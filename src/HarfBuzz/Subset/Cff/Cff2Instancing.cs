// Port of cff2_instancing_plan_t (hb-subset-cff2.cc): CFF2 partial instancing. Each VarData is instanced
// once with identity delta rows; the surviving tuples' delta columns map a blend's old per-region deltas onto
// the new regions, and the old region scalars at the new default fold the pinned-away part into the default.
using HarfBuzz.OT.Var;
using HarfBuzz.Subset.Var;

namespace HarfBuzz.Subset.Cff;

internal sealed class Cff2InstancingPlan
{
    private const long BudgetCells = 1L << 26; // HB_BUDGET_SUBSET_CFF2_CELLS

    /// <summary><c>vardata_transform_t</c>.</summary>
    internal sealed class VarDataTransform
    {
        /// <summary>new_deltas[j] = Σ_i Matrix[j][i] * old_deltas[i].</summary>
        public readonly List<float[]> Matrix = [];

        /// <summary>The old store's region scalars at the new default location, one per old region.</summary>
        public float[] Gains = [];

        public readonly List<SortedDictionary<uint, AxisRange>> Regions = [];
        public readonly List<int> RegionIndices = [];
        public uint NewMajor;
        public bool Alive;

        /// <summary><c>transform_delta</c>.</summary>
        public double TransformDelta(int j, ReadOnlySpan<double> deltas)
        {
            float[] col = Matrix[j];
            double d = 0;
            int count = Math.Min(col.Length, deltas.Length);
            for (int c = 0; c < count; c++) d += (double)col[c] * deltas[c];
            return d;
        }
    }

    private VarDataTransform[] _transforms = [];
    private readonly List<SortedDictionary<uint, AxisRange>> _newRegions = [];
    private readonly List<SortedDictionary<uint, AxisRange>> _origRegions = [];
    private readonly HashSet<uint> _usedMajors = [];
    private uint _newMajorCount;

    public bool HasVariations => _newMajorCount != 0;

    public VarDataTransform? GetTransform(uint major) => major < (uint)_transforms.Length ? _transforms[major] : null;

    /// <summary><c>note_use</c>: a retained blend references this VarData.</summary>
    public void NoteUse(uint major)
    {
        if (major < (uint)_transforms.Length) _usedMajors.Add(major);
    }

    /// <summary><c>remap_ivs</c>: dead VarDatas fall back to 0, their blends having become static.</summary>
    public uint RemapIvs(uint oldIvs)
    {
        VarDataTransform? t = GetTransform(oldIvs);
        return t is not null && t.Alive ? t.NewMajor : 0;
    }

    /// <summary><c>fold_deltas</c>.</summary>
    public double FoldDeltas(uint oldIvs, ReadOnlySpan<double> deltas)
    {
        VarDataTransform? t = GetTransform(oldIvs);
        if (t is null || t.Gains.Length != deltas.Length) return 0;
        double v = 0;
        for (int i = 0; i < deltas.Length; i++) v += (double)t.Gains[i] * deltas[i];
        return v;
    }

    /// <summary><c>create</c>.</summary>
    public bool Create(Cff2Accelerator acc, SubsetPlan plan)
    {
        byte[] t = acc.T;
        int ivs = acc.Ivs;
        int majorCount = VarStoreReader.DataSetCount(t, ivs);
        _transforms = new VarDataTransform[majorCount];
        if (!ItemVariations.GetVarRegions(t, ivs, plan.AxesOldIndexTagMap, _origRegions)) return false;
        long budget = BudgetCells;
        for (int m = 0; m < majorCount; m++)
        {
            int vd = VarStoreReader.DataSet(t, ivs, m);
            int k = VarStoreReader.RegionIndexCount(t, vd);
            VarDataTransform tr = _transforms[m] = new VarDataTransform();
            budget -= (long)k * k;
            if (budget < 0) return false;
            tr.Gains = acc.RegionScalars((uint)m, plan.NormalizedCoords);

            TupleVariations tuples = new();
            for (int r = 0; r < k; r++)
            {
                TupleDelta tuple = new() { DeltasX = new float[k], Indices = new bool[k] };
                Array.Fill(tuple.Indices, true);
                tuple.DeltasX[r] = 1f;
                int regionIndex = (int)VarStoreReader.RegionIndex(t, vd, r);
                if (regionIndex >= _origRegions.Count) return false;
                tuple.AxisTuples = new SortedDictionary<uint, AxisRange>(_origRegions[regionIndex]);
                tuples.TupleVars.Add(tuple);
            }
            if (!tuples.Instantiate(plan.AxesLocation, plan.AxesTripleDistances)) return false;
            budget -= (long)tuples.TupleVars.Count * k;
            if (budget < 0) return false;
            foreach (TupleDelta tuple in tuples.TupleVars)
            {
                if (tuple.DeltasX.Length != k) return false;
                tr.Matrix.Add((float[])tuple.DeltasX.Clone());
                tr.Regions.Add(tuple.AxisTuples);
            }
        }
        return true;
    }

    /// <summary><c>finalize</c>: number the surviving VarDatas and build the new global region list.</summary>
    public bool Finalize()
    {
        for (int m = 0; m < _transforms.Length; m++)
        {
            VarDataTransform t = _transforms[m];
            t.Alive = t.Matrix.Count != 0 && _usedMajors.Contains((uint)m);
            if (t.Alive) t.NewMajor = _newMajorCount++;
        }
        Dictionary<string, int> regionIdxMap = [];
        List<SortedDictionary<uint, AxisRange>> regionPtrs = [];
        foreach (VarDataTransform t in _transforms)
        {
            if (!t.Alive) continue;
            foreach (SortedDictionary<uint, AxisRange> region in t.Regions) regionIdxMap.TryAdd(ItemVariations.RegionKey(region), -1);
        }
        foreach (SortedDictionary<uint, AxisRange> r in _origRegions)
        {
            string key = ItemVariations.RegionKey(r);
            if (regionIdxMap.TryGetValue(key, out int idx) && idx == -1)
            {
                regionIdxMap[key] = regionPtrs.Count;
                regionPtrs.Add(r);
            }
        }
        foreach (VarDataTransform t in _transforms)
        {
            if (!t.Alive) continue;
            foreach (SortedDictionary<uint, AxisRange> region in t.Regions)
            {
                string key = ItemVariations.RegionKey(region);
                if (regionIdxMap.TryGetValue(key, out int idx) && idx == -1)
                {
                    regionIdxMap[key] = regionPtrs.Count;
                    regionPtrs.Add(region);
                }
            }
        }
        foreach (VarDataTransform t in _transforms)
        {
            if (!t.Alive) continue;
            foreach (SortedDictionary<uint, AxisRange> region in t.Regions)
            {
                if (!regionIdxMap.TryGetValue(ItemVariations.RegionKey(region), out int idx)) return false;
                t.RegionIndices.Add(idx);
            }
        }
        _newRegions.Clear();
        _newRegions.AddRange(regionPtrs);
        return true;
    }

    /// <summary><c>serialize_var_store</c>: a CFF2ItemVariationStore whose VarDatas carry only region indexes.</summary>
    public bool SerializeVarStore(Serializer c, List<uint> axisTags)
    {
        uint dataCount = _newMajorCount;
        long headerSize = 2 + 4 + 2 + (4L * dataCount);
        long offset = headerSize;
        List<uint> dataOffsets = [];
        foreach (VarDataTransform t in _transforms)
        {
            if (!t.Alive) continue;
            dataOffsets.Add((uint)offset);
            offset += 6 + (2L * t.RegionIndices.Count);
        }
        if (dataOffsets.Count != dataCount) return false;
        uint regionsOffset = (uint)offset;
        long total = offset + 4 + ((long)_newRegions.Count * axisTags.Count * 6);
        if (total > 0xFFFFFFFFL || dataCount > 0xFFFF || axisTags.Count > 0xFFFF || _newRegions.Count > 0x7FFF) return false;

        int size = c.AllocateSize(2);
        if (size < 0) return false;
        c.PutU16(size, (uint)Math.Min(total, 0xFFFF));
        int header = c.AllocateSize(headerSize);
        if (header < 0) return false;
        c.PutU16(header, 1);
        c.PutU32(header + 2, regionsOffset);
        c.PutU16(header + 6, dataCount);
        for (int i = 0; i < dataCount; i++) c.PutU32(header + 8 + (4 * i), dataOffsets[i]);
        foreach (VarDataTransform t in _transforms)
        {
            if (!t.Alive) continue;
            int k = t.RegionIndices.Count;
            if (k > 0xFFFF) return false;
            int v = c.AllocateSize(6 + (2 * k));
            if (v < 0) return false;
            c.PutU16(v + 4, (uint)k);
            for (int j = 0; j < k; j++)
            {
                if (t.RegionIndices[j] > 0xFFFF) return false;
                c.PutU16(v + 6 + (2 * j), (uint)t.RegionIndices[j]);
            }
        }
        return ItemVariations.SerializeRegionList(c, axisTags, _newRegions);
    }
}
