// Port of the subset() parts of hb-ot-layout-common.hh (hb_subset_layout_context_t, Coverage /
// ClassDef serialization, Script/LangSys/Feature/FeatureParams/Lookup lists) and of GSUBGPOS::subset
// in hb-ot-layout-gsubgpos.hh. Offsets into the source table are absolute; 0 is the Null object.
using HarfBuzz.OT;
using HarfBuzz.OT.Layout;

namespace HarfBuzz.Subset.Layout;

/// <summary><c>hb_subset_layout_context_t</c>.</summary>
internal sealed class LayoutContext
{
    public const int MaxScripts = 500, MaxLangSys = 2000, MaxFeatureIndices = 8000, MaxLookupVisitCount = 35000;
    public const uint NotFoundIndex = 0xFFFF;

    public readonly SubsetContext C;
    public readonly uint TableTag;
    public readonly Dictionary<uint, uint> LookupIndexMap;
    public readonly Dictionary<uint, Set> ScriptLangsysMap;
    public readonly Dictionary<uint, uint> FeatureIndexMap;
    public readonly Dictionary<uint, uint> FeatureMapWDuplicates;
    public readonly Dictionary<uint, int> FeatureSubstitutesMap;
    public readonly Dictionary<uint, Set> LookupVariations;
    public readonly Dictionary<uint, Set>? FeatureRecordCondIdxMap;
    public readonly Set CatchAllRecordFeatureIdxes;
    public readonly Dictionary<uint, (int Feature, uint Tag)> FeatureIdxTagMap;

    public uint CurScriptIndex = 0xFFFF;
    public uint CurFeatureIndex = NotFoundIndex;
    public uint CurFeatureVarRecordIdx;

    private int _scriptCount, _langsysCount, _featureIndexCount, _lookupIndexCount;

    public LayoutContext(SubsetContext c, uint tag)
    {
        C = c;
        TableTag = tag;
        SubsetPlan p = c.Plan;
        bool gsub = tag == OtTags.Gsub;
        LookupIndexMap = gsub ? p.GsubLookups : p.GposLookups;
        ScriptLangsysMap = gsub ? p.GsubLangsys : p.GposLangsys;
        FeatureIndexMap = gsub ? p.GsubFeatures : p.GposFeatures;
        FeatureMapWDuplicates = gsub ? p.GsubFeaturesWDuplicates : p.GposFeaturesWDuplicates;
        FeatureSubstitutesMap = gsub ? p.GsubFeatureSubstitutesMap : p.GposFeatureSubstitutesMap;
        LookupVariations = gsub ? p.GsubLookupVariations : p.GposLookupVariations;
        FeatureRecordCondIdxMap = p.UserAxesLocation.Count == 0 ? null : gsub ? p.GsubFeatureRecordCondIdxMap : p.GposFeatureRecordCondIdxMap;
        CatchAllRecordFeatureIdxes = gsub ? p.GsubOldFeatures : p.GposOldFeatures;
        FeatureIdxTagMap = gsub ? p.GsubOldFeatureIdxTagMap : p.GposOldFeatureIdxTagMap;
    }

    public bool VisitScript() => _scriptCount++ < MaxScripts;
    public bool VisitLangSys() => _langsysCount++ < MaxLangSys;
    public bool VisitFeatureIndex(int count)
    {
        _featureIndexCount += count;
        return _featureIndexCount < MaxFeatureIndices;
    }
    public bool VisitLookupIndex()
    {
        _lookupIndexCount++;
        return _lookupIndexCount < MaxLookupVisitCount;
    }
}

/// <summary>
/// The field sizes of a subtable format (<c>OT::Layout::SmallTypes</c> / <c>MediumTypes</c>, hb-ot-dual.hh): <see cref="W"/> is
/// <c>Types::size</c> (glyph ids, <c>Types::HBUINT</c> counts and values, <c>Types::Offset</c>), <see cref="L"/> the size of
/// <c>Types::LOffset</c> (the subtable headers' coverage, class and array offsets).
/// </summary>
internal readonly record struct Ty(int W, int L)
{
    public static readonly Ty Small = new(2, 2), Medium = new(3, 4);

    public static Ty Of(bool medium) => medium ? Medium : Small;

    public bool IsMedium => W == 3;

    /// <summary>Reads a <c>Types::HBUINT</c> / <c>HBGlyphID</c>.</summary>
    public uint V(ReadOnlySpan<byte> t, int o) => W == 3 ? R.U24(t, o) : R.U16(t, o);

    /// <summary>A <c>Types::OffsetTo</c> at <paramref name="b"/> + <paramref name="at"/>, absolute; 0 when null.</summary>
    public int Off(ReadOnlySpan<byte> t, int b, int at) => LayoutSubset.OffN(t, b, at, W);

    /// <summary>A <c>Types::LOffsetTo</c> at <paramref name="b"/> + <paramref name="at"/>, absolute; 0 when null.</summary>
    public int LOff(ReadOnlySpan<byte> t, int b, int at) => LayoutSubset.OffN(t, b, at, L);
}

/// <summary>Serialization helpers shared by the layout subsetters.</summary>
internal static class LayoutSubset
{
    /// <summary>An offset field of <paramref name="size"/> bytes (2, 3 or 4) at <paramref name="b"/> + <paramref name="at"/>, absolute; 0 when null.</summary>
    public static int OffN(ReadOnlySpan<byte> t, int b, int at, int size)
    {
        if (b <= 0) return 0;
        uint o = size switch { 2 => R.U16(t, b + at), 3 => R.U24(t, b + at), _ => R.U32(t, b + at) };
        return o == 0 || o > int.MaxValue - b ? 0 : b + (int)o;
    }

    public const uint NoVariationsIndex = 0xFFFFFFFF;

    /// <summary>An Offset16 field at <paramref name="b"/> + <paramref name="at"/>, absolute; 0 when null.</summary>
    public static int Off16(ReadOnlySpan<byte> t, int b, int at)
    {
        if (b <= 0) return 0;
        int o = R.U16(t, b + at);
        return o == 0 ? 0 : b + o;
    }

    /// <summary>An Offset16 field of the table header (the table itself is at 0).</summary>
    public static int RootOff16(ReadOnlySpan<byte> t, int at) => R.U16(t, at);

    public static int RootOff32(ReadOnlySpan<byte> t, int at)
    {
        uint o = R.U32(t, at);
        return o > int.MaxValue ? 0 : (int)o;
    }

    public static int Off32(ReadOnlySpan<byte> t, int b, int at)
    {
        if (b <= 0) return 0;
        uint o = R.U32(t, b + at);
        return o == 0 || o > int.MaxValue - b ? 0 : b + (int)o;
    }

    /// <summary>A u16 of an object that may be Null (offset 0).</summary>
    public static ushort U16(ReadOnlySpan<byte> t, int o, int at) => o <= 0 ? (ushort)0 : R.U16(t, o + at);

    public static uint U32(ReadOnlySpan<byte> t, int o, int at) => o <= 0 ? 0u : R.U32(t, o + at);

    /// <summary><c>OffsetTo::serialize_subset</c>: writes 0, subsets the target as a child object, links it.</summary>
    public static bool SerializeSubset(Serializer s, int outPos, int width, int src, Func<int, bool> dispatch, bool hasNull = true)
    {
        PutOffset(s, outPos, width, 0);
        if (src <= 0) return false;
        s.Push();
        bool ret = dispatch(src);
        if (ret || !hasNull) s.AddLink(outPos, width, s.PopPack());
        else s.PopDiscard();
        return ret;
    }

    /// <summary><c>OffsetTo::serialize_serialize</c>.</summary>
    public static bool SerializeSerialize(Serializer s, int outPos, int width, Func<bool> serialize)
    {
        PutOffset(s, outPos, width, 0);
        s.Push();
        bool ret = serialize();
        if (ret) s.AddLink(outPos, width, s.PopPack());
        else s.PopDiscard();
        return ret;
    }

    private static void PutOffset(Serializer s, int pos, int width, uint v)
    {
        if (pos < 0) return;
        if (width == 4) s.PutU32(pos, v);
        else if (width == 3) s.PutU24(pos, v);
        else s.PutU16(pos, v);
    }

    // ---- Coverage ----

    /// <summary><c>Coverage::serialize</c> (formats 1/2; 3/4 for 24-bit ids).</summary>
    public static bool CoverageSerialize(Serializer c, IReadOnlyList<uint> glyphs)
    {
        int pos = c.Head;
        if (c.AllocateSize(2) < 0) return false;
        int count = glyphs.Count;
        int numRanges = 0;
        uint last = unchecked((uint)-2), max = 0;
        bool unsorted = false;
        foreach (uint g in glyphs)
        {
            if (last != unchecked((uint)-2) && g < last) unsorted = true;
            if (last + 1 != g) numRanges++;
            last = g;
            if (g > max) max = g;
        }
        uint format = !unsorted && count <= numRanges * 3 ? 1u : 2u;
        bool big = max > 0xFFFF;
        if (big) format += 2;
        if (max > 0xFFFFFF)
        {
            c.CheckSuccess(false, SerializeError.IntOverflow);
            return false;
        }
        c.PutU16(pos, format);
        // CoverageFormat1_3 / 2_4<MediumTypes>: 24-bit glyph ids, counts and (format 4) coverage indices.
        int gw = big ? 3 : 2;
        if (format is 1 or 3)
        {
            int cnt = c.AllocateSize(gw);
            if (cnt < 0) return false;
            c.PutW(cnt, gw, (uint)count);
            int arr = c.AllocateSize((long)count * gw, false);
            if (arr < 0) return false;
            for (int i = 0; i < count; i++)
            {
                if (big) c.PutU24(arr + (i * 3), glyphs[i]); else c.PutU16(arr + (i * 2), glyphs[i]);
            }
            return true;
        }
        // format 2 / 4
        numRanges = 0;
        last = unchecked((uint)-2);
        foreach (uint g in glyphs)
        {
            if (last + 1 != g) numRanges++;
            last = g;
        }
        int recSize = 3 * gw;
        int nr = c.AllocateSize(gw);
        if (nr < 0) return false;
        c.PutW(nr, gw, (uint)numRanges);
        int recs = c.AllocateSize((long)numRanges * recSize);
        if (recs < 0) return false;
        if (numRanges == 0) return true;
        uint cov = 0;
        int range = -1;
        last = unchecked((uint)-2);
        bool uns = false;
        foreach (uint g in glyphs)
        {
            if (last + 1 != g)
            {
                if (last != unchecked((uint)-2) && last + 1 > g) uns = true;
                range++;
                int r0 = recs + (range * recSize);
                PutGid(c, r0, g, gw);
                PutGid(c, r0 + (2 * gw), cov, gw);
            }
            PutGid(c, recs + (range * recSize) + gw, g, gw);
            last = g;
            cov++;
        }
        if (uns)
        {
            List<byte[]> items = [];
            for (int i = 0; i < numRanges; i++) items.Add(c.Span(recs + (i * recSize), recSize).ToArray());
            // RangeRecord::cmp_range: by first, last, then value (a total order on these records).
            items.Sort((a, b) =>
            {
                int r = GetGid(a, 0, gw).CompareTo(GetGid(b, 0, gw));
                if (r == 0) r = GetGid(a, gw, gw).CompareTo(GetGid(b, gw, gw));
                return r != 0 ? r : GetGid(a, 2 * gw, gw).CompareTo(GetGid(b, 2 * gw, gw));
            });
            for (int i = 0; i < numRanges; i++) items[i].CopyTo(c.Span(recs + (i * recSize), recSize));
        }
        return true;
    }

    private static void PutGid(Serializer c, int p, uint g, int gw)
    {
        if (gw == 3) c.PutU24(p, g); else c.PutU16(p, g);
    }

    private static uint GetGid(byte[] a, int o, int gw) => gw == 3 ? (uint)((a[o] << 16) | (a[o + 1] << 8) | a[o + 2]) : (uint)((a[o] << 8) | a[o + 1]);

    /// <summary>Serializes a Coverage as a child object linked from the Offset16 at <paramref name="outPos"/>.</summary>
    public static bool CoverageSerializeSerialize(Serializer s, int outPos, IReadOnlyList<uint> glyphs, int width = 2) =>
        SerializeSerialize(s, outPos, width, () => CoverageSerialize(s, glyphs));

    /// <summary><c>Coverage::subset</c>.</summary>
    public static bool CoverageSubset(SubsetContext c, ReadOnlySpan<byte> t, int cov)
    {
        SubsetPlan plan = c.Plan;
        uint numGlyphs = (uint)plan.Source.GlyphCount;
        if (!c.CheckOps(Math.Min(CoverageSet.Population(t, cov), numGlyphs))) return false;
        List<uint> it = [];
        CoverageSet.Iterate(t, cov, it);
        List<uint> glyphs = new(it.Count);
        for (int i = 0; i < it.Count && i < numGlyphs; i++)
        {
            uint g = plan.MapGsubGlyph(it[i]);
            if (g != Set.Invalid) glyphs.Add(g);
        }
        CoverageSerialize(c.Serializer, glyphs);
        return glyphs.Count > 0;
    }

    /// <summary>The coverage glyphs zipped with an index range (<c>hb_zip (coverage, range (count))</c>).</summary>
    public static List<(uint Glyph, int Index)> ZipCoverage(ReadOnlySpan<byte> t, int cov, int count)
    {
        List<uint> it = [];
        CoverageSet.Iterate(t, cov, it);
        List<(uint, int)> r = new(Math.Min(it.Count, Math.Max(count, 0)));
        for (int i = 0; i < it.Count && i < count; i++) r.Add((it[i], i));
        return r;
    }

    public static bool CoverageHas(ReadOnlySpan<byte> t, int cov, uint g) => Coverage.Get(t, cov, g) != Coverage.NotCovered;

    // ---- ClassDef ----

    /// <summary><c>ClassDef::serialize</c> (picks the smallest format).</summary>
    public static bool ClassDefSerialize(Serializer c, List<(uint Gid, uint Klass)> itWithClassZero)
    {
        int pos = c.Head;
        if (c.AllocateSize(2) < 0) return false;
        List<(uint Gid, uint Klass)> glyphs = new(itWithClassZero.Count);
        foreach (var x in itWithClassZero) if (x.Klass != 0) glyphs.Add(x);

        uint format = 2;
        if (glyphs.Count > 0)
        {
            uint glyphMin = glyphs[0].Gid;
            uint glyphMax = glyphMin;
            uint classMax = 0;
            uint numRanges = 1;
            uint prevGid = glyphMin, prevKlass = glyphs[0].Klass;
            foreach ((uint curGid, uint curKlass) in glyphs)
            {
                if (curKlass > classMax) classMax = curKlass;
                if (curGid == glyphMin) continue;
                if (curGid > glyphMax) glyphMax = curGid;
                if (curGid != prevGid + 1 || curKlass != prevKlass) numRanges++;
                prevGid = curGid;
                prevKlass = curKlass;
            }
            ulong bestSize = ulong.MaxValue;
            uint glyphSpan = glyphMax - glyphMin + 1;
            void Consider(uint candidate, ulong size)
            {
                if (size >= bestSize) return;
                bestSize = size;
                format = candidate;
            }
            if (glyphMax <= 0xFFFF && glyphSpan <= 0xFFFF && classMax <= 0xFFFF) Consider(1, 6 + (2UL * glyphSpan));
            if (glyphMax <= 0xFFFF && numRanges <= 0xFFFF && classMax <= 0xFFFF) Consider(2, 4 + (numRanges * 6UL));
            if (glyphMax <= 0xFFFFFF && glyphSpan <= 0xFFFFFF && classMax <= 0xFFFFFF) Consider(3, 8 + (3UL * glyphSpan));
            if (glyphMax <= 0xFFFFFF && numRanges <= 0xFFFFFF && classMax <= 0xFFFF) Consider(4, 5 + (numRanges * 8UL));
            if (bestSize == ulong.MaxValue)
            {
                c.CheckSuccess(false, SerializeError.IntOverflow);
                return false;
            }
        }
        c.PutU16(pos, format);
        return format switch
        {
            1 or 3 => ClassDefFormat13Serialize(c, pos, glyphs, format == 3),
            _ => ClassDefFormat24Serialize(c, pos, glyphs, format == 4),
        };
    }

    private static bool ClassDefFormat13Serialize(Serializer c, int pos, List<(uint Gid, uint Klass)> it, bool big)
    {
        int gw = big ? 3 : 2;
        int hdr = c.AllocateSize(gw + gw);
        if (hdr < 0) return false;
        if (it.Count == 0)
        {
            return true;
        }
        uint glyphMin = it[0].Gid, glyphMax = 0;
        foreach (var x in it) glyphMax = Math.Max(glyphMax, x.Gid);
        uint glyphCount = glyphMax - glyphMin + 1;
        if (big) { c.PutU24(hdr, glyphMin); c.PutU24(hdr + 3, glyphCount); }
        else { c.PutU16(hdr, glyphMin); c.PutU16(hdr + 2, glyphCount); }
        int arr = c.AllocateSize((long)glyphCount * gw);
        if (arr < 0) return false;
        foreach ((uint g, uint k) in it)
        {
            // An unsorted input (custom glyph mapping) can fall outside the array; HarfBuzz's
            // out-of-range writes go to the Crap pool, so they are dropped.
            uint idx0 = g - glyphMin;
            if (idx0 >= glyphCount) continue;
            int idx = (int)idx0;
            if (big) c.PutU24(arr + (idx * 3), k); else c.PutU16(arr + (idx * 2), k);
        }
        _ = pos;
        return true;
    }

    private static bool ClassDefFormat24Serialize(Serializer c, int pos, List<(uint Gid, uint Klass)> it, bool big)
    {
        int gw = big ? 3 : 2;
        int recSize = (2 * gw) + 2;
        int lenPos = c.AllocateSize(big ? 3 : 2);
        if (lenPos < 0) return false;
        if (it.Count == 0) return true;
        bool unsorted = false;
        uint numRanges = 1;
        uint prevGid = it[0].Gid, prevKlass = it[0].Klass;
        int record = c.AllocateSize(recSize);
        if (record < 0) return false;
        PutGid(c, record, prevGid, gw);
        PutGid(c, record + gw, prevGid, gw);
        c.PutU16(record + (2 * gw), prevKlass);
        int first = record;
        for (int i = 1; i < it.Count; i++)
        {
            (uint curGid, uint curKlass) = it[i];
            if (curGid != prevGid + 1 || curKlass != prevKlass)
            {
                if (curGid < prevGid) unsorted = true;
                if (record < 0) break;
                PutGid(c, record + gw, prevGid, gw);
                numRanges++;
                record = c.AllocateSize(recSize);
                if (record >= 0)
                {
                    PutGid(c, record, curGid, gw);
                    PutGid(c, record + gw, curGid, gw);
                    c.PutU16(record + (2 * gw), curKlass);
                }
            }
            prevKlass = curKlass;
            prevGid = curGid;
        }
        if (c.InError) return false;
        if (record >= 0) PutGid(c, record + gw, prevGid, gw);
        if (big) c.PutU24(lenPos, numRanges); else c.PutU16(lenPos, numRanges);
        if (unsorted)
        {
            List<byte[]> items = [];
            for (int i = 0; i < numRanges; i++) items.Add(c.Span(first + (i * recSize), recSize).ToArray());
            // RangeRecord::cmp_range: by first, last, then value (a total order on these records).
            items.Sort((a, b) =>
            {
                int r = GetGid(a, 0, gw).CompareTo(GetGid(b, 0, gw));
                if (r == 0) r = GetGid(a, gw, gw).CompareTo(GetGid(b, gw, gw));
                return r != 0 ? r : GetGid(a, 2 * gw, 2).CompareTo(GetGid(b, 2 * gw, 2));
            });
            for (int i = 0; i < numRanges; i++) items[i].CopyTo(c.Span(first + (i * recSize), recSize));
        }
        _ = pos;
        return true;
    }

    /// <summary><c>ClassDef_remap_and_serialize</c>.</summary>
    private static bool ClassDefRemapAndSerialize(Serializer c, Set klasses, bool useClassZero,
        List<(uint Gid, uint Klass)> glyphAndKlass, Dictionary<uint, uint>? klassMap)
    {
        if (klassMap is null) return ClassDefSerialize(c, glyphAndKlass);
        if (!useClassZero) klassMap[0] = 0;
        uint idx = klassMap.ContainsKey(0) ? 1u : 0u;
        foreach (uint k in klasses)
        {
            if (klassMap.ContainsKey(k)) continue;
            klassMap[k] = idx;
            idx++;
        }
        for (int i = 0; i < glyphAndKlass.Count; i++)
        {
            (uint g, uint k) = glyphAndKlass[i];
            glyphAndKlass[i] = (g, klassMap.TryGetValue(k, out uint nk) ? nk : Set.Invalid);
        }
        return ClassDefSerialize(c, glyphAndKlass);
    }

    /// <summary><c>ClassDef::subset</c>.</summary>
    public static bool ClassDefSubset(SubsetContext c, ReadOnlySpan<byte> t, int cd, Dictionary<uint, uint>? klassMap = null,
        bool keepEmptyTable = true, bool useClassZero = true, int glyphFilterCoverage = -1)
    {
        SubsetPlan plan = c.Plan;
        Set glyphset = plan.GlyphsetGsub;
        int format = cd <= 0 ? 0 : R.U16(t, cd);
        List<(uint, uint)> glyphAndKlass = [];
        Set origKlasses = new();
        bool hasFilter = glyphFilterCoverage >= 0;
        switch (format)
        {
            case 1 or 3: // ClassDefFormat1_3: startGlyph, classValue count and values of Types::size bytes
            {
                int w = format == 3 ? 3 : 2;
                uint start = LT.Value(t, cd + 2, w);
                uint len = LT.Value(t, cd + 2 + w, w);
                for (uint gid = start; gid < start + len; gid++)
                {
                    uint newGid = plan.MapGsubGlyph(gid);
                    if (newGid == Set.Invalid) continue;
                    if (hasFilter && !CoverageHas(t, glyphFilterCoverage, gid)) continue;
                    uint klass = LT.Value(t, cd + 2 + (2 * w) + (int)((gid - start) * w), w);
                    if (klass == 0) continue;
                    glyphAndKlass.Add((newGid, klass));
                    origKlasses.Add(klass);
                }
                if (useClassZero)
                {
                    if (hasFilter && !c.CheckOps(glyphset.Population)) return false;
                    uint glyphCount = hasFilter ? CountFiltered(t, glyphset, glyphFilterCoverage) : glyphset.Population;
                    useClassZero = glyphCount <= glyphAndKlass.Count;
                }
                break;
            }
            case 2 or 4: // ClassDefFormat2_4: ranges of (first, last: Types::size bytes, 16-bit class)
            {
                int w = format == 4 ? 3 : 2;
                int recSize = (2 * w) + 2;
                int n = (int)LT.Value(t, cd + 2, w);
                uint glyphSetCost = glyphset.Population * CoverageSet.BitStorage((uint)n);
                uint population = 0;
                ulong pop = 0;
                for (int i = 0; i < n; i++)
                {
                    int rec = cd + 2 + w + (i * recSize);
                    uint f = LT.Value(t, rec, w), l = LT.Value(t, rec + w, w);
                    pop += l < f ? 0u : l - f + 1;
                }
                population = pop > uint.MaxValue ? uint.MaxValue : (uint)pop;
                if (!c.CheckOps(Math.Min(glyphSetCost, population))) return false;
                if (glyphSetCost < population)
                {
                    foreach (uint g in glyphset)
                    {
                        uint klass = OT.Layout.ClassDef.Get(t, cd, g);
                        if (klass == 0) continue;
                        uint newGid = plan.MapGsubGlyph(g);
                        if (newGid == Set.Invalid) continue;
                        if (hasFilter && !CoverageHas(t, glyphFilterCoverage, g)) continue;
                        glyphAndKlass.Add((newGid, klass));
                        origKlasses.Add(klass);
                    }
                }
                else
                {
                    uint numSourceGlyphs = (uint)plan.Source.GlyphCount;
                    for (int i = 0; i < n; i++)
                    {
                        int rec = cd + 2 + w + (i * recSize);
                        uint klass = R.U16(t, rec + (2 * w));
                        if (klass == 0) continue;
                        uint start = LT.Value(t, rec, w);
                        uint end = Math.Min(LT.Value(t, rec + w, w) + 1, numSourceGlyphs);
                        for (uint g = start; g < end; g++)
                        {
                            uint newGid = plan.MapGsubGlyph(g);
                            if (newGid == Set.Invalid) continue;
                            if (hasFilter && !CoverageHas(t, glyphFilterCoverage, g)) continue;
                            glyphAndKlass.Add((newGid, klass));
                            origKlasses.Add(klass);
                        }
                    }
                }
                if (hasFilter && !c.CheckOps(glyphset.Population)) return false;
                uint gc = hasFilter ? CountFiltered(t, glyphset, glyphFilterCoverage) : glyphset.Population;
                useClassZero = useClassZero && gc <= glyphAndKlass.Count;
                break;
            }
            default:
                return false;
        }
        if (!ClassDefRemapAndSerialize(c.Serializer, origKlasses, useClassZero, glyphAndKlass, klassMap)) return false;
        return keepEmptyTable || glyphAndKlass.Count > 0;
    }

    private static uint CountFiltered(ReadOnlySpan<byte> t, Set glyphset, int cov)
    {
        uint n = 0;
        foreach (uint g in glyphset) if (CoverageHas(t, cov, g)) n++;
        return n;
    }

    // ---- Script / LangSys / Feature lists ----

    /// <summary><c>IndexArray::serialize</c>: nothing when empty (the count is part of the caller's min size).</summary>
    private static void IndexArraySerialize(Serializer c, LayoutContext l, int arrPos, List<uint> it)
    {
        if (it.Count == 0) return;
        // extend_min on an IndexArray that the caller's extend_min already covered is a no-op.
        uint len = 0;
        foreach (uint v in it)
        {
            if (!l.VisitLookupIndex()) break;
            if (c.WriteU16(v) < 0) break;
            len++;
            c.PutU16(arrPos, len);
        }
    }

    /// <summary><c>FeatureParams::subset</c>.</summary>
    private static bool FeatureParamsSubset(SubsetContext c, ReadOnlySpan<byte> t, int fp, uint tag)
    {
        Serializer s = c.Serializer;
        if (tag == OtTags.T("size")) return s.Embed(R.Slice(t, fp, 10)) >= 0;
        if ((tag & 0xFFFF0000u) == OtTags.T("ss\0\0")) return s.Embed(R.Slice(t, fp, 4)) >= 0;
        if ((tag & 0xFFFF0000u) == OtTags.T("cv\0\0"))
        {
            int size = 14 + (R.U16(t, fp + 12) * 3);
            return s.Embed(R.Slice(t, fp, size)) >= 0;
        }
        return false;
    }

    /// <summary><c>Feature::subset</c>.</summary>
    public static bool FeatureSubset(SubsetContext c, LayoutContext l, ReadOnlySpan<byte> t, int f, uint tag, bool hasTag)
    {
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(4);
        if (outp < 0) return false;
        int fpOff = Off16(t, f, 0);
        byte[] arr = c.SourceArray;
        SerializeSubset(s, outp, 2, fpOff, fp => hasTag && FeatureParamsSubset(c, arr, fp, tag));
        List<uint> it = [];
        if (l.CurFeatureIndex != LayoutContext.NotFoundIndex && l.LookupVariations.TryGetValue(l.CurFeatureIndex, out Set? lv))
        {
            foreach (uint li in lv)
                if (l.LookupIndexMap.TryGetValue(li, out uint ni)) it.Add(ni);
        }
        else
        {
            int n = U16(t, f, 2);
            for (int i = 0; i < n; i++)
            {
                uint li = R.U16(t, f + 4 + (i * 2));
                if (l.LookupIndexMap.TryGetValue(li, out uint ni)) it.Add(ni);
            }
        }
        IndexArraySerialize(s, l, outp + 2, it);
        return true;
    }

    /// <summary><c>Record&lt;Type&gt;::subset</c>: embeds the 6-byte record and subsets its target.</summary>
    private static bool RecordSubset(SubsetContext c, ReadOnlySpan<byte> t, int rec, int listBase, Func<int, uint, bool> subset)
    {
        Serializer s = c.Serializer;
        int outp = s.Embed(t.Slice(rec, 6));
        if (outp < 0) return false;
        uint tag = R.U32(t, rec);
        return SerializeSubset(s, outp + 4, 2, Off16(t, listBase, rec + 4 - listBase), o => subset(o, tag));
    }

    /// <summary><c>RecordListOfFeature::subset</c>.</summary>
    public static bool FeatureListSubset(SubsetContext c, LayoutContext l, ReadOnlySpan<byte> t, int list)
    {
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(2);
        if (outp < 0) return false;
        byte[] arr = c.SourceArray;
        int n = U16(t, list, 0);
        uint len = 0;
        for (int i = 0; i < n; i++)
        {
            if (!l.FeatureIndexMap.ContainsKey((uint)i)) continue;
            int rec = list + 2 + (i * 6);
            int fSub = l.FeatureSubstitutesMap.TryGetValue((uint)i, out int fs) ? fs : -1;
            l.CurFeatureIndex = (uint)i;
            Serializer.Snapshot snap = s.TakeSnapshot();
            bool ret;
            if (fSub < 0)
            {
                ret = RecordSubset(c, t, rec, list, (fo, tag) => FeatureSubset(c, l, arr, fo, tag, true));
            }
            else
            {
                int o = s.Embed(t.Slice(rec, 6));
                ret = false;
                if (o >= 0)
                {
                    uint tag = R.U32(t, rec);
                    s.Push();
                    s.PutU16(o + 4, 0);
                    ret = FeatureSubset(c, l, arr, fSub, tag, true);
                    if (ret) s.AddLink16(o + 4, s.PopPack());
                    else s.PopDiscard();
                }
            }
            if (!ret) s.Revert(snap);
            else
            {
                len++;
                s.PutU16(outp, len);
            }
            l.CurFeatureIndex = LayoutContext.NotFoundIndex;
        }
        return true;
    }

    /// <summary><c>LangSys::subset</c>.</summary>
    private static bool LangSysSubset(SubsetContext c, LayoutContext l, ReadOnlySpan<byte> t, int ls)
    {
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(6);
        if (outp < 0) return false;
        uint req = U16(t, ls, 2);
        s.PutU16(outp + 2, l.FeatureMapWDuplicates.TryGetValue(req, out uint v) ? v : 0xFFFFu);
        int n = U16(t, ls, 4);
        if (!l.VisitFeatureIndex(n)) return false;
        List<uint> it = [];
        for (int i = 0; i < n; i++)
        {
            uint fi = R.U16(t, ls + 6 + (i * 2));
            if (l.FeatureMapWDuplicates.TryGetValue(fi, out uint nf)) it.Add(nf);
        }
        bool ret = it.Count > 0;
        IndexArraySerialize(s, l, outp + 4, it);
        return ret;
    }

    /// <summary><c>Script::subset</c>.</summary>
    private static bool ScriptSubset(SubsetContext c, LayoutContext l, ReadOnlySpan<byte> t, int script, uint tag)
    {
        if (!l.VisitScript()) return false;
        if (!c.Plan.LayoutScripts.Contains(tag)) return false;
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(4);
        if (outp < 0) return false;
        byte[] arr = c.SourceArray;
        bool defaultLang = false;
        int def = Off16(t, script, 0);
        if (def != 0)
        {
            s.Push();
            bool ret = LangSysSubset(c, l, arr, def);
            if (!ret && tag != OtTags.T("DFLT"))
            {
                s.PopDiscard();
                s.PutU16(outp, 0);
            }
            else
            {
                s.AddLink16(outp, s.PopPack());
                defaultLang = true;
            }
        }
        uint langSysLen = 0;
        if (l.ScriptLangsysMap.TryGetValue(l.CurScriptIndex, out Set? active))
        {
            int n = U16(t, script, 2);
            for (int i = 0; i < n; i++)
            {
                if (!active.Contains((uint)i)) continue;
                if (!l.VisitLangSys()) continue;
                int rec = script + 4 + (i * 6);
                Serializer.Snapshot snap = s.TakeSnapshot();
                bool ret = RecordSubset(c, t, rec, script, (o, _) => LangSysSubset(c, l, arr, o));
                if (!ret) s.Revert(snap);
                else
                {
                    langSysLen++;
                    s.PutU16(outp + 2, langSysLen);
                }
            }
        }
        return langSysLen > 0 || defaultLang || l.TableTag == OtTags.Gsub;
    }

    /// <summary><c>RecordListOfScript::subset</c>.</summary>
    public static bool ScriptListSubset(SubsetContext c, LayoutContext l, ReadOnlySpan<byte> t, int list)
    {
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(2);
        if (outp < 0) return false;
        byte[] arr = c.SourceArray;
        int n = U16(t, list, 0);
        uint len = 0;
        for (int i = 0; i < n; i++)
        {
            int rec = list + 2 + (i * 6);
            Serializer.Snapshot snap = s.TakeSnapshot();
            l.CurScriptIndex = (uint)i;
            bool ret = RecordSubset(c, t, rec, list, (o, tag) => ScriptSubset(c, l, arr, o, tag));
            if (!ret) s.Revert(snap);
            else
            {
                len++;
                s.PutU16(outp, len);
            }
        }
        return true;
    }

    // ---- Lookups ----

    /// <summary><c>subset_offset_array</c>: appends an offset and subsets its target, dropping it on failure.</summary>
    public static bool SubsetOffsetArrayAppend(Serializer s, int arrPos, ref uint len, int width, int src, Func<int, bool> dispatch, int lenWidth = 2)
    {
        Serializer.Snapshot snap = s.TakeSnapshot();
        len++;
        if (!s.ExtendSize(arrPos, lenWidth + (len * (long)width)))
        {
            len--;
            return false;
        }
        s.PutW(arrPos, lenWidth, len);
        int o = arrPos + lenWidth + (int)((len - 1) * width);
        bool ret = SerializeSubset(s, o, width, src, dispatch);
        if (!ret)
        {
            len--;
            s.PutW(arrPos, lenWidth, len);
            s.Revert(snap);
        }
        return ret;
    }

    /// <summary><c>Lookup::subset</c>.</summary>
    public static bool LookupSubset(SubsetContext c, ReadOnlySpan<byte> t, int lookup, bool gsub, Func<int, int, bool> subtableSubset)
    {
        Serializer s = c.Serializer;
        SubsetPlan plan = c.Plan;
        int outp = s.AllocateSize(6);
        if (outp < 0) return false;
        uint lookupType = R.U16(t, lookup), lookupFlag = R.U16(t, lookup + 2);
        s.PutU16(outp, lookupType);
        s.PutU16(outp + 2, lookupFlag);
        Set glyphset = plan.GlyphsetGsub;
        int n = R.U16(t, lookup + 4);
        uint len = 0;
        for (int i = 0; i < n; i++)
        {
            int sub = Off16(t, lookup, 6 + (i * 2));
            if (!LayoutClosure.SubtableIntersects(t, gsub, (int)lookupType, sub, glyphset)) continue;
            SubsetOffsetArrayAppend(s, outp + 4, ref len, 2, sub, o => subtableSubset(o, (int)lookupType));
        }
        if ((lookupFlag & 0x0010) != 0)
        {
            uint markFilteringSet = R.U16(t, lookup + 6 + (n * 2));
            if (!plan.UsedMarkSetsMap.TryGetValue(markFilteringSet, out uint idx))
            {
                uint newFlag = lookupFlag;
                newFlag &= ~0x0010u;
                newFlag |= 0x0008u;
                s.PutU16(outp + 2, newFlag);
            }
            else
            {
                if (s.WriteU16(idx) < 0) return false;
            }
        }
        return true;
    }

    /// <summary><c>LookupOffsetList::subset</c>.</summary>
    /// <param name="width">The lookup offsets' size: 2, or 4 for a LookupList2 (<c>LookupOffsetList&lt;TLookup, HBUINT32&gt;</c>).</param>
    public static bool LookupListSubset(SubsetContext c, LayoutContext l, ReadOnlySpan<byte> t, int list, bool gsub, Func<int, int, bool> subtableSubset,
        int width = 2)
    {
        Serializer s = c.Serializer;
        int outp = s.AllocateSize(2);
        if (outp < 0) return false;
        byte[] arr = c.SourceArray;
        int n = U16(t, list, 0);
        uint len = 0;
        for (int i = 0; i < n; i++)
        {
            if (!l.LookupIndexMap.ContainsKey((uint)i)) continue;
            int lk = OffN(t, list, 2 + (i * width), width);
            SubsetOffsetArrayAppend(s, outp, ref len, width, lk, o => LookupSubset(c, arr, o, gsub, subtableSubset));
        }
        return true;
    }

    /// <summary><c>GSUBGPOS::subset</c>.</summary>
    public static bool GsubGposSubset(SubsetContext c, bool gsub, Func<int, int, bool> subtableSubset)
    {
        ReadOnlySpan<byte> t = c.Source.Span;
        // plan->source_table<> sanitizes fully (lazy_some_gpos unset); a source table that fails fails the subset.
        if (!LayoutSanitize.SanitizeGsubGpos(t, gsub, lazySomeGpos: false)) return c.Serializer.Err(SerializeError.Other);
        if (R.U16(t, 0) != 1) return false;
        byte[] arr = c.SourceArray;
        Serializer s = c.Serializer;
        LayoutContext l = new(c, gsub ? OtTags.Gsub : OtTags.Gpos);
        uint version = R.U32(t, 0);
        if (version >= 0x00010002) return GsubGpos12Subset(c, l, t, version, gsub, subtableSubset);
        int outp = s.AllocateSize(10);
        if (outp < 0) return false;
        s.PutU32(outp, version);
        SerializeSubset(s, outp + 8, 2, RootOff16(t, 8), o => LookupListSubset(c, l, arr, o, gsub, subtableSubset));
        SerializeSubset(s, outp + 6, 2, RootOff16(t, 6), o => FeatureListSubset(c, l, arr, o));
        SerializeSubset(s, outp + 4, 2, RootOff16(t, 4), o => ScriptListSubset(c, l, arr, o));

        if (version >= 0x00010001)
        {
            Serializer.Snapshot snapshot = s.TakeSnapshot();
            int fv = s.AllocateSize(4);
            if (fv < 0) return false;
            bool ret = !c.Plan.AllAxesPinned &&
                SerializeSubset(s, fv, 4, RootOff32(t, 10), o => FeatureVariationsSubset.Subset(c, l, arr, o));
            if (!ret)
            {
                s.Revert(snapshot);
                s.PutU32(outp, 0x00010000);
            }
        }
        return true;
    }

    /// <summary>
    /// <c>GSUBGPOS::subset</c> of a version 1.2 table: the 16-bit list offsets are written as 0 and the lists go behind the
    /// 32-bit scriptList2/featureList2 offsets, except a 16-bit source LookupList, which stays behind lookupList.
    /// </summary>
    private static bool GsubGpos12Subset(SubsetContext c, LayoutContext l, ReadOnlySpan<byte> t, uint version, bool gsub, Func<int, int, bool> subtableSubset)
    {
        Serializer s = c.Serializer;
        byte[] arr = c.SourceArray;
        // extend_min, then extend_size to get_size (): the v1.1 header and the three Offset32s.
        int outp = s.AllocateSize(26);
        if (outp < 0) return false;
        s.PutU32(outp, version);
        int lookupList2 = RootOff32(t, 22), featureList2 = RootOff32(t, 18), scriptList2 = RootOff32(t, 14);
        if (lookupList2 != 0)
            SerializeSubset(s, outp + 22, 4, lookupList2, o => LookupListSubset(c, l, arr, o, gsub, subtableSubset, 4));
        else
            SerializeSubset(s, outp + 8, 2, RootOff16(t, 8), o => LookupListSubset(c, l, arr, o, gsub, subtableSubset));
        SerializeSubset(s, outp + 18, 4, featureList2 != 0 ? featureList2 : RootOff16(t, 6), o => FeatureListSubset(c, l, arr, o));
        SerializeSubset(s, outp + 14, 4, scriptList2 != 0 ? scriptList2 : RootOff16(t, 4), o => ScriptListSubset(c, l, arr, o));
        // The header already holds featureVars; a failed subset only zeroes it (the version stays 1.2).
        bool ret = !c.Plan.AllAxesPinned &&
            SerializeSubset(s, outp + 10, 4, RootOff32(t, 10), o => FeatureVariationsSubset.Subset(c, l, arr, o));
        if (!ret) s.PutU32(outp + 10, 0);
        return true;
    }
}
