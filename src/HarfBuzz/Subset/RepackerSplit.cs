// Port of the GSUB/GPOS subtable splitting of the repacker: _presplit_subtables_if_needed (hb-repacker.hh),
// Lookup::split_subtables_if_needed / add_sub_tables (graph/gsubgpos-graph.hh), graph/split-helpers.hh,
// graph/pairpos-graph.hh, graph/markbasepos-graph.hh, graph/ligature-graph.hh, graph/coverage-graph.hh,
// graph/classdef-graph.hh and the graph_t helpers they use (move_child(ren), mutable_index_for_child,
// remap_child, unshare_duplicate_children). graph_result_t errors become RepackException, which fails the
// repack as an error result does; the places that ignore an error (value_or, skipped subtables) catch it.
using HarfBuzz.OT.Layout;
using HarfBuzz.Subset.Layout;

namespace HarfBuzz.Subset;

internal static partial class Repacker
{
    private static ushort U16(byte[] d, int o) => (ushort)((d[o] << 8) | d[o + 1]);

    private static uint U24(byte[] d, int o) => (uint)((d[o] << 16) | (d[o + 1] << 8) | d[o + 2]);

    private static void PutU16(byte[] d, int o, uint v)
    {
        d[o] = (byte)(v >> 8);
        d[o + 1] = (byte)v;
    }

    private static int ValueLen(uint format) => System.Numerics.BitOperations.PopCount(format & 0xFFFF);

    internal sealed partial class Graph
    {
        /// <summary><c>normalize</c>: sorts the links of every object and zeroes their offset fields.</summary>
        public void Normalize()
        {
            foreach (Vertex v in Vertices)
            {
                v.SortRealLinks();
                foreach (SerializeLink l in v.RealLinks) v.Data.AsSpan(l.Position, l.Width).Clear();
            }
        }

        /// <summary><c>operator==</c>: the graphs reachable from the roots have equal bytes and links.</summary>
        public bool StructurallyEquals(Graph other) =>
            VertexEquals(RootIdx, other.RootIdx, other);

        private bool VertexEquals(uint a, uint b, Graph other)
        {
            Vertex va = Vertices[(int)a], vb = other.Vertices[(int)b];
            if (!va.Bytes.SequenceEqual(vb.Bytes) || va.RealLinks.Count != vb.RealLinks.Count) return false;
            for (int i = 0; i < va.RealLinks.Count; i++)
            {
                SerializeLink la = va.RealLinks[i], lb = vb.RealLinks[i];
                if (la.Width != lb.Width || la.IsSigned != lb.IsSigned || la.Whence != lb.Whence || la.Position != lb.Position || la.Bias != lb.Bias)
                    return false;
                if (!VertexEquals((uint)la.ObjIdx, (uint)lb.ObjIdx, other)) return false;
            }
            return true;
        }

        /// <summary><c>index_for_offset</c> with its errors (out of bounds, no link at the offset) thrown.</summary>
        public uint IndexForOffsetChecked(uint node, int position)
        {
            uint idx = IndexForOffset(node, position);
            if (idx == Invalid) throw new RepackException("invalid argument");
            return idx;
        }

        /// <summary><c>find_subgraph_size (...).value_or (0)</c>.</summary>
        public long SubgraphSizeOr0(uint node, Set visited)
        {
            try
            {
                return FindSubgraphSize(node, visited);
            }
            catch (RepackException)
            {
                return 0;
            }
        }

        /// <summary><c>gsubgpos_graph_context_t::create_node</c>: a new zero-filled object.</summary>
        public uint CreateNode(int size) => NewNode(new byte[size]);

        /// <summary><c>add_link</c>: a 16-bit link from <paramref name="parent"/> at <paramref name="position"/>.</summary>
        public void AddLink(uint parent, int position, uint child)
        {
            if (parent >= Vertices.Count || child >= Vertices.Count) throw new RepackException("out of bounds");
            Vertices[(int)parent].AddRealLink(2, child, position);
            Vertices[(int)child].AddParent(parent, false);
        }

        /// <summary><c>add_virtual_link</c> of ligature-graph.hh.</summary>
        public void AddVirtualLink(uint from, uint to)
        {
            if (from >= Vertices.Count || to >= Vertices.Count) throw new RepackException("out of bounds");
            Vertices[(int)to].AddParent(from, true);
            Vertices[(int)from].VirtualLinks.Add(new SerializeLink { ObjIdx = (int)to });
        }

        /// <summary><c>clear_virtual_links</c> of ligature-graph.hh.</summary>
        public void ClearVirtualLinks(uint node)
        {
            Vertex v = Vertices[(int)node];
            foreach (SerializeLink l in v.VirtualLinks) Vertices[l.ObjIdx].RemoveParent(node);
            v.VirtualLinks.Clear();
        }

        /// <summary><c>move_child</c> (16-bit offsets).</summary>
        public uint MoveChild(uint oldParent, int oldPosition, uint newParent, int newPosition)
        {
            _distanceInvalid = true;
            _positionsInvalid = true;
            if (oldParent >= Vertices.Count || newParent >= Vertices.Count) throw new RepackException("out of bounds");
            Vertex oldV = Vertices[(int)oldParent], newV = Vertices[(int)newParent];
            uint childId = IndexForOffsetChecked(oldParent, oldPosition);
            newV.AddRealLink(2, childId, newPosition);
            Vertex child = Vertices[(int)childId];
            child.AddParent(newParent, false);
            for (int i = 0; i < oldV.RealLinks.Count; i++)
            {
                SerializeLink l = oldV.RealLinks[i];
                if (l.ObjIdx != childId || l.Position != oldPosition) continue;
                oldV.RemoveRealLinkUnordered(i);
                break;
            }
            child.RemoveParent(oldParent);
            return childId;
        }

        /// <summary>
        /// <c>move_children</c>: the links of <paramref name="oldParent"/> in [<paramref name="oldStart"/>,
        /// <paramref name="oldEnd"/>) move, in order, to <paramref name="newParent"/> from <paramref name="newStart"/>.
        /// </summary>
        public void MoveChildren(uint oldParent, int oldStart, int oldEnd, uint newParent, int newStart)
        {
            if (oldParent >= Vertices.Count || newParent >= Vertices.Count) throw new RepackException("out of bounds");
            _distanceInvalid = true;
            _positionsInvalid = true;
            Vertex oldV = Vertices[(int)oldParent], newV = Vertices[(int)newParent];
            List<SerializeLink> oldLinks = [];
            foreach (SerializeLink l in oldV.RealLinks)
            {
                if (l.Position < oldStart || l.Position >= oldEnd)
                {
                    oldLinks.Add(l);
                    continue;
                }
                uint childId = (uint)l.ObjIdx;
                if (childId >= Vertices.Count) throw new RepackException("out of bounds");
                newV.AddRealLink(2, childId, newStart + (l.Position - oldStart));
                Vertex child = Vertices[(int)childId];
                child.AddParent(newParent, false);
                child.RemoveParent(oldParent);
            }
            oldV.RealLinks = oldLinks;
        }

        /// <summary><c>duplicate (parent_idx, child_idx, copy_table)</c>.</summary>
        public uint Duplicate(uint parentIdx, uint childIdx, bool copyTable)
        {
            if (parentIdx >= Vertices.Count || childIdx >= Vertices.Count) throw new RepackException("out of bounds");
            UpdateParents();
            Vertex child = Vertices[(int)childIdx];
            uint linksToChild = child.IncomingEdgesFromParent(parentIdx);
            if (child.IncomingEdges <= linksToChild || child.HasIncomingVirtualEdges) throw new RepackException("invalid argument");
            uint cloneIdx = Duplicate(childIdx, copyTable);
            if (parentIdx == cloneIdx) parentIdx++;
            Vertex parent = Vertices[(int)parentIdx];
            for (int i = 0; i < parent.RealLinks.Count; i++)
            {
                if (parent.RealLinks[i].ObjIdx != childIdx) continue;
                SerializeLink l = parent.RealLinks[i];
                ReassignLink(ref l, parentIdx, cloneIdx, false);
                parent.RealLinks[i] = l;
            }
            for (int i = 0; i < parent.VirtualLinks.Count; i++)
            {
                if (parent.VirtualLinks[i].ObjIdx != childIdx) continue;
                SerializeLink l = parent.VirtualLinks[i];
                ReassignLink(ref l, parentIdx, cloneIdx, true);
                parent.VirtualLinks[i] = l;
            }
            return cloneIdx;
        }

        /// <summary><c>mutable_index_for_child</c>: the child, or a deep copy if other parents share it.</summary>
        public uint MutableIndexForChild(uint node, uint child)
        {
            if (node >= Vertices.Count || child >= Vertices.Count) throw new RepackException("out of bounds");
            foreach (uint p in Vertices[(int)child].ParentsIter())
            {
                if (p != node) return Duplicate(node, child, true);
            }
            return child;
        }

        /// <summary><c>mutable_index_for_offset</c>.</summary>
        public uint MutableIndexForOffset(uint node, int position) => MutableIndexForChild(node, IndexForOffsetChecked(node, position));

        /// <summary><c>remap_child</c>: a shallow copy of the child takes over every link from the parent.</summary>
        public uint RemapChild(uint parentIdx, uint oldChild)
        {
            if (parentIdx >= Vertices.Count || oldChild >= Vertices.Count) throw new RepackException("out of bounds");
            uint newChild = Duplicate(oldChild);
            Vertex parent = Vertices[(int)parentIdx];
            for (int i = 0; i < parent.RealLinks.Count; i++)
            {
                if (parent.RealLinks[i].ObjIdx != oldChild) continue;
                SerializeLink l = parent.RealLinks[i];
                ReassignLink(ref l, parentIdx, newChild, false);
                parent.RealLinks[i] = l;
            }
            for (int i = 0; i < parent.VirtualLinks.Count; i++)
            {
                if (parent.VirtualLinks[i].ObjIdx != oldChild) continue;
                SerializeLink l = parent.VirtualLinks[i];
                ReassignLink(ref l, parentIdx, newChild, true);
                parent.VirtualLinks[i] = l;
            }
            return newChild;
        }

        /// <summary><c>unshare_duplicate_children</c>.</summary>
        public void UnshareDuplicateChildren(uint parentIdx, int firstLinkPos)
        {
            if (parentIdx >= Vertices.Count) throw new RepackException("out of bounds");
            UpdateParents();
            List<uint> dropped = [];
            int numLinks = Vertices[(int)parentIdx].RealLinks.Count;
            for (int i = 0; i < numLinks; i++)
            {
                SerializeLink l = Vertices[(int)parentIdx].RealLinks[i];
                uint childIdx = (uint)l.ObjIdx;
                if (childIdx >= Vertices.Count) throw new RepackException("out of bounds");
                if (l.Position < firstLinkPos) continue;
                dropped.Clear();
                Vertices[(int)childIdx].DedupVirtualLinks(dropped);
                foreach (uint target in dropped)
                {
                    if (target < Vertices.Count) Vertices[(int)target].RemoveParent(childIdx);
                }
                if (Vertices[(int)childIdx].IncomingEdges <= 1) continue;
                if (Vertices[(int)childIdx].HasIncomingVirtualEdges) throw new RepackException("invalid argument");
                uint cloneIdx = Duplicate(childIdx, true);
                Vertex parent = Vertices[(int)parentIdx];
                SerializeLink link = parent.RealLinks[i];
                ReassignLink(ref link, parentIdx, cloneIdx, false);
                parent.RealLinks[i] = link;
            }
        }
    }

    // ---- gsubgpos_graph_context_t / Lookup ----

    internal sealed partial class GsubGposContext
    {
        public readonly Dictionary<uint, List<uint>> SplitSubtables = [];
    }

    /// <summary><c>_presplit_subtables_if_needed</c>.</summary>
    private static void PresplitSubtablesIfNeeded(GsubGposContext c)
    {
        foreach (uint lookupIndex in c.Lookups.ToArray()) SplitSubtablesIfNeeded(c, lookupIndex);
    }

    /// <summary><c>Lookup::split_subtables_if_needed</c>.</summary>
    internal static void SplitSubtablesIfNeeded(GsubGposContext c, uint thisIndex)
    {
        Graph g = c.G;
        byte[] lookup = g.Vertices[(int)thisIndex].Data;
        uint type = U16(lookup, 0);
        bool isExt = type == c.ExtensionType;
        bool gpos = c.TableTag == OT.OtTags.Gpos;
        if (!isExt && !IsSupportedType(gpos, type)) return;

        List<(int Index, List<uint> Subtables)> allNewSubtables = [];
        int subtableCount = U16(lookup, 4);
        for (int i = 0; i < subtableCount; i++)
        {
            // This assumes a GSUB/GPOS-like table; a subtable whose offset doesn't resolve is skipped.
            uint subtableIndex;
            try
            {
                subtableIndex = g.IndexForOffset(thisIndex, 6 + (2 * i));
            }
            catch (RepackException)
            {
                continue;
            }
            if (subtableIndex == Invalid) continue;
            if (isExt)
            {
                uint extIndex = subtableIndex;
                Vertex ext = g.Vertices[(int)extIndex];
                if (ext.Size < 8) continue; // ExtensionFormat1::sanitize
                subtableIndex = g.IndexForOffsetChecked(extIndex, 4);
                type = U16(ext.Data, 2);
                if (!IsSupportedType(gpos, type)) continue;
            }

            if (c.SplitSubtables.TryGetValue(subtableIndex, out List<uint>? splitResult))
            {
                if (splitResult.Count == 0) continue;
                allNewSubtables.Add((i, splitResult));
                continue;
            }
            List<uint> newSubTables = (gpos, type) switch
            {
                (true, 2) => SplitPairPos(c, subtableIndex),
                (true, 4) => SplitMarkBasePos(c, subtableIndex),
                (false, 4) => SplitLigatureSubst(c, subtableIndex),
                _ => [],
            };
            c.SplitSubtables[subtableIndex] = newSubTables;
            if (newSubTables.Count != 0) allNewSubtables.Add((i, newSubTables));
        }

        if (allNewSubtables.Count != 0) AddSubTables(c, thisIndex, type, allNewSubtables);
    }

    private static bool IsSupportedType(bool gpos, uint type) => gpos ? type is 2 or 4 : type == 4;

    /// <summary><c>Lookup::add_sub_tables</c>.</summary>
    private static void AddSubTables(GsubGposContext c, uint thisIndex, uint type, List<(int Index, List<uint> Subtables)> subtableIds)
    {
        Graph g = c.G;
        Vertex v = g.Vertices[(int)thisIndex];
        byte[] old = v.Data;
        bool isExt = U16(old, 0) == c.ExtensionType;
        bool useMarkFilteringSet = (U16(old, 2) & 0x10) != 0;

        // fix_existing_subtable_links
        int shift = 0;
        foreach ((int index, List<uint> subtables) in subtableIds)
        {
            int insertIndex = index + shift;
            int posOffset = subtables.Count * 2;
            int insertOffset = 6 + (insertIndex * 2);
            shift += subtables.Count;
            for (int k = 0; k < v.RealLinks.Count; k++)
            {
                SerializeLink l = v.RealLinks[k];
                if (l.Position <= insertOffset) continue;
                l.Position += posOffset;
                v.RealLinks[k] = l;
            }
            for (int k = 0; k < v.VirtualLinks.Count; k++)
            {
                SerializeLink l = v.VirtualLinks[k];
                if (l.Position <= insertOffset) continue;
                l.Position += posOffset;
                v.VirtualLinks[k] = l;
            }
        }

        int newSubtableCount = 0;
        foreach ((_, List<uint> subtables) in subtableIds) newSubtableCount += subtables.Count;
        int newSize = v.Size + (newSubtableCount * 2);
        byte[] buffer = new byte[newSize];
        v.Bytes.CopyTo(buffer);
        if (useMarkFilteringSet) v.Bytes[^2..].CopyTo(buffer.AsSpan(newSize - 2));
        int oldCount = U16(old, 4);
        v.SetBuffer(buffer);
        PutU16(buffer, 4, (uint)(oldCount + newSubtableCount));

        shift = 0;
        foreach ((int index, List<uint> subtables) in subtableIds)
        {
            int offsetIndex = index + shift + 1;
            shift += subtables.Count;
            foreach (uint id in subtables)
            {
                uint subtableId = id;
                if (isExt)
                {
                    uint extId = c.CreateExtensionSubtable(subtableId, type);
                    g.Vertices[(int)subtableId].AddParent(extId, false);
                    subtableId = extId;
                }
                v.AddRealLink(2, subtableId, 6 + (2 * offsetIndex++));
                g.Vertices[(int)subtableId].AddParent(thisIndex, false);
            }
        }
        // Repacker sort order depends on link order, which we've messed up so resort it.
        v.SortRealLinks();
    }

    // ---- split-helpers.hh ----

    private interface ISplitContext
    {
        uint OriginalCount { get; }

        uint CloneRange(uint start, uint end);

        void Shrink(uint count);
    }

    /// <summary><c>actuate_subtable_split</c>.</summary>
    private static List<uint> ActuateSubtableSplit(ISplitContext ctx, List<uint> splitPoints)
    {
        List<uint> newObjects = [];
        if (splitPoints.Count == 0) return newObjects;
        for (int i = 0; i < splitPoints.Count; i++)
        {
            uint start = splitPoints[i];
            uint end = i < splitPoints.Count - 1 ? splitPoints[i + 1] : ctx.OriginalCount;
            newObjects.Add(ctx.CloneRange(start, end));
        }
        ctx.Shrink(splitPoints[0]);
        return newObjects;
    }

    // ---- coverage-graph.hh / classdef-graph.hh ----

    /// <summary>The vertex bytes behind two zero bytes, so the layout readers (which treat offset 0 as Null) read it at 2.</summary>
    private static byte[] Padded(Vertex v)
    {
        byte[] r = new byte[v.Size + 2];
        v.Bytes.CopyTo(r.AsSpan(2));
        return r;
    }

    /// <summary><c>graph::Coverage::sanitize</c>.</summary>
    private static bool CoverageSanitize(Vertex v)
    {
        int len = v.Size;
        byte[] d = v.Data;
        if (len < 2) return false;
        return U16(d, 0) switch
        {
            1 => len >= 4 && len >= 4L + (2L * U16(d, 2)),
            2 => len >= 4 && len >= 4L + (6L * U16(d, 2)),
            3 => len >= 5 && len >= 5L + (3L * U24(d, 2)),
            4 => len >= 5 && len >= 5L + (9L * U24(d, 2)),
            _ => false,
        };
    }

    /// <summary><c>graph::ClassDef::sanitize</c>.</summary>
    private static bool ClassDefSanitize(Vertex v)
    {
        int len = v.Size;
        byte[] d = v.Data;
        if (len < 2) return false;
        return U16(d, 0) switch
        {
            1 => len >= 6 && len >= 6L + (2L * U16(d, 4)),
            2 => len >= 4 && len >= 4L + (6L * U16(d, 2)),
            3 => len >= 8 && len >= 8L + (3L * U24(d, 5)),
            4 => len >= 5 && len >= 5L + (8L * U24(d, 2)),
            _ => false,
        };
    }

    /// <summary>The glyphs of a sanitized Coverage vertex (<c>Coverage::iter</c>).</summary>
    private static List<uint> CoverageGlyphs(Vertex v)
    {
        List<uint> glyphs = [];
        CoverageSet.Iterate(Padded(v), 2, glyphs);
        return glyphs;
    }

    /// <summary>The (glyph, class) of each coverage glyph in a sanitized ClassDef vertex.</summary>
    private static List<(uint Gid, uint Klass)> GlyphClasses(List<uint> glyphs, Vertex classDef)
    {
        byte[] cd = Padded(classDef);
        List<(uint, uint)> r = new(glyphs.Count);
        foreach (uint g in glyphs) r.Add((g, ClassDef.Get(cd, 2, g)));
        return r;
    }

    private static Vertex SanitizedCoverage(Graph g, uint index)
    {
        Vertex v = g.Vertices[(int)index];
        if (!CoverageSanitize(v)) throw new RepackException("sanitize failure");
        return v;
    }

    private static Vertex SanitizedClassDef(Graph g, uint index)
    {
        Vertex v = g.Vertices[(int)index];
        if (!ClassDefSanitize(v)) throw new RepackException("sanitize failure");
        return v;
    }

    /// <summary><c>Coverage::make_coverage</c>: replaces the bytes of <paramref name="destObj"/>.</summary>
    private static void MakeCoverage(Graph g, List<uint> glyphs, uint destObj, int maxSize)
    {
        byte[] buffer = new byte[maxSize];
        Serializer s = new(buffer, maxSize);
        LayoutSubset.CoverageSerialize(s, glyphs);
        s.EndSerialize();
        if (s.InError) throw new RepackException("allocation failure");
        g.Vertices[(int)destObj].SetBuffer(s.CopyBytes());
    }

    /// <summary><c>ClassDef::make_class_def</c>.</summary>
    private static void MakeClassDef(Graph g, List<(uint Gid, uint Klass)> glyphAndClass, uint destObj, int maxSize)
    {
        byte[] buffer = new byte[maxSize];
        Serializer s = new(buffer, maxSize);
        LayoutSubset.ClassDefSerialize(s, glyphAndClass);
        s.EndSerialize();
        if (s.InError) throw new RepackException("allocation failure");
        g.Vertices[(int)destObj].SetBuffer(s.CopyBytes());
    }

    /// <summary><c>Coverage::add_coverage</c>.</summary>
    private static void AddCoverage(Graph g, uint parentId, int linkPosition, List<uint> glyphs, int maxSize)
    {
        uint coveragePrimeId = g.NewNode([]);
        MakeCoverage(g, glyphs, coveragePrimeId, maxSize);
        g.Vertices[(int)parentId].AddRealLink(2, coveragePrimeId, linkPosition);
        g.Vertices[(int)coveragePrimeId].AddParent(parentId, false);
    }

    /// <summary><c>ClassDef::add_class_def</c>.</summary>
    private static void AddClassDef(Graph g, uint parentId, int linkPosition, List<(uint Gid, uint Klass)> glyphAndClass, int maxSize)
    {
        uint classDefPrimeId = g.NewNode([]);
        MakeClassDef(g, glyphAndClass, classDefPrimeId, maxSize);
        g.Vertices[(int)parentId].AddRealLink(2, classDefPrimeId, linkPosition);
        g.Vertices[(int)classDefPrimeId].AddParent(parentId, false);
    }

    private static List<uint> CoverageRange(List<uint> glyphs, uint start, uint end)
    {
        List<uint> r = [];
        for (int i = 0; i < glyphs.Count; i++)
        {
            if ((uint)i >= start && (uint)i < end) r.Add(glyphs[i]);
        }
        return r;
    }

    /// <summary><c>Coverage::clone_coverage</c>.</summary>
    private static void CloneCoverage(Graph g, uint coverageId, uint newParentId, int linkPosition, uint start, uint end)
    {
        int coverageSize = g.Vertices[(int)coverageId].TableSize;
        Vertex v = SanitizedCoverage(g, coverageId);
        AddCoverage(g, newParentId, linkPosition, CoverageRange(CoverageGlyphs(v), start, end), coverageSize);
    }

    /// <summary><c>Coverage::filter_coverage</c>.</summary>
    private static void FilterCoverage(Graph g, uint existingCoverage, uint start, uint end)
    {
        int coverageSize = g.Vertices[(int)existingCoverage].TableSize;
        Vertex v = SanitizedCoverage(g, existingCoverage);
        MakeCoverage(g, CoverageRange(CoverageGlyphs(v), start, end), existingCoverage, (coverageSize * 2) + 100);
    }

    /// <summary><c>class_def_size_estimator_t</c>.</summary>
    internal sealed class ClassDefSizeEstimator
    {
        private readonly Dictionary<uint, uint> _numRangesPerClass = [];
        private readonly Dictionary<uint, Set> _glyphsPerClass = [];
        private readonly Set _includedClasses = new(), _includedGlyphs = new(), _includedClassDefGlyphs = new();
        private uint _coverageRangeCount, _classDefRangeCount, _classMax, _coverageSize;

        public ClassDefSizeEstimator(List<(uint Gid, uint Klass)> glyphAndClass)
        {
            Reset();
            foreach ((uint gid, uint klass) in glyphAndClass)
            {
                if (!_glyphsPerClass.TryGetValue(klass, out Set? glyphs))
                {
                    glyphs = new Set();
                    _glyphsPerClass[klass] = glyphs;
                }
                glyphs.Add(gid);
            }
            foreach ((uint klass, Set glyphs) in _glyphsPerClass)
            {
                if (klass == 0) continue; // class 0 doesn't get encoded.
                uint start = Set.Invalid, end = Set.Invalid, count = 0;
                while (glyphs.NextRange(ref start, ref end)) count++;
                _numRangesPerClass[klass] = count;
            }
        }

        public void Reset()
        {
            _includedGlyphs.Clear();
            _includedClassDefGlyphs.Clear();
            _includedClasses.Clear();
            _coverageRangeCount = 0;
            _classDefRangeCount = 0;
            _classMax = 0;
            _coverageSize = ComputeCoverageSize();
        }

        public uint CoverageSize => _coverageSize;

        public uint AddClassDefSize(uint klass)
        {
            if (!_includedClasses.Has(klass))
            {
                bool has = _glyphsPerClass.TryGetValue(klass, out Set? glyphs);
                if (has)
                {
                    uint start = Set.Invalid, end = Set.Invalid;
                    while (glyphs!.NextRange(ref start, ref end))
                    {
                        _coverageRangeCount++;
                        if (start != 0 && _includedGlyphs.Has(start - 1)) _coverageRangeCount--;
                        if (_includedGlyphs.Has(end + 1)) _coverageRangeCount--;
                    }
                    _includedGlyphs.Union(glyphs);
                    if (klass != 0) _includedClassDefGlyphs.Union(glyphs);
                    _coverageSize = ComputeCoverageSize();
                }
                if (klass != 0)
                {
                    _classDefRangeCount += _numRangesPerClass.GetValueOrDefault(klass);
                    if (has && klass > _classMax) _classMax = klass;
                }
                _includedClasses.Add(klass);
            }
            return ClassDefSize();
        }

        private uint ComputeCoverageSize()
        {
            uint glyphSize = GlyphIdSize(_includedGlyphs);
            uint baseSize = 2 + glyphSize;
            uint rangeSize = 3 * glyphSize;
            uint format1 = baseSize + (glyphSize * _includedGlyphs.Population);
            uint format2 = baseSize + (rangeSize * _coverageRangeCount);
            return Math.Min(format1, format2);
        }

        private static uint GlyphIdSize(Set glyphs) => !glyphs.IsEmpty && glyphs.Max > 0xFFFF ? 3u : 2u;

        private uint ClassDefSize()
        {
            if (_includedClassDefGlyphs.IsEmpty) return 4;
            uint best = uint.MaxValue;
            uint glyphMax = _includedClassDefGlyphs.Max;
            uint glyphSpan = glyphMax - _includedClassDefGlyphs.Min + 1;
            if (glyphMax <= 0xFFFF && glyphSpan <= 0xFFFF && _classMax <= 0xFFFF) best = Math.Min(best, 6 + (2 * glyphSpan));
            if (glyphMax <= 0xFFFF && _classDefRangeCount <= 0xFFFF && _classMax <= 0xFFFF) best = Math.Min(best, 4 + (6 * _classDefRangeCount));
            if (glyphMax <= 0xFFFFFF && glyphSpan <= 0xFFFFFF && _classMax <= 0xFFFFFF) best = Math.Min(best, 8 + (3 * glyphSpan));
            if (glyphMax <= 0xFFFFFF && _classDefRangeCount <= 0xFFFFFF && _classMax <= 0xFFFF) best = Math.Min(best, 5 + (8 * _classDefRangeCount));
            return best;
        }
    }

    // ---- pairpos-graph.hh ----

    private static List<uint> SplitPairPos(GsubGposContext c, uint objIdx)
    {
        Vertex v = c.G.Vertices[(int)objIdx];
        byte[] d = v.Data;
        int len = v.Size;
        // PairPos::sanitize
        if (len < 2) return [];
        switch (U16(d, 0))
        {
            case 1:
                if (len < 10 || len < 10L + (2L * U16(d, 8))) return [];
                return SplitPairPosFormat1(c, objIdx);
            case 2:
                return PairPosFormat2Sanitize(v) ? SplitPairPosFormat2(c, objIdx) : [];
            default:
                return []; // 24-bit formats already have widened offsets; leave them unsplit.
        }
    }

    /// <summary><c>graph::PairPosFormat2::sanitize</c>.</summary>
    internal static bool PairPosFormat2Sanitize(Vertex v)
    {
        byte[] d = v.Data;
        if (v.Size < 16) return false;
        long class1RecordSize = (long)U16(d, 14) * 2 * (ValueLen(U16(d, 4)) + ValueLen(U16(d, 6)));
        return v.Size - 16 >= class1RecordSize * U16(d, 12);
    }

    private static List<uint> SplitPairPosFormat1(GsubGposContext c, uint thisIndex)
    {
        Graph g = c.G;
        Set visited = new();
        uint coverageId = g.IndexForOffsetChecked(thisIndex, 2);
        uint coverageSize = (uint)g.Vertices[(int)coverageId].TableSize;
        const uint baseSize = 10;
        uint partialCoverageSize = 4;
        uint accumulated = baseSize;
        List<uint> splitPoints = [];
        Dictionary<int, uint> pairSets = g.Vertices[(int)thisIndex].PositionToIndexMap();
        uint count = U16(g.Vertices[(int)thisIndex].Data, 8);
        for (uint i = 0; i < count; i++)
        {
            if (!pairSets.TryGetValue((int)(10 + (2 * i)), out uint pairSetIndex)) throw new RepackException("invalid argument");
            uint accumulatedDelta = (uint)g.SubgraphSizeOr0(pairSetIndex, visited) + 2;
            partialCoverageSize += 2;
            accumulated += accumulatedDelta;
            uint total = accumulated + Math.Min(partialCoverageSize, coverageSize);
            if (total >= (1 << 16))
            {
                splitPoints.Add(i);
                accumulated = baseSize + accumulatedDelta;
                partialCoverageSize = 6;
                visited.Clear();
            }
        }
        return ActuateSubtableSplit(new PairPosFormat1Split(g, thisIndex), splitPoints);
    }

    private sealed class PairPosFormat1Split(Graph g, uint thisIndex) : ISplitContext
    {
        public uint OriginalCount => U16(g.Vertices[(int)thisIndex].Data, 8);

        public uint CloneRange(uint start, uint end)
        {
            byte[] thiz = g.Vertices[(int)thisIndex].Data;
            uint numPairSets = end - start;
            uint primeId = g.CreateNode((int)(10 + (numPairSets * 2)));
            byte[] prime = g.Vertices[(int)primeId].Data;
            PutU16(prime, 0, U16(thiz, 0));
            PutU16(prime, 4, U16(thiz, 4));
            PutU16(prime, 6, U16(thiz, 6));
            PutU16(prime, 8, numPairSets);

            g.Vertices[(int)thisIndex].SortRealLinks();
            g.MoveChildren(thisIndex, (int)(10 + (start * 2)), (int)(10 + (end * 2)), primeId, 10);

            uint coverageId = g.IndexForOffsetChecked(thisIndex, 2);
            CloneCoverage(g, coverageId, primeId, 2, start, end);
            return primeId;
        }

        public void Shrink(uint count)
        {
            Vertex v = g.Vertices[(int)thisIndex];
            uint oldCount = U16(v.Data, 8);
            if (count >= oldCount) return;
            PutU16(v.Data, 8, count);
            v.Truncate(v.Size - (int)((oldCount - count) * 2));

            uint coverage = g.MutableIndexForOffset(thisIndex, 2);
            Vertex cv = SanitizedCoverage(g, coverage);
            int coverageSize = cv.TableSize;
            List<uint> glyphs = CoverageGlyphs(cv);
            MakeCoverage(g, CoverageRange(glyphs, 0, count), coverage, coverageSize);
        }
    }

    private static List<uint> DeviceTableIndices(uint format)
    {
        int i = 0;
        List<uint> result = [];
        for (int bit = 0; bit < 4; bit++)
        {
            if ((format & (1u << bit)) != 0) i++;
        }
        for (int bit = 4; bit < 8; bit++)
        {
            if ((format & (1u << bit)) != 0) result.Add((uint)i++);
        }
        return result;
    }

    private static List<uint> SplitPairPosFormat2(GsubGposContext c, uint thisIndex)
    {
        Graph g = c.G;
        byte[] thiz = g.Vertices[(int)thisIndex].Data;
        const uint baseSize = 16;
        uint classDef2Size = (uint)g.Vertices[(int)g.IndexForOffsetChecked(thisIndex, 10)].TableSize;
        Vertex coverage = SanitizedCoverage(g, g.IndexForOffsetChecked(thisIndex, 2));
        Vertex classDef1 = SanitizedClassDef(g, g.IndexForOffsetChecked(thisIndex, 8));
        ClassDefSizeEstimator estimator = new(GlyphClasses(CoverageGlyphs(coverage), classDef1));

        uint valueFormat1 = U16(thiz, 4), valueFormat2 = U16(thiz, 6);
        uint class1Count = U16(thiz, 12), class2Count = U16(thiz, 14);
        uint value1Len = (uint)ValueLen(valueFormat1), value2Len = (uint)ValueLen(valueFormat2);
        uint class1RecordSize = class2Count * 2 * (value1Len + value2Len);
        uint totalValueLen = value1Len + value2Len;

        uint accumulated = baseSize;
        uint coverageSize = 4, classDef1Size = 4;
        uint maxCoverageSize = coverageSize, maxClassDef1Size = classDef1Size;
        List<uint> splitPoints = [];

        Dictionary<int, uint> deviceTables = g.Vertices[(int)thisIndex].PositionToIndexMap();
        List<uint> format1Devices = DeviceTableIndices(valueFormat1);
        List<uint> format2Devices = DeviceTableIndices(valueFormat2);
        bool hasDeviceTables = format1Devices.Count != 0 || format2Devices.Count != 0;

        Set visited = new();
        for (uint i = 0; i < class1Count; i++)
        {
            uint accumulatedDelta = class1RecordSize;
            classDef1Size = estimator.AddClassDefSize(i);
            coverageSize = estimator.CoverageSize;
            maxCoverageSize = Math.Max(maxCoverageSize, coverageSize);
            maxClassDef1Size = Math.Max(maxClassDef1Size, classDef1Size);

            if (hasDeviceTables)
            {
                for (uint j = 0; j < class2Count; j++)
                {
                    uint value1Index = totalValueLen * ((class2Count * i) + j);
                    uint value2Index = value1Index + value1Len;
                    accumulatedDelta += SizeOfValueRecordChildren(g, deviceTables, format1Devices, value1Index, visited);
                    accumulatedDelta += SizeOfValueRecordChildren(g, deviceTables, format2Devices, value2Index, visited);
                }
            }

            accumulated += accumulatedDelta;
            uint total = accumulated + coverageSize + classDef1Size + classDef2Size
                         // The largest object will pack last and can exceed the size limit.
                         - Math.Max(Math.Max(coverageSize, classDef1Size), classDef2Size);
            if (total >= (1 << 16))
            {
                splitPoints.Add(i);
                // split does not include i, so add the size for i when we reset the size counters.
                accumulated = baseSize + accumulatedDelta;
                estimator.Reset();
                classDef1Size = estimator.AddClassDefSize(i);
                coverageSize = estimator.CoverageSize;
                visited.Clear(); // node sharing isn't allowed between splits.
            }
        }

        PairPosFormat2Split ctx = new(g, thisIndex, class1RecordSize, maxCoverageSize, maxClassDef1Size,
            format1Devices.Count != 0 || format2Devices.Count != 0);
        return ActuateSubtableSplit(ctx, splitPoints);
    }

    private static uint SizeOfValueRecordChildren(Graph g, Dictionary<int, uint> deviceTables, List<uint> deviceTableIndices, uint valueRecordIndex, Set visited)
    {
        uint size = 0;
        foreach (uint i in deviceTableIndices)
        {
            int recordPosition = (int)(16 + (2 * (valueRecordIndex + i)));
            if (!deviceTables.TryGetValue(recordPosition, out uint objIdx)) continue;
            size += (uint)g.SubgraphSizeOr0(objIdx, visited);
        }
        return size;
    }

    private sealed class PairPosFormat2Split(Graph g, uint thisIndex, uint class1RecordSize, uint maxCoverageSize, uint maxClassDefSize, bool hasDevices) : ISplitContext
    {
        public uint OriginalCount => U16(g.Vertices[(int)thisIndex].Data, 12);

        public uint CloneRange(uint start, uint end)
        {
            byte[] thiz = g.Vertices[(int)thisIndex].Data;
            uint numRecords = end - start;
            uint primeId = g.CreateNode((int)(16 + (numRecords * class1RecordSize)));
            byte[] prime = g.Vertices[(int)primeId].Data;
            PutU16(prime, 0, U16(thiz, 0));
            PutU16(prime, 4, U16(thiz, 4));
            PutU16(prime, 6, U16(thiz, 6));
            PutU16(prime, 12, numRecords);
            PutU16(prime, 14, U16(thiz, 14));

            // clone_class1_records
            thiz.AsSpan((int)(16 + (start * class1RecordSize)), (int)(numRecords * class1RecordSize)).CopyTo(prime.AsSpan(16));
            if (hasDevices)
            {
                // The only links in the class1 records are the ones to device tables.
                g.Vertices[(int)thisIndex].SortRealLinks();
                g.MoveChildren(thisIndex, (int)(16 + (start * class1RecordSize)), (int)(16 + (end * class1RecordSize)), primeId, 16);
            }

            Vertex coverage = SanitizedCoverage(g, g.IndexForOffsetChecked(thisIndex, 2));
            Vertex classDef1 = SanitizedClassDef(g, g.IndexForOffsetChecked(thisIndex, 8));
            List<(uint Gid, uint Klass)> klassMap = [];
            foreach ((uint gid, uint klass) in GlyphClasses(CoverageGlyphs(coverage), classDef1))
            {
                if (klass >= start && klass < end) klassMap.Add((gid, klass - start));
            }
            AddCoverage(g, primeId, 2, klassMap.ConvertAll(static p => p.Gid), (int)maxCoverageSize);
            AddClassDef(g, primeId, 8, klassMap, (int)maxClassDefSize);

            uint classDef2Id = g.IndexForOffsetChecked(thisIndex, 10);
            g.Vertices[(int)primeId].AddRealLink(2, classDef2Id, 10);
            g.Vertices[(int)classDef2Id].AddParent(primeId, false);
            return primeId;
        }

        public void Shrink(uint count)
        {
            Vertex v = g.Vertices[(int)thisIndex];
            uint oldCount = U16(v.Data, 12);
            if (count >= oldCount) return;
            PutU16(v.Data, 12, count);
            v.Truncate(v.Size - (int)((oldCount - count) * class1RecordSize));

            uint coverage = g.MutableIndexForOffset(thisIndex, 2);
            Vertex cv = SanitizedCoverage(g, coverage);
            uint classDef1 = g.MutableIndexForOffset(thisIndex, 8);
            Vertex cdv = SanitizedClassDef(g, classDef1);

            List<(uint Gid, uint Klass)> klassMap = [];
            foreach ((uint gid, uint klass) in GlyphClasses(CoverageGlyphs(cv), cdv))
            {
                if (klass < count) klassMap.Add((gid, klass));
            }
            int classDefSize = cdv.TableSize;
            List<uint> newCoverage = klassMap.ConvertAll(static p => p.Gid);
            // existing ranges may not be kept, worst case size is a format 1 coverage table.
            MakeCoverage(g, newCoverage, coverage, 4 + (newCoverage.Count * 2));
            MakeClassDef(g, klassMap, classDef1, classDefSize);
        }
    }

    // ---- markbasepos-graph.hh ----

    private static List<uint> SplitMarkBasePos(GsubGposContext c, uint objIdx)
    {
        Vertex v = c.G.Vertices[(int)objIdx];
        // MarkBasePos::sanitize; format 2 (24-bit) is left unsplit.
        if (v.Size < 2 || U16(v.Data, 0) != 1 || v.Size < 12) return [];
        return SplitMarkBasePosFormat1(c, objIdx);
    }

    private sealed class ClassInfo
    {
        public readonly Set Marks = new();
        public readonly List<uint> ChildIndices = [];
    }

    /// <summary><c>MarkArray::sanitize</c>.</summary>
    private static Vertex SanitizedMarkArray(Graph g, uint index)
    {
        Vertex v = g.Vertices[(int)index];
        if (v.Size < 2 || v.Size < 2L + (4L * U16(v.Data, 0))) throw new RepackException("sanitize failure");
        return v;
    }

    /// <summary><c>graph::AnchorMatrix::sanitize</c>.</summary>
    internal static bool AnchorMatrixSanitize(Vertex v, uint classCount) =>
        v.Size >= 2 && (ulong)(v.Size - 2) >= 2UL * classCount * U16(v.Data, 0);

    private static Vertex SanitizedAnchorMatrix(Graph g, uint index, uint classCount)
    {
        Vertex v = g.Vertices[(int)index];
        if (!AnchorMatrixSanitize(v, classCount)) throw new RepackException("sanitize failure");
        return v;
    }

    private static List<uint> SplitMarkBasePosFormat1(GsubGposContext c, uint thisIndex)
    {
        Graph g = c.G;
        Set visited = new();
        uint baseCoverageId = g.IndexForOffsetChecked(thisIndex, 4);
        uint baseSize = 12 + 2 + 2 + (uint)g.Vertices[(int)baseCoverageId].TableSize;

        List<ClassInfo> classToInfo = GetClassInfo(g, thisIndex);
        uint classCount = U16(g.Vertices[(int)thisIndex].Data, 6);
        Vertex baseArray = SanitizedAnchorMatrix(g, g.IndexForOffsetChecked(thisIndex, 10), classCount);
        uint baseCount = U16(baseArray.Data, 0);

        uint partialCoverageSize = 4;
        uint accumulated = baseSize;
        List<uint> splitPoints = [];
        for (uint klass = 0; klass < classCount; klass++)
        {
            ClassInfo info = classToInfo[(int)klass];
            partialCoverageSize += 2 * info.Marks.Population;
            uint accumulatedDelta = (4 * info.Marks.Population) + (2 * baseCount);
            foreach (uint objIdx in info.ChildIndices) accumulatedDelta += (uint)g.SubgraphSizeOr0(objIdx, visited);
            accumulated += accumulatedDelta;
            uint total = accumulated + partialCoverageSize;
            if (total >= (1 << 16))
            {
                splitPoints.Add(klass);
                accumulated = baseSize + accumulatedDelta;
                partialCoverageSize = 4 + (2 * info.Marks.Population);
                visited.Clear();
            }
        }

        uint markArrayId = g.IndexForOffsetChecked(thisIndex, 8);
        Dictionary<int, uint> markArrayLinks = g.Vertices[(int)markArrayId].PositionToIndexMap();
        return ActuateSubtableSplit(new MarkBasePosSplit(g, thisIndex, classToInfo, markArrayLinks), splitPoints);
    }

    private static List<ClassInfo> GetClassInfo(Graph g, uint thisIndex)
    {
        List<ClassInfo> classToInfo = [];
        uint classCount = U16(g.Vertices[(int)thisIndex].Data, 6);
        if (classCount == 0) return classToInfo;
        for (uint i = 0; i < classCount; i++) classToInfo.Add(new ClassInfo());

        Vertex markArray = SanitizedMarkArray(g, g.IndexForOffsetChecked(thisIndex, 8));
        byte[] ma = markArray.Data;
        uint markCount = U16(ma, 0);
        for (uint mark = 0; mark < markCount; mark++)
        {
            uint klass = U16(ma, (int)(2 + (4 * mark)));
            if (klass >= classCount) continue;
            classToInfo[(int)klass].Marks.Add(mark);
        }
        foreach (SerializeLink link in markArray.RealLinks)
        {
            int mark = (link.Position - 2) / 4;
            uint klass = U16(ma, 2 + (4 * mark));
            if (klass >= classCount) continue;
            classToInfo[(int)klass].ChildIndices.Add((uint)link.ObjIdx);
        }

        Vertex baseArray = g.Vertices[(int)g.IndexForOffsetChecked(thisIndex, 10)];
        foreach (SerializeLink link in baseArray.RealLinks)
        {
            uint index = (uint)(link.Position - 2) / 2;
            classToInfo[(int)(index % classCount)].ChildIndices.Add((uint)link.ObjIdx);
        }
        return classToInfo;
    }

    private sealed class MarkBasePosSplit(Graph g, uint thisIndex, List<ClassInfo> classToInfo, Dictionary<int, uint> markArrayLinks) : ISplitContext
    {
        public uint OriginalCount => U16(g.Vertices[(int)thisIndex].Data, 6);

        private Set MarksFor(uint start, uint end)
        {
            Set marks = new();
            for (uint klass = start; klass < end; klass++) marks.Union(classToInfo[(int)klass].Marks);
            return marks;
        }

        private static List<uint> CoverageMarks(Vertex coverage, Set marks)
        {
            List<uint> glyphs = CoverageGlyphs(coverage);
            List<uint> r = [];
            for (int i = 0; i < glyphs.Count; i++)
            {
                if (marks.Has((uint)i)) r.Add(glyphs[i]);
            }
            return r;
        }

        public void Shrink(uint count)
        {
            Vertex v = g.Vertices[(int)thisIndex];
            uint oldCount = U16(v.Data, 6);
            if (count >= oldCount) return;
            PutU16(v.Data, 6, count);

            uint markCoverage = g.MutableIndexForOffset(thisIndex, 2);
            Vertex mcv = SanitizedCoverage(g, markCoverage);
            Set marks = MarksFor(0, count);
            MakeCoverage(g, CoverageMarks(mcv, marks), markCoverage, (int)(4 + (2 * marks.Population)));

            // AnchorMatrix::shrink
            uint baseArray = g.MutableIndexForOffset(thisIndex, 10);
            Vertex bv = SanitizedAnchorMatrix(g, baseArray, oldCount);
            if (count >= oldCount) throw new RepackException("invalid argument");
            uint baseCount = U16(bv.Data, 0);
            bv.Truncate((int)(2 + (2 * baseCount * count)));
            for (int i = 0; i < bv.RealLinks.Count; i++)
            {
                SerializeLink link = bv.RealLinks[i];
                uint index = (uint)(link.Position - 2) / 2;
                uint @base = index / oldCount, klass = index % oldCount;
                if (klass >= count) throw new RepackException("invalid argument"); // should have already been removed
                link.Position = (int)(2 + (2 * ((@base * count) + klass)));
                bv.RealLinks[i] = link;
            }

            // MarkArray::shrink
            uint markArray = g.MutableIndexForOffset(thisIndex, 8);
            Vertex mav = SanitizedMarkArray(g, markArray);
            foreach (SerializeLink link in mav.RealLinks) g.Vertices[link.ObjIdx].RemoveParent(markArray);
            mav.RealLinks.Clear();
            byte[] ma = mav.Data;
            uint len = U16(ma, 0);
            uint newIndex = 0;
            for (uint k = 0; k < len; k++)
            {
                uint klass = U16(ma, (int)(2 + (4 * k)));
                if (klass >= count) continue;
                PutU16(ma, (int)(2 + (4 * newIndex)), klass);
                if (markArrayLinks.TryGetValue((int)(2 + (4 * k) + 2), out uint objIdx))
                    g.AddLink(markArray, (int)(2 + (4 * newIndex) + 2), objIdx);
                newIndex++;
            }
            PutU16(ma, 0, newIndex);
            mav.Truncate((int)(2 + (4 * newIndex)));
        }

        public uint CloneRange(uint start, uint end)
        {
            uint primeId = g.CreateNode(12);
            byte[] prime = g.Vertices[(int)primeId].Data;
            byte[] thiz = g.Vertices[(int)thisIndex].Data;
            PutU16(prime, 0, U16(thiz, 0));
            PutU16(prime, 6, end - start);

            uint baseCoverageId = g.IndexForOffsetChecked(thisIndex, 4);
            g.AddLink(primeId, 4, baseCoverageId);

            Vertex markCoverage = SanitizedCoverage(g, g.IndexForOffsetChecked(thisIndex, 2));
            Set marks = MarksFor(start, end);
            AddCoverage(g, primeId, 2, CoverageMarks(markCoverage, marks), (int)((marks.Population * 2) + 4));

            uint markArray = g.MutableIndexForOffset(thisIndex, 8);
            SanitizedMarkArray(g, markArray);
            uint newMarkArray = CloneMarkArray(markArray, marks, start);
            g.AddLink(primeId, 8, newMarkArray);

            uint classCount = U16(thiz, 6);
            uint baseArray = g.MutableIndexForOffset(thisIndex, 10);
            SanitizedAnchorMatrix(g, baseArray, classCount);
            uint newBaseArray = CloneAnchorMatrix(baseArray, start, end, classCount);
            g.AddLink(primeId, 10, newBaseArray);
            return primeId;
        }

        /// <summary><c>MarkArray::clone</c>.</summary>
        private uint CloneMarkArray(uint index, Set marks, uint startClass)
        {
            uint primeId = g.CreateNode((int)(2 + (4 * marks.Population)));
            byte[] prime = g.Vertices[(int)primeId].Data;
            byte[] thiz = g.Vertices[(int)index].Data;
            PutU16(prime, 0, marks.Population);
            int i = 0;
            foreach (uint mark in marks)
            {
                PutU16(prime, 2 + (4 * i), (uint)(U16(thiz, (int)(2 + (4 * mark))) - startClass));
                int offsetPos = (int)(2 + (4 * mark) + 2);
                if (markArrayLinks.TryGetValue(offsetPos, out uint anchorIndex)) g.AddLink(primeId, 2 + (4 * i) + 2, anchorIndex);
                i++;
            }

            // Remove the old links of all of the moved marks in one pass.
            Vertex v = g.Vertices[(int)index];
            for (int j = 0; j < v.RealLinks.Count; j++)
            {
                SerializeLink link = v.RealLinks[j];
                uint mark = (uint)(link.Position - 2) / 4;
                if (!marks.Has(mark)) continue;
                g.Vertices[link.ObjIdx].RemoveParent(index);
                v.RemoveRealLinkUnordered(j);
                j--;
            }
            v.SortRealLinks();
            return primeId;
        }

        /// <summary><c>AnchorMatrix::clone</c>.</summary>
        private uint CloneAnchorMatrix(uint index, uint start, uint end, uint classCount)
        {
            Vertex v = g.Vertices[(int)index];
            uint baseCount = U16(v.Data, 0);
            uint newClassCount = end - start;
            uint primeId = g.CreateNode((int)(2 + (2 * newClassCount * baseCount)));
            PutU16(g.Vertices[(int)primeId].Data, 0, baseCount);
            for (int i = 0; i < v.RealLinks.Count; i++)
            {
                SerializeLink link = v.RealLinks[i];
                uint oldIndex = (uint)(link.Position - 2) / 2;
                uint klass = oldIndex % classCount;
                if (klass < start || klass >= end) continue;
                uint @base = oldIndex / classCount;
                uint newIndex = (@base * newClassCount) + (klass - start);
                uint childIdx = (uint)link.ObjIdx;
                g.AddLink(primeId, (int)(2 + (2 * newIndex)), childIdx);
                g.Vertices[(int)childIdx].RemoveParent(index);
                v.RemoveRealLinkUnordered(i);
                i--;
            }
            v.SortRealLinks();
            return primeId;
        }
    }

    // ---- ligature-graph.hh ----

    private static List<uint> SplitLigatureSubst(GsubGposContext c, uint objIdx)
    {
        Vertex v = c.G.Vertices[(int)objIdx];
        // LigatureSubst::sanitize; format 2 (24-bit) is left unsplit.
        if (v.Size < 2 || U16(v.Data, 0) != 1) return [];
        if (v.Size < 6 || v.Size < 6L + (2L * U16(v.Data, 4))) return [];
        return SplitLigatureSubstFormat1(c.G, objIdx);
    }

    /// <summary><c>LigatureSet::sanitize</c> through <c>as_table_from_index</c>.</summary>
    private static Vertex SanitizedLigatureSet(Graph g, uint index)
    {
        if (index >= g.Vertices.Count) throw new RepackException("out of bounds");
        Vertex v = g.Vertices[(int)index];
        if (v.Size < 2 || v.Size < 2L + (2L * U16(v.Data, 0))) throw new RepackException("sanitize failure");
        return v;
    }

    /// <summary><c>liga_set_index_to_object_id</c>.</summary>
    private static uint[] LigaSetIndexToObjectId(Graph g, uint thisIndex)
    {
        Vertex v = g.Vertices[(int)thisIndex];
        uint[] map = new uint[U16(v.Data, 4)];
        Array.Fill(map, Invalid);
        foreach (SerializeLink l in v.RealLinks)
        {
            if (l.Position < 6) continue;
            int arrayIndex = (l.Position - 6) / 2;
            if (l.Width != 2 || (l.Position - 6) % 2 != 0 || arrayIndex >= map.Length) throw new RepackException("invalid argument");
            map[arrayIndex] = (uint)l.ObjIdx;
        }
        return map;
    }

    /// <summary><c>ligature_index_to_object_id</c>.</summary>
    private static uint[] LigatureIndexToObjectId(Vertex ligaSet)
    {
        uint[] map = new uint[U16(ligaSet.Data, 0)];
        Array.Fill(map, Invalid);
        foreach (SerializeLink l in ligaSet.RealLinks)
        {
            if (l.Position < 2) continue;
            int arrayIndex = (l.Position - 2) / 2;
            if (l.Width != 2 || (l.Position - 2) % 2 != 0 || arrayIndex >= map.Length) throw new RepackException("invalid argument");
            map[arrayIndex] = (uint)l.ObjIdx;
        }
        return map;
    }

    private static List<uint> SplitLigatureSubstFormat1(Graph g, uint thisIndex)
    {
        uint[] ligaSetIds = LigaSetIndexToObjectId(g, thisIndex);
        uint setCount = U16(g.Vertices[(int)thisIndex].Data, 4);

        // compute_split_points: coverage packs last, so the offset at risk is the one to it.
        const uint baseSize = 6;
        uint accumulated = baseSize;
        uint ligatureIndex = 0;
        List<uint> splitPoints = [];
        for (uint i = 0; i < setCount; i++)
        {
            accumulated += 2 + 2;
            Vertex ligaSet = SanitizedLigatureSet(g, ligaSetIds[i]);
            uint[] indexToId = LigatureIndexToObjectId(ligaSet);
            uint n = U16(ligaSet.Data, 0);
            for (uint j = 0; j < n; j++, ligatureIndex++)
            {
                uint ligaId = indexToId[j];
                if (ligaId == Invalid) continue;
                uint ligaSize = (uint)g.Vertices[(int)ligaId].TableSize;
                accumulated += 2 + ligaSize;
                if (accumulated >= (1 << 16))
                {
                    splitPoints.Add(ligatureIndex);
                    accumulated = baseSize + (2 * 2) + 2 + ligaSize;
                }
            }
        }
        if (splitPoints.Count == 0) return [];

        uint totalLigas = 0;
        for (uint i = 0; i < setCount; i++) totalLigas += U16(SanitizedLigatureSet(g, ligaSetIds[i]).Data, 0);
        List<uint> counts = [];
        for (uint i = 0; i < setCount; i++) counts.Add(U16(SanitizedLigatureSet(g, ligaSetIds[i]).Data, 0));

        // The split edits LigatureSet vertices in place, which assumes one vertex per coverage entry.
        g.UnshareDuplicateChildren(thisIndex, (int)baseSize);
        ligaSetIds = LigaSetIndexToObjectId(g, thisIndex);

        return ActuateSubtableSplit(new LigatureSubstSplit(g, thisIndex, totalLigas, counts, ligaSetIds), splitPoints);
    }

    private sealed class LigatureSubstSplit(Graph g, uint thisIndex, uint originalCount, List<uint> ligaCounts, uint[] ligaSetIds) : ISplitContext
    {
        private int _firstSet;
        private uint _firstLiga;

        public uint OriginalCount => originalCount;

        public uint CloneRange(uint start, uint end)
        {
            // Ranges arrive in order: advance past earlier sets once across all ranges.
            while (_firstSet < ligaCounts.Count && _firstLiga + ligaCounts[_firstSet] <= start) _firstLiga += ligaCounts[_firstSet++];
            return Clone(_firstSet, _firstLiga, start, end);
        }

        /// <summary><c>current_liga_set_bounds</c>.</summary>
        private static (uint Min, uint End) CurrentLigaSetBounds(Vertex ligaSet)
        {
            uint minIndex = Invalid, maxIndex = 0;
            foreach (SerializeLink l in ligaSet.RealLinks)
            {
                if (l.Position < 2) continue;
                uint ligaIndex = (uint)(l.Position - 2) / 2;
                minIndex = Math.Min(minIndex, ligaIndex);
                maxIndex = Math.Max(maxIndex, ligaIndex);
            }
            return (minIndex, maxIndex + 1);
        }

        /// <summary><c>compact_liga_set</c>.</summary>
        private static void CompactLigaSet(Vertex v)
        {
            uint len = U16(v.Data, 0);
            if (len <= v.RealLinks.Count) return;
            uint toRemove = len - (uint)v.RealLinks.Count;
            int newPosition = 2;
            v.SortRealLinks();
            for (int i = 0; i < v.RealLinks.Count; i++)
            {
                SerializeLink l = v.RealLinks[i];
                l.Position = newPosition;
                newPosition += 2;
                v.RealLinks[i] = l;
            }
            PutU16(v.Data, 0, (uint)v.RealLinks.Count);
            v.Truncate(v.Size - (int)(toRemove * 2));
        }

        private uint Clone(int firstSet, uint firstLiga, uint start, uint end)
        {
            const int baseSize = 6;
            byte[] thiz = g.Vertices[(int)thisIndex].Data;
            uint capacity = Math.Min(U16(thiz, 4), end - start);
            uint primeId = g.CreateNode((int)(baseSize + (capacity * 2)));
            Vertex primeV = g.Vertices[(int)primeId];
            PutU16(primeV.Data, 0, U16(thiz, 0));
            PutU16(primeV.Data, 4, capacity);

            // A placeholder coverage, the target of the virtual links added below; filtered at the end.
            uint coverageId = g.IndexForOffsetChecked(thisIndex, 2);
            uint coveragePrimeId = g.Duplicate(coverageId);
            g.Vertices[(int)primeId].AddRealLink(2, coveragePrimeId, 2);
            g.Vertices[(int)coveragePrimeId].AddParent(primeId, false);

            uint count = firstLiga;
            uint ligaSetCount = 0;
            uint ligaSetStart = Invalid;
            uint ligaSetEnd = 0; // inclusive
            int movedEnd = 0;
            for (int i = firstSet; i < ligaCounts.Count && count < end; i++)
            {
                uint numLigas = ligaCounts[i];
                uint currentStart = count;
                uint currentEnd = count + numLigas;
                if (currentStart >= end || start >= currentEnd)
                {
                    count += numLigas;
                    continue;
                }

                if (i >= movedEnd && currentStart >= start && currentEnd <= end)
                {
                    // Move the whole run of liga sets fully contained within [start, end) at once.
                    uint runEnd = currentEnd;
                    movedEnd = i + 1;
                    while (movedEnd < ligaCounts.Count && runEnd < end && runEnd + ligaCounts[movedEnd] <= end) runEnd += ligaCounts[movedEnd++];
                    g.MoveChildren(thisIndex, baseSize + (i * 2), baseSize + (movedEnd * 2), primeId, (int)(baseSize + (ligaSetCount * 2)));
                }

                bool moved = i < movedEnd;
                uint mutableId = g.MutableIndexForChild(moved ? primeId : thisIndex, ligaSetIds[i]);
                if (!moved) ligaSetIds[i] = mutableId;
                Vertex ligaSet = SanitizedLigatureSet(g, mutableId);
                uint ligaSetIndex = mutableId;

                // Bounds may need to be adjusted if some ligas have been previously removed.
                (uint boundsMin, uint boundsEnd) = CurrentLigaSetBounds(ligaSet);
                currentStart = Math.Max(count + boundsMin, currentStart);
                currentEnd = Math.Min(count + boundsEnd, currentEnd);

                uint ligaSetPrimeId;
                if (moved || (currentStart >= start && currentEnd <= end))
                {
                    // Fully contained: the whole set moves to the new subtable (if not done already).
                    ligaSetEnd = (uint)i;
                    if ((uint)i < ligaSetStart) ligaSetStart = (uint)i;
                    ligaSetPrimeId = ligaSetIndex;
                    if (!moved) g.MoveChild(thisIndex, baseSize + (i * 2), primeId, (int)(baseSize + (ligaSetCount * 2)));
                    ligaSetCount++;
                    CompactLigaSet(ligaSet);
                }
                else
                {
                    // Partial overlap: a new set takes the intersecting ligatures.
                    uint startIndex = Math.Max(start, currentStart) - count;
                    uint endIndex = Math.Min(end, currentEnd) - count;
                    if (endIndex < startIndex) throw new RepackException("invalid argument");
                    uint ligaCount = endIndex - startIndex;
                    ligaSetPrimeId = g.CreateNode((int)(2 + (ligaCount * 2)));
                    PutU16(g.Vertices[(int)ligaSetPrimeId].Data, 0, ligaCount);
                    g.MoveChildren(ligaSetIndex, (int)(2 + (startIndex * 2)), (int)(2 + (endIndex * 2)), ligaSetPrimeId, 2);
                    ligaSetEnd = (uint)i;
                    if ((uint)i < ligaSetStart) ligaSetStart = (uint)i;
                    g.AddLink(primeId, (int)(baseSize + (ligaSetCount++ * 2)), ligaSetPrimeId);
                }

                // The new liga set and its ligatures need a virtual link to the new coverage table.
                g.ClearVirtualLinks(ligaSetPrimeId);
                g.AddVirtualLink(ligaSetPrimeId, coveragePrimeId);
                foreach (SerializeLink l in g.Vertices[(int)ligaSetPrimeId].RealLinks.ToArray())
                {
                    g.ClearVirtualLinks((uint)l.ObjIdx);
                    g.AddVirtualLink((uint)l.ObjIdx, coveragePrimeId);
                }

                count += numLigas;
            }

            // move_child () removes links unordered: keep shortest-distance tie breaking deterministic.
            primeV = g.Vertices[(int)primeId];
            primeV.SortRealLinks();
            primeV.Truncate(primeV.Size - (int)((U16(primeV.Data, 4) - ligaSetCount) * 2));
            PutU16(primeV.Data, 4, ligaSetCount);

            FilterCoverage(g, coveragePrimeId, ligaSetStart, ligaSetEnd + 1);
            return primeId;
        }

        public void Shrink(uint count)
        {
            if (count >= originalCount) return;
            Set retainedIndices = new();
            uint newLigaSetCount = 0;
            for (int i = 0; i < ligaCounts.Count; i++)
            {
                uint mutableId = g.MutableIndexForChild(thisIndex, ligaSetIds[i]);
                Vertex ligaSet = SanitizedLigatureSet(g, mutableId);

                // Drop the virtual links to coverage from all descendants; re-added below for the retained ones.
                g.ClearVirtualLinks(mutableId);
                retainedIndices.Add(mutableId);
                foreach (uint ligaIndex in LigatureIndexToObjectId(ligaSet))
                {
                    if (ligaIndex == Invalid) continue;
                    g.ClearVirtualLinks(ligaIndex);
                    retainedIndices.Add(ligaIndex);
                }

                uint numLigas = ligaCounts[i];
                if (numLigas >= count)
                {
                    // drop the trailing ligas from this set and all subsequent sets
                    uint numLigasToRemove = numLigas - count;
                    newLigaSetCount = (uint)i + 1;
                    ligaSet.Truncate(ligaSet.Size - (int)(numLigasToRemove * 2));
                    PutU16(ligaSet.Data, 0, count);
                    break;
                }
                count -= numLigas;
            }

            Vertex thisVertex = g.Vertices[(int)thisIndex];
            thisVertex.Truncate(thisVertex.Size - (int)((U16(thisVertex.Data, 4) - newLigaSetCount) * 2));
            PutU16(thisVertex.Data, 4, newLigaSetCount);

            // Coverage matches the number of liga sets, so rebuild it.
            uint coverageIdx = g.IndexForOffsetChecked(thisIndex, 2);
            Vertex coverageV = g.Vertices[(int)coverageIdx];
            int coverageSize = coverageV.TableSize;
            List<uint> coverageGlyphs = CoverageGlyphs(coverageV);
            if (coverageV.IsShared) coverageIdx = g.RemapChild(thisIndex, coverageIdx);
            foreach (uint i in retainedIndices) g.AddVirtualLink(i, coverageIdx);
            MakeCoverage(g, CoverageRange(coverageGlyphs, 0, newLigaSetCount), coverageIdx, coverageSize);
        }
    }
}
