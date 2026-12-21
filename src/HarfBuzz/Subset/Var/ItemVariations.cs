// Port of item_variations_t (hb-ot-var-common.hh) and delta_row_encoding_t, the instancing
// VarRegionList / VarData / ItemVariationStore serializers (hb-ot-layout-common.hh): an
// ItemVariationStore is decompiled into column (region) tuples, instanced like tuple variations,
// and rebuilt into a (by default optimized) store with a map from old to new VarIdxes.
using HarfBuzz.OT.Var;
using HarfBuzz.OT;

namespace HarfBuzz.Subset.Var;

/// <summary><c>delta_row_encoding_t</c>.</summary>
internal sealed class DeltaRowEncoding
{
    public byte[] Chars;
    public int Width;
    public int Overhead;
    public List<int[]> Items;

    public DeltaRowEncoding(List<int[]> rows, int numCols)
    {
        Items = rows;
        Chars = new byte[numCols];
        CalculateChars();
    }

    private void CalculateChars()
    {
        bool longWords = false;
        foreach (int[] row in Items)
        {
            for (int i = 0; i < row.Length; i++)
            {
                int v = row[i];
                if (v == 0) continue;
                if (v > 32767 || v < -32768)
                {
                    longWords = true;
                    Chars[i] = Math.Max(Chars[i], (byte)4);
                }
                else if (v > 127 || v < -128)
                {
                    Chars[i] = Math.Max(Chars[i], (byte)2);
                }
                else
                {
                    Chars[i] = Math.Max(Chars[i], (byte)1);
                }
            }
        }
        if (longWords)
        {
            for (int i = 0; i < Chars.Length; i++)
                if (Chars[i] == 1) Chars[i] = 2;
        }
        CharsChanged();
    }

    private void CharsChanged()
    {
        int width = 0, columns = 0;
        foreach (byte v in Chars)
        {
            width += v;
            columns += v != 0 ? 1 : 0;
        }
        Width = width;
        Overhead = CharsOverhead(columns);
    }

    private static int CharsOverhead(int numColumns) => 4 + 6 + (numColumns * 2);

    private int Gain(int additionalBytesPerRow = 1) => Math.Max(0, Overhead - (Items.Count * additionalBytesPerRow));

    public int GainFromMerging(DeltaRowEncoding other)
    {
        int additional = other.Width - Width;
        if (additional > 0)
        {
            if (Gain(additional) == 0) return 0;
        }
        else if (other.Gain(-additional) == 0)
        {
            return 0;
        }
        int combinedWidth = 0, combinedColumns = 0;
        for (int i = 0; i < Chars.Length; i++)
        {
            int v = Math.Max(Chars[i], other.Chars[i]);
            combinedWidth += v;
            combinedColumns += v != 0 ? 1 : 0;
        }
        int combinedGain = Overhead + other.Overhead;
        combinedGain -= (combinedWidth - Width) * Items.Count;
        combinedGain -= (combinedWidth - other.Width) * other.Items.Count;
        combinedGain -= CharsOverhead(combinedColumns);
        return combinedGain;
    }

    public void Merge(DeltaRowEncoding other)
    {
        Items.AddRange(other.Items);
        for (int i = 0; i < Chars.Length; i++) Chars[i] = Math.Max(Chars[i], other.Chars[i]);
        CharsChanged();
    }

    /// <summary><c>delta_row_encoding_t::cmp</c>.</summary>
    public readonly struct Comparer : HbSort.IComparer<DeltaRowEncoding>
    {
        public int Compare(in DeltaRowEncoding a, in DeltaRowEncoding b)
        {
            if (a.Width != b.Width) return a.Width - b.Width;
            // b->chars.cmp (a->chars): equal lengths, so memcmp (a, b).
            for (int i = 0; i < a.Chars.Length && i < b.Chars.Length; i++)
                if (a.Chars[i] != b.Chars[i]) return a.Chars[i] - b.Chars[i];
            return b.Chars.Length - a.Chars.Length == 0 ? 0 : a.Chars.Length - b.Chars.Length;
        }
    }
}

/// <summary><c>item_variations_t</c>.</summary>
internal sealed class ItemVariations
{
    private const int MaxVarstoreRows = 1 << 21; // HB_SUBSET_MAX_VARSTORE_ROWS
    private const long MaxVarstoreDeltas = 1L << 26; // HB_SUBSET_MAX_VARSTORE_DELTAS
    private const int MaxTupleAxes = 1 << 20; // HB_VARSTORE_MAX_TUPLE_AXES
    private int _numTupleAxes;

    private readonly List<TupleVariations> _vars = [];
    private readonly List<int> _varDataNumRows = [];
    private readonly List<SortedDictionary<uint, AxisRange>> _origRegionList = [];
    public readonly List<SortedDictionary<uint, AxisRange>> RegionList = [];
    private readonly Dictionary<string, int> _regionMap = [];
    public readonly List<DeltaRowEncoding> Encodings = [];
    public readonly Dictionary<uint, uint> VaridxMap = [];
    public bool HasLong;

    internal static string RegionKey(SortedDictionary<uint, AxisRange> r) => new TupleDelta { AxisTuples = r }.AxisKey();

    /// <summary><c>instantiate</c>; <paramref name="layoutConditions"/> also instances the GDEF ConditionValues.</summary>
    public bool Instantiate(byte[] t, int ivs, SubsetPlan plan, bool optimize = true, bool useNoVariationIdx = true, IncBimap[]? innerMaps = null,
        bool layoutConditions = false)
    {
        if (!CreateFromItemVarStore(t, ivs, plan.AxesOldIndexTagMap, innerMaps)) return false;
        // avar2 partial instancing: cull unreachable regions.
        if (plan.HasAvar2 && plan.Avar2ReachableRanges.Count != 0)
            foreach (TupleVariations vt in _vars) vt.CullUnreachable(plan.Avar2ReachableRanges);
        if (!InstantiateTupleVars(plan.AxesLocation, plan.AxesTripleDistances, !layoutConditions)) return false;
        if (layoutConditions && (!InstantiateConditionValues(plan, t, ivs) || !BuildRegionList())) return false;
        return AsItemVarStore(optimize, useNoVariationIdx);
    }

    /// <summary>
    /// <c>instantiate_condition_values</c>: each layout ConditionValue's instanced (varIdx, default), in a private
    /// row scaled to keep its sign exact when the shared row's integer rounding would lose it.
    /// </summary>
    private bool InstantiateConditionValues(SubsetPlan plan, byte[] t, int ivs)
    {
        Dictionary<long, (uint VarIdx, int Default)> conditionMap = plan.LayoutConditionIdxValueMap;
        conditionMap.Clear();
        if (plan.LayoutConditionValues.Count == 0) return true;
        List<(long Key, uint Idx, int Value)> conditions = [];
        foreach ((long key, (uint idx, int value)) in plan.LayoutConditionValues) conditions.Add((key, idx, value));
        // Row order must not depend on where the source conditions are.
        conditions.Sort(static (a, b) => a.Idx != b.Idx ? a.Idx.CompareTo(b.Idx) : a.Value.CompareTo(b.Value));
        Dictionary<uint, uint> outerMap = [];
        uint newOuter = 0;
        for (int i = 0; i < plan.GdefVarstoreInnerMaps.Length; i++)
            if (plan.GdefVarstoreInnerMaps[i].Population != 0) outerMap[(uint)i] = newOuter++;
        foreach ((long key, uint oldIdx, int defaultValue) in conditions)
        {
            double value = defaultValue + HarfBuzz.OT.Var.ItemVariationStore.GetDeltaDouble(t, ivs, oldIdx, plan.NormalizedCoords);
            uint oldOuter = oldIdx >> 16;
            if (!outerMap.TryGetValue(oldOuter, out uint outer)) continue;
            uint inner = plan.GdefVarstoreInnerMaps[oldOuter][oldIdx & 0xFFFF];
            uint idx = (outer << 16) | inner;
            if (outer >= _vars.Count || inner >= _varDataNumRows[(int)outer]) continue;

            List<TupleDelta> tuples = _vars[(int)outer].TupleVars;
            double maximum = Math.Abs(value);
            bool variable = false;
            foreach (TupleDelta tuple in tuples)
            {
                if (inner >= tuple.DeltasX.Length) return false;
                float delta = tuple.DeltasX[inner];
                variable |= delta != 0f;
                maximum = Math.Max(maximum, Math.Abs((double)delta));
            }
            if (!variable)
            {
                conditionMap[key] = (Layout.LayoutSubset.NoVariationsIndex, value > 0 ? 1 : 0);
                continue;
            }
            double scale = 1.0;
            while (maximum * scale > int.MaxValue) scale *= 0.5;
            // Positive rescaling preserves the Boolean boundary: prefer exact integers, else use 32-bit precision.
            while (maximum * scale * 2 <= int.MaxValue)
            {
                bool integral = value * scale == Math.Round(value * scale);
                foreach (TupleDelta tuple in tuples)
                    integral &= tuple.DeltasX[inner] * scale == Math.Round(tuple.DeltasX[inner] * scale);
                if (integral) break;
                scale *= 2;
            }
            int defaultScaled = (int)Math.Round(value * scale, MidpointRounding.AwayFromZero);
            if (scale != 1.0 || defaultScaled < -32768 || defaultScaled > 32767)
            {
                // A condition may share its row with a positioning value: give it a private copy before rounding.
                TupleVariations privateRow = new();
                foreach (TupleDelta tuple in tuples)
                {
                    if (tuple.DeltasX[inner] == 0f) continue;
                    privateRow.TupleVars.Add(new TupleDelta
                    {
                        AxisTuples = new SortedDictionary<uint, AxisRange>(tuple.AxisTuples),
                        Indices = [true],
                        DeltasX = [(float)Math.Round(tuple.DeltasX[inner] * scale, MidpointRounding.AwayFromZero)],
                    });
                }
                if (_vars.Count >= 0xFFFF) return false;
                idx = (uint)_vars.Count << 16;
                _vars.Add(privateRow);
                _varDataNumRows.Add(1);
                if (defaultScaled < -32768 || defaultScaled > 32767)
                {
                    // Keep the Boolean result in the int16 default; a neutral region carries the excess, in exact parts.
                    int bias = defaultScaled - Math.Clamp(defaultScaled, -32768, 32767);
                    defaultScaled -= bias;
                    int high = bias / 65536 * 65536;
                    foreach (int part in (ReadOnlySpan<int>)[high, bias - high])
                        if (part != 0) AddTuple((int)(idx >> 16), [], 0, part, 1);
                }
            }
            conditionMap[key] = (idx, defaultScaled);
        }
        return true;
    }

    /// <summary><c>create_from_item_varstore</c>.</summary>
    public bool CreateFromItemVarStore(byte[] t, int ivs, Dictionary<uint, uint> axesOldIndexTagMap, IncBimap[]? innerMaps)
    {
        if (innerMaps is { Length: 0 }) innerMaps = null; // an empty hb_array_t
        if (!GetVarRegions(t, ivs, axesOldIndexTagMap, _origRegionList)) return false;

        int numVarData = VarStoreReader.DataSetCount(t, ivs);
        if (innerMaps is not null && innerMaps.Length != numVarData) return false;
        for (int i = 0; i < numVarData; i++)
        {
            if (innerMaps is not null && innerMaps[i].Population == 0) continue;
            TupleVariations vt = new();
            if (!CreateFromItemVarData(t, VarStoreReader.DataSet(t, ivs, i), vt, out int itemCount, innerMaps?[i])) return false;
            _varDataNumRows.Add(itemCount);
            _vars.Add(vt);
        }
        return true;
    }

    /// <summary><c>VarRegionList::get_var_regions</c>: each region's non-zero-peak axes, by tag.</summary>
    internal static bool GetVarRegions(byte[] t, int ivs, Dictionary<uint, uint> axesOldIndexTagMap, List<SortedDictionary<uint, AxisRange>> output)
    {
        int regions = VarStoreReader.Regions(t, ivs);
        int axisCount = VarStoreReader.RegionAxisCount(t, regions);
        int regionCount = VarStoreReader.RegionCount(t, regions) & 0x7FFF;
        for (int r = 0; r < regionCount; r++)
        {
            SortedDictionary<uint, AxisRange> axisTuples = [];
            int rec = regions + 4 + (r * axisCount * 6);
            for (int i = 0; i < axisCount; i++)
            {
                if (!axesOldIndexTagMap.TryGetValue((uint)i, out uint tag)) return false;
                float minVal = R.I16(t, rec + (i * 6)) / 16384f;
                float defVal = R.I16(t, rec + (i * 6) + 2) / 16384f;
                float maxVal = R.I16(t, rec + (i * 6) + 4) / 16384f;
                if (defVal != 0f) axisTuples[tag] = new AxisRange(minVal, defVal, maxVal);
            }
            output.Add(axisTuples);
        }
        return true;
    }

    /// <summary><c>tuple_variations_t::create_from_item_var_data</c>.</summary>
    private bool CreateFromItemVarData(byte[] t, int vd, TupleVariations vt, out int itemCount, IncBimap? innerMap)
    {
        itemCount = 0;
        if (vd == 0) return true;
        int numRegions = VarStoreReader.RegionIndexCount(t, vd);
        itemCount = innerMap is not null ? innerMap.Population : VarStoreReader.ItemCount(t, vd);
        if (itemCount == 0) return true;
        int rowSize = VarStoreReader.RowSize(t, vd);
        int deltaBytes = VarStoreReader.DeltaBytes(t, vd);
        Dictionary<int, int> regionTupleMap = [];
        for (int r = 0; r < numRegions; r++)
        {
            int regionIndex = (int)VarStoreReader.RegionIndex(t, vd, r);
            if (regionIndex >= _origRegionList.Count) return false;
            if (regionTupleMap.TryGetValue(regionIndex, out int tupleIndex))
            {
                TupleDelta tuple0 = vt.TupleVars[tupleIndex];
                for (int i = 0; i < itemCount; i++)
                    tuple0.DeltasX[i] += VarStoreReader.GetItemDeltaFast(t, vd, innerMap is not null ? innerMap.Backward((uint)i) : (uint)i, r, deltaBytes, rowSize);
                continue;
            }
            _numTupleAxes += _origRegionList[regionIndex].Count;
            if (_numTupleAxes > MaxTupleAxes) return false;
            TupleDelta tuple = new()
            {
                DeltasX = new float[itemCount],
                Indices = new bool[itemCount],
                AxisTuples = new SortedDictionary<uint, AxisRange>(_origRegionList[regionIndex]),
            };
            for (int i = 0; i < itemCount; i++)
            {
                tuple.Indices[i] = true;
                tuple.DeltasX[i] = VarStoreReader.GetItemDeltaFast(t, vd, innerMap is not null ? innerMap.Backward((uint)i) : (uint)i, r, deltaBytes, rowSize);
            }
            regionTupleMap[regionIndex] = vt.TupleVars.Count;
            vt.TupleVars.Add(tuple);
        }
        return true;
    }

    /// <summary><c>instantiate_tuple_vars</c>.</summary>
    public bool InstantiateTupleVars(Dictionary<uint, AxisRange> location, Dictionary<uint, (double Negative, double Positive)> distances, bool buildRegions = true)
    {
        foreach (TupleVariations vt in _vars)
            if (!vt.Instantiate(location, distances)) return false;
        return !buildRegions || BuildRegionList();
    }

    private static int ClampToInt(float d)
    {
        double r = HbMath.RoundF((double)d);
        return r >= int.MaxValue ? int.MaxValue : r <= int.MinValue ? int.MinValue : (int)r;
    }

    /// <summary><c>add_vardata</c>: a new VarData subtable; its outer index.</summary>
    public int AddVardata(int itemCount)
    {
        _vars.Add(new TupleVariations());
        _varDataNumRows.Add(itemCount);
        return _vars.Count - 1;
    }

    /// <summary><c>get_item_count</c>.</summary>
    public int GetItemCount(int outer) => outer < _varDataNumRows.Count ? _varDataNumRows[outer] : 0;

    /// <summary><c>duplicate_row</c>: appends a copy of row <paramref name="inner"/>; the new inner index, or -1.</summary>
    public int DuplicateRow(int outer, int inner)
    {
        if (outer >= _vars.Count || inner >= _varDataNumRows[outer] || _varDataNumRows[outer] >= 0xFFFF) return -1;
        foreach (TupleDelta tuple in _vars[outer].TupleVars)
        {
            if (inner >= tuple.DeltasX.Length || inner >= tuple.Indices.Length) return -1;
            tuple.Indices = [.. tuple.Indices, tuple.Indices[inner]];
            tuple.DeltasX = [.. tuple.DeltasX, tuple.DeltasX[inner]];
            if (tuple.DeltasY is { } dy && inner < dy.Length) tuple.DeltasY = [.. dy, dy[inner]];
        }
        return _varDataNumRows[outer]++;
    }

    /// <summary><c>add_tuple</c>: a tuple with one non-zero delta at <paramref name="inner"/> (an empty region is a bias).</summary>
    public void AddTuple(int outer, SortedDictionary<uint, AxisRange> axisTuples, int inner, int delta, int itemCount)
    {
        if (outer >= _vars.Count) return;
        TupleDelta tuple = new() { AxisTuples = axisTuples, Indices = new bool[itemCount], DeltasX = new float[itemCount] };
        Array.Fill(tuple.Indices, true);
        tuple.DeltasX[inner] = delta;
        _vars[outer].TupleVars.Add(tuple);
    }

    /// <summary><c>build_region_list</c>.</summary>
    public bool BuildRegionList()
    {
        HashSet<string> allRegions = [], usedRegions = [];
        List<(string Key, SortedDictionary<uint, AxisRange> Region)> allUnique = [];
        foreach (TupleVariations sub in _vars)
        {
            foreach (TupleDelta tuple in sub.TupleVars)
            {
                string key = tuple.AxisKey();
                if (!usedRegions.Contains(key))
                {
                    bool allZeros = true;
                    foreach (float d in tuple.DeltasX)
                    {
                        if (ClampToInt(d) != 0)
                        {
                            allZeros = false;
                            break;
                        }
                    }
                    if (!allZeros) usedRegions.Add(key);
                }
                if (!allRegions.Add(key)) continue;
                allUnique.Add((key, tuple.AxisTuples));
            }
        }
        if (allRegions.Count == 0 || allUnique.Count == 0) return true;
        int idx = 0;
        foreach (SortedDictionary<uint, AxisRange> r in _origRegionList)
        {
            string key = RegionKey(r);
            if (!allRegions.Contains(key) || !usedRegions.Contains(key)) continue;
            RegionList.Add(r);
            _regionMap[key] = idx;
            allRegions.Remove(key);
            idx++;
        }
        foreach ((string key, SortedDictionary<uint, AxisRange> r) in allUnique)
        {
            if (!allRegions.Contains(key) || !usedRegions.Contains(key)) continue;
            RegionList.Add(r);
            _regionMap[key] = idx;
            allRegions.Remove(key);
            idx++;
        }
        return true;
    }

    private static int CmpRow(int[] a, int[] b)
    {
        int n = Math.Min(a.Length, b.Length);
        for (int i = 0; i < n; i++)
            if (a[i] != b[i]) return a[i] < b[i] ? -1 : 1;
        return a.Length < b.Length ? -1 : a.Length > b.Length ? 1 : 0;
    }

    private readonly struct RowSortComparer : HbSort.IComparer<(int[] Row, uint Index)>
    {
        public int Compare(in (int[] Row, uint Index) a, in (int[] Row, uint Index) b)
        {
            int c = CmpRow(a.Row, b.Row);
            if (c != 0) return c;
            return a.Index < b.Index ? -1 : a.Index > b.Index ? 1 : 0;
        }
    }

    private readonly struct RowComparer : HbSort.IComparer<int[]>
    {
        public int Compare(in int[] a, in int[] b) => CmpRow(a, b);
    }

    /// <summary><c>as_item_varstore</c>.</summary>
    public bool AsItemVarStore(bool optimize = true, bool useNoVariationIdx = true)
    {
        if (RegionList.Count == 0) return true;
        int numCols = RegionList.Count;
        long totalRows = 0;
        foreach (int n in _varDataNumRows) totalRows += n;
        if (totalRows > MaxVarstoreRows || totalRows * numCols > MaxVarstoreDeltas) return false;
        int[][] deltaRows = new int[totalRows][];
        for (int i = 0; i < totalRows; i++) deltaRows[i] = new int[numCols];

        Dictionary<uint, int[]> frontMapping = [];
        int startRow = 0;
        List<int[]> allRows = [];
        List<int> allRowsMajor = [];
        for (int major = 0; major < _vars.Count; major++)
        {
            TupleVariations tuples = _vars[major];
            int numRows = _varDataNumRows[major];
            if (numRows == 0) continue;
            foreach (TupleDelta tuple in tuples.TupleVars)
            {
                if (tuple.DeltasX.Length != numRows) return false;
                if (!_regionMap.TryGetValue(tuple.AxisKey(), out int colIdx)) continue;
                for (int i = 0; i < numRows; i++)
                {
                    int rounded = ClampToInt(tuple.DeltasX[i]);
                    long sum = (long)deltaRows[startRow + i][colIdx] + rounded;
                    if (sum < int.MinValue || sum > int.MaxValue) return false;
                    int delta = (int)sum;
                    deltaRows[startRow + i][colIdx] = delta;
                    HasLong |= delta < -32768 || delta > 32767;
                }
            }
            for (int minor = 0; minor < numRows; minor++)
            {
                int[] row = deltaRows[startRow + minor];
                if (useNoVariationIdx && !row.AsSpan().ContainsAnyExcept(0)) continue;
                frontMapping[(uint)((major << 16) + minor)] = row;
                allRows.Add(row);
                allRowsMajor.Add(major);
            }
            startRow += numRows;
        }

        bool[] dropped = new bool[allRows.Count];
        if (optimize)
        {
            (int[] Row, uint Index)[] order = new (int[], uint)[allRows.Count];
            for (int i = 0; i < order.Length; i++) order[i] = (allRows[i], (uint)i);
            HbSort.Sort(order.AsSpan(), new RowSortComparer());
            for (int k = 1; k < order.Length; k++)
                if (CmpRow(order[k - 1].Row, order[k].Row) == 0) dropped[order[k].Index] = true;
        }

        List<DeltaRowEncoding> encodingObjs = [];
        int ridx = 0;
        for (int major = 0; major < _vars.Count; major++)
        {
            List<int[]> majorRows = [];
            while (ridx < allRows.Count && allRowsMajor[ridx] == major)
            {
                if (!optimize || !dropped[ridx]) majorRows.Add(allRows[ridx]);
                ridx++;
            }
            if (majorRows.Count != 0) encodingObjs.Add(new DeltaRowEncoding(majorRows, numCols));
        }

        if (!optimize)
        {
            Encodings.AddRange(encodingObjs);
            return true;
        }

        DeltaRowEncoding[] objs = [.. encodingObjs];
        HbSort.Sort(objs.AsSpan(), new DeltaRowEncoding.Comparer());
        encodingObjs = [.. objs];

        // Repeatedly combine the two encodings with the best gain.
        PriorityQueue<(int I, int J), ulong> queue = new();
        int numTodos = encodingObjs.Count;
        for (int i = 0; i < numTodos; i++)
        {
            for (int j = i + 1; j < numTodos; j++)
            {
                int gain = encodingObjs[i].GainFromMerging(encodingObjs[j]);
                if (gain > 0) queue.Enqueue((i, j), Encode(gain, i, j));
            }
        }
        HashSet<int> removed = [];
        while (queue.Count > 0)
        {
            (int i, int j) = queue.Dequeue();
            if (removed.Contains(i) || removed.Contains(j)) continue;
            DeltaRowEncoding encoding = encodingObjs[i];
            DeltaRowEncoding other = encodingObjs[j];
            removed.Add(i);
            removed.Add(j);
            encoding.Merge(other);
            for (int idx = 0; idx < encodingObjs.Count; idx++)
            {
                if (removed.Contains(idx)) continue;
                DeltaRowEncoding obj = encodingObjs[idx];
                if (obj.Width == encoding.Width && obj.Chars.AsSpan().SequenceEqual(encoding.Chars))
                {
                    encoding.Items.AddRange(obj.Items);
                    removed.Add(idx);
                    continue;
                }
                int combinedGain = encoding.GainFromMerging(obj);
                if (combinedGain > 0) queue.Enqueue((idx, encodingObjs.Count), Encode(combinedGain, idx, encodingObjs.Count));
            }
            encodingObjs.Add(encoding);
        }
        int numFinal = encodingObjs.Count - removed.Count;
        if (numFinal <= 0) return false;
        for (int i = 0; i < encodingObjs.Count; i++)
            if (!removed.Contains(i)) Encodings.Add(encodingObjs[i]);
        return CompileVaridxMap(frontMapping);
    }

    private static ulong Encode(int gain, int i, int j) => ((ulong)(uint)(0xFFFFFF - gain) << 40) | ((ulong)(uint)i << 20) | (uint)j;

    /// <summary><c>compile_varidx_map</c>.</summary>
    private bool CompileVaridxMap(Dictionary<uint, int[]> frontMapping)
    {
        List<(int[] Row, uint Index)> backMapping = [];
        List<DeltaRowEncoding> split = [];
        foreach (DeltaRowEncoding encoding in Encodings)
        {
            if (encoding.Items.Count == 0) return false;
            int numRows = encoding.Items.Count;
            int numCols = encoding.Chars.Length;
            int[][] items = [.. encoding.Items];
            HbSort.Sort(items.AsSpan(), new RowComparer());
            for (int start = 0; start < numRows; start += 0xFFFF)
            {
                int chunkLen = Math.Min(numRows - start, 0xFFFF);
                List<int[]> rows = new(chunkLen);
                int major = split.Count;
                for (int minor = 0; minor < chunkLen; minor++)
                {
                    int[] row = items[start + minor];
                    rows.Add(row);
                    backMapping.Add((row, (uint)((major << 16) + minor)));
                }
                split.Add(new DeltaRowEncoding(rows, numCols));
            }
        }
        Encodings.Clear();
        Encodings.AddRange(split);
        (int[] Row, uint Index)[] back = [.. backMapping];
        HbSort.Sort(back.AsSpan(), new RowSortComparer());
        foreach ((uint oldVaridx, int[] row) in frontMapping)
        {
            // hb_bsearch over the content-sorted back mapping.
            int lo = 0, hi = back.Length - 1;
            uint result = 0xFFFFFFFF; // HB_OT_LAYOUT_NO_VARIATIONS_INDEX
            while (lo <= hi)
            {
                int mid = (lo + hi) >> 1;
                int c = CmpRow(row, back[mid].Row);
                if (c < 0) hi = mid - 1;
                else if (c > 0) lo = mid + 1;
                else
                {
                    result = back[mid].Index;
                    break;
                }
            }
            VaridxMap[oldVaridx] = result;
        }
        return true;
    }

    /// <summary>
    /// <c>ItemVariationStore::serialize (has_long, axis_tags, region_list, vardata_encodings)</c>; false (with
    /// nothing written but the header) when there is no variation data.
    /// </summary>
    public bool Serialize(Serializer c, List<uint> axisTags)
    {
        int o = c.AllocateSize(8);
        if (o < 0) return false;
        c.PutU16(o, 1);
        // regions.serialize_serialize
        c.Push();
        if (!SerializeRegionList(c, axisTags))
        {
            c.PopDiscard();
            return false;
        }
        c.AddLink(o + 2, 4, c.PopPack());
        int numVarData = Encodings.Count;
        if (numVarData == 0) return false;
        if (!c.CheckAssignU16(o + 6, numVarData, SerializeError.IntOverflow)) return false;
        int offsets = c.AllocateSize(numVarData * 4);
        if (offsets < 0) return false;
        for (int i = 0; i < numVarData; i++)
        {
            c.Push();
            if (!SerializeVarData(c, Encodings[i].Items))
            {
                c.PopDiscard();
                return false;
            }
            c.AddLink(offsets + (i * 4), 4, c.PopPack());
        }
        return true;
    }

    private bool SerializeRegionList(Serializer c, List<uint> axisTags) => SerializeRegionList(c, axisTags, RegionList);

    /// <summary><c>VarRegionList::serialize (axis_tags, regions)</c>.</summary>
    internal static bool SerializeRegionList(Serializer c, List<uint> axisTags, List<SortedDictionary<uint, AxisRange>> regionList)
    {
        int axisCount = axisTags.Count, regionCount = regionList.Count;
        if (axisCount == 0 || regionCount == 0) return false;
        if (regionCount > 0x7FFF)
        {
            c.Err(SerializeError.IntOverflow);
            return false;
        }
        int o = c.AllocateSize(4);
        if (o < 0) return false;
        c.PutU16(o, (uint)axisCount);
        c.PutU16(o + 2, (uint)regionCount);
        foreach (SortedDictionary<uint, AxisRange> region in regionList)
        {
            foreach (uint tag in axisTags)
            {
                int p = c.AllocateSize(6);
                if (p < 0) return false;
                if (region.TryGetValue(tag, out AxisRange coords))
                {
                    c.PutI16(p, F2Dot14(coords.Minimum));
                    c.PutI16(p + 2, F2Dot14(coords.Middle));
                    c.PutI16(p + 4, F2Dot14(coords.Maximum));
                }
            }
        }
        return true;
    }

    private static int F2Dot14(float v) => (short)(int)HbMath.RoundF(v * 16384f);

    /// <summary><c>VarData::serialize (has_long, rows)</c>.</summary>
    private bool SerializeVarData(Serializer c, List<int[]> rows)
    {
        int rowCount = rows.Count;
        if (rowCount == 0) return false;
        int o = c.AllocateSize(6);
        if (o < 0) return false;
        if (!c.CheckAssignU16(o, rowCount, SerializeError.IntOverflow)) return false;
        bool hasLong = HasLong;
        int minThreshold = hasLong ? -32768 : -128, maxThreshold = hasLong ? 32767 : 127;
        int numRegions = rows[0].Length;
        byte[] deltaSz = new byte[numRegions]; // 0 zero, 1 non-word, 2 word
        int wordCount = 0;
        for (int r = 0; r < numRegions; r++)
        {
            for (int i = 0; i < rowCount; i++)
            {
                int delta = rows[i][r];
                if (delta < minThreshold || delta > maxThreshold)
                {
                    deltaSz[r] = 2;
                    wordCount++;
                    break;
                }
                if (delta != 0) deltaSz[r] = 1;
            }
        }
        int wordIndex = 0, nonWordIndex = wordCount;
        Dictionary<int, int> riMap = [];
        for (int r = 0; r < numRegions; r++)
        {
            if (deltaSz[r] == 0) continue;
            int newR = deltaSz[r] == 2 ? wordIndex++ : nonWordIndex++;
            riMap[newR] = r;
        }
        c.PutU16(o + 2, (uint)(wordCount | (hasLong ? 0x8000 : 0)));
        int riCount = riMap.Count;
        c.PutU16(o + 4, (uint)riCount);
        int ri = c.AllocateSize(riCount * 2);
        if (ri < 0) return false;
        for (int r = 0; r < riCount; r++)
        {
            if (!riMap.TryGetValue(r, out int idx)) return false;
            c.PutU16(ri + (r * 2), (uint)idx);
        }
        int rowSize = (wordCount + riCount) * (hasLong ? 2 : 1);
        int data = c.AllocateSize((long)rowSize * rowCount);
        if (data < 0) return false;
        for (int i = 0; i < rowCount; i++)
        {
            int p = data + (i * rowSize);
            for (int r = 0; r < riCount; r++)
            {
                int delta = rows[i][riMap[r]];
                if (hasLong)
                {
                    if (r < wordCount) c.PutI32(p + (4 * r), delta);
                    else c.PutI16(p + (4 * wordCount) + (2 * (r - wordCount)), delta);
                }
                else if (r < wordCount)
                {
                    c.PutI16(p + (2 * r), delta);
                }
                else
                {
                    c.PutU8(p + (2 * wordCount) + (r - wordCount), (uint)(byte)(sbyte)delta);
                }
            }
        }
        return true;
    }
}
