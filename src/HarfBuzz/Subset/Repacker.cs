// Port of the overflow resolution of hb-repacker.hh, graph/graph.hh and graph/serialize.hh: the
// packed object graph is re-sorted (shortest distance with priorities), 32-bit subgraphs get their
// own spaces, shared children are duplicated, and the result is serialized again.
// The GSUB/GPOS specializations (extension promotion, subtable splitting) are in RepackerSplit.cs.
namespace HarfBuzz.Subset;

internal static partial class Repacker
{
    private const int MaxIterations = 500;
    internal const int MaxVertices = 800000;
    private const int MaxSpaces = 8000;
    private const uint Invalid = 0xFFFFFFFF;

    internal sealed class RepackException(string message) : Exception(message);

    internal sealed class Vertex
    {
        public long Distance;
        public uint Space;
        public long Start, End;
        public uint Priority;
        /// <summary>The object's bytes: the first <see cref="Size"/> bytes of <see cref="Data"/>, which duplicates share.</summary>
        public byte[] Data = [];
        public int Size;
        public List<SerializeLink> RealLinks = [];
        public List<SerializeLink> VirtualLinks = [];
        public uint IncomingEdges;
        public uint SingleParent = Invalid;
        public bool HasIncomingVirtualEdges;
        public readonly Dictionary<uint, uint> Parents = [];
        public readonly HashSet<uint> VirtualParents = [];

        public int TableSize => Size;

        public Span<byte> Bytes => Data.AsSpan(0, Size);

        /// <summary><c>set_buffer</c> with a new buffer.</summary>
        public void SetBuffer(byte[] data)
        {
            Data = data;
            Size = data.Length;
        }

        /// <summary><c>shrink_buffer</c> / <c>set_buffer (head, head + size)</c>: keeps the first <paramref name="size"/> bytes.</summary>
        public void Truncate(int size) => Size = size;

        /// <summary><c>sort_real_links</c> (<c>link_t::cmp</c>: position, then object index).</summary>
        public void SortRealLinks() => RealLinks.Sort(static (a, b) => a.Position != b.Position ? a.Position.CompareTo(b.Position) : a.ObjIdx.CompareTo(b.ObjIdx));

        /// <summary><c>hb_vector_t::remove_unordered</c> on the real links.</summary>
        public void RemoveRealLinkUnordered(int i)
        {
            int last = RealLinks.Count - 1;
            if (i != last) RealLinks[i] = RealLinks[last];
            RealLinks.RemoveAt(last);
        }

        public void AddRealLink(int width, uint objIdx, int position) =>
            RealLinks.Add(new SerializeLink { Width = (byte)width, ObjIdx = (int)objIdx, Position = position });

        /// <summary><c>position_to_index_map</c>.</summary>
        public Dictionary<int, uint> PositionToIndexMap()
        {
            Dictionary<int, uint> r = new(RealLinks.Count);
            foreach (SerializeLink l in RealLinks) r[l.Position] = (uint)l.ObjIdx;
            return r;
        }

        /// <summary><c>dedup_virtual_links</c>.</summary>
        public void DedupVirtualLinks(List<uint> removed)
        {
            if (VirtualLinks.Count <= 1) return;
            HashSet<int> seen = [];
            int w = 0;
            for (int r = 0; r < VirtualLinks.Count; r++)
            {
                int objIdx = VirtualLinks[r].ObjIdx;
                if (!seen.Add(objIdx))
                {
                    removed.Add((uint)objIdx);
                    continue;
                }
                VirtualLinks[w++] = VirtualLinks[r];
            }
            VirtualLinks.RemoveRange(w, VirtualLinks.Count - w);
        }

        public bool IsShared => Parents.Count > VirtualParents.Count + 1;

        public bool IsLeaf => RealLinks.Count == 0 && VirtualLinks.Count == 0;

        public IEnumerable<uint> ParentsIter()
        {
            if (SingleParent != Invalid) yield return SingleParent;
            foreach (uint p in Parents.Keys) yield return p;
        }

        public IEnumerable<(SerializeLink Link, bool Virtual, int Index)> AllLinks()
        {
            for (int i = 0; i < RealLinks.Count; i++) yield return (RealLinks[i], false, i);
            for (int i = 0; i < VirtualLinks.Count; i++) yield return (VirtualLinks[i], true, i);
        }

        public uint IncomingEdgesFromParent(uint parent)
        {
            if (SingleParent != Invalid) return SingleParent == parent ? 1u : 0u;
            return Parents.TryGetValue(parent, out uint c) ? c : 0;
        }

        public void ResetParents()
        {
            IncomingEdges = 0;
            HasIncomingVirtualEdges = false;
            SingleParent = Invalid;
            Parents.Clear();
            VirtualParents.Clear();
        }

        public void AddParent(uint parent, bool isVirtual)
        {
            HasIncomingVirtualEdges |= isVirtual;
            if (isVirtual) VirtualParents.Add(parent);
            if (IncomingEdges == 0)
            {
                SingleParent = parent;
                IncomingEdges = 1;
                return;
            }
            if (SingleParent != Invalid)
            {
                Parents[SingleParent] = 1;
                SingleParent = Invalid;
            }
            if (Parents.TryGetValue(parent, out uint v)) Parents[parent] = v + 1;
            else Parents[parent] = 1;
            IncomingEdges++;
        }

        public void RemoveParent(uint parent)
        {
            if (parent == SingleParent)
            {
                SingleParent = Invalid;
                IncomingEdges--;
                VirtualParents.Clear();
                return;
            }
            if (Parents.TryGetValue(parent, out uint v))
            {
                IncomingEdges--;
                if (v > 1)
                {
                    Parents[parent] = v - 1;
                }
                else
                {
                    Parents.Remove(parent);
                    VirtualParents.Remove(parent);
                }
                if (IncomingEdges == 1)
                {
                    using Dictionary<uint, uint>.KeyCollection.Enumerator e = Parents.Keys.GetEnumerator();
                    e.MoveNext();
                    SingleParent = e.Current;
                    Parents.Clear();
                }
            }
        }

        public bool RaisePriority()
        {
            if (HasMaxPriority) return false;
            Priority++;
            return true;
        }

        public bool GiveMaxPriority()
        {
            bool result = false;
            while (!HasMaxPriority)
            {
                result = true;
                Priority++;
            }
            return result;
        }

        public bool HasMaxPriority => Priority >= 3;

        public long ModifiedDistance(uint order)
        {
            long md = Math.Clamp(Distance + DistanceModifier(), 0L, long.MaxValue >> 18);
            if (HasMaxPriority) md = 0;
            return (md << 18) | (0x003FFFF & order);
        }

        private long DistanceModifier()
        {
            if (Priority == 0) return 0;
            long ts = TableSize;
            return Priority == 1 ? -ts / 2 : -ts;
        }
    }

    internal sealed partial class Graph
    {
        public readonly List<Vertex> Vertices = [];
        public List<uint> Ordering = [];
        private bool _parentsInvalid = true, _distanceInvalid = true, _positionsInvalid = true;
        private readonly List<uint> _numRootsForSpace = [1];

        public static Graph Create(IReadOnlyList<SerializeObject?> objects, byte[] buf) =>
            Create(objects.Count, i => objects[i] is { } o
                ? new Vertex
                {
                    Data = buf.AsSpan(o.Head, o.Tail - o.Head).ToArray(),
                    Size = o.Tail - o.Head,
                    RealLinks = [.. o.RealLinks],
                    VirtualLinks = [.. o.VirtualLinks],
                }
                : null);

        /// <summary><c>graph_t::create</c> over <paramref name="count"/> packed objects (the first may be the nil object).</summary>
        public static Graph Create(int count, Func<int, Vertex?> vertexAt)
        {
            if (count > MaxVertices) throw new RepackException("limit");
            Graph g = new();
            bool removedNil = false;
            uint[] ordering = new uint[count];
            int order = count;
            int skip = 0;
            for (int i = 0; i < count; i++)
            {
                Vertex? vertex = vertexAt(i);
                if (i == 0 && vertex is null)
                {
                    removedNil = true;
                    order--;
                    skip++;
                    continue;
                }
                Vertex v = vertex ?? throw new RepackException("invalid object");
                g.Vertices.Add(v);
                ValidateLinks(v, count, removedNil);
                uint objIdx = (uint)(i - skip);
                ordering[--order] = objIdx;
                if (!removedNil) continue;
                for (int k = 0; k < v.RealLinks.Count; k++)
                {
                    SerializeLink l = v.RealLinks[k];
                    l.ObjIdx--;
                    v.RealLinks[k] = l;
                }
                for (int k = 0; k < v.VirtualLinks.Count; k++)
                {
                    SerializeLink l = v.VirtualLinks[k];
                    l.ObjIdx--;
                    v.VirtualLinks[k] = l;
                }
            }
            g.Ordering = [.. ordering.AsSpan(0, count - skip)];
            g.IsFullyConnected();
            return g;
        }

        private static void ValidateLinks(Vertex v, int numObjects, bool removedNil)
        {
            HashSet<int> assigned = [];
            foreach (SerializeLink l in v.RealLinks)
            {
                if (l.ObjIdx < 0 || l.ObjIdx >= numObjects || (removedNil && l.ObjIdx == 0)) throw new RepackException("invalid object index");
                int start = l.Position, end = start + l.Width - 1;
                if (l.Width is < 2 or > 4) throw new RepackException("invalid link width");
                if (start < 0 || end < start || end >= v.TableSize) throw new RepackException("link out of bounds");
                for (int b = start; b <= end; b++)
                    if (!assigned.Add(b)) throw new RepackException("overlapping links");
            }
        }

        public uint RootIdx => Ordering[0];

        public void IsFullyConnected()
        {
            UpdateParents();
            if (Vertices[(int)RootIdx].IncomingEdges != 0) throw new RepackException("orphaned");
            for (uint i = 0; i < RootIdx; i++)
                if (Vertices[(int)i].IncomingEdges == 0) throw new RepackException("orphaned");
        }

        public void UpdateParents()
        {
            if (!_parentsInvalid) return;
            int count = Vertices.Count;
            foreach (Vertex v in Vertices) v.ResetParents();
            for (int p = 0; p < count; p++)
            {
                foreach (SerializeLink l in Vertices[p].RealLinks)
                {
                    if ((uint)l.ObjIdx >= count) throw new RepackException("invalid");
                    Vertices[l.ObjIdx].AddParent((uint)p, false);
                }
                foreach (SerializeLink l in Vertices[p].VirtualLinks)
                {
                    if ((uint)l.ObjIdx >= count) throw new RepackException("invalid");
                    Vertices[l.ObjIdx].AddParent((uint)p, true);
                }
            }
            _parentsInvalid = false;
        }

        public void UpdatePositions()
        {
            if (!_positionsInvalid) return;
            long pos = 0;
            foreach (uint i in Ordering)
            {
                Vertex v = Vertices[(int)i];
                v.Start = pos;
                pos += v.TableSize;
                v.End = pos;
            }
            _positionsInvalid = false;
        }

        private void UpdateDistances()
        {
            if (!_distanceInvalid) return;
            int count = Vertices.Count;
            foreach (Vertex v in Vertices) v.Distance = long.MaxValue;
            Vertices[(int)RootIdx].Distance = 0;
            PriorityQueue<uint, long> queue = new();
            queue.Enqueue(RootIdx, 0);
            bool[] visited = new bool[count];
            while (queue.Count > 0)
            {
                uint nextIdx = queue.Dequeue();
                if (visited[nextIdx]) continue;
                Vertex next = Vertices[(int)nextIdx];
                long nextDistance = next.Distance;
                visited[nextIdx] = true;
                foreach ((SerializeLink link, _, _) in next.AllLinks())
                {
                    if ((uint)link.ObjIdx >= count) throw new RepackException("out of bounds");
                    if (visited[link.ObjIdx]) continue;
                    Vertex child = Vertices[link.ObjIdx];
                    int linkWidth = link.Width != 0 ? link.Width : 4;
                    long childWeight = child.TableSize + ((1L << (linkWidth * 8)) * (child.Space + 1));
                    long childDistance = nextDistance + childWeight;
                    if (childDistance < child.Distance)
                    {
                        child.Distance = childDistance;
                        queue.Enqueue((uint)link.ObjIdx, childDistance);
                    }
                }
            }
            _distanceInvalid = false;
        }

        public void SortShortestDistanceIfNeeded()
        {
            if (!_positionsInvalid) return;
            SortShortestDistance();
        }

        public void SortShortestDistance()
        {
            _positionsInvalid = true;
            if (Vertices.Count <= 1) return;
            UpdateDistances();
            PriorityQueue<uint, long> queue = new();
            uint[] newOrdering = new uint[Vertices.Count];
            uint[] removedEdges = new uint[Vertices.Count];
            UpdateParents();
            queue.Enqueue(RootIdx, Vertices[(int)RootIdx].ModifiedDistance(0));
            uint order = 1;
            int pos = 0;
            while (queue.Count > 0)
            {
                uint nextId = queue.Dequeue();
                if (pos >= newOrdering.Length) throw new RepackException("cycle");
                newOrdering[pos++] = nextId;
                Vertex next = Vertices[(int)nextId];
                foreach ((SerializeLink link, _, _) in next.AllLinks())
                {
                    if ((uint)link.ObjIdx >= Vertices.Count) throw new RepackException("out of bounds");
                    removedEdges[link.ObjIdx]++;
                    Vertex v = Vertices[link.ObjIdx];
                    if (v.IncomingEdges - removedEdges[link.ObjIdx] == 0)
                        queue.Enqueue((uint)link.ObjIdx, v.ModifiedDistance(order++));
                }
            }
            if (pos != Vertices.Count) throw new RepackException("orphaned");
            Ordering = [.. newOrdering];
        }

        private void TraverseBfs(uint start, Func<uint, SerializeLink?, uint, uint, bool> visitEdge, bool realLinksOnly = false)
        {
            if (start >= Vertices.Count) throw new RepackException("out of bounds");
            if (!visitEdge(Invalid, null, start, 0)) return;
            List<uint> queue = [start];
            int head = 0;
            uint depth = 0;
            while (head < queue.Count)
            {
                int levelEnd = queue.Count;
                while (head < levelEnd)
                {
                    uint nodeIdx = queue[head++];
                    Vertex v = Vertices[(int)nodeIdx];
                    int numReal = v.RealLinks.Count;
                    int total = numReal + (realLinksOnly ? 0 : v.VirtualLinks.Count);
                    for (int i = 0; i < total; i++)
                    {
                        SerializeLink link = i < numReal ? v.RealLinks[i] : v.VirtualLinks[i - numReal];
                        uint child = (uint)link.ObjIdx;
                        if (!visitEdge(nodeIdx, link, child, depth + 1)) continue;
                        if (queue.Count >= Vertices.Count) throw new RepackException("cycle");
                        queue.Add(child);
                    }
                }
                depth++;
            }
        }

        public void FindSubgraph(uint node, Dictionary<uint, uint> subgraph)
        {
            TraverseBfs(node, (_, _, child, depth) =>
            {
                if (depth == 0) return true;
                if (subgraph.TryGetValue(child, out uint c))
                {
                    subgraph[child] = c + 1;
                    return false;
                }
                subgraph[child] = 1;
                return true;
            });
        }

        public void FindSubgraph(uint node, Set subgraph)
        {
            TraverseBfs(node, (_, _, child, _) =>
            {
                if (subgraph.Has(child)) return false;
                subgraph.Add(child);
                return true;
            });
        }

        public void Find32BitRoots(uint node, Set found)
        {
            Set visited = new();
            TraverseBfs(node, (parent, link, child, _) =>
            {
                if (link is not null && found.Has(parent)) return false;
                if (link is { } l && !l.IsSigned && l.Width == 4)
                {
                    found.Add((uint)l.ObjIdx);
                    visited.Add((uint)l.ObjIdx);
                    return false;
                }
                if (visited.Has(child)) return false;
                visited.Add(child);
                return true;
            }, true);
        }

        private void FindSpaceRoots(Set visited, Set roots)
        {
            uint rootIndex = RootIdx;
            foreach (uint i in Ordering)
            {
                if (visited.Has(i)) continue;
                foreach (SerializeLink l in Vertices[(int)i].RealLinks)
                {
                    if (l.IsSigned || l.Width < 3) continue;
                    if (i == rootIndex && l.Width == 3) continue;
                    if (l.Width >= 3)
                    {
                        Set subRoots = new();
                        Find32BitRoots((uint)l.ObjIdx, subRoots);
                        if (!subRoots.IsEmpty)
                        {
                            foreach (uint s in subRoots)
                            {
                                roots.Add(s);
                                FindSubgraph(s, visited);
                            }
                            continue;
                        }
                    }
                    roots.Add((uint)l.ObjIdx);
                    FindSubgraph((uint)l.ObjIdx, visited);
                }
            }
        }

        public bool AssignSpaces()
        {
            UpdateParents();
            foreach (Vertex v in Vertices)
            {
                v.Space = 0;
                v.Priority = 0;
            }
            _numRootsForSpace.Clear();
            _numRootsForSpace.Add(1);
            _distanceInvalid = true;
            _positionsInvalid = true;
            Set visited = new(), roots = new();
            FindSpaceRoots(visited, roots);
            visited.Invert();
            if (roots.IsEmpty) return false;
            while (!roots.IsEmpty)
            {
                uint next = roots.Min;
                Set connected = new();
                FindConnectedNodes(next, roots, visited, connected);
                IsolateSubgraph(connected);
                uint nextSpace = NextSpace;
                if (nextSpace >= MaxSpaces) throw new RepackException("limit");
                _numRootsForSpace.Add(0);
                foreach (uint root in connected)
                {
                    Vertices[(int)root].Space = nextSpace;
                    _numRootsForSpace[(int)nextSpace]++;
                    _distanceInvalid = true;
                    _positionsInvalid = true;
                }
            }
            return true;
        }

        private void WideParents(Set nodes, Dictionary<uint, uint> counts, Set parents)
        {
            Set allParents = new();
            foreach (uint n in nodes)
            {
                counts[n] = 0;
                foreach (uint p in Vertices[(int)n].ParentsIter()) allParents.Add(p);
            }
            foreach (uint p in allParents)
            {
                foreach (SerializeLink l in Vertices[(int)p].RealLinks)
                {
                    if ((l.Width == 3 || l.Width == 4) && !l.IsSigned && counts.TryGetValue((uint)l.ObjIdx, out uint c))
                    {
                        counts[(uint)l.ObjIdx] = c + 1;
                        parents.Add(p);
                    }
                }
            }
        }

        public bool IsolateSubgraph(Set roots)
        {
            UpdateParents();
            Dictionary<uint, uint> subgraph = [];
            Set parents = new();
            WideParents(roots, subgraph, parents);
            foreach (uint r in roots) FindSubgraph(r, subgraph);

            Dictionary<uint, uint> indexMap = [];
            bool madeChanges = false;
            foreach ((uint node, uint incoming) in subgraph.ToArray())
            {
                if (incoming < Vertices[(int)node].IncomingEdges)
                {
                    madeChanges = true;
                    DuplicateSubgraph(node, indexMap);
                }
            }
            if (!madeChanges) return false;

            List<uint> newSubgraph = [];
            foreach (uint n in subgraph.Keys) newSubgraph.Add(indexMap.TryGetValue(n, out uint v) ? v : n);
            RemapObjIndices(indexMap, newSubgraph, false);
            RemapObjIndices(indexMap, [.. parents], true);
            foreach (uint next in roots.ToArray())
            {
                if (indexMap.TryGetValue(next, out uint v))
                {
                    roots.Remove(next);
                    roots.Add(v);
                }
            }
            return true;
        }

        public void DuplicateSubgraph(uint node, Dictionary<uint, uint> indexMap)
        {
            TraverseBfs(node, (_, _, child, _) =>
            {
                if (indexMap.ContainsKey(child)) return false;
                indexMap[child] = Duplicate(child);
                return true;
            });
        }

        public uint Duplicate(uint nodeIdx, bool copyTable = false)
        {
            if (nodeIdx >= Vertices.Count) throw new RepackException("out of bounds");
            if (Vertices.Count >= MaxVertices) throw new RepackException("limit");
            _positionsInvalid = true;
            _distanceInvalid = true;
            Vertex child = Vertices[(int)nodeIdx];
            Vertex clone = new()
            {
                Data = copyTable && child.Size != 0 ? child.Bytes.ToArray() : child.Data,
                Size = child.Size,
                Distance = child.Distance,
                Space = child.Space,
            };
            Vertices.Add(clone);
            uint cloneIdx = (uint)Vertices.Count - 1;
            Ordering.Add(cloneIdx);
            foreach (SerializeLink l in child.RealLinks)
            {
                clone.RealLinks.Add(l);
                Vertices[l.ObjIdx].AddParent(cloneIdx, false);
            }
            foreach (SerializeLink l in child.VirtualLinks)
            {
                clone.VirtualLinks.Add(l);
                Vertices[l.ObjIdx].AddParent(cloneIdx, true);
            }
            return cloneIdx;
        }

        /// <summary><c>duplicate (parents, child)</c>; <see cref="Invalid"/> for INVALID_ARGUMENT.</summary>
        public uint Duplicate(Set parents, uint childIdx)
        {
            if (parents.IsEmpty) return Invalid;
            if (childIdx >= Vertices.Count) throw new RepackException("out of bounds");
            UpdateParents();
            Vertex child = Vertices[(int)childIdx];
            uint linksToChild = 0;
            foreach (uint p in parents)
            {
                if (p >= Vertices.Count) throw new RepackException("out of bounds");
                linksToChild += child.IncomingEdgesFromParent(p);
            }
            if (child.IncomingEdges <= linksToChild || child.HasIncomingVirtualEdges) return Invalid;
            uint cloneIdx = Duplicate(childIdx);
            foreach (uint p0 in parents)
            {
                uint p = p0;
                if (p == cloneIdx) p++;
                Vertex parent = Vertices[(int)p];
                for (int i = 0; i < parent.RealLinks.Count; i++)
                {
                    if (parent.RealLinks[i].ObjIdx != childIdx) continue;
                    SerializeLink l = parent.RealLinks[i];
                    ReassignLink(ref l, p, cloneIdx, false);
                    parent.RealLinks[i] = l;
                }
                for (int i = 0; i < parent.VirtualLinks.Count; i++)
                {
                    if (parent.VirtualLinks[i].ObjIdx != childIdx) continue;
                    SerializeLink l = parent.VirtualLinks[i];
                    ReassignLink(ref l, p, cloneIdx, true);
                    parent.VirtualLinks[i] = l;
                }
            }
            return cloneIdx;
        }

        private void ReassignLink(ref SerializeLink link, uint parentIdx, uint newIdx, bool isVirtual)
        {
            uint oldIdx = (uint)link.ObjIdx;
            link.ObjIdx = (int)newIdx;
            Vertices[(int)oldIdx].RemoveParent(parentIdx);
            Vertices[(int)newIdx].AddParent(parentIdx, isVirtual);
        }

        private void RemapObjIndices(Dictionary<uint, uint> idMap, List<uint> subgraph, bool onlyWide)
        {
            if (idMap.Count == 0) return;
            foreach (uint i in subgraph)
            {
                Vertex vertex = Vertices[(int)i];
                for (int k = 0; k < vertex.RealLinks.Count; k++)
                {
                    SerializeLink l = vertex.RealLinks[k];
                    if (!idMap.TryGetValue((uint)l.ObjIdx, out uint v)) continue;
                    if (onlyWide && (l.IsSigned || (l.Width != 4 && l.Width != 3))) continue;
                    ReassignLink(ref l, i, v, false);
                    vertex.RealLinks[k] = l;
                }
                for (int k = 0; k < vertex.VirtualLinks.Count; k++)
                {
                    SerializeLink l = vertex.VirtualLinks[k];
                    if (!idMap.TryGetValue((uint)l.ObjIdx, out uint v)) continue;
                    if (onlyWide && (l.IsSigned || (l.Width != 4 && l.Width != 3))) continue;
                    ReassignLink(ref l, i, v, true);
                    vertex.VirtualLinks[k] = l;
                }
            }
        }

        private void FindConnectedNodes(uint start, Set targets, Set visited, Set connected)
        {
            if (visited.Has(start)) return;
            Stack<uint> stack = new();
            void Handle(uint n)
            {
                visited.Add(n);
                if (targets.Has(n))
                {
                    targets.Remove(n);
                    connected.Add(n);
                }
                stack.Push(n);
            }
            Handle(start);
            while (stack.Count > 0)
            {
                uint n = stack.Pop();
                Vertex v = Vertices[(int)n];
                foreach ((SerializeLink l, _, _) in v.AllLinks())
                {
                    if (visited.Has((uint)l.ObjIdx)) continue;
                    Handle((uint)l.ObjIdx);
                }
                foreach (uint p in v.ParentsIter().ToArray())
                {
                    if (visited.Has(p)) continue;
                    Handle(p);
                }
            }
        }

        public uint IndexForOffset(uint node, int position)
        {
            if (node >= Vertices.Count) throw new RepackException("out of bounds");
            Vertex v = Vertices[(int)node];
            if (position < 0 || position >= v.TableSize) throw new RepackException("out of bounds");
            foreach (SerializeLink l in v.RealLinks)
                if (l.Position == position) return (uint)l.ObjIdx;
            return Invalid;
        }

        public long FindSubgraphSize(uint node, Set subgraph, uint maxDepth = Invalid)
        {
            long size = 0;
            TraverseBfs(node, (_, _, child, depth) =>
            {
                if (subgraph.Has(child)) return false;
                subgraph.Add(child);
                size += Vertices[(int)child].TableSize;
                return depth < maxDepth;
            }, true);
            return size;
        }

        public uint NewNode(byte[] data)
        {
            if (Vertices.Count >= MaxVertices) throw new RepackException("limit");
            _positionsInvalid = true;
            _distanceInvalid = true;
            Vertices.Add(new Vertex { Data = data, Size = data.Length });
            uint idx = (uint)Vertices.Count - 1;
            Ordering.Add(idx);
            return idx;
        }

        public bool RaiseChildrensPriority(uint parent)
        {
            bool made = false;
            foreach ((SerializeLink l, _, _) in Vertices[(int)parent].AllLinks()) made |= Vertices[l.ObjIdx].RaisePriority();
            return made;
        }

        public uint NumRootsForSpace(uint space) => _numRootsForSpace[(int)space];

        public uint NextSpace => (uint)_numRootsForSpace.Count;

        public void MoveToNewSpace(Set indices)
        {
            if (_numRootsForSpace.Count >= MaxSpaces) throw new RepackException("limit");
            _numRootsForSpace.Add(0);
            uint newSpace = (uint)_numRootsForSpace.Count - 1;
            foreach (uint index in indices)
            {
                Vertex node = Vertices[(int)index];
                _numRootsForSpace[(int)node.Space]--;
                _numRootsForSpace[(int)newSpace]++;
                node.Space = newSpace;
                _distanceInvalid = true;
                _positionsInvalid = true;
            }
        }

        public uint SpaceFor(uint index, out uint root)
        {
            while (true)
            {
                Vertex node = Vertices[(int)index];
                if (node.Space != 0)
                {
                    root = index;
                    return node.Space;
                }
                if (node.IncomingEdges == 0)
                {
                    root = index;
                    return 0;
                }
                using IEnumerator<uint> e = node.ParentsIter().GetEnumerator();
                e.MoveNext();
                index = e.Current;
            }
        }

        private static long ComputeOffset(Graph g, uint parentIdx, SerializeLink link)
        {
            Vertex parent = g.Vertices[(int)parentIdx], child = g.Vertices[link.ObjIdx];
            long offset = link.Whence switch
            {
                Whence.Head => child.Start - parent.Start,
                Whence.Tail => child.Start - parent.End,
                _ => child.Start,
            };
            return offset - link.Bias;
        }

        private static bool IsValidOffset(long offset, SerializeLink link)
        {
            if (link.Width == 0) return link.IsSigned || offset >= 0;
            if (link.IsSigned)
                return link.Width == 4 ? offset >= int.MinValue && offset <= int.MaxValue : offset >= short.MinValue && offset <= short.MaxValue;
            return link.Width switch
            {
                4 => offset >= 0 && offset < (1L << 32),
                3 => offset >= 0 && offset < (1 << 24),
                _ => offset >= 0 && offset < (1 << 16),
            };
        }

        public bool WillOverflow(List<(uint Parent, uint Child)>? overflows = null)
        {
            overflows?.Clear();
            UpdatePositions();
            HashSet<uint> overflowing = [];
            foreach (uint p in Ordering)
            {
                overflowing.Clear();
                foreach (SerializeLink link in Vertices[(int)p].RealLinks)
                {
                    long offset = ComputeOffset(this, p, link);
                    if (IsValidOffset(offset, link)) continue;
                    if (overflows is null) return true;
                    if (!overflowing.Add((uint)link.ObjIdx)) continue;
                    overflows.Add((p, (uint)link.ObjIdx));
                }
            }
            return overflows is not null && overflows.Count > 0;
        }

        public byte[]? Serialize()
        {
            long size = 0;
            foreach (Vertex v in Vertices) size += v.TableSize;
            if (size == 0) return [];
            if (size > int.MaxValue) return null;
            byte[] buffer = new byte[size];
            Serializer c = new(buffer, buffer.Length);
            c.StartSerialize();
            int[] idMap = new int[Ordering.Count];
            for (int pos = Ordering.Count - 1; pos >= 0; pos--)
            {
                uint i = Ordering[pos];
                c.Push();
                Vertex v = Vertices[(int)i];
                int start = c.AllocateSize(v.TableSize);
                if (start < 0) return null;
                v.Bytes.CopyTo(c.Span(start, v.TableSize));
                foreach (SerializeLink link in v.RealLinks)
                {
                    if (link.Width == 0) continue;
                    if (link.Position < 0 || link.Position > v.TableSize || v.TableSize - link.Position < link.Width)
                    {
                        c.Err(SerializeError.Other);
                        continue;
                    }
                    c.Span(start + link.Position, link.Width).Clear();
                    c.AddLink(start + link.Position, link.Width, idMap[link.ObjIdx], link.Whence, link.Bias, link.IsSigned && link.Width != 3);
                }
                idMap[i] = c.PopPack(false);
            }
            c.EndSerialize();
            if (c.InError) return null;
            return c.CopyBytes();
        }
    }

    public static byte[]? ResolveOverflows(IReadOnlyList<SerializeObject?> packed, byte[] buf, uint tag, int maxRounds = 32) =>
        ResolveOverflows(() => Graph.Create(packed, buf), tag, maxRounds, false);

    /// <summary><c>hb_resolve_overflows</c>.</summary>
    internal static byte[]? ResolveOverflows(Func<Graph> create, uint tag, int maxRounds, bool recalculateExtensions)
    {
        try
        {
            Graph g = create();
            ResolveGraphOverflows(tag, maxRounds, recalculateExtensions, g);
            return g.Serialize();
        }
        catch (RepackException e)
        {
            if (Environment.GetEnvironmentVariable("HB_SUBSET_DEBUG") == "1") Console.Error.WriteLine("repack: " + e.Message);
            return null;
        }
    }

    internal static void ResolveGraphOverflows(uint tag, int maxRounds, bool alwaysRecalculateExtensions, Graph g)
    {
        g.SortShortestDistance();
        if (!g.WillOverflow()) return;
        bool isGsubOrGpos = tag == OT.OtTags.Gpos || tag == OT.OtTags.Gsub;
        if (isGsubOrGpos) GsubGposSpecialization(tag, alwaysRecalculateExtensions, g);

        int round = 0, totalIterations = 0;
        List<(uint Parent, uint Child)> overflows = [];
        while (round < maxRounds && totalIterations < MaxIterations)
        {
            if (!g.WillOverflow(overflows)) break;
            totalIterations++;
            Set priorityBumpedParents = new();
            if (!TryIsolatingSubgraphs(overflows, g))
            {
                round++;
                if (!ProcessOverflows(overflows, priorityBumpedParents, g)) break;
            }
            g.SortShortestDistance();
        }

        if (g.WillOverflow())
        {
            if (isGsubOrGpos && !alwaysRecalculateExtensions)
            {
                ResolveGraphOverflows(tag, maxRounds, true, g);
                return;
            }
            throw new RepackException("overflow resolution failed");
        }
    }

    private static void GsubGposSpecialization(uint tag, bool alwaysRecalculateExtensions, Graph g)
    {
        if (!alwaysRecalculateExtensions)
        {
            AssignSpacesAndSort(g);
            return;
        }
        GsubGposContext? ctx = GsubGposContext.Create(tag, g);
        if (ctx is null)
        {
            AssignSpacesAndSort(g);
            return;
        }
        PresplitSubtablesIfNeeded(ctx);
        PromoteExtensionsIfNeeded(ctx);
        g.SortShortestDistanceIfNeeded();
        if (!g.WillOverflow()) return;
        AssignSpacesAndSort(g);
    }

    /// <summary><c>gsubgpos_graph_context_t</c>.</summary>
    internal sealed partial class GsubGposContext
    {
        public uint TableTag;
        public Graph G = null!;
        public uint LookupListIndex;
        public readonly SortedSet<uint> Lookups = [];
        public readonly Dictionary<uint, uint> SubtableToExtension = [];

        public uint ExtensionType => TableTag == OT.OtTags.Gpos ? 9u : 7u;

        public static GsubGposContext? Create(uint tag, Graph g)
        {
            Vertex rootV = g.Vertices[(int)g.RootIdx];
            byte[] root = rootV.Data;
            // GSTAR::sanitize (GSUBGPOS::get_size).
            if (rootV.Size < 10 || U16(root, 0) != 1) return null;
            int minor = U16(root, 2);
            int size = 10 + (minor >= 1 ? 4 : 0) + (minor >= 2 ? 12 : 0);
            if (rootV.Size < size) return null;
            GsubGposContext c = new() { TableTag = tag, G = g };
            // get_lookup_list_field_offset: the 32-bit lookupList2 of a 1.2 table when it is set, whose
            // LookupList has 32-bit offsets (find_lookups<MediumTypes>: MediumTypes::HBLUINT).
            bool medium = minor >= 2 && (root[22] | root[23] | root[24] | root[25]) != 0;
            int listField = medium ? 22 : 8;
            int offSize = medium ? 4 : 2;
            uint list = g.IndexForOffset(g.RootIdx, listField);
            if (list == Invalid) throw new RepackException("invalid");
            c.LookupListIndex = list;
            Vertex llV = g.Vertices[(int)list];
            byte[] ll = llV.Data;
            if (llV.Size < 2) return null;
            int n = U16(ll, 0);
            if (llV.Size < offSize * n) return null;
            for (int i = 0; i < n; i++)
            {
                uint lookup = g.IndexForOffset(list, 2 + (i * offSize));
                if (lookup == Invalid) throw new RepackException("invalid");
                if (!LookupSanitize(g.Vertices[(int)lookup])) continue;
                c.Lookups.Add(lookup);
            }
            return c;
        }

        public static bool LookupSanitize(Vertex v)
        {
            byte[] d = v.Data;
            if (v.Size < 6) return false;
            int size = 6 + (2 * U16(d, 4)) + ((U16(d, 2) & 0x10) != 0 ? 2 : 0);
            return v.Size >= size;
        }

        public int NumberOfSubtables(uint lookup) => U16(G.Vertices[(int)lookup].Data, 4);

        public bool IsExtension(uint lookup) => U16(G.Vertices[(int)lookup].Data, 0) == ExtensionType;

        public void MakeExtension(uint lookup)
        {
            byte[] d = G.Vertices[(int)lookup].Data;
            uint type = U16(d, 0);
            if (type == ExtensionType) return;
            HashSet<uint> seen = [];
            List<uint> subtables = [];
            int n = U16(d, 4);
            for (int i = 0; i < n; i++)
            {
                uint st = G.IndexForOffset(lookup, 6 + (2 * i));
                if (st == Invalid) throw new RepackException("invalid");
                if (!seen.Add(st)) continue;
                subtables.Add(st);
            }
            foreach (uint st in subtables) MakeSubtableExtension(lookup, st, type);
            d[0] = (byte)(ExtensionType >> 8);
            d[1] = (byte)ExtensionType;
        }

        public uint CreateExtensionSubtable(uint subtable, uint type)
        {
            byte[] ext = new byte[8];
            ext[1] = 1;
            ext[2] = (byte)(type >> 8);
            ext[3] = (byte)type;
            uint idx = G.NewNode(ext);
            G.Vertices[(int)idx].RealLinks.Add(new SerializeLink { Width = 4, ObjIdx = (int)subtable, Position = 4 });
            return idx;
        }

        private void MakeSubtableExtension(uint lookup, uint subtable, uint type)
        {
            bool existing = SubtableToExtension.TryGetValue(subtable, out uint ext);
            if (!existing)
            {
                ext = CreateExtensionSubtable(subtable, type);
                SubtableToExtension[subtable] = ext;
            }
            Vertex sv = G.Vertices[(int)subtable], lv = G.Vertices[(int)lookup];
            int replaced = 0;
            for (int i = 0; i < lv.RealLinks.Count; i++)
            {
                if (lv.RealLinks[i].ObjIdx != subtable) continue;
                SerializeLink l = lv.RealLinks[i];
                l.ObjIdx = (int)ext;
                lv.RealLinks[i] = l;
                replaced++;
            }
            Vertex ev = G.Vertices[(int)ext];
            for (int i = 0; i < replaced; i++)
            {
                sv.RemoveParent(lookup);
                ev.AddParent(lookup, false);
            }
            if (!existing) sv.AddParent(ext, false);
        }
    }

    /// <summary><c>lookup_size_t::cmp</c>.</summary>
    private readonly struct LookupSizeComparer : HbSort.IComparer<(uint Index, long Size, int NumSubtables)>
    {
        public int Compare(in (uint Index, long Size, int NumSubtables) a, in (uint Index, long Size, int NumSubtables) b)
        {
            double pa = (double)a.NumSubtables / a.Size, pb = (double)b.NumSubtables / b.Size;
            if (pa == pb) return (int)b.Index - (int)a.Index;
            double d = pb - pa;
            return d < 0 ? -1 : d > 0 ? 1 : 0;
        }
    }

    /// <summary><c>_promote_extensions_if_needed</c>.</summary>
    private static void PromoteExtensionsIfNeeded(GsubGposContext c)
    {
        if (c.Lookups.Count == 0) return;
        Graph g = c.G;
        long totalLookupTableSizes = 0;
        List<(uint Index, long Size, int NumSubtables)> sizes = [];
        foreach (uint li in c.Lookups)
        {
            totalLookupTableSizes += g.Vertices[(int)li].TableSize;
            sizes.Add((li, g.FindSubgraphSize(li, new Set()), c.NumberOfSubtables(li)));
        }
        (uint, long, int)[] arr = [.. sizes];
        HbSort.Sort(arr.AsSpan(), new LookupSizeComparer());

        long lookupListSize = g.Vertices[(int)c.LookupListIndex].TableSize;
        long l2l3 = lookupListSize + totalLookupTableSizes;
        long l3l4 = totalLookupTableSizes;
        long l4plus = 0;
        foreach ((_, _, int ns) in arr)
        {
            l3l4 += ns * 8;
            l4plus += ns * 8;
        }
        bool layersFull = false;
        foreach ((uint li, long size, int ns) in arr)
        {
            if (c.IsExtension(li)) continue;
            if (!layersFull)
            {
                long lookupSize = g.Vertices[(int)li].TableSize;
                long subtablesSize = g.FindSubgraphSize(li, new Set(), 1) - lookupSize;
                long remaining = size - subtablesSize - lookupSize;
                l3l4 += subtablesSize;
                l3l4 -= ns * 8;
                l4plus += subtablesSize + remaining;
                if (l2l3 < (1 << 16) && l3l4 < (1 << 16) && l4plus < (1 << 16)) continue;
                layersFull = true;
            }
            c.MakeExtension(li);
        }
    }

    internal static void AssignSpacesAndSort(Graph g)
    {
        if (g.AssignSpaces()) g.SortShortestDistance();
        else g.SortShortestDistanceIfNeeded();
    }

    private static bool TryIsolatingSubgraphs(List<(uint Parent, uint Child)> overflows, Graph g)
    {
        uint space = 0;
        Set rootsToIsolate = new();
        for (int i = overflows.Count - 1; i >= 0; i--)
        {
            uint overflowSpace = g.SpaceFor(overflows[i].Parent, out uint root);
            if (overflowSpace == 0) continue;
            if (g.NumRootsForSpace(overflowSpace) <= 1) continue;
            if (space == 0) space = overflowSpace;
            if (space == overflowSpace) rootsToIsolate.Add(root);
        }
        if (rootsToIsolate.IsEmpty) return false;
        uint maximumToMove = Math.Max(g.NumRootsForSpace(space) / 2u, 1u);
        if (rootsToIsolate.Population > maximumToMove)
        {
            int extra = (int)(rootsToIsolate.Population - maximumToMove);
            foreach (uint id in g.Ordering)
            {
                if (extra == 0) break;
                if (rootsToIsolate.Has(id))
                {
                    rootsToIsolate.Remove(id);
                    extra--;
                }
            }
        }
        g.IsolateSubgraph(rootsToIsolate);
        g.MoveToNewSpace(rootsToIsolate);
        return true;
    }

    internal static bool ResolveSharedOverflow(List<(uint Parent, uint Child)> overflows, int index, Graph g)
    {
        (uint rParent, uint rChild) = overflows[index];
        Set parents = new();
        parents.Add(rParent);
        for (int i = index - 1; i >= 0; i--)
            if (overflows[i].Child == rChild) parents.Add(overflows[i].Parent);
        uint result = g.Duplicate(parents, rChild);
        if (result == Invalid && parents.Population > 2)
        {
            parents.Remove(parents.Min);
            result = g.Duplicate(parents, rChild);
        }
        if (result == Invalid) return false;
        if (parents.Population > 1) g.Vertices[(int)result].GiveMaxPriority();
        return true;
    }

    private static bool ProcessOverflows(List<(uint Parent, uint Child)> overflows, Set priorityBumpedParents, Graph g)
    {
        bool resolutionAttempted = false;
        for (int i = overflows.Count - 1; i >= 0; i--)
        {
            (uint parent, uint child) = overflows[i];
            if (g.Vertices[(int)child].IsShared)
            {
                if (ResolveSharedOverflow(overflows, i, g)) return true;
            }
            if (g.Vertices[(int)child].IsLeaf && !priorityBumpedParents.Has(parent))
            {
                bool raised = g.RaiseChildrensPriority(parent);
                priorityBumpedParents.Add(parent);
                if (raised) resolutionAttempted = true;
            }
        }
        return resolutionAttempted;
    }
}
