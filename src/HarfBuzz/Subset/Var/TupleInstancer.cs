// Port of tuple_delta_t and TupleVariationData::tuple_variations_t (hb-ot-var-common.hh): decompiling
// tuple variations into per-point deltas, instancing them against new axis limits (rebase_tent),
// inferring and merging deltas, IUP optimization and compiling them back.
using System.Runtime.InteropServices;
using HarfBuzz.OT;
using HarfBuzz.Subset.Instancer;

namespace HarfBuzz.Subset.Var;

/// <summary><c>tuple_delta_t</c>.</summary>
internal sealed class TupleDelta
{
    public SortedDictionary<uint, AxisRange> AxisTuples = [];
    public bool[] Indices = [];
    public float[] DeltasX = [];
    public float[]? DeltasY;

    public byte[] CompiledTupleHeader = [];
    public byte[] CompiledDeltas = [];
    public short[] CompiledPeakCoords = [];
    public short[] CompiledIntermCoords = [];

    public TupleDelta Copy() => new()
    {
        AxisTuples = new SortedDictionary<uint, AxisRange>(AxisTuples),
        Indices = (bool[])Indices.Clone(),
        DeltasX = (float[])DeltasX.Clone(),
        DeltasY = (float[]?)DeltasY?.Clone(),
        CompiledTupleHeader = (byte[])CompiledTupleHeader.Clone(),
        CompiledDeltas = (byte[])CompiledDeltas.Clone(),
        CompiledPeakCoords = (short[])CompiledPeakCoords.Clone(),
        CompiledIntermCoords = (short[])CompiledIntermCoords.Clone(),
    };

    /// <summary>The axis tuples as a key (<c>hb_hashmap_t</c> equality).</summary>
    public string AxisKey()
    {
        System.Text.StringBuilder sb = new();
        foreach ((uint tag, AxisRange r) in AxisTuples)
        {
            sb.Append(tag).Append(':').Append(BitConverter.SingleToInt32Bits(r.Minimum)).Append(',')
              .Append(BitConverter.SingleToInt32Bits(r.Middle)).Append(',').Append(BitConverter.SingleToInt32Bits(r.Maximum)).Append(';');
        }
        return sb.ToString();
    }

    /// <summary><c>operator +=</c>.</summary>
    public void Add(TupleDelta o)
    {
        int num = Indices.Length;
        for (int i = 0; i < num; i++)
        {
            if (Indices[i])
            {
                if (o.Indices[i])
                {
                    DeltasX[i] += o.DeltasX[i];
                    if (DeltasY is not null && o.DeltasY is not null) DeltasY[i] += o.DeltasY[i];
                }
            }
            else
            {
                if (!o.Indices[i]) continue;
                Indices[i] = true;
                DeltasX[i] = o.DeltasX[i];
                if (DeltasY is not null && o.DeltasY is not null) DeltasY[i] = o.DeltasY[i];
            }
        }
    }

    /// <summary><c>operator *=</c>.</summary>
    public void Scale(float scalar)
    {
        if (scalar == 1f) return;
        for (int i = 0; i < Indices.Length; i++)
        {
            if (!Indices[i]) continue;
            DeltasX[i] *= scalar;
            if (DeltasY is not null) DeltasY[i] *= scalar;
        }
    }

    /// <summary><c>change_tuple_var_axis_limit</c>.</summary>
    public void ChangeAxisLimit(uint axisTag, AxisRange axisLimit, (double, double) distances, List<TupleDelta> output, List<(float Scalar, AxisRange Tent)> solutions)
    {
        output.Clear();
        if (!AxisTuples.TryGetValue(axisTag, out AxisRange tent))
        {
            output.Add(this);
            return;
        }
        if ((tent.Minimum < 0f && tent.Maximum > 0f) || !(tent.Minimum <= tent.Middle && tent.Middle <= tent.Maximum)) return;
        if (tent.Middle == 0f)
        {
            output.Add(this);
            return;
        }
        if (!axisLimit.IsPoint &&
            !(-1f <= axisLimit.Minimum && axisLimit.Minimum <= axisLimit.Middle && axisLimit.Middle <= axisLimit.Maximum && axisLimit.Maximum <= 1f))
            return;

        Solver.RebaseTent(tent, axisLimit, distances, solutions);
        for (int i = 0; i < solutions.Count; i++)
        {
            (float scalar, AxisRange t) = solutions[i];
            TupleDelta newVar = i < solutions.Count - 1 ? Copy() : this;
            if (t == default) newVar.AxisTuples.Remove(axisTag);
            else newVar.AxisTuples[axisTag] = t;
            newVar.Scale(scalar);
            output.Add(newVar);
        }
    }

    private static short F2Dot14(float v) => (short)(int)HbMath.RoundF(v * 16384f);

    /// <summary><c>compile_coords</c>.</summary>
    public void CompileCoords(Dictionary<uint, uint> axesIndexMap, Dictionary<uint, uint> axesOldIndexTagMap)
    {
        int curAxisCount = axesIndexMap.Count;
        CompiledPeakCoords = new short[curAxisCount];
        CompiledIntermCoords = [];
        int origAxisCount = axesOldIndexTagMap.Count;
        int j = 0;
        for (uint i = 0; i < origAxisCount; i++)
        {
            if (!axesIndexMap.ContainsKey(i)) continue;
            uint axisTag = axesOldIndexTagMap[i];
            if (AxisTuples.TryGetValue(axisTag, out AxisRange coords))
            {
                float minVal = coords.Minimum, val = coords.Middle, maxVal = coords.Maximum;
                CompiledPeakCoords[j] = F2Dot14(val);
                if (minVal != Math.Min(val, 0f) || maxVal != Math.Max(val, 0f))
                {
                    if (CompiledIntermCoords.Length == 0)
                    {
                        CompiledIntermCoords = new short[2 * curAxisCount];
                        for (int k = 0; k < j; k++)
                        {
                            int peak = CompiledPeakCoords[k];
                            if (peak == 0) continue;
                            CompiledIntermCoords[k] = (short)Math.Min(peak, 0);
                            CompiledIntermCoords[curAxisCount + k] = (short)Math.Max(peak, 0);
                        }
                    }
                }
                if (CompiledIntermCoords.Length != 0)
                {
                    CompiledIntermCoords[j] = F2Dot14(minVal);
                    CompiledIntermCoords[curAxisCount + j] = F2Dot14(maxVal);
                }
            }
            j++;
        }
    }

    /// <summary><c>compile_tuple_var_header</c>.</summary>
    public bool CompileTupleVarHeader(Dictionary<uint, uint> axesIndexMap, int pointsDataLength, Dictionary<uint, uint> axesOldIndexTagMap,
        Dictionary<string, int>? sharedTuplesIdxMap)
    {
        if (CompiledDeltas.Length == 0) return true;
        if (sharedTuplesIdxMap is null) CompileCoords(axesIndexMap, axesOldIndexTagMap);
        int flag;
        bool shared = sharedTuplesIdxMap is not null && sharedTuplesIdxMap.TryGetValue(CoordsKey(CompiledPeakCoords), out int sharedIndex);
        sharedIndex = shared ? sharedTuplesIdxMap![CoordsKey(CompiledPeakCoords)] : 0;
        int peakCount = shared ? 0 : CompiledPeakCoords.Length;
        int intermCount = CompiledIntermCoords.Length;
        if (!shared && peakCount == 0) return false;
        int headerLen = 4 + ((peakCount + intermCount) * 2);
        byte[] h = new byte[headerLen];
        if (shared)
        {
            flag = sharedIndex;
        }
        else
        {
            flag = TupleVariationReader.EmbeddedPeakTuple;
            for (int i = 0; i < peakCount; i++) W16(h, 4 + (i * 2), CompiledPeakCoords[i]);
        }
        if (intermCount != 0)
        {
            flag |= TupleVariationReader.IntermediateRegion;
            for (int i = 0; i < intermCount; i++) W16(h, 4 + ((peakCount + i) * 2), CompiledIntermCoords[i]);
        }
        if (pointsDataLength != 0) flag |= TupleVariationReader.PrivatePointNumbers;
        W16(h, 0, (short)(ushort)(pointsDataLength + CompiledDeltas.Length));
        W16(h, 2, (short)(ushort)flag);
        CompiledTupleHeader = h;
        return true;
    }

    public static string CoordsKey(short[] coords) => string.Join(",", coords);

    private static void W16(byte[] b, int p, short v) => System.Buffers.Binary.BinaryPrimitives.WriteInt16BigEndian(b.AsSpan(p), v);

    public bool CompileDeltas()
    {
        byte[]? d = CompileDeltas(Indices, DeltasX, DeltasY);
        if (d is null) return false;
        CompiledDeltas = d;
        return true;
    }

    private static int ClampToInt(double v)
    {
        double r = HbMath.RoundF(v);
        return r >= int.MaxValue ? int.MaxValue : r <= int.MinValue ? int.MinValue : (int)r;
    }

    /// <summary><c>compile_deltas</c>: null on failure.</summary>
    public static byte[]? CompileDeltas(bool[] pointIndices, float[] xDeltas, float[]? yDeltas)
    {
        List<int> rounded = [];
        for (int i = 0; i < pointIndices.Length; i++)
            if (pointIndices[i]) rounded.Add(ClampToInt(xDeltas[i]));
        if (rounded.Count == 0) return [];
        List<byte> o = [];
        TupleValues.Compile(CollectionsMarshal.AsSpan(rounded), o);
        if (yDeltas is not null)
        {
            int j = 0;
            for (int idx = 0; idx < pointIndices.Length; idx++)
            {
                if (!pointIndices[idx]) continue;
                if (j >= rounded.Count) return null;
                rounded[j++] = ClampToInt(yDeltas[idx]);
            }
            if (j != rounded.Count) return null;
            TupleValues.Compile(CollectionsMarshal.AsSpan(rounded), o);
        }
        return [.. o];
    }

    /// <summary><c>calc_inferred_deltas</c>.</summary>
    public bool CalcInferredDeltas(List<ContourPoint> origPoints)
    {
        int pointCount = origPoints.Count;
        if (pointCount != Indices.Length) return false;
        int refCount = 0;
        List<int> endPoints = [];
        for (int i = 0; i < pointCount; i++)
        {
            if (Indices[i]) refCount++;
            if (origPoints[i].IsEndPoint) endPoints.Add(i);
        }
        if (refCount == pointCount) return true;
        float[] dy = DeltasY!;
        HashSet<int> inferred = [];
        int startPoint = 0;
        foreach (int endPoint in endPoints)
        {
            int unrefCount = 0;
            for (int i = startPoint; i < endPoint + 1; i++) unrefCount += Indices[i] ? 1 : 0;
            unrefCount = endPoint - startPoint + 1 - unrefCount;
            int j = startPoint;
            if (unrefCount == 0 || unrefCount > endPoint - startPoint) goto NoMoreGaps;
            while (true)
            {
                int prev, next, i;
                while (true)
                {
                    i = j;
                    j = NextIndex(i, startPoint, endPoint);
                    if (Indices[i] && !Indices[j]) break;
                }
                prev = j = i;
                while (true)
                {
                    i = j;
                    j = NextIndex(i, startPoint, endPoint);
                    if (!Indices[i] && Indices[j]) break;
                }
                next = j;
                i = prev;
                while (true)
                {
                    i = NextIndex(i, startPoint, endPoint);
                    if (i == next) break;
                    DeltasX[i] = InferDelta(origPoints[i].X, origPoints[prev].X, origPoints[next].X, DeltasX[prev], DeltasX[next]);
                    dy[i] = InferDelta(origPoints[i].Y, origPoints[prev].Y, origPoints[next].Y, dy[prev], dy[next]);
                    inferred.Add(i);
                    if (--unrefCount == 0) goto NoMoreGaps;
                }
            }
        NoMoreGaps:
            startPoint = endPoint + 1;
        }
        for (int i = 0; i < pointCount; i++)
        {
            if (Indices[i]) continue;
            if (!inferred.Contains(i))
            {
                DeltasX[i] = 0f;
                dy[i] = 0f;
            }
            Indices[i] = true;
        }
        return true;
    }

    private static float InferDelta(float targetVal, float prevVal, float nextVal, float prevDelta, float nextDelta)
    {
        if (prevVal == nextVal) return prevDelta == nextDelta ? prevDelta : 0f;
        if (targetVal <= Math.Min(prevVal, nextVal)) return prevVal < nextVal ? prevDelta : nextDelta;
        if (targetVal >= Math.Max(prevVal, nextVal)) return prevVal > nextVal ? prevDelta : nextDelta;
        float r = (targetVal - prevVal) / (nextVal - prevVal);
        return prevDelta + (r * (nextDelta - prevDelta));
    }

    private static int NextIndex(int i, int start, int end) => i >= end ? start : i + 1;

    /// <summary><c>optimize</c>: IUP delta optimization.</summary>
    public bool Optimize(List<ContourPoint> contourPoints, bool isComposite, double tolerance = 0.5 + 1e-10)
    {
        int count = contourPoints.Count;
        if (DeltasX.Length != count || DeltasY is null || DeltasY.Length != count) return false;
        int[] rx = new int[count], ry = new int[count];
        for (int i = 0; i < count; i++)
        {
            rx[i] = ClampToInt(DeltasX[i]);
            ry[i] = ClampToInt(DeltasY[i]);
        }
        bool[] optIndices = new bool[count];
        if (!Iup.IupDeltaOptimize(contourPoints, rx, ry, optIndices, tolerance)) return false;
        int refCount = 0;
        foreach (bool f in optIndices) refCount += f ? 1 : 0;
        if (refCount == count) return true;

        float[] optX = [], optY = [];
        bool compWithoutDeltas = isComposite && refCount == 0;
        if (compWithoutDeltas)
        {
            optX = new float[count];
            optY = new float[count];
            optIndices[0] = true;
            for (int i = 1; i < count; i++) optIndices[i] = false;
        }
        byte[] optPointData = CompilePointSet(optIndices);
        byte[]? optDeltasData = CompileDeltas(optIndices, compWithoutDeltas ? optX : DeltasX, compWithoutDeltas ? optY : DeltasY);
        if (optDeltasData is null) return false;
        byte[] pointData = CompilePointSet(Indices);
        byte[]? deltasData = CompileDeltas(Indices, DeltasX, DeltasY);
        if (deltasData is null) return false;
        if (optPointData.Length + optDeltasData.Length < pointData.Length + deltasData.Length)
        {
            Indices = optIndices;
            if (compWithoutDeltas)
            {
                DeltasX = optX;
                DeltasY = optY;
            }
        }
        return true;
    }

    /// <summary><c>compile_point_set</c>.</summary>
    public static byte[] CompilePointSet(bool[] pointIndices)
    {
        int numPoints = 0;
        foreach (bool b in pointIndices) numPoints += b ? 1 : 0;
        if (numPoints == 0) return [];
        int indicesLength = pointIndices.Length;
        if (numPoints == indicesLength) return [0];
        byte[] o = new byte[2 + (3 * numPoints)];
        int pos = 0;
        if (numPoints < 0x80)
        {
            o[pos++] = (byte)numPoints;
        }
        else
        {
            o[pos++] = (byte)((numPoints >> 8) | 0x80);
            o[pos++] = (byte)(numPoints & 0xFF);
        }
        const int maxRunLength = 0x7F;
        int i = 0, lastValue = 0, numEncoded = 0;
        while (i < indicesLength && numEncoded < numPoints)
        {
            int runLength = 0;
            int headerPos = pos;
            o[pos++] = 0;
            bool useByteEncoding = false, newRun = true;
            while (i < indicesLength && numEncoded < numPoints && runLength <= maxRunLength)
            {
                while (i < indicesLength && !pointIndices[i]) i++;
                if (i >= indicesLength) break;
                int curValue = i;
                int delta = curValue - lastValue;
                if (newRun)
                {
                    useByteEncoding = delta <= 0xFF;
                    newRun = false;
                }
                if (useByteEncoding && delta > 0xFF) break;
                if (useByteEncoding)
                {
                    o[pos++] = (byte)delta;
                }
                else
                {
                    o[pos++] = (byte)(delta >> 8);
                    o[pos++] = (byte)(delta & 0xFF);
                }
                i++;
                lastValue = curValue;
                runLength++;
                numEncoded++;
            }
            o[headerPos] = useByteEncoding ? (byte)(runLength - 1) : (byte)((runLength - 1) | 0x80);
        }
        return o.AsSpan(0, pos).ToArray();
    }
}

/// <summary><c>TupleVariationData::tuple_variations_t</c>.</summary>
internal sealed class TupleVariations
{
    public List<TupleDelta> TupleVars = [];

    /// <summary><c>cull_unreachable</c>: drops tuples whose region a partial avar2 instance can never reach.</summary>
    public void CullUnreachable(Dictionary<uint, AxisRange> reachableRanges) =>
        TupleVars.RemoveAll(t => Avar2Culling.RegionIsDead(t.AxisTuples, reachableRanges));

    // Compiled point sets, deduplicated by content (point_data_map / point_set_count_map), in first-use order.
    private readonly Dictionary<string, (byte[] Data, int Count, int Order)> _pointData = [];
    private string? _sharedPointsKey;
    public int CompiledByteSize;
    private bool _needsPadding;
    public bool IsComposite;

    public bool IsEmpty => TupleVars.Count == 0;

    private static string PointsKey(bool[] p)
    {
        char[] c = new char[p.Length];
        for (int i = 0; i < p.Length; i++) c[i] = p[i] ? '1' : '0';
        return new string(c);
    }

    private byte[]? SharedPointsBytes => _sharedPointsKey is null ? null : _pointData[_sharedPointsKey].Data;

    public int VarCount
    {
        get
        {
            int count = 0;
            foreach (TupleDelta t in TupleVars)
                if (t.CompiledDeltas.Length != 0) count++;
            byte[]? shared = SharedPointsBytes;
            if (shared is not null && shared.Length != 0) count |= TupleVariationReader.SharedPointNumbers;
            return count;
        }
    }

    /// <summary><c>create_from_tuple_var_data</c>.</summary>
    public bool CreateFromTupleVarData(ReadOnlySpan<byte> d, ref TupleVariationReader.Iterator it, int axisCount, int pointCount, bool isGvar,
        Dictionary<uint, uint> axesOldIndexTagMap, List<int> sharedIndices, ReadOnlySpan<byte> sharedTuples, bool isCompositeGlyph, ref long budget)
    {
        List<int> privateIndices = [];
        int[] deltasX = [], deltasY = [];
        do
        {
            int p = it.SerializedData;
            int length = it.DataSize;
            if (p + length > d.Length) return false;
            if ((budget -= axisCount) < 0) return false;
            SortedDictionary<uint, AxisRange> axisTuples = [];
            if (!UnpackAxisTuples(d, it.Current, axisCount, sharedTuples, axesOldIndexTagMap, axisTuples) || axisTuples.Count == 0) return false;

            int end = p + length;
            bool hasPrivatePoints = (R.U16(d, it.Current + 2) & TupleVariationReader.PrivatePointNumbers) != 0;
            if (hasPrivatePoints && !TupleVariationReader.DecompilePoints(d, ref p, end, privateIndices)) return false;
            List<int> indices = hasPrivatePoints ? privateIndices : sharedIndices;
            bool applyToAll = indices.Count == 0;
            int numDeltas = applyToAll ? pointCount : indices.Count;
            if (deltasX.Length < numDeltas) deltasX = new int[numDeltas];
            if (!TupleValues.Decompile(d, ref p, end, deltasX.AsSpan(0, numDeltas))) return false;
            if (isGvar)
            {
                if (deltasY.Length < numDeltas) deltasY = new int[numDeltas];
                if (!TupleValues.Decompile(d, ref p, end, deltasY.AsSpan(0, numDeltas))) return false;
            }
            if ((budget -= pointCount) < 0) return false;

            TupleDelta var = new()
            {
                AxisTuples = axisTuples,
                Indices = new bool[pointCount],
                DeltasX = new float[pointCount],
                DeltasY = isGvar ? new float[pointCount] : null,
            };
            for (int i = 0; i < numDeltas; i++)
            {
                int idx = applyToAll ? i : indices[i];
                if ((uint)idx >= (uint)pointCount) continue;
                var.Indices[idx] = true;
                var.DeltasX[idx] = deltasX[i];
                if (isGvar) var.DeltasY![idx] = deltasY[i];
            }
            TupleVars.Add(var);
        } while (it.MoveToNext());
        IsComposite = isCompositeGlyph;
        return true;
    }

    /// <summary><c>TupleVariationHeader::unpack_axis_tuples</c>.</summary>
    public static bool UnpackAxisTuples(ReadOnlySpan<byte> d, int h, int axisCount, ReadOnlySpan<byte> sharedTuples,
        Dictionary<uint, uint> axesOldIndexTagMap, SortedDictionary<uint, AxisRange> axisTuples)
    {
        int ti = R.U16(d, h + 2);
        ReadOnlySpan<byte> peak;
        int all = h + 4;
        if ((ti & TupleVariationReader.EmbeddedPeakTuple) != 0)
        {
            peak = d.Slice(all, axisCount * 2);
        }
        else
        {
            int index = ti & TupleVariationReader.TupleIndexMask;
            if ((index + 1) * axisCount * 2 > sharedTuples.Length) return false;
            peak = sharedTuples.Slice(index * axisCount * 2, axisCount * 2);
        }
        bool hasInterm = (ti & TupleVariationReader.IntermediateRegion) != 0;
        int startT = all + ((ti & TupleVariationReader.EmbeddedPeakTuple) != 0 ? axisCount * 2 : 0);
        int endT = startT + (axisCount * 2);
        for (int i = 0; i < axisCount; i++)
        {
            float pk = R.I16(peak, i * 2) / 16384f;
            if (pk == 0f) continue;
            if (!axesOldIndexTagMap.TryGetValue((uint)i, out uint tag)) return false;
            float start, end;
            if (hasInterm)
            {
                start = R.I16(d, startT + (i * 2)) / 16384f;
                end = R.I16(d, endT + (i * 2)) / 16384f;
            }
            else
            {
                start = Math.Min(pk, 0f);
                end = Math.Max(pk, 0f);
            }
            axisTuples[tag] = new AxisRange(start, pk, end);
        }
        return true;
    }

    /// <summary><c>change_tuple_variations_axis_limits</c>.</summary>
    private bool ChangeAxisLimits(Dictionary<uint, AxisRange> location, Dictionary<uint, (double Negative, double Positive)> distances)
    {
        List<uint> axisTags = [.. location.Keys];
        axisTags.Sort();
        List<TupleDelta> output = [];
        List<(float, AxisRange)> solutions = [];
        foreach (uint axisTag in axisTags)
        {
            AxisRange axisLimit = location[axisTag];
            (double, double) dist = distances.TryGetValue(axisTag, out var dd) ? dd : (1.0, 1.0);
            List<TupleDelta> newVars = [];
            foreach (TupleDelta var in TupleVars)
            {
                var.ChangeAxisLimit(axisTag, axisLimit, dist, output, solutions);
                newVars.AddRange(output);
            }
            TupleVars = newVars;
        }
        return true;
    }

    /// <summary><c>merge_tuple_variations</c>.</summary>
    private bool MergeTupleVariations(List<ContourPoint>? contourPoints)
    {
        List<TupleDelta> newVars = new(TupleVars.Count);
        Dictionary<string, int> m = [];
        foreach (TupleDelta var in TupleVars)
        {
            if (var.AxisTuples.Count == 0)
            {
                if (contourPoints is not null && !AddDeltas(contourPoints, var)) return false;
                continue;
            }
            string key = var.AxisKey();
            if (m.TryGetValue(key, out int idx))
            {
                newVars[idx].Add(var);
            }
            else
            {
                newVars.Add(var);
                m[key] = newVars.Count - 1;
            }
        }
        TupleVars = newVars;
        return true;
    }

    /// <summary><c>contour_point_vector_t::add_deltas</c>.</summary>
    private static bool AddDeltas(List<ContourPoint> points, TupleDelta var)
    {
        if (var.Indices.Length != points.Count) return false;
        Span<ContourPoint> span = CollectionsMarshal.AsSpan(points);
        for (int i = 0; i < span.Length; i++)
        {
            if (!var.Indices[i]) continue;
            span[i].X += var.DeltasX[i];
            if (var.DeltasY is not null) span[i].Y += var.DeltasY[i];
        }
        return true;
    }

    /// <summary><c>instantiate</c>.</summary>
    public bool Instantiate(Dictionary<uint, AxisRange> location, Dictionary<uint, (double Negative, double Positive)> distances,
        List<ContourPoint>? contourPoints = null, bool optimize = false)
    {
        if (TupleVars.Count == 0) return true;
        if (!ChangeAxisLimits(location, distances)) return false;
        if (contourPoints is not null)
        {
            foreach (TupleDelta var in TupleVars)
                if (!var.CalcInferredDeltas(contourPoints)) return false;
        }
        if (optimize && contourPoints is null) return false;
        if (!MergeTupleVariations(optimize ? contourPoints : null)) return false;
        if (optimize)
        {
            Span<ContourPoint> span = CollectionsMarshal.AsSpan(contourPoints);
            for (int i = 0; i + 4 < span.Length; i++)
            {
                span[i].X = HbMath.RoundF(span[i].X);
                span[i].Y = HbMath.RoundF(span[i].Y);
            }
            foreach (TupleDelta var in TupleVars)
                if (!var.Optimize(contourPoints!, IsComposite)) return false;
        }
        return true;
    }

    private void CompileAllPointSets()
    {
        foreach (TupleDelta tuple in TupleVars)
        {
            string key = PointsKey(tuple.Indices);
            if (_pointData.TryGetValue(key, out var e))
            {
                _pointData[key] = (e.Data, e.Count + 1, e.Order);
                continue;
            }
            _pointData[key] = (TupleDelta.CompilePointSet(tuple.Indices), 1, _pointData.Count);
        }
    }

    /// <summary><c>find_shared_points</c> (ties go to the first point set compiled).</summary>
    private void FindSharedPoints()
    {
        int maxSavedBytes = 0;
        foreach (KeyValuePair<string, (byte[] Data, int Count, int Order)> kv in _pointData.OrderBy(kv => kv.Value.Order))
        {
            int dataLength = kv.Value.Data.Length;
            if (dataLength == 0) continue;
            if (kv.Value.Count <= 1)
            {
                _sharedPointsKey = null;
                return;
            }
            int saved = dataLength * (kv.Value.Count - 1);
            if (saved > maxSavedBytes)
            {
                maxSavedBytes = saved;
                _sharedPointsKey = kv.Key;
            }
        }
    }

    /// <summary><c>compile_bytes</c>.</summary>
    public bool CompileBytes(Dictionary<uint, uint> axesIndexMap, Dictionary<uint, uint> axesOldIndexTagMap, bool useSharedPoints, bool isGvar = false,
        Dictionary<string, int>? sharedTuplesIdxMap = null)
    {
        if (TupleVars.Count == 0) return true;
        CompileAllPointSets();
        CompiledByteSize += 4;
        if (useSharedPoints)
        {
            FindSharedPoints();
            if (SharedPointsBytes is { } sp) CompiledByteSize += sp.Length;
        }
        foreach (TupleDelta tuple in TupleVars)
        {
            string key = PointsKey(tuple.Indices);
            byte[] pointsData = _pointData[key].Data;
            if (pointsData.Length == 0) continue;
            if (!tuple.CompileDeltas()) return false;
            int pointsDataLength = key != _sharedPointsKey ? pointsData.Length : 0;
            if (!tuple.CompileTupleVarHeader(axesIndexMap, pointsDataLength, axesOldIndexTagMap, sharedTuplesIdxMap)) return false;
            CompiledByteSize += tuple.CompiledTupleHeader.Length + pointsDataLength + tuple.CompiledDeltas.Length;
        }
        if (isGvar && CompiledByteSize % 2 != 0)
        {
            _needsPadding = true;
            CompiledByteSize++;
        }
        return true;
    }

    /// <summary><c>TupleVariationData::serialize</c>: the TupleVariationData (nothing when empty).</summary>
    public bool Serialize(Serializer c, bool isGvar)
    {
        if (TupleVars.Count == 0) return true;
        int o = c.AllocateSize(4);
        if (o < 0) return false;
        if (!c.CheckAssignU16(o, VarCount, SerializeError.IntOverflow)) return false;
        int totalHeaderLen = 0;
        foreach (TupleDelta tuple in TupleVars)
        {
            if (c.Embed(tuple.CompiledTupleHeader) < 0 && tuple.CompiledTupleHeader.Length != 0) return false;
            totalHeaderLen += tuple.CompiledTupleHeader.Length;
        }
        int dataOffset = 4 + totalHeaderLen + (isGvar ? 0 : 4);
        if (!c.CheckAssignU16(o + 2, dataOffset, SerializeError.IntOverflow)) return false;

        byte[]? shared = SharedPointsBytes;
        if (isGvar && shared is not null) c.Embed(shared);
        foreach (TupleDelta tuple in TupleVars)
        {
            string key = PointsKey(tuple.Indices);
            byte[] pointData = _pointData[key].Data;
            if (!isGvar || key != _sharedPointsKey) c.Embed(pointData);
            c.Embed(tuple.CompiledDeltas);
            if (c.InError) return false;
        }
        if (isGvar && _needsPadding) c.WriteU8(0);
        return !c.InError;
    }
}
