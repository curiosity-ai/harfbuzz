// Port of hb-ot-layout-common.hh (Coverage, ClassDef, Device, ScriptList/LangSys, FeatureList,
// FeatureVariations, LookupList) and hb-ot-layout-gdef-table.hh / OT/Layout/GDEF/GDEF.hh.
using HarfBuzz.OT.Var;

namespace HarfBuzz.OT.Layout;

internal static class LookupFlag
{
    public const uint RightToLeft = 0x0001;
    public const uint IgnoreBaseGlyphs = 0x0002;
    public const uint IgnoreLigatures = 0x0004;
    public const uint IgnoreMarks = 0x0008;
    public const uint IgnoreFlags = 0x000E;
    public const uint UseMarkFilteringSet = 0x0010;
    public const uint MarkAttachmentType = 0xFF00;
}

internal static class GlyphPropsFlags
{
    public const ushort BaseGlyph = 0x02;
    public const ushort Ligature = 0x04;
    public const ushort Mark = 0x08;
    public const ushort Substituted = 0x10;
    public const ushort Ligated = 0x20;
    public const ushort Multiplied = 0x40;
    public const ushort Preserve = Substituted | Ligated | Multiplied;
}

internal static class Coverage
{
    public const int NotCovered = -1;

    public static int Get(ReadOnlySpan<byte> t, int offset, uint glyph)
    {
        if (offset <= 0)
        {
            return NotCovered;
        }
        int format = R.U16(t, offset);
        int count = R.U16(t, offset + 2);
        int lo = 0, hi = count - 1;
        switch (format)
        {
            case 1:
                while (lo <= hi)
                {
                    int mid = (lo + hi) >>> 1;
                    uint g = R.U16(t, offset + 4 + (mid * 2));
                    if (glyph < g)
                    {
                        hi = mid - 1;
                    }
                    else if (glyph > g)
                    {
                        lo = mid + 1;
                    }
                    else
                    {
                        return R.Has(t, offset + 4 + (mid * 2), 2) ? mid : NotCovered;
                    }
                }
                return NotCovered;
            case 2:
                while (lo <= hi)
                {
                    int mid = (lo + hi) >>> 1;
                    int rec = offset + 4 + (mid * 6);
                    uint start = R.U16(t, rec), end = R.U16(t, rec + 2);
                    if (glyph < start)
                    {
                        hi = mid - 1;
                    }
                    else if (glyph > end)
                    {
                        lo = mid + 1;
                    }
                    else
                    {
                        // HarfBuzz: start > end ranges never match (bsearch over sorted ranges).
                        return R.Has(t, rec, 6) ? R.U16(t, rec + 4) + (int)(glyph - start) : NotCovered;
                    }
                }
                return NotCovered;
            default:
                return NotCovered;
        }
    }

    /// <summary>Adds the coverage's glyphs to <paramref name="digest"/>.</summary>
    public static void CollectDigest(ReadOnlySpan<byte> t, int offset, ref SetDigest digest)
    {
        if (offset <= 0)
        {
            return;
        }
        int format = R.U16(t, offset);
        int count = R.U16(t, offset + 2);
        switch (format)
        {
            case 1:
                for (int i = 0; i < count; i++)
                {
                    digest.Add(R.U16(t, offset + 4 + (i * 2)));
                }
                break;
            case 2:
                for (int i = 0; i < count; i++)
                {
                    int rec = offset + 4 + (i * 6);
                    uint s = R.U16(t, rec), e = R.U16(t, rec + 2);
                    if (s <= e)
                    {
                        digest.AddRange(s, e);
                    }
                }
                break;
            default:
                break;
        }
    }
}

internal static class ClassDef
{
    public static uint Get(ReadOnlySpan<byte> t, int offset, uint glyph)
    {
        if (offset <= 0)
        {
            return 0;
        }
        switch (R.U16(t, offset))
        {
            case 1:
            {
                uint start = R.U16(t, offset + 2);
                uint count = R.U16(t, offset + 4);
                uint i = glyph - start;
                return i < count ? R.U16(t, offset + 6 + ((int)i * 2)) : 0u;
            }
            case 2:
            {
                int count = R.U16(t, offset + 2);
                int lo = 0, hi = count - 1;
                while (lo <= hi)
                {
                    int mid = (lo + hi) >>> 1;
                    int rec = offset + 4 + (mid * 6);
                    uint s = R.U16(t, rec), e = R.U16(t, rec + 2);
                    if (glyph < s)
                    {
                        hi = mid - 1;
                    }
                    else if (glyph > e)
                    {
                        lo = mid + 1;
                    }
                    else
                    {
                        return R.U16(t, rec + 4);
                    }
                }
                return 0;
            }
            default:
                return 0;
        }
    }
}

/// <summary>Device and VariationIndex tables.</summary>
internal static class Device
{
    private static int HintingDelta(ReadOnlySpan<byte> t, int d, uint ppem, int scale)
    {
        if (ppem == 0)
        {
            return 0;
        }
        uint startSize = R.U16(t, d), endSize = R.U16(t, d + 2);
        uint f = R.U16(t, d + 4);
        if (f < 1 || f > 3 || ppem < startSize || ppem > endSize)
        {
            return 0;
        }
        uint s = ppem - startSize;
        uint word = R.U16(t, d + 6 + ((int)(s >> (int)(4 - f)) * 2));
        uint bits = word >> (int)(16 - (((s & ((1u << (int)(4 - f)) - 1)) + 1) << (int)f));
        uint mask = 0xFFFFu >> (int)(16 - (1 << (int)f));
        int delta = (int)(bits & mask);
        if ((uint)delta >= ((mask + 1) >> 1))
        {
            delta -= (int)(mask + 1);
        }
        if (delta == 0)
        {
            return 0;
        }
        return (int)(delta * (long)scale / ppem);
    }

    private static float VariationDelta(ReadOnlySpan<byte> t, int d, Font font, ReadOnlySpan<byte> gdef, int varStore)
    {
        uint outer = R.U16(t, d), inner = R.U16(t, d + 2);
        return ItemVariationStore.GetDelta(gdef, varStore, outer, inner, font.Coords);
    }

    public static int GetXDelta(ReadOnlySpan<byte> t, int d, Font font, ReadOnlySpan<byte> gdef, int varStore)
    {
        if (d <= 0)
        {
            return 0;
        }
        switch (R.U16(t, d + 4))
        {
            case 1 or 2 or 3:
                return HintingDelta(t, d, font.XPpem, font.XScale);
            case 0x8000:
                return !font.HasNonzeroCoords ? 0 : font.EmScalefX(VariationDelta(t, d, font, gdef, varStore));
            default:
                return 0;
        }
    }

    public static int GetYDelta(ReadOnlySpan<byte> t, int d, Font font, ReadOnlySpan<byte> gdef, int varStore)
    {
        if (d <= 0)
        {
            return 0;
        }
        switch (R.U16(t, d + 4))
        {
            case 1 or 2 or 3:
                return HintingDelta(t, d, font.YPpem, font.YScale);
            case 0x8000:
                return !font.HasNonzeroCoords ? 0 : font.EmScalefY(VariationDelta(t, d, font, gdef, varStore));
            default:
                return 0;
        }
    }

    public static float GetXDeltaF(ReadOnlySpan<byte> t, int d, Font font, ReadOnlySpan<byte> gdef, int varStore) =>
        R.U16(t, d + 4) == 0x8000
            ? (!font.HasNonzeroCoords ? 0f : VariationDelta(t, d, font, gdef, varStore) * font.XMultF)
            : GetXDelta(t, d, font, gdef, varStore);

    public static float GetYDeltaF(ReadOnlySpan<byte> t, int d, Font font, ReadOnlySpan<byte> gdef, int varStore) =>
        R.U16(t, d + 4) == 0x8000
            ? (!font.HasNonzeroCoords ? 0f : VariationDelta(t, d, font, gdef, varStore) * font.YMultF)
            : GetYDelta(t, d, font, gdef, varStore);
}

/// <summary>GDEF accelerator (<c>GDEF::accelerator_t</c>).</summary>
internal sealed class Gdef
{
    private readonly ReadOnlyMemory<byte> _table;
    private readonly int _glyphClassDef;
    private readonly int _markAttachClassDef;
    private readonly int _markGlyphSets;
    public readonly int VarStore;
    public readonly int MarkGlyphSetCount;

    public Gdef(Face face)
    {
        ReadOnlyMemory<byte> table = face.ReferenceTable(new Tag(OtTags.Gdef));
        ReadOnlySpan<byte> t = table.Span;
        if (R.U16(t, 0) != 1 || t.Length < 12 || IsBlocklisted(t.Length, face))
        {
            table = ReadOnlyMemory<byte>.Empty;
            t = default;
        }
        _table = table;
        uint version = R.U32(t, 0);
        _glyphClassDef = R.U16(t, 4);
        _markAttachClassDef = R.U16(t, 10);
        _markGlyphSets = version >= 0x00010002 ? R.U16(t, 12) : 0;
        VarStore = version >= 0x00010003 ? (int)R.U32(t, 14) : 0;
        MarkGlyphSetCount = _markGlyphSets > 0 && R.U16(t, _markGlyphSets) == 1 ? R.U16(t, _markGlyphSets + 2) : 0;
    }

    public ReadOnlySpan<byte> Table => _table.Span;

    public bool HasData => !_table.IsEmpty;

    public bool HasGlyphClasses => _glyphClassDef != 0;

    public uint GetGlyphClass(uint glyph) => ClassDef.Get(Table, _glyphClassDef, glyph);

    public ushort GetGlyphProps(uint glyph)
    {
        ReadOnlySpan<byte> t = Table;
        switch (ClassDef.Get(t, _glyphClassDef, glyph))
        {
            case 1:
                return GlyphPropsFlags.BaseGlyph;
            case 2:
                return GlyphPropsFlags.Ligature;
            case 3:
                return (ushort)(GlyphPropsFlags.Mark | (ClassDef.Get(t, _markAttachClassDef, glyph) << 8));
            default:
                return 0;
        }
    }

    public bool MarkSetCovers(uint setIndex, uint glyph)
    {
        ReadOnlySpan<byte> t = Table;
        if (setIndex >= MarkGlyphSetCount)
        {
            return false;
        }
        int cov = (int)R.U32(t, _markGlyphSets + 4 + ((int)setIndex * 4));
        return cov != 0 && Coverage.Get(t, _markGlyphSets + cov, glyph) != Coverage.NotCovered;
    }

    public uint SanitizeLookupProps(uint props)
    {
        if ((props & LookupFlag.UseMarkFilteringSet) != 0 && (props >> 16) >= MarkGlyphSetCount)
        {
            props &= ~LookupFlag.UseMarkFilteringSet;
        }
        return props;
    }

    private static bool IsBlocklisted(int gdefLength, Face face)
    {
        int gsub = face.Table(OtTags.Gsub).Length, gpos = face.Table(OtTags.Gpos).Length;
        return (gdefLength, gsub, gpos) switch
        {
            (442, 2874, 42038) or (430, 2874, 40662) or (442, 2874, 39116) or (430, 2874, 39374) or (490, 3046, 41638)
            or (478, 3046, 41902) or (898, 12554, 46470) or (910, 12566, 47732) or (928, 23298, 59332) or (940, 23310, 60732)
            or (964, 23836, 60072) or (976, 23832, 61456) or (994, 24474, 60336) or (1006, 24470, 61740) or (1006, 24576, 61346)
            or (1018, 24572, 62828) or (1006, 24576, 61352) or (1018, 24572, 62834) or (832, 7324, 47162) or (844, 7302, 45474)
            or (180, 13054, 7254) or (192, 12638, 7254) or (192, 12690, 7254) or (188, 248, 3852) or (188, 264, 3426)
            or (1058, 47032, 11818) or (1046, 47030, 12600) or (1058, 71796, 16770) or (1046, 71790, 17862) or (1046, 71788, 17112)
            or (1058, 71794, 17514) or (1330, 109904, 57938) or (1330, 109904, 58972) or (1004, 59092, 14836) or (588, 5078, 14418)
            or (588, 5078, 14238) or (894, 17162, 33960) or (894, 17154, 34472) or (816, 7868, 17052) or (816, 7868, 17138) => true,
            _ => false,
        };
    }
}

/// <summary>A resolved lookup: type (extension resolved per subtable), props and subtable offsets.</summary>
internal sealed class LookupInfo
{
    public int Type;
    public uint Props;
    public int[] Subtables = [];
    public int[] SubtableTypes = [];

    /// <summary>Glyphs each subtable's first-glyph coverage may contain (<c>hb_accelerate_subtables_context_t</c>).</summary>
    public SetDigest[] SubtableDigests = [];

    /// <summary>The union of <see cref="SubtableDigests"/>.</summary>
    public SetDigest Digest;
}

/// <summary>The GSUB/GPOS common header (<c>GSUBGPOS</c>) with script, feature and lookup lists.</summary>
internal sealed class GsubGpos
{
    public const int NoFeatureIndex = 0xFFFF;
    public const uint NoVariationsIndex = 0xFFFFFFFF;

    public readonly bool IsGsub;
    private readonly ReadOnlyMemory<byte> _table;
    public readonly uint Version;
    public readonly int ScriptList;
    public readonly int FeatureList;
    public readonly int LookupList;
    public readonly int FeatureVariations;
    private readonly LookupInfo?[] _lookups;

    public GsubGpos(Face face, bool gsub)
        : this(face.ReferenceTable(new Tag(gsub ? OtTags.Gsub : OtTags.Gpos)), gsub)
    {
    }

    /// <summary>A GSUB/GPOS table over raw bytes (also used for synthesized fallback lookups).</summary>
    public GsubGpos(ReadOnlyMemory<byte> table, bool gsub)
    {
        IsGsub = gsub;
        ReadOnlySpan<byte> t = table.Span;
        if (R.U16(t, 0) != 1 || t.Length < 10)
        {
            table = ReadOnlyMemory<byte>.Empty;
            t = default;
        }
        _table = table;
        Version = R.U32(t, 0);
        ScriptList = R.U16(t, 4);
        FeatureList = R.U16(t, 6);
        LookupList = R.U16(t, 8);
        FeatureVariations = Version >= 0x00010001 ? (int)R.U32(t, 10) : 0;
        _lookups = new LookupInfo?[LookupCount];
    }

    public ReadOnlySpan<byte> Table => _table.Span;

    public bool HasData => !_table.IsEmpty;

    public int LookupCount => LookupList > 0 ? R.U16(Table, LookupList) : 0;

    public int ScriptCount => ScriptList > 0 ? R.U16(Table, ScriptList) : 0;

    public uint ScriptTag(int i) => R.U32(Table, ScriptList + 2 + (i * 6));

    public int ScriptOffset(int i)
    {
        int o = R.U16(Table, ScriptList + 2 + (i * 6) + 4);
        return o == 0 ? 0 : ScriptList + o;
    }

    public int FeatureCount => FeatureList > 0 ? R.U16(Table, FeatureList) : 0;

    public uint FeatureTag(int i) => (uint)i >= (uint)FeatureCount ? 0u : R.U32(Table, FeatureList + 2 + (i * 6));

    public int FeatureOffset(int i)
    {
        if ((uint)i >= (uint)FeatureCount)
        {
            return 0;
        }
        int o = R.U16(Table, FeatureList + 2 + (i * 6) + 4);
        return o == 0 ? 0 : FeatureList + o;
    }

    /// <summary>Finds the script with <paramref name="tag"/>; -1 when missing.</summary>
    public int FindScriptIndex(uint tag)
    {
        int n = ScriptCount;
        int lo = 0, hi = n - 1;
        // ScriptList is sorted; HarfBuzz bsearches it.
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            uint t = ScriptTag(mid);
            if (tag < t)
            {
                hi = mid - 1;
            }
            else if (tag > t)
            {
                lo = mid + 1;
            }
            else
            {
                return mid;
            }
        }
        return -1;
    }

    public const int DefaultLanguageIndex = 0xFFFF;

    /// <summary>The LangSys offset for a script index and language index (0xFFFF = default).</summary>
    public int LangSysOffset(int scriptIndex, int languageIndex)
    {
        if (scriptIndex < 0 || scriptIndex >= ScriptCount)
        {
            return 0;
        }
        int s = ScriptOffset(scriptIndex);
        if (s == 0)
        {
            return 0;
        }
        ReadOnlySpan<byte> t = Table;
        if (languageIndex == DefaultLanguageIndex)
        {
            int d = R.U16(t, s);
            return d == 0 ? 0 : s + d;
        }
        int count = R.U16(t, s + 2);
        if (languageIndex >= count)
        {
            return 0;
        }
        int o = R.U16(t, s + 4 + (languageIndex * 6) + 4);
        return o == 0 ? 0 : s + o;
    }

    public int FindLanguageIndex(int scriptIndex, uint tag)
    {
        int s = scriptIndex >= 0 && scriptIndex < ScriptCount ? ScriptOffset(scriptIndex) : 0;
        if (s == 0)
        {
            return -1;
        }
        ReadOnlySpan<byte> t = Table;
        int count = R.U16(t, s + 2);
        int lo = 0, hi = count - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            uint tg = R.U32(t, s + 4 + (mid * 6));
            if (tag < tg)
            {
                hi = mid - 1;
            }
            else if (tag > tg)
            {
                lo = mid + 1;
            }
            else
            {
                return mid;
            }
        }
        return -1;
    }

    /// <summary>Feature indices of a LangSys (empty when <paramref name="langSys"/> is 0).</summary>
    public void LangSysFeatures(int langSys, out int requiredIndex, List<int> features)
    {
        features.Clear();
        requiredIndex = NoFeatureIndex;
        if (langSys == 0)
        {
            return;
        }
        ReadOnlySpan<byte> t = Table;
        requiredIndex = R.U16(t, langSys + 2);
        int count = R.U16(t, langSys + 4);
        for (int i = 0; i < count; i++)
        {
            features.Add(R.U16(t, langSys + 6 + (i * 2)));
        }
    }

    /// <summary>The Feature table to use for <paramref name="featureIndex"/> under a FeatureVariations record.</summary>
    public int FeatureVariationOffset(int featureIndex, uint variationsIndex)
    {
        if (variationsIndex != NoVariationsIndex && Version >= 0x00010001 && FeatureVariations > 0)
        {
            ReadOnlySpan<byte> t = Table;
            int fv = FeatureVariations;
            uint count = R.U32(t, fv + 4);
            if (variationsIndex < count)
            {
                int subst = (int)R.U32(t, fv + 8 + ((int)variationsIndex * 8) + 4);
                if (subst != 0)
                {
                    subst += fv;
                    int n = R.U16(t, subst + 4);
                    int lo = 0, hi = n - 1;
                    while (lo <= hi)
                    {
                        int mid = (lo + hi) >>> 1;
                        int rec = subst + 6 + (mid * 6);
                        int fi = R.U16(t, rec);
                        if (featureIndex < fi)
                        {
                            hi = mid - 1;
                        }
                        else if (featureIndex > fi)
                        {
                            lo = mid + 1;
                        }
                        else
                        {
                            int o = (int)R.U32(t, rec + 2);
                            return o == 0 ? 0 : subst + o;
                        }
                    }
                }
            }
        }
        return FeatureOffset(featureIndex);
    }

    public void FeatureLookups(int featureIndex, uint variationsIndex, List<int> lookups)
    {
        lookups.Clear();
        int f = FeatureVariationOffset(featureIndex, variationsIndex);
        if (f == 0)
        {
            return;
        }
        ReadOnlySpan<byte> t = Table;
        int count = R.U16(t, f + 2);
        for (int i = 0; i < count; i++)
        {
            lookups.Add(R.U16(t, f + 4 + (i * 2)));
        }
    }

    /// <summary>
    /// The <c>Array32Of&lt;LookupVariationRecord&gt;</c> of FeatureVariations 1.1 (after the
    /// FeatureVariationRecords), or 0 (<c>FeatureVariations::get_lookup_variation_records</c>).
    /// </summary>
    private int LookupVariationRecords
    {
        get
        {
            if (FeatureVariations == 0)
            {
                return 0;
            }
            ReadOnlySpan<byte> t = Table;
            int fv = FeatureVariations;
            uint version = R.U32(t, fv);
            if (version >> 16 != 1 || version < 0x00010001)
            {
                return 0;
            }
            long p = fv + 8 + ((long)R.U32(t, fv + 4) * 8);
            return p + 4 <= t.Length ? (int)p : 0;
        }
    }

    private int[]? _lookupConditions;

    /// <summary>
    /// The distinct non-null conditions of the lookup variation records (absolute offsets), in the
    /// order <c>FeatureVariations::collect_lookup_conditions</c> visits them.
    /// </summary>
    private int[] LookupConditions
    {
        get
        {
            int[]? cached = Volatile.Read(ref _lookupConditions);
            if (cached is not null)
            {
                return cached;
            }
            var result = new List<int>();
            int lvr = LookupVariationRecords;
            if (lvr != 0)
            {
                ReadOnlySpan<byte> t = Table;
                int fv = FeatureVariations;
                uint count = R.U32(t, lvr);
                var visitedTables = new HashSet<uint>();
                var visited = new HashSet<int>();
                for (long i = 0; i < count && lvr + 4 + ((i + 1) * 6) <= t.Length; i++)
                {
                    uint offset = R.U32(t, lvr + 4 + (int)(i * 6) + 2);
                    if (offset == 0 || !visitedTables.Add(offset))
                    {
                        continue;
                    }
                    int flt = FeatureLookupsTable(fv, offset);
                    if (flt == 0)
                    {
                        continue;
                    }
                    uint records = R.U32(t, flt + 6);
                    for (long j = 0; j < records && flt + 10 + ((j + 1) * 8) <= t.Length; j++)
                    {
                        uint c = R.U32(t, flt + 10 + (int)(j * 8));
                        if (c != 0 && (long)flt + c < t.Length && visited.Add(flt + (int)c))
                        {
                            result.Add(flt + (int)c);
                        }
                    }
                }
            }
            Interlocked.CompareExchange(ref _lookupConditions, [.. result], null);
            return _lookupConditions!;
        }
    }

    /// <summary>A FeatureLookupsTable at <paramref name="offset"/> from FeatureVariations, or 0 when it is not version 1.</summary>
    private int FeatureLookupsTable(int fv, uint offset)
    {
        ReadOnlySpan<byte> t = Table;
        long flt = fv + (long)offset;
        if (offset == 0 || flt + 10 > t.Length || R.U16(t, (int)flt) != 1)
        {
            return 0;
        }
        return (int)flt;
    }

    /// <summary>
    /// Which lookup-variation conditions hold at <paramref name="coords"/>, as the shape-plan key
    /// (<c>hb_ot_shape_plan_key_t::lookup_conditions</c>, there a sorted list of the true conditions):
    /// bit i is condition i of <see cref="LookupConditions"/>; past 64 conditions the rest are hashed in.
    /// </summary>
    public ulong LookupConditionState(ReadOnlySpan<int> coords, Gdef gdef)
    {
        int[] conditions = LookupConditions;
        if (conditions.Length == 0)
        {
            return 0;
        }
        ReadOnlySpan<byte> t = Table;
        ulong state = 0;
        for (int i = 0; i < conditions.Length; i++)
        {
            if (ConditionMatches(t, conditions[i], coords, gdef, 0))
            {
                state = i < 64 ? state | (1ul << i) : System.Numerics.BitOperations.RotateLeft(state, 7) ^ (ulong)(i + 1) * 0x9E3779B97F4A7C15ul;
            }
        }
        return state;
    }

    /// <summary>
    /// The lookups of <paramref name="featureIndex"/> under a lookup variation record, sorted and
    /// without duplicates (<c>FeatureVariations::get_lookup_variations</c>); false when no record
    /// names the feature and its lookups are the (possibly substituted) Feature's.
    /// </summary>
    public bool GetLookupVariations(int featureIndex, uint variationsIndex, ReadOnlySpan<int> coords, Gdef gdef, List<int> lookups)
    {
        int lvr = LookupVariationRecords;
        if (lvr == 0)
        {
            return false;
        }
        ReadOnlySpan<byte> t = Table;
        uint count = R.U32(t, lvr);
        for (long i = 0; i < count && lvr + 4 + ((i + 1) * 6) <= t.Length; i++)
        {
            int rec = lvr + 4 + (int)(i * 6);
            if (R.U16(t, rec) != featureIndex)
            {
                continue;
            }
            lookups.Clear();
            int flt = FeatureLookupsTable(FeatureVariations, R.U32(t, rec + 2));
            if (flt == 0)
            {
                // A null or broken FeatureLookupsTable is the Null table: no default lookups, no records.
                return true;
            }
            if ((R.U16(t, flt + 4) & 1) != 0)
            {
                FeatureLookups(featureIndex, variationsIndex, lookups);
            }
            uint records = R.U32(t, flt + 6);
            for (long j = 0; j < records && flt + 10 + ((j + 1) * 8) <= t.Length; j++)
            {
                int r = flt + 10 + (int)(j * 8);
                uint c = R.U32(t, r);
                if (c != 0 && !ConditionMatches(t, (long)flt + c < t.Length ? flt + (int)c : -1, coords, gdef, 0))
                {
                    continue;
                }
                uint l = R.U32(t, r + 4);
                if (l == 0 || (long)flt + l >= t.Length)
                {
                    continue;
                }
                int list = flt + (int)l;
                int n = R.U16(t, list);
                for (int k = 0; k < n; k++)
                {
                    lookups.Add(R.U16(t, list + 2 + (k * 2)));
                }
            }
            lookups.Sort();
            int w = 0;
            for (int k = 0; k < lookups.Count; k++)
            {
                if (w == 0 || lookups[k] != lookups[w - 1])
                {
                    lookups[w++] = lookups[k];
                }
            }
            lookups.RemoveRange(w, lookups.Count - w);
            return true;
        }
        return false;
    }

    /// <summary>The first FeatureVariations record whose conditions match <paramref name="coords"/>.</summary>
    public uint FindVariationsIndex(ReadOnlySpan<int> coords, Gdef gdef)
    {
        if (FeatureVariations == 0)
        {
            return NoVariationsIndex;
        }
        ReadOnlySpan<byte> t = Table;
        int fv = FeatureVariations;
        uint count = R.U32(t, fv + 4);
        for (uint i = 0; i < count; i++)
        {
            int cs = (int)R.U32(t, fv + 8 + ((int)i * 8));
            if (ConditionSetMatches(t, cs == 0 ? 0 : fv + cs, coords, gdef))
            {
                return i;
            }
        }
        return NoVariationsIndex;
    }

    private static bool ConditionSetMatches(ReadOnlySpan<byte> t, int cs, ReadOnlySpan<int> coords, Gdef gdef)
    {
        if (cs == 0)
        {
            return true;
        }
        int n = R.U16(t, cs);
        for (int i = 0; i < n; i++)
        {
            int c = (int)R.U32(t, cs + 2 + (i * 4));
            if (!ConditionMatches(t, c == 0 ? 0 : cs + c, coords, gdef, 0))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary><c>Condition::evaluate</c>; <paramref name="c"/> 0 is a null offset (the nil condition, true).</summary>
    private static bool ConditionMatches(ReadOnlySpan<byte> t, int c, ReadOnlySpan<int> coords, Gdef gdef, int depth)
    {
        if (depth > 64)
        {
            return false;
        }
        if (c == 0)
        {
            // A null condition offset resolves to the nil Condition, whose reserved format 0 is True.
            return true;
        }
        switch (R.U16(t, c))
        {
            case 0:
                return true;
            case 1:
            {
                int axis = R.U16(t, c + 2);
                int coord = axis < coords.Length ? coords[axis] : 0;
                return R.I16(t, c + 4) <= coord && coord <= R.I16(t, c + 6);
            }
            case 2:
            {
                // ConditionValue: default value + delta must be > 0.
                int value = R.I16(t, c + 2);
                uint varIdx = R.U32(t, c + 4);
                float delta = gdef.HasData ? ItemVariationStore.GetDelta(gdef.Table, gdef.VarStore, varIdx, coords) : 0;
                return value + (double)delta > 0;
            }
            case 3:
            {
                int n = R.U8(t, c + 2);
                for (int i = 0; i < n; i++)
                {
                    int o = (int)R.U24(t, c + 3 + (i * 3));
                    if (!ConditionMatches(t, o == 0 ? 0 : c + o, coords, gdef, depth + 1))
                    {
                        return false;
                    }
                }
                return true;
            }
            case 4:
            {
                int n = R.U8(t, c + 2);
                for (int i = 0; i < n; i++)
                {
                    int o = (int)R.U24(t, c + 3 + (i * 3));
                    if (ConditionMatches(t, o == 0 ? 0 : c + o, coords, gdef, depth + 1))
                    {
                        return true;
                    }
                }
                return false;
            }
            case 5:
            {
                int o = (int)R.U24(t, c + 2);
                return !ConditionMatches(t, o == 0 ? 0 : c + o, coords, gdef, depth + 1);
            }
            default:
                return false;
        }
    }

    /// <summary>The resolved lookup at <paramref name="index"/> (cached).</summary>
    public LookupInfo? GetLookup(int index)
    {
        if ((uint)index >= (uint)_lookups.Length)
        {
            return null;
        }
        LookupInfo? info = Volatile.Read(ref _lookups[index]);
        if (info is not null)
        {
            return info;
        }
        info = BuildLookup(index);
        Interlocked.CompareExchange(ref _lookups[index], info, null);
        return _lookups[index];
    }

    private LookupInfo BuildLookup(int index)
    {
        ReadOnlySpan<byte> t = Table;
        int o = R.U16(t, LookupList + 2 + (index * 2));
        var info = new LookupInfo();
        if (o == 0)
        {
            return info;
        }
        int l = LookupList + o;
        info.Type = R.U16(t, l);
        uint flag = R.U16(t, l + 2);
        int count = R.U16(t, l + 4);
        info.Props = flag;
        if ((flag & LookupFlag.UseMarkFilteringSet) != 0)
        {
            info.Props |= (uint)R.U16(t, l + 6 + (count * 2)) << 16;
        }
        int extType = IsGsub ? 7 : 9;
        var subs = new List<int>(count);
        var types = new List<int>(count);
        for (int i = 0; i < count; i++)
        {
            int so = R.U16(t, l + 6 + (i * 2));
            int sub = so == 0 ? 0 : l + so;
            int type = info.Type;
            if (type == extType && sub != 0)
            {
                // ExtensionFormat1: format, extensionLookupType, extensionOffset (32-bit).
                if (R.U16(t, sub) == 1)
                {
                    type = R.U16(t, sub + 2);
                    uint ext = R.U32(t, sub + 4);
                    sub = ext == 0 || type == extType ? 0 : sub + (int)ext;
                }
                else
                {
                    sub = 0;
                }
            }
            subs.Add(sub);
            types.Add(type);
        }
        info.Subtables = [.. subs];
        info.SubtableTypes = [.. types];
        info.SubtableDigests = new SetDigest[subs.Count];
        for (int i = 0; i < subs.Count; i++)
        {
            info.SubtableDigests[i] = SubtableDigest(t, subs[i], types[i]);
            info.Digest.Union(info.SubtableDigests[i]);
        }
        return info;
    }

    /// <summary>
    /// The digest of the coverage that the subtable's first glyph must be in (its <c>get_coverage</c>);
    /// a glyph outside it cannot start a match, so the subtable is skipped without side effects.
    /// </summary>
    private SetDigest SubtableDigest(ReadOnlySpan<byte> t, int sub, int type)
    {
        var digest = default(SetDigest);
        if (sub == 0 || sub + 2 > t.Length)
        {
            return digest;
        }
        int format = R.U16(t, sub);
        int coverage;
        bool contextual = IsGsub ? type is 5 or 6 : type is 7 or 8;
        bool chain = IsGsub ? type == 6 : type == 8;
        if (contextual && format == 3)
        {
            if (!chain)
            {
                // ContextFormat3: format, glyphCount, lookupCount, coverage[glyphCount].
                coverage = R.U16(t, sub + 2) == 0 ? 0 : R.U16(t, sub + 6);
            }
            else
            {
                // ChainContextFormat3: format, backtrack[], input[], lookahead[].
                int backtrackCount = R.U16(t, sub + 2);
                int inputAt = sub + 4 + (backtrackCount * 2);
                coverage = R.U16(t, inputAt) == 0 ? 0 : R.U16(t, inputAt + 2);
            }
        }
        else if (contextual && format is not (1 or 2))
        {
            return digest;
        }
        else
        {
            coverage = R.U16(t, sub + 2);
        }
        if (coverage == 0)
        {
            return digest;
        }
        Coverage.CollectDigest(t, sub + coverage, ref digest);
        return digest;
    }

    /// <summary>The <c>rvrn</c>-aware required feature tag of a LangSys.</summary>
    public bool GetRequiredFeature(int scriptIndex, int languageIndex, out int featureIndex, out uint featureTag)
    {
        int ls = LangSysOffset(scriptIndex, languageIndex);
        featureIndex = ls == 0 ? NoFeatureIndex : R.U16(Table, ls + 2);
        featureTag = FeatureTag(featureIndex);
        return featureIndex != NoFeatureIndex;
    }

    /// <summary>Finds a feature by tag in a LangSys (<c>hb_ot_layout_language_find_feature</c>).</summary>
    public bool LanguageFindFeature(int scriptIndex, int languageIndex, uint tag, out int featureIndex)
    {
        int ls = LangSysOffset(scriptIndex, languageIndex);
        featureIndex = NoFeatureIndex;
        if (ls == 0)
        {
            return false;
        }
        ReadOnlySpan<byte> t = Table;
        int count = R.U16(t, ls + 4);
        for (int i = 0; i < count; i++)
        {
            int fi = R.U16(t, ls + 6 + (i * 2));
            if (FeatureTag(fi) == tag)
            {
                featureIndex = fi;
                return true;
            }
        }
        return false;
    }

    /// <summary>Finds a feature by tag in the whole FeatureList (<c>hb_ot_layout_table_find_feature</c>).</summary>
    public bool TableFindFeature(uint tag, out int featureIndex)
    {
        int n = FeatureCount;
        for (int i = 0; i < n; i++)
        {
            if (FeatureTag(i) == tag)
            {
                featureIndex = i;
                return true;
            }
        }
        featureIndex = NoFeatureIndex;
        return false;
    }
}
