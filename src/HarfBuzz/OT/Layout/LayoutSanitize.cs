// Port of the sanitize methods of hb-ot-layout-common.hh, hb-ot-layout-gsubgpos.hh,
// OT/Layout/{Common,GSUB,GPOS,GDEF}/*.hh: GSUB, GPOS and GDEF are sanitized when the face loads
// them (GSUBGPOS::accelerator_t with lazy_some_gpos, GDEF::accelerator_t); a table that fails reads
// as empty. HarfBuzz 15.2 sanitizes without edits, so one bad offset rejects the whole table.
// The beyond-64k (MediumTypes) subtable formats and the version 1.2 / GDEF 1.4 lists are sanitized as the
// same templates with their field sizes.
namespace HarfBuzz.OT.Layout;

internal static partial class LayoutSanitize
{
    private const int MaxNestingLevel = 64; // HB_MAX_NESTING_LEVEL
    private const int SetDigestSize = 24; // sizeof (hb_set_digest_t): three uint64 masks
    private const int RuleSetDigestSize = 8; // sizeof (hb_ot_layout_ruleset_digest_t)

    // GSUB/GPOS lookup types
    private const int GsubExtension = 7, GposExtension = 9;

    /// <summary><c>GSUB::sanitize</c> / <c>GPOS::sanitize</c> (<c>GSUBGPOS::sanitize&lt;TLookup&gt;</c>).</summary>
    public static bool SanitizeGsubGpos(ReadOnlySpan<byte> table, bool gsub) => SanitizeGsubGpos(table, gsub, lazySomeGpos: true);

    /// <summary>
    /// <see cref="SanitizeGsubGpos(ReadOnlySpan{byte}, bool)"/>; with <paramref name="lazySomeGpos"/> false (as the
    /// subsetter sanitizes, <c>lazy_some_gpos</c> unset) GPOS value devices and anchors are checked too.
    /// </summary>
    public static bool SanitizeGsubGpos(ReadOnlySpan<byte> table, bool gsub, bool lazySomeGpos)
    {
        if (table.IsEmpty)
        {
            return true;
        }
        var c = new Sanitizer(table) { LazySomeGpos = lazySomeGpos };
        if (!c.CheckStruct(0, 4) || c.U16(0) != 1)
        {
            return false;
        }
        uint version = c.U32(0);
        long size = 10 + (version >= 0x00010001 ? 4 : 0) + (version >= 0x00010002 ? 12 : 0);
        if (!c.CheckRange(0, size))
        {
            return false;
        }
        bool scriptListOk = Offset16(ref c, 4, 0, static (ref Sanitizer c, long p) => ScriptList(ref c, p));
        bool featureListOk = Offset16(ref c, 6, 0, static (ref Sanitizer c, long p) => FeatureList(ref c, p));
        bool lookupListOk = Offset16(ref c, 8, 0, gsub ? static (ref Sanitizer c, long p) => LookupList(ref c, p, true)
            : static (ref Sanitizer c, long p) => LookupList(ref c, p, false));
        long featureList = c.U16(6);
        if (version >= 0x00010002)
        {
            // scriptList2/featureList2/lookupList2 (beyond 64k): 32-bit offsets that replace the 16-bit lists when set;
            // LookupList2's lookup offsets are 32-bit.
            if (c.U32(14) != 0)
            {
                scriptListOk = Offset32(ref c, 14, 0, static (ref Sanitizer c, long p) => ScriptList(ref c, p));
            }
            if (c.U32(18) != 0)
            {
                featureListOk = Offset32(ref c, 18, 0, static (ref Sanitizer c, long p) => FeatureList(ref c, p));
                featureList = c.U32(18);
            }
            if (c.U32(22) != 0)
            {
                lookupListOk = Offset32(ref c, 22, 0, gsub ? static (ref Sanitizer c, long p) => LookupList(ref c, p, true, 4)
                    : static (ref Sanitizer c, long p) => LookupList(ref c, p, false, 4));
            }
        }
        if (!(scriptListOk && featureListOk && lookupListOk))
        {
            return false;
        }
        if (version >= 0x00010001)
        {
            long fv = c.U32(10);
            if (fv != 0 && !FeatureVariations(ref c, fv, featureList))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary><c>GDEF::sanitize</c>.</summary>
    public static bool SanitizeGdef(ReadOnlySpan<byte> table)
    {
        if (table.IsEmpty)
        {
            return true;
        }
        var c = new Sanitizer(table);
        if (!c.CheckStruct(0, 4) || c.U16(0) != 1)
        {
            return false;
        }
        uint version = c.U32(0);
        long size = 12 + (version >= 0x00010002 ? 2 : 0) + (version >= 0x00010003 ? 4 : 0) + (version >= 0x00010004 ? 20 : 0);
        if (!c.CheckRange(0, size))
        {
            return false;
        }
        bool glyphClassDefOk = Offset16(ref c, 4, 0, static (ref Sanitizer c, long p) => ClassDef(ref c, p));
        bool attachListOk = Offset16(ref c, 6, 0, static (ref Sanitizer c, long p) => AttachList(ref c, p));
        bool ligCaretListOk = Offset16(ref c, 8, 0, static (ref Sanitizer c, long p) => LigCaretList(ref c, p, 2));
        bool markAttachClassDefOk = Offset16(ref c, 10, 0, static (ref Sanitizer c, long p) => ClassDef(ref c, p));
        bool markGlyphSetsOk = version < 0x00010002 || Offset16(ref c, 12, 0, static (ref Sanitizer c, long p) => MarkGlyphSets(ref c, p));
        if (version >= 0x00010004)
        {
            // Beyond 64k: 32-bit offsets that replace the 16-bit ones when set (LigCaretList2 is LigCaretList<MediumTypes>).
            if (c.U32(18) != 0)
            {
                glyphClassDefOk = Offset32(ref c, 18, 0, static (ref Sanitizer c, long p) => ClassDef(ref c, p));
            }
            if (c.U32(22) != 0)
            {
                attachListOk = Offset32(ref c, 22, 0, static (ref Sanitizer c, long p) => AttachList(ref c, p));
            }
            if (c.U32(26) != 0)
            {
                ligCaretListOk = Offset32(ref c, 26, 0, static (ref Sanitizer c, long p) => LigCaretList(ref c, p, 3));
            }
            if (c.U32(30) != 0)
            {
                markAttachClassDefOk = Offset32(ref c, 30, 0, static (ref Sanitizer c, long p) => ClassDef(ref c, p));
            }
            if (c.U32(34) != 0)
            {
                markGlyphSetsOk = Offset32(ref c, 34, 0, static (ref Sanitizer c, long p) => MarkGlyphSets(ref c, p));
            }
        }
        return glyphClassDefOk && attachListOk && ligCaretListOk && markAttachClassDefOk && markGlyphSetsOk
            && (version < 0x00010003 || Offset32(ref c, 14, 0, static (ref Sanitizer c, long p) => ItemVariationStore(ref c, p)));
    }

    internal delegate bool Check(ref Sanitizer c, long p);

    // ---- hb-open-type primitives ----

    /// <summary><c>Offset16To&lt;T&gt;::sanitize (c, base)</c>: null is fine.</summary>
    private static bool Offset16(ref Sanitizer c, long field, long @base, Check check)
    {
        if (!c.CheckStruct(field, 2))
        {
            return false;
        }
        uint o = c.U16(field);
        return o == 0 || check(ref c, @base + o);
    }

    private static bool Offset24(ref Sanitizer c, long field, long @base, Check check)
    {
        if (!c.CheckStruct(field, 3))
        {
            return false;
        }
        uint o = c.U24(field);
        return o == 0 || check(ref c, @base + o);
    }

    internal static bool Offset32(ref Sanitizer c, long field, long @base, Check check)
    {
        if (!c.CheckStruct(field, 4))
        {
            return false;
        }
        uint o = c.U32(field);
        return o == 0 || check(ref c, @base + o);
    }

    /// <summary><c>Array16Of&lt;T&gt;::sanitize_shallow</c>.</summary>
    internal static bool Array16(ref Sanitizer c, long p, int itemSize) =>
        c.CheckStruct(p, 2) && c.CheckRange(p + 2, (long)c.U16(p) * itemSize);

    private static bool Array24(ref Sanitizer c, long p, int itemSize) =>
        c.CheckStruct(p, 3) && c.CheckRange(p + 3, (long)c.U24(p) * itemSize);

    internal static bool Array32(ref Sanitizer c, long p, int itemSize) =>
        c.CheckStruct(p, 4) && c.CheckArray(p + 4, c.U32(p), itemSize);

    /// <summary><c>Array16OfOffset16To&lt;T&gt;::sanitize (c, base)</c>.</summary>
    private static bool OffsetArray16(ref Sanitizer c, long p, long @base, Check check)
    {
        if (!Array16(ref c, p, 2))
        {
            return false;
        }
        int count = c.U16(p);
        for (int i = 0; i < count; i++)
        {
            if (!Offset16(ref c, p + 2 + (i * 2L), @base, check))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary><c>Array16Of&lt;Offset32To&lt;T&gt;&gt;::sanitize (c, base)</c>.</summary>
    internal static bool Offset32Array16(ref Sanitizer c, long p, long @base, Check check)
    {
        if (!Array16(ref c, p, 4))
        {
            return false;
        }
        int count = c.U16(p);
        for (int i = 0; i < count; i++)
        {
            if (!Offset32(ref c, p + 2 + (i * 4L), @base, check))
            {
                return false;
            }
        }
        return true;
    }

    // ---- Coverage, ClassDef, Device ----

    public static bool Coverage(ref Sanitizer c, long p)
    {
        if (!c.CheckStruct(p, 2))
        {
            return false;
        }
        return c.U16(p) switch
        {
            1 => Array16(ref c, p + 2, 2),
            2 => Array16(ref c, p + 2, 6),
            3 => Array24(ref c, p + 2, 3),
            4 => Array24(ref c, p + 2, 9),
            _ => true,
        };
    }

    private static bool ClassDef(ref Sanitizer c, long p)
    {
        if (!c.CheckStruct(p, 2))
        {
            return false;
        }
        return c.U16(p) switch
        {
            1 => c.CheckStruct(p, 6) && Array16(ref c, p + 4, 2),
            2 => Array16(ref c, p + 2, 6),
            3 => c.CheckStruct(p, 8) && Array24(ref c, p + 5, 3),
            4 => Array24(ref c, p + 2, 8),
            _ => true,
        };
    }

    private static bool Device(ref Sanitizer c, long p)
    {
        if (!c.CheckStruct(p + 4, 2))
        {
            return false;
        }
        uint format = c.U16(p + 4);
        switch (format)
        {
            case 1 or 2 or 3:
            {
                // HintingDevice::get_size
                uint start = c.U16(p), end = c.U16(p + 2);
                long size = start > end ? 6 : 2 * (4 + ((end - start) >> (int)(4 - format)));
                return c.CheckStruct(p, 6) && c.CheckRange(p, size);
            }
            case 0x8000:
                return c.CheckStruct(p, 6);
            default:
                return true;
        }
    }

    // ---- ScriptList, FeatureList, LookupList ----

    /// <summary><c>RecordArrayOf&lt;T&gt;::sanitize (c, base)</c>: records of (tag, Offset16To&lt;T&gt;).</summary>
    private static bool RecordArray(ref Sanitizer c, long p, long @base, bool feature)
    {
        if (!Array16(ref c, p, 6))
        {
            return false;
        }
        int count = c.U16(p);
        for (int i = 0; i < count; i++)
        {
            long record = p + 2 + (i * 6L);
            if (!c.CheckStruct(record, 6) || !c.CheckStruct(record + 4, 2))
            {
                return false;
            }
            uint o = c.U16(record + 4);
            if (o != 0 && !(feature ? Feature(ref c, @base + o, c.U32(record)) : Script(ref c, @base + o)))
            {
                return false;
            }
        }
        return true;
    }

    private static bool ScriptList(ref Sanitizer c, long p) => RecordArray(ref c, p, p, feature: false);

    private static bool Script(ref Sanitizer c, long p) =>
        Offset16(ref c, p, p, static (ref Sanitizer c, long p) => LangSys(ref c, p)) && LangSysArray(ref c, p + 2, p);

    private static bool LangSysArray(ref Sanitizer c, long p, long @base)
    {
        if (!Array16(ref c, p, 6))
        {
            return false;
        }
        int count = c.U16(p);
        for (int i = 0; i < count; i++)
        {
            long record = p + 2 + (i * 6L);
            if (!c.CheckStruct(record, 6) || !Offset16(ref c, record + 4, @base, static (ref Sanitizer c, long p) => LangSys(ref c, p)))
            {
                return false;
            }
        }
        return true;
    }

    private static bool LangSys(ref Sanitizer c, long p) => c.CheckStruct(p, 6) && Array16(ref c, p + 4, 2);

    private static bool FeatureList(ref Sanitizer c, long p) => RecordArray(ref c, p, p, feature: true);

    private static bool Feature(ref Sanitizer c, long p, uint tag)
    {
        if (!c.CheckStruct(p, 4) || !c.CheckStruct(p, 2))
        {
            return false;
        }
        uint o = c.U16(p);
        return (o == 0 || FeatureParams(ref c, p + o, tag)) && Array16(ref c, p + 2, 2);
    }

    private static bool FeatureParams(ref Sanitizer c, long p, uint tag)
    {
        if (tag == 0x73697A65) // 'size'
        {
            // FeatureParamsSize::sanitize
            if (!c.CheckStruct(p, 10))
            {
                return false;
            }
            uint designSize = c.U16(p), subfamilyId = c.U16(p + 2), subfamilyNameId = c.U16(p + 4);
            uint rangeStart = c.U16(p + 6), rangeEnd = c.U16(p + 8);
            if (designSize == 0)
            {
                return false;
            }
            if (subfamilyId == 0 && subfamilyNameId == 0 && rangeStart == 0 && rangeEnd == 0)
            {
                return true;
            }
            return !(designSize < rangeStart || designSize > rangeEnd || subfamilyNameId < 256 || subfamilyNameId > 32767);
        }
        if ((tag & 0xFFFF0000u) == 0x73730000) // ssXX
        {
            return c.CheckStruct(p, 4); // FeatureParamsStylisticSet
        }
        if ((tag & 0xFFFF0000u) == 0x63760000) // cvXX
        {
            return c.CheckStruct(p, 14) && Array16(ref c, p + 12, 3); // FeatureParamsCharacterVariants
        }
        return true;
    }

    /// <summary><c>List16OfOffsetTo&lt;Lookup, HBUINT16/HBUINT32&gt;</c>: <paramref name="offSize"/>-byte lookup offsets.</summary>
    private static bool LookupList(ref Sanitizer c, long p, bool gsub, int offSize = 2)
    {
        if (!Array16(ref c, p, offSize))
        {
            return false;
        }
        int count = c.U16(p);
        for (int i = 0; i < count; i++)
        {
            long field = p + 2 + (i * (long)offSize);
            if (!c.CheckStruct(field, offSize))
            {
                return false;
            }
            uint o = offSize == 2 ? c.U16(field) : c.U32(field);
            if (o != 0 && !Lookup(ref c, p + o, gsub))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary><c>Lookup::sanitize&lt;TSubTable&gt;</c>.</summary>
    private static bool Lookup(ref Sanitizer c, long p, bool gsub)
    {
        if (!(c.CheckStruct(p, 6) && Array16(ref c, p + 4, 2)))
        {
            return false;
        }
        int subtables = c.U16(p + 4);
        if (!c.VisitSubtables(subtables))
        {
            return false;
        }
        if ((c.U16(p + 2) & LookupFlag.UseMarkFilteringSet) != 0 && !c.CheckStruct(p + 6 + (subtables * 2L), 2))
        {
            return false;
        }
        // get_subtables<TSubTable> ().sanitize (c, this, get_type ())
        if (!Array16(ref c, p + 4, 2))
        {
            return false;
        }
        int type = c.U16(p);
        for (int i = 0; i < subtables; i++)
        {
            long field = p + 6 + (i * 2L);
            if (!c.CheckStruct(field, 2))
            {
                return false;
            }
            uint o = c.U16(field);
            if (o != 0 && !(gsub ? SubstSubtable(ref c, p + o, type) : PosSubtable(ref c, p + o, type)))
            {
                return false;
            }
        }
        if (type == (gsub ? GsubExtension : GposExtension))
        {
            // All subtables of an Extension lookup must have the same type.
            uint first = ExtensionType(ref c, p, 0);
            for (int i = 1; i < subtables; i++)
            {
                if (ExtensionType(ref c, p, i) != first)
                {
                    return false;
                }
            }
        }
        return true;
    }

    private static uint ExtensionType(ref Sanitizer c, long lookup, int i)
    {
        uint o = c.U16(lookup + 6 + (i * 2L));
        return o == 0 || c.U16(lookup + o) != 1 ? 0u : c.U16(lookup + o + 2);
    }

    // ---- Subtables ----
    // The beyond-64k (MediumTypes) formats are the same templates as the 16-bit ones with other field sizes:
    // w is Types::size (glyph ids, Types::HBUINT, Types::Offset: 2 or 3), l is Types::LOffset's (2 or 4).

    /// <summary>An offset of <paramref name="size"/> bytes (2, 3 or 4) at <paramref name="field"/>; null is fine.</summary>
    private static bool OffsetN(ref Sanitizer c, long field, long @base, int size, Check check) => size switch
    {
        2 => Offset16(ref c, field, @base, check),
        3 => Offset24(ref c, field, @base, check),
        _ => Offset32(ref c, field, @base, check),
    };

    /// <summary><c>ArrayOf&lt;T, LenType&gt;::sanitize_shallow</c> with a <paramref name="countSize"/>-byte count (2 or 3).</summary>
    private static bool ArrayN(ref Sanitizer c, long p, int countSize, int itemSize) =>
        countSize == 2 ? Array16(ref c, p, itemSize) : Array24(ref c, p, itemSize);

    private static uint CountN(ref Sanitizer c, long p, int countSize) => countSize == 2 ? c.U16(p) : c.U24(p);

    /// <summary><c>ArrayOf&lt;OffsetTo&lt;T&gt;&gt;::sanitize (c, base)</c>: a <paramref name="countSize"/>-byte count of <paramref name="offSize"/>-byte offsets.</summary>
    private static bool OffsetArrayN(ref Sanitizer c, long p, int countSize, int offSize, long @base, Check check)
    {
        if (!ArrayN(ref c, p, countSize, offSize))
        {
            return false;
        }
        uint count = CountN(ref c, p, countSize);
        for (uint i = 0; i < count; i++)
        {
            if (!OffsetN(ref c, p + countSize + (i * (long)offSize), @base, offSize, check))
            {
                return false;
            }
        }
        return true;
    }

    private static bool Cov(ref Sanitizer c, long field, long @base, int size = 2) =>
        OffsetN(ref c, field, @base, size, static (ref Sanitizer c, long p) => Coverage(ref c, p));

    private static bool Cd(ref Sanitizer c, long field, long @base, int size = 2) =>
        OffsetN(ref c, field, @base, size, static (ref Sanitizer c, long p) => ClassDef(ref c, p));

    /// <summary>
    /// A subtable's format as its 16-bit counterpart and its field sizes; 0 for formats without a sanitizer of their
    /// own (they pass). See <see cref="GsubGpos.SubtableFormat(bool, ReadOnlySpan{byte}, int, int, out bool)"/>.
    /// </summary>
    private static int Format(ref Sanitizer c, long p, bool gsub, int type, out int w, out int l)
    {
        int format = GsubGpos.SubtableFormat(gsub, c.Data, p is > 0 and <= int.MaxValue ? (int)p : 0, type, out bool medium);
        w = medium ? 3 : 2;
        l = medium ? 4 : 2;
        return format;
    }

    private static bool SubstSubtable(ref Sanitizer c, long p, int type)
    {
        if (type is >= 1 and <= 8 && type != GsubExtension && !c.CheckStruct(p, 2))
        {
            return false;
        }
        switch (type)
        {
            case 1: // SingleSubst
                return Format(ref c, p, true, 1, out int w, out int l) switch
                {
                    1 => c.CheckStruct(p, 2 + l + w) && Cov(ref c, p + 2, p, l),
                    2 => Cov(ref c, p + 2, p, l) && ArrayN(ref c, p + 2 + l, w, w),
                    _ => true,
                };
            case 2 or 3: // MultipleSubst (Sequence), AlternateSubst (AlternateSet): Array16Of<Types::HBGlyphID>
                if (Format(ref c, p, true, type, out w, out l) != 1)
                {
                    return true;
                }
                return Cov(ref c, p + 2, p, l) && OffsetArrayN(ref c, p + 2 + l, w, w, p, w == 2
                    ? static (ref Sanitizer c, long s) => Array16(ref c, s, 2)
                    : static (ref Sanitizer c, long s) => Array16(ref c, s, 3));
            case 4: // LigatureSubst
                if (Format(ref c, p, true, 4, out w, out l) != 1)
                {
                    return true;
                }
                return Cov(ref c, p + 2, p, l) && OffsetArrayN(ref c, p + 2 + l, w, w, p, w == 2
                    ? static (ref Sanitizer c, long s) => LigatureSet(ref c, s, 2)
                    : static (ref Sanitizer c, long s) => LigatureSet(ref c, s, 3));
            case 5:
                return Context(ref c, p, gsub: true);
            case 6:
                return ChainContext(ref c, p, gsub: true);
            case GsubExtension:
                return Extension(ref c, p, gsub: true);
            case 8: // ReverseChainSingleSubst
            {
                if (Format(ref c, p, true, 8, out w, out l) != 1)
                {
                    return true;
                }
                // coverage, backtrack, lookahead, then the substitutes.
                if (!(Cov(ref c, p + 2, p, l) && CoverageArray(ref c, p + 2 + l, p, w)))
                {
                    return false;
                }
                long lookahead = p + 2 + l + 2 + (c.U16(p + 2 + l) * (long)w);
                if (!CoverageArray(ref c, lookahead, p, w))
                {
                    return false;
                }
                return ArrayN(ref c, lookahead + 2 + (c.U16(lookahead) * (long)w), w, w);
            }
            default:
                return true;
        }
    }

    /// <summary><c>LigatureSet&lt;Types&gt;</c>: Array16Of offsets to Ligatures (ligGlyph, HeadlessArray16Of&lt;Types::HBGlyphID&gt;).</summary>
    private static bool LigatureSet(ref Sanitizer c, long p, int w) =>
        OffsetArrayN(ref c, p, 2, w, p, w == 2
            ? static (ref Sanitizer c, long l) => Ligature(ref c, l, 2)
            : static (ref Sanitizer c, long l) => Ligature(ref c, l, 3));

    private static bool Ligature(ref Sanitizer c, long l, int w) =>
        c.CheckStruct(l, w) && c.CheckStruct(l + w, 2) && (c.U16(l + w) == 0 || c.CheckRange(l + w + 2, (c.U16(l + w) - 1) * (long)w));

    /// <summary><c>Array16Of&lt;Types::OffsetTo&lt;Coverage&gt;&gt;::sanitize (c, base)</c>.</summary>
    private static bool CoverageArray(ref Sanitizer c, long p, long @base, int w = 2) =>
        OffsetArrayN(ref c, p, 2, w, @base, static (ref Sanitizer c, long q) => Coverage(ref c, q));

    private static bool CheckLookupCacheSize(ref Sanitizer c, uint count, int digestSize) =>
        count <= uint.MaxValue / (uint)digestSize && c.CheckOps((long)count * digestSize);

    private static bool Context(ref Sanitizer c, long p, bool gsub)
    {
        if (!c.CheckStruct(p, 2))
        {
            return false;
        }
        switch (Format(ref c, p, gsub, gsub ? 5 : 7, out int w, out int l))
        {
            case 1:
                // RuleSet<Types> is RuleSetOf<SmallTypes, Rule<Types>>: 16-bit rule offsets, Types::HBUINT glyphs.
                return Cov(ref c, p + 2, p, l) && OffsetArrayN(ref c, p + 2 + l, w, w, p, w == 2
                    ? static (ref Sanitizer c, long rs) => RuleSet(ref c, rs, 2, 2)
                    : static (ref Sanitizer c, long rs) => RuleSet(ref c, rs, 2, 3));
            case 2:
                // ClassRuleSet<Types> is RuleSetOf<Types, Rule<SmallTypes>>: Types::Offset rule offsets, 16-bit classes.
                return Cov(ref c, p + 2, p, l) && Cd(ref c, p + 2 + l, p, l)
                    && OffsetArrayN(ref c, p + 2 + (2 * l), w, w, p, w == 2
                        ? static (ref Sanitizer c, long rs) => RuleSet(ref c, rs, 2, 2)
                        : static (ref Sanitizer c, long rs) => RuleSet(ref c, rs, 3, 2))
                    && CheckLookupCacheSize(ref c, CountN(ref c, p + 2 + (2 * l), w), RuleSetDigestSize);
            case 3:
            {
                if (!c.CheckStruct(p, 6))
                {
                    return false;
                }
                int count = c.U16(p + 2);
                if (count == 0 || !c.CheckArray(p + 6, count, w))
                {
                    return false;
                }
                for (int i = 0; i < count; i++)
                {
                    if (!Cov(ref c, p + 6 + (i * (long)w), p, w))
                    {
                        return false;
                    }
                }
                return c.CheckArray(p + 6 + (count * (long)w), c.U16(p + 4), 4);
            }
            default:
                return true;
        }
    }

    /// <summary>
    /// <c>RuleSetOf</c>: an Array16Of of <paramref name="offSize"/>-byte offsets to Rules (inputCount, lookupCount,
    /// inputZ[inputCount - 1] of <paramref name="valueSize"/>-byte values, lookup records).
    /// </summary>
    private static bool RuleSet(ref Sanitizer c, long p, int offSize, int valueSize) =>
        OffsetArrayN(ref c, p, 2, offSize, p, valueSize == 2
            ? static (ref Sanitizer c, long r) => Rule(ref c, r, 2)
            : static (ref Sanitizer c, long r) => Rule(ref c, r, 3));

    private static bool Rule(ref Sanitizer c, long r, int w)
    {
        if (!c.CheckStruct(r, 4))
        {
            return false;
        }
        int inputCount = c.U16(r);
        return c.CheckRange(r + 4, ((long)w * (inputCount != 0 ? inputCount - 1 : 0)) + (4L * c.U16(r + 2)));
    }

    private static bool ChainContext(ref Sanitizer c, long p, bool gsub)
    {
        if (!c.CheckStruct(p, 2))
        {
            return false;
        }
        switch (Format(ref c, p, gsub, gsub ? 6 : 8, out int w, out int l))
        {
            case 1:
                // ChainRuleSet<Types> is ChainRuleSetOf<Types, ChainRule<Types>>.
                return Cov(ref c, p + 2, p, l) && OffsetArrayN(ref c, p + 2 + l, w, w, p, w == 2
                    ? static (ref Sanitizer c, long rs) => ChainRuleSet(ref c, rs, 2, 2)
                    : static (ref Sanitizer c, long rs) => ChainRuleSet(ref c, rs, 3, 3));
            case 2:
                // The rule set array is an Array16Of in both ChainContextFormat2 and 5; ChainClassRuleSet<Types> is
                // ChainRuleSetOf<Types, ChainRule<SmallTypes>> (16-bit classes).
                return Cov(ref c, p + 2, p, l) && Cd(ref c, p + 2 + l, p, l) && Cd(ref c, p + 2 + (2 * l), p, l) && Cd(ref c, p + 2 + (3 * l), p, l)
                    && OffsetArrayN(ref c, p + 2 + (4 * l), 2, w, p, w == 2
                        ? static (ref Sanitizer c, long rs) => ChainRuleSet(ref c, rs, 2, 2)
                        : static (ref Sanitizer c, long rs) => ChainRuleSet(ref c, rs, 3, 2))
                    && CheckLookupCacheSize(ref c, c.U16(p + 2 + (4 * l)), RuleSetDigestSize);
            case 3:
            {
                long backtrack = p + 2;
                if (!CoverageArray(ref c, backtrack, p))
                {
                    return false;
                }
                long input = backtrack + 2 + (c.U16(backtrack) * 2L);
                if (!CoverageArray(ref c, input, p) || c.U16(input) == 0)
                {
                    return false;
                }
                long lookahead = input + 2 + (c.U16(input) * 2L);
                if (!CoverageArray(ref c, lookahead, p))
                {
                    return false;
                }
                return Array16(ref c, lookahead + 2 + (c.U16(lookahead) * 2L), 4);
            }
            default:
                return true;
        }
    }

    /// <summary><c>ChainRuleSetOf</c>: an Array16Of of <paramref name="offSize"/>-byte offsets to ChainRules of <paramref name="valueSize"/>-byte values.</summary>
    private static bool ChainRuleSet(ref Sanitizer c, long p, int offSize, int valueSize) =>
        OffsetArrayN(ref c, p, 2, offSize, p, valueSize == 2
            ? static (ref Sanitizer c, long r) => ChainRule(ref c, r, 2)
            : static (ref Sanitizer c, long r) => ChainRule(ref c, r, 3));

    /// <summary><c>ChainRule::sanitize</c> ("hyper-optimized"): only the lengths, then the lookup records.</summary>
    private static bool ChainRule(ref Sanitizer c, long r, int w)
    {
        if (!c.CheckStruct(r, 2))
        {
            return false;
        }
        long input = r + 2 + (c.U16(r) * (long)w);
        if (!c.CheckStruct(input, 2))
        {
            return false;
        }
        int lenP1 = c.U16(input);
        long lookahead = input + 2 + ((lenP1 != 0 ? lenP1 - 1 : 0) * (long)w);
        if (!c.CheckStruct(lookahead, 2))
        {
            return false;
        }
        long lookup = lookahead + 2 + (c.U16(lookahead) * (long)w);
        return c.CheckOps(lookup - r) && Array16(ref c, lookup, 4);
    }

    private static bool Extension(ref Sanitizer c, long p, bool gsub)
    {
        if (!c.CheckStruct(p, 2))
        {
            return false;
        }
        if (c.U16(p) != 1)
        {
            return true;
        }
        // ExtensionFormat1::sanitize (from may_dispatch), then the extended subtable.
        int type = c.U16(p + 2);
        if (!c.CheckStruct(p, 8) || type == (gsub ? GsubExtension : GposExtension))
        {
            return false;
        }
        uint offset = c.U32(p + 4);
        if (offset == 0)
        {
            // A null extensionOffset is the Null subtable, whose format field lies outside the blob: may_dispatch
            // fails for every lookup type with formats (an unknown type dispatches to nothing and passes).
            return type is < 1 or > 8;
        }
        long sub = p + offset;
        return gsub ? SubstSubtable(ref c, sub, type) : PosSubtable(ref c, sub, type);
    }

    private static int ValueLen(uint format) => System.Numerics.BitOperations.PopCount(format & 0xFF);

    private static bool PosSubtable(ref Sanitizer c, long p, int type)
    {
        if (type is >= 1 and <= 8 && !c.CheckStruct(p, 2))
        {
            return false;
        }
        int format = Format(ref c, p, false, type, out int w, out int l);
        switch (type)
        {
            case 1: // SinglePos (value devices are checked lazily)
            {
                long vf = p + 2 + l;
                return format switch
                {
                    1 => c.CheckStruct(p, 4 + l) && Cov(ref c, p + 2, p, l) && c.CheckRange(vf + 2, ValueLen(c.U16(vf)) * 2L)
                        && (c.LazySomeGpos || ValueDevices(ref c, p, vf + 2, 1, 0, c.U16(vf))),
                    2 => c.CheckStruct(p, 4 + l + w) && Cov(ref c, p + 2, p, l) && SanitizeValues(ref c, vf + 2 + w, CountN(ref c, vf + 2, w), ValueLen(c.U16(vf)) * 2)
                        && (c.LazySomeGpos || ValueDevices(ref c, p, vf + 2 + w, CountN(ref c, vf + 2, w), ValueLen(c.U16(vf)) * 2, c.U16(vf))),
                    _ => true,
                };
            }
            case 2: // PairPos
            {
                long vf = p + 2 + l;
                switch (format)
                {
                    case 1:
                    {
                        long array = vf + 4;
                        if (!c.CheckStruct(p, 6 + l + w) || !CheckLookupCacheSize(ref c, CountN(ref c, array, w), SetDigestSize))
                        {
                            return false;
                        }
                        int stride = w + (2 * (ValueLen(c.U16(vf)) + ValueLen(c.U16(vf + 2))));
                        if (!Cov(ref c, p + 2, p, l) || !ArrayN(ref c, array, w, w))
                        {
                            return false;
                        }
                        uint count = CountN(ref c, array, w);
                        for (uint i = 0; i < count; i++)
                        {
                            long field = array + w + (i * (long)w);
                            if (!c.CheckStruct(field, w))
                            {
                                return false;
                            }
                            uint o = w == 2 ? c.U16(field) : c.U24(field);
                            // PairSet::sanitize (values lazy): Types::HBUINT count, then the records.
                            if (o != 0 && !(c.CheckStruct(p + o, w) && c.CheckRange(p + o + w, CountN(ref c, p + o, w), stride)))
                            {
                                return false;
                            }
                            if (o != 0 && !c.LazySomeGpos)
                            {
                                long set = p + o;
                                uint records = CountN(ref c, set, w);
                                uint vf1 = c.U16(vf), vf2 = c.U16(vf + 2);
                                if (!ValueDevices(ref c, set, set + w + w, records, stride, vf1)
                                    || !ValueDevices(ref c, set, set + w + w + (2 * ValueLen(vf1)), records, stride, vf2))
                                {
                                    return false;
                                }
                            }
                        }
                        return true;
                    }
                    case 2:
                    {
                        long counts = vf + 4 + (2 * l);
                        if (!(c.CheckStruct(p, 10 + (3 * l)) && Cov(ref c, p + 2, p, l) && Cd(ref c, vf + 4, p, l) && Cd(ref c, vf + 4 + l, p, l)))
                        {
                            return false;
                        }
                        int stride = 2 * (ValueLen(c.U16(vf)) + ValueLen(c.U16(vf + 2)));
                        long count = (long)c.U16(counts) * c.U16(counts + 2);
                        if (!(c.CheckRange(counts + 4, count, stride) && (stride != 0 || c.CheckOps(count))))
                        {
                            return false;
                        }
                        uint f1 = c.U16(vf), f2 = c.U16(vf + 2);
                        return c.LazySomeGpos || (ValueDevices(ref c, p, counts + 4, count, stride, f1)
                            && ValueDevices(ref c, p, counts + 4 + (2 * ValueLen(f1)), count, stride, f2));
                    }
                    default:
                        return true;
                }
            }
            case 3: // CursivePos (anchors lazy): Types::ArrayOf of (entry, exit) offsets
                if (format != 1 || !(Cov(ref c, p + 2, p, l) && ArrayN(ref c, p + 2 + l, w, 2 * w)))
                {
                    return format != 1;
                }
                if (!c.LazySomeGpos)
                {
                    // EntryExitRecord::sanitize: both anchors.
                    long records = p + 2 + l;
                    uint n = CountN(ref c, records, w);
                    for (uint i = 0; i < n; i++)
                    {
                        long rec = records + w + (i * 2L * w);
                        if (!OffsetToAnchor(ref c, rec, p, w) || !OffsetToAnchor(ref c, rec + w, p, w))
                        {
                            return false;
                        }
                    }
                }
                return true;
            case 4 or 6: // MarkBasePos (Types::HBUINT rows), MarkMarkPos (16-bit rows)
                return format != 1 || (c.CheckStruct(p, 4 + (4 * l)) && Cov(ref c, p + 2, p, l) && Cov(ref c, p + 2 + l, p, l)
                    && OffsetN(ref c, p + 4 + (2 * l), p, l, w == 2
                        ? static (ref Sanitizer c, long a) => MarkArray(ref c, a, 2)
                        : static (ref Sanitizer c, long a) => MarkArray(ref c, a, 3))
                    && AnchorMatrixAt(ref c, p + 4 + (3 * l), p, l, c.U16(p + 2 + (2 * l)), type == 4 ? w : 2, w));
            case 5: // MarkLigPos
            {
                if (format != 1)
                {
                    return true;
                }
                if (!(c.CheckStruct(p, 4 + (4 * l)) && Cov(ref c, p + 2, p, l) && Cov(ref c, p + 2 + l, p, l)
                    && OffsetN(ref c, p + 4 + (2 * l), p, l, w == 2
                        ? static (ref Sanitizer c, long a) => MarkArray(ref c, a, 2)
                        : static (ref Sanitizer c, long a) => MarkArray(ref c, a, 3))))
                {
                    return false;
                }
                // LigatureArray: Types::ArrayOf<Types::OffsetTo<AnchorMatrix<Types, HBUINT16>>> (base = the array)
                long field = p + 4 + (3 * l);
                if (!c.CheckStruct(field, l))
                {
                    return false;
                }
                uint o = l == 2 ? c.U16(field) : c.U32(field);
                if (o == 0)
                {
                    return true;
                }
                long array = p + o;
                int cols = c.U16(p + 2 + (2 * l));
                if (!ArrayN(ref c, array, w, w))
                {
                    return false;
                }
                uint n = CountN(ref c, array, w);
                for (uint i = 0; i < n; i++)
                {
                    if (!AnchorMatrixAt(ref c, array + w + (i * (long)w), array, w, cols, 2, w))
                    {
                        return false;
                    }
                }
                return true;
            }
            case 7:
                return Context(ref c, p, gsub: false);
            case 8:
                return ChainContext(ref c, p, gsub: false);
            case GposExtension:
                return Extension(ref c, p, gsub: false);
            default:
                return true;
        }
    }

    /// <summary><c>ValueFormat::sanitize_values</c> with lazy device checks.</summary>
    private static bool SanitizeValues(ref Sanitizer c, long values, long count, int size) =>
        c.CheckRange(values, count, size) && (size != 0 || c.CheckOps(count));

    /// <summary><c>MarkArray&lt;Types&gt;</c>: Types::ArrayOf of (class, Types::OffsetTo&lt;Anchor&gt;) records.</summary>
    private static bool MarkArray(ref Sanitizer c, long p, int w)
    {
        int recordSize = 2 + w;
        if (!ArrayN(ref c, p, w, recordSize))
        {
            return false;
        }
        uint count = CountN(ref c, p, w);
        for (uint i = 0; i < count; i++)
        {
            long record = p + w + (i * (long)recordSize);
            if (!c.CheckStruct(record, recordSize) || !OffsetN(ref c, record + 2, p, w, static (ref Sanitizer c, long a) => Anchor(ref c, a)))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>
    /// An offset of <paramref name="offSize"/> bytes to an <c>AnchorMatrix&lt;Types, RowCount&gt;</c> with
    /// <paramref name="cols"/> columns, <paramref name="rowsSize"/>-byte rows and <paramref name="w"/>-byte anchor offsets (anchors lazy).
    /// </summary>
    private static bool AnchorMatrixAt(ref Sanitizer c, long field, long @base, int offSize, int cols, int rowsSize, int w)
    {
        if (!c.CheckStruct(field, offSize))
        {
            return false;
        }
        uint o = offSize switch { 2 => c.U16(field), 3 => c.U24(field), _ => c.U32(field) };
        if (o == 0)
        {
            return true;
        }
        long m = @base + o;
        long count = (long)CountN(ref c, m, rowsSize) * cols;
        if (!(c.CheckStruct(m, rowsSize) && c.CheckArray(m + rowsSize, count, w)))
        {
            return false;
        }
        if (!c.LazySomeGpos)
        {
            for (long i = 0; i < count; i++)
            {
                if (!OffsetToAnchor(ref c, m + rowsSize + (i * w), m, w))
                {
                    return false;
                }
            }
        }
        return true;
    }

    /// <summary>
    /// <c>ValueFormat::sanitize_values_stride_unsafe</c>: the Device tables of <paramref name="count"/> values of
    /// <paramref name="format"/> at <paramref name="values"/>, <paramref name="stride"/> bytes apart.
    /// </summary>
    private static bool ValueDevices(ref Sanitizer c, long @base, long values, long count, int stride, uint format)
    {
        if ((format & 0xF0) == 0)
        {
            return true;
        }
        for (long i = 0; i < count; i++)
        {
            long v = values + (i * stride);
            for (int bit = 4; bit < 8; bit++)
            {
                if ((format & (1u << bit)) == 0)
                {
                    continue;
                }
                long field = v + (2 * System.Numerics.BitOperations.PopCount(format & ((1u << bit) - 1)));
                if (!OffsetToDevice(ref c, field, @base))
                {
                    return false;
                }
            }
        }
        return true;
    }

    /// <summary>An offset of <paramref name="size"/> bytes to an Anchor (<c>OffsetTo&lt;Anchor&gt;::sanitize</c>).</summary>
    internal static bool OffsetToAnchor(ref Sanitizer c, long field, long @base, int size) =>
        OffsetN(ref c, field, @base, size, static (ref Sanitizer c, long a) => Anchor(ref c, a));

    /// <summary>An Offset16 to a Device (<c>Offset16To&lt;Device&gt;::sanitize</c>).</summary>
    internal static bool OffsetToDevice(ref Sanitizer c, long field, long @base) =>
        Offset16(ref c, field, @base, static (ref Sanitizer c, long d) => Device(ref c, d));

    private static bool Anchor(ref Sanitizer c, long p)
    {
        if (!c.CheckStruct(p, 2))
        {
            return false;
        }
        return c.U16(p) switch
        {
            1 => c.CheckStruct(p, 6),
            2 => c.CheckStruct(p, 8),
            3 => c.CheckStruct(p, 10)
                && Offset16(ref c, p + 6, p, static (ref Sanitizer c, long d) => Device(ref c, d))
                && Offset16(ref c, p + 8, p, static (ref Sanitizer c, long d) => Device(ref c, d)),
            _ => true,
        };
    }

    // ---- FeatureVariations ----

    private static bool FeatureVariations(ref Sanitizer c, long p, long featureList)
    {
        if (!c.CheckStruct(p, 4) || c.U16(p) != 1 || !Array32(ref c, p + 4, 8))
        {
            return false;
        }
        uint count = c.U32(p + 4);
        for (uint i = 0; i < count; i++)
        {
            long record = p + 8 + (i * 8L);
            if (!Offset32(ref c, record, p, static (ref Sanitizer c, long cs) => ConditionSet(ref c, cs)))
            {
                return false;
            }
            if (!c.CheckStruct(record + 4, 4))
            {
                return false;
            }
            uint o = c.U32(record + 4);
            if (o != 0 && !FeatureTableSubstitution(ref c, p + o, featureList))
            {
                return false;
            }
        }
        if (c.U16(p + 2) < 1)
        {
            return true;
        }
        // LookupVariationRecords: Array32Of<LookupVariationRecord> after varRecords
        long lookupRecords = p + 8 + (count * 8L);
        if (!Array32(ref c, lookupRecords, 6))
        {
            return false;
        }
        uint n = c.U32(lookupRecords);
        for (uint i = 0; i < n; i++)
        {
            long record = lookupRecords + 4 + (i * 6L);
            if (!c.CheckStruct(record, 6) || !Offset32(ref c, record + 2, p, static (ref Sanitizer c, long t) => FeatureLookupsTable(ref c, t)))
            {
                return false;
            }
        }
        return true;
    }

    private static bool FeatureLookupsTable(ref Sanitizer c, long p)
    {
        if (!c.CheckStruct(p, 4) || c.U16(p) != 1 || !Array32(ref c, p + 6, 8))
        {
            return false;
        }
        uint n = c.U32(p + 6);
        for (uint i = 0; i < n; i++)
        {
            long record = p + 10 + (i * 8L);
            if (!Offset32(ref c, record, p, static (ref Sanitizer c, long cd) => Condition(ref c, cd))
                || !Offset32(ref c, record + 4, p, static (ref Sanitizer c, long li) => Array16(ref c, li, 2)))
            {
                return false;
            }
        }
        return true;
    }

    private static bool ConditionSet(ref Sanitizer c, long p) =>
        Offset32Array16(ref c, p, p, static (ref Sanitizer c, long cd) => Condition(ref c, cd));

    internal static bool Condition(ref Sanitizer c, long p)
    {
        if (c.RecursionDepth >= MaxNestingLevel)
        {
            return false;
        }
        c.RecursionDepth++;
        bool ok = ConditionDispatch(ref c, p);
        c.RecursionDepth--;
        return ok;
    }

    private static bool ConditionDispatch(ref Sanitizer c, long p)
    {
        if (!c.CheckStruct(p, 2))
        {
            return false;
        }
        switch (c.U16(p))
        {
            case 1 or 2: // ConditionAxisRange, ConditionValue
                return c.CheckStruct(p, 8);
            case 3 or 4: // ConditionAnd, ConditionOr: Array8OfOffset24To<Condition>
            {
                if (!c.CheckStruct(p + 2, 1))
                {
                    return false;
                }
                int count = c.U8(p + 2);
                if (!c.CheckArray(p + 3, count, 3))
                {
                    return false;
                }
                for (int i = 0; i < count; i++)
                {
                    if (!Offset24(ref c, p + 3 + (i * 3L), p, static (ref Sanitizer c, long cd) => Condition(ref c, cd)))
                    {
                        return false;
                    }
                }
                return true;
            }
            case 5: // ConditionNegate
                return Offset24(ref c, p + 2, p, static (ref Sanitizer c, long cd) => Condition(ref c, cd));
            default:
                return true;
        }
    }

    private static bool FeatureTableSubstitution(ref Sanitizer c, long p, long featureList)
    {
        if (!c.CheckStruct(p, 4) || c.U16(p) != 1 || !Array16(ref c, p + 4, 6))
        {
            return false;
        }
        int count = c.U16(p + 4);
        int features = featureList == 0 ? 0 : c.U16(featureList);
        for (int i = 0; i < count; i++)
        {
            long record = p + 6 + (i * 6L);
            if (!c.CheckStruct(record, 6))
            {
                return false;
            }
            // The substitute is read with the tag of the feature it replaces.
            int index = c.U16(record);
            uint tag = index < features ? c.U32(featureList + 2 + (index * 6L)) : 0u;
            if (!c.CheckStruct(record + 2, 4))
            {
                return false;
            }
            uint o = c.U32(record + 2);
            if (o != 0 && !Feature(ref c, p + o, tag))
            {
                return false;
            }
        }
        return true;
    }

    // ---- GDEF ----

    private static bool AttachList(ref Sanitizer c, long p) =>
        Cov(ref c, p, p) && OffsetArray16(ref c, p + 2, p, static (ref Sanitizer c, long a) => Array16(ref c, a, 2));

    /// <summary><c>LigCaretList&lt;Types&gt;</c>: a Types::LOffsetTo coverage and a Types::ArrayOf LigGlyph offsets.</summary>
    private static bool LigCaretList(ref Sanitizer c, long p, int w) =>
        Cov(ref c, p, p, w == 2 ? 2 : 4) && OffsetArrayN(ref c, p + (w == 2 ? 2 : 4), w, w, p, static (ref Sanitizer c, long lg) =>
            OffsetArray16(ref c, lg, lg, static (ref Sanitizer c, long cv) => CaretValue(ref c, cv)));

    private static bool CaretValue(ref Sanitizer c, long p)
    {
        if (!c.CheckStruct(p, 2))
        {
            return false;
        }
        return c.U16(p) switch
        {
            1 or 2 => c.CheckStruct(p, 4),
            3 => c.CheckStruct(p, 6) && Offset16(ref c, p + 4, p, static (ref Sanitizer c, long d) => Device(ref c, d)),
            _ => true,
        };
    }

    private static bool MarkGlyphSets(ref Sanitizer c, long p)
    {
        if (!c.CheckStruct(p, 2))
        {
            return false;
        }
        return c.U16(p) != 1 || Offset32Array16(ref c, p + 2, p, static (ref Sanitizer c, long cov) => Coverage(ref c, cov));
    }

    /// <summary><c>ItemVariationStore::sanitize</c>.</summary>
    public static bool ItemVariationStore(ref Sanitizer c, long p)
    {
        if (!c.CheckStruct(p, 8) || c.U16(p) != 1)
        {
            return false;
        }
        return Offset32(ref c, p + 2, p, static (ref Sanitizer c, long r) =>
                c.CheckStruct(r, 4) && c.CheckArray(r + 4, (long)c.U16(r) * c.U16(r + 2), 6))
            && Offset32Array16(ref c, p + 6, p, static (ref Sanitizer c, long d) =>
            {
                // VarData
                if (!c.CheckStruct(d, 6) || !Array16(ref c, d + 4, 2))
                {
                    return false;
                }
                int regions = c.U16(d + 4);
                uint wordSizeCount = c.U16(d + 2);
                int wordCount = (int)(wordSizeCount & 0x7FFF);
                bool longWords = (wordSizeCount & 0x8000) != 0;
                if (wordCount > regions)
                {
                    return false;
                }
                long rowSize = (wordCount + regions) * (longWords ? 2L : 1L);
                return c.CheckRange(d + 6 + (regions * 2L), c.U16(d), rowSize);
            });
    }
}
