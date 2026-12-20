// Port of the reading side of TupleVariationData (hb-ot-var-common.hh: TupleVariationHeader,
// tuple_iterator_t, decompile_points) and TupleValues (hb-open-type.hh), plus cvar's
// calculate_cvt_deltas / add_cvt_and_apply_deltas (hb-ot-var-cvar-table.hh).
using HarfBuzz.OT;

namespace HarfBuzz.Subset.Var;

/// <summary><c>TupleValues</c>: packed deltas.</summary>
internal static class TupleValues
{
    private const int ValuesAreZeros = 0x80, ValuesAreBytes = 0x00, ValuesAreWords = 0x40, ValuesAreLongs = 0xC0,
        ValuesSizeMask = 0xC0, ValueRunCountMask = 0x3F;

    /// <summary><c>TupleValues::decompile</c> of <paramref name="values"/>.Length values (no consume_all).</summary>
    public static bool Decompile(ReadOnlySpan<byte> d, ref int p, int end, Span<int> values)
    {
        int i = 0, count = values.Length;
        while (i < count)
        {
            if (p >= end) return false;
            int control = d[p++];
            int runCount = (control & ValueRunCountMask) + 1;
            int stop = i + runCount;
            if (stop > count) return false;
            switch (control & ValuesSizeMask)
            {
                case ValuesAreZeros:
                    values[i..stop].Clear();
                    i = stop;
                    break;
                case ValuesAreWords:
                    if (end - p < runCount * 2) return false;
                    for (; i < stop; i++, p += 2) values[i] = (short)((d[p] << 8) | d[p + 1]);
                    break;
                case ValuesAreLongs:
                    if (end - p < runCount * 4) return false;
                    for (; i < stop; i++, p += 4) values[i] = (int)(((uint)d[p] << 24) | ((uint)d[p + 1] << 16) | ((uint)d[p + 2] << 8) | d[p + 3]);
                    break;
                default:
                    if (end - p < runCount) return false;
                    for (; i < stop; i++) values[i] = (sbyte)d[p++];
                    break;
            }
        }
        return true;
    }

    /// <summary><c>TupleValues::compile_unsafe</c>.</summary>
    public static void Compile(ReadOnlySpan<int> values, List<byte> o)
    {
        int n = values.Length, i = 0;
        while (i < n)
        {
            int val = values[i];
            if (val == 0) EncodeZeros(ref i, o, values);
            else if ((sbyte)val == val) EncodeBytes(ref i, o, values);
            else if ((short)val == val) EncodeWords(ref i, o, values);
            else EncodeLongs(ref i, o, values);
        }
    }

    private static void EncodeZeros(ref int i, List<byte> o, ReadOnlySpan<int> values)
    {
        int run = 0;
        while (i < values.Length && values[i] == 0)
        {
            i++;
            run++;
        }
        while (run >= 64)
        {
            o.Add(ValuesAreZeros | 63);
            run -= 64;
        }
        if (run != 0) o.Add((byte)(ValuesAreZeros | (run - 1)));
    }

    private static void EncodeBytes(ref int i, List<byte> o, ReadOnlySpan<int> values)
    {
        int start = i, n = values.Length;
        while (i < n)
        {
            int val = values[i];
            if ((sbyte)val != val) break;
            // Two or more zeros in a row start a new run.
            if (val == 0 && i + 1 < n && values[i + 1] == 0) break;
            i++;
        }
        int run = i - start;
        while (run >= 64)
        {
            o.Add(ValuesAreBytes | 63);
            for (int j = 0; j < 64; j++) o.Add((byte)values[start + j]);
            start += 64;
            run -= 64;
        }
        if (run != 0)
        {
            o.Add((byte)(ValuesAreBytes | (run - 1)));
            for (int j = 0; j < run; j++) o.Add((byte)values[start + j]);
        }
    }

    private static void EncodeWords(ref int i, List<byte> o, ReadOnlySpan<int> values)
    {
        int start = i, n = values.Length;
        while (i < n)
        {
            int val = values[i];
            if ((short)val != val) break;
            if (val == 0) break;
            // Keep a word run going over a single byte-sized value.
            if ((sbyte)val == val && i + 1 < n && (sbyte)values[i + 1] == values[i + 1]) break;
            i++;
        }
        int run = i - start;
        while (run >= 64)
        {
            o.Add(ValuesAreWords | 63);
            for (int j = 0; j < 64; j++)
            {
                short v = (short)values[start + j];
                o.Add((byte)(v >> 8));
                o.Add((byte)(v & 0xFF));
            }
            start += 64;
            run -= 64;
        }
        if (run != 0)
        {
            o.Add((byte)(ValuesAreWords | (run - 1)));
            while (start < i)
            {
                short v = (short)values[start++];
                o.Add((byte)(v >> 8));
                o.Add((byte)(v & 0xFF));
            }
        }
    }

    private static void EncodeLongs(ref int i, List<byte> o, ReadOnlySpan<int> values)
    {
        int start = i, n = values.Length;
        while (i < n)
        {
            if ((short)values[i] == values[i]) break;
            i++;
        }
        int run = i - start;
        while (run >= 64)
        {
            o.Add(ValuesAreLongs | 63);
            for (int j = 0; j < 64; j++) AddI32(o, values[start + j]);
            start += 64;
            run -= 64;
        }
        if (run != 0)
        {
            o.Add((byte)(ValuesAreLongs | (run - 1)));
            while (start < i) AddI32(o, values[start++]);
        }
    }

    private static void AddI32(List<byte> o, int v)
    {
        o.Add((byte)(v >> 24));
        o.Add((byte)(v >> 16));
        o.Add((byte)(v >> 8));
        o.Add((byte)v);
    }
}

/// <summary>The reading side of <c>TupleVariationData</c>.</summary>
internal static class TupleVariationReader
{
    public const int EmbeddedPeakTuple = 0x8000, IntermediateRegion = 0x4000, PrivatePointNumbers = 0x2000, TupleIndexMask = 0x0FFF;
    public const int SharedPointNumbers = 0x8000, CountMask = 0x0FFF;

    /// <summary><c>TupleVariationHeader::get_size</c>.</summary>
    public static int HeaderSize(ReadOnlySpan<byte> d, int h, int axisCount)
    {
        int ti = R.U16(d, h + 2);
        int count = ((ti & EmbeddedPeakTuple) != 0 ? 1 : 0) + ((ti & IntermediateRegion) != 0 ? 2 : 0);
        return 4 + (count * axisCount * 2);
    }

    /// <summary><c>decompile_points</c>.</summary>
    public static bool DecompilePoints(ReadOnlySpan<byte> d, ref int p, int end, List<int> points)
    {
        points.Clear();
        if (p + 1 > end) return false;
        int count = d[p++];
        if ((count & 0x80) != 0)
        {
            if (p + 1 > end) return false;
            count = ((count & 0x7F) << 8) | d[p++];
        }
        int n = 0, i = 0;
        while (i < count)
        {
            if (p + 1 > end) return false;
            int control = d[p++];
            int run = (control & 0x7F) + 1;
            int stop = i + run;
            if (stop > count) return false;
            if ((control & 0x80) != 0)
            {
                if (p + (run * 2) > end) return false;
                for (; i < stop; i++, p += 2)
                {
                    n += R.U16(d, p);
                    points.Add(n);
                }
            }
            else
            {
                if (p + run > end) return false;
                for (; i < stop; i++)
                {
                    n += d[p++];
                    points.Add(n);
                }
            }
        }
        return true;
    }

    /// <summary><c>TupleVariationHeader::calculate_scalar</c> with embedded or shared peaks (2.14 coordinates).</summary>
    public static float CalculateScalar(ReadOnlySpan<byte> d, int h, ReadOnlySpan<int> coords, int coordCount, ReadOnlySpan<byte> sharedTuples)
    {
        int ti = R.U16(d, h + 2);
        int index = ti & TupleIndexMask;
        bool hasInterm = (ti & IntermediateRegion) != 0;
        ReadOnlySpan<byte> peak;
        int all = h + 4;
        if ((ti & EmbeddedPeakTuple) != 0)
        {
            peak = d.Slice(all, coordCount * 2);
        }
        else
        {
            if ((index + 1) * coordCount * 2 > sharedTuples.Length) return 0f;
            peak = sharedTuples.Slice(index * coordCount * 2, coordCount * 2);
        }
        int startT = all + ((ti & EmbeddedPeakTuple) != 0 ? coordCount * 2 : 0);
        int endT = startT + (coordCount * 2);
        float scalar = 1f;
        for (int i = 0; i < coordCount; i++)
        {
            int pk = R.I16(peak, i * 2);
            if (pk == 0) continue;
            int v = i < coords.Length ? coords[i] : 0;
            if (v == 0) return 0f;
            if (v == pk) continue;
            if (hasInterm)
            {
                int start = R.I16(d, startT + (i * 2));
                int end = R.I16(d, endT + (i * 2));
                if (start > pk || pk > end || (start < 0 && end > 0 && pk != 0)) continue;
                if (v < start || v > end) return 0f;
                if (v < pk)
                {
                    if (pk != start) scalar *= (float)(v - start) / (pk - start);
                }
                else if (pk != end)
                {
                    scalar *= (float)(end - v) / (end - pk);
                }
            }
            else if (v < Math.Min(0, pk) || v > Math.Max(0, pk))
            {
                return 0f;
            }
            else
            {
                scalar *= (float)v / pk;
            }
        }
        return scalar;
    }

    /// <summary><c>tuple_iterator_t</c> over one TupleVariationData.</summary>
    public ref struct Iterator
    {
        private readonly ReadOnlySpan<byte> _d;
        private readonly int _end;
        private readonly int _axisCount;
        private int _tuplesLeft;
        private int _dataOffset;
        private int _currentSize;
        private readonly int _dataBase;

        /// <summary>The current TupleVariationHeader.</summary>
        public int Current;

        /// <param name="d">The table.</param>
        /// <param name="varData">The TupleVariationData.</param>
        /// <param name="end">The end of the bytes the data may use.</param>
        /// <param name="tableBase">What the data offset is relative to.</param>
        public Iterator(ReadOnlySpan<byte> d, int varData, int end, int axisCount, int tableBase)
        {
            _d = d;
            _end = end;
            _axisCount = axisCount;
            _tuplesLeft = varData + 4 <= end ? R.U16(d, varData) & CountMask : 0;
            Current = varData + 4;
            _dataBase = tableBase + (varData + 4 <= end ? R.U16(d, varData + 2) : 0);
            _dataOffset = 0;
            _currentSize = 0;
            HasSharedPoints = varData + 4 <= end && (R.U16(d, varData) & SharedPointNumbers) != 0;
        }

        public readonly bool HasSharedPoints;

        public bool GetSharedIndices(List<int> sharedIndices)
        {
            sharedIndices.Clear();
            if (!HasSharedPoints) return true;
            int p = _dataBase;
            if (!DecompilePoints(_d, ref p, _end, sharedIndices)) return false;
            _dataOffset = p - _dataBase;
            return true;
        }

        public bool IsValid()
        {
            if (_tuplesLeft <= 0) return false;
            if (Current + 4 > _end) return false;
            _currentSize = HeaderSize(_d, Current, _axisCount);
            return Current + _currentSize <= _end;
        }

        public bool MoveToNext()
        {
            _dataOffset += R.U16(_d, Current);
            Current += _currentSize;
            _tuplesLeft--;
            return IsValid();
        }

        public readonly int SerializedData => _dataBase + _dataOffset;

        public readonly int DataSize => R.U16(_d, Current);
    }
}

/// <summary>cvar: the cvt with the instance's deltas applied (<c>cvar::add_cvt_and_apply_deltas</c>).</summary>
internal static class CvarInstancer
{
    /// <summary><c>cvar::subset</c>: partial instancing of the cvt variations.</summary>
    public static bool Subset(SubsetContext c)
    {
        SubsetPlan plan = c.Plan;
        byte[] t = c.SourceArray;
        if (t.Length < 8 || R.U16(t, 0) != 1)
        {
            c.Serializer.Err(SerializeError.Other);
            return false;
        }
        if (plan.AllAxesPinned) return false;
        int axisCount = plan.AxesOldIndexTagMap.Count;
        int pointCount = plan.Source.Table(OtTags.T("cvt ")).Length / 2;
        long budget = Math.Max((long)t.Length * 64, 1L << 20);

        // decompile_tuple_variations
        List<int> sharedIndices = [];
        TupleVariationReader.Iterator it = new(t, 4, t.Length, axisCount, 0);
        if (!it.GetSharedIndices(sharedIndices) || !it.IsValid()) return false;
        TupleVariations vars = new();
        if (!vars.CreateFromTupleVarData(t, ref it, axisCount, pointCount, false, plan.AxesOldIndexTagMap, sharedIndices, default, false, ref budget))
            return false;
        if (!vars.Instantiate(plan.AxesLocation, plan.AxesTripleDistances)) return false;
        if (!vars.CompileBytes(plan.AxesIndexMap, plan.AxesOldIndexTagMap, false)) return false;

        // serialize
        if (vars.IsEmpty) return false;
        Serializer s = c.Serializer;
        if (s.Embed(t.AsSpan(0, 4)) < 0) return false;
        return vars.Serialize(s, false);
    }

    public static bool AddCvtAndApplyDeltas(SubsetPlan plan)
    {
        ReadOnlySpan<byte> cvt = plan.Source.Table(OtTags.T("cvt "));
        byte[] cvtPrime = cvt.ToArray();
        int numCvt = cvtPrime.Length / 2;
        float[] deltas = new float[numCvt];
        ReadOnlySpan<byte> cvar = plan.Source.Table(OtTags.T("cvar"));
        if (cvar.Length >= 8 && R.U16(cvar, 0) == 1 && !CalculateCvtDeltas(cvar, plan.NormalizedCoords, deltas)) return false;
        for (int i = 0; i < numCvt; i++)
        {
            double v = R.I16(cvtPrime, i * 2) + (double)HbMath.RoundF(deltas[i]);
            short s = v >= short.MaxValue ? short.MaxValue : v <= short.MinValue ? short.MinValue : (short)v;
            System.Buffers.Binary.BinaryPrimitives.WriteInt16BigEndian(cvtPrime.AsSpan(i * 2), s);
        }
        return plan.AddTable(OtTags.T("cvt "), cvtPrime);
    }

    /// <summary><c>cvar::calculate_cvt_deltas</c>.</summary>
    private static bool CalculateCvtDeltas(ReadOnlySpan<byte> cvar, int[] coords, float[] cvtDeltas)
    {
        if (coords.Length == 0) return true;
        int axisCount = coords.Length;
        List<int> sharedIndices = [], privateIndices = [];
        TupleVariationReader.Iterator it = new(cvar, 4, cvar.Length, axisCount, 0);
        if (!it.GetSharedIndices(sharedIndices) || !it.IsValid()) return true; // not applied at all
        int[] unpacked = [];
        do
        {
            float scalar = TupleVariationReader.CalculateScalar(cvar, it.Current, coords, axisCount, default);
            if (scalar == 0f) continue;
            int p = it.SerializedData;
            int length = it.DataSize;
            if (p + length > cvar.Length) return false;
            int end = p + length;
            bool hasPrivatePoints = (R.U16(cvar, it.Current + 2) & TupleVariationReader.PrivatePointNumbers) != 0;
            if (hasPrivatePoints && !TupleVariationReader.DecompilePoints(cvar, ref p, end, privateIndices)) return false;
            List<int> indices = hasPrivatePoints ? privateIndices : sharedIndices;
            bool applyToAll = indices.Count == 0;
            int numDeltas = applyToAll ? cvtDeltas.Length : indices.Count;
            if (unpacked.Length < numDeltas) unpacked = new int[numDeltas];
            if (!TupleValues.Decompile(cvar, ref p, end, unpacked.AsSpan(0, numDeltas))) return false;
            for (int i = 0; i < numDeltas; i++)
            {
                int idx = applyToAll ? i : indices[i];
                if ((uint)idx >= (uint)cvtDeltas.Length) continue;
                if (scalar != 1f) cvtDeltas[idx] += unpacked[i] * scalar;
                else cvtDeltas[idx] += unpacked[i];
            }
        } while (it.MoveToNext());
        return true;
    }
}
