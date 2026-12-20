// Port of the sanitize methods of hb-ot-layout-common.hh, hb-ot-layout-gsubgpos.hh,
// OT/Layout/{Common,GSUB,GPOS,GDEF}/*.hh: GSUB, GPOS and GDEF are sanitized when the face loads
// them (GSUBGPOS::accelerator_t with lazy_some_gpos, GDEF::accelerator_t); a table that fails reads
// as empty. HarfBuzz 15.2 sanitizes without edits, so one bad offset rejects the whole table.
// The beyond-64k (MediumTypes) subtable formats and the version 1.2 / GDEF 1.4 lists are accepted
// without checks: the port does not apply them.
namespace HarfBuzz.OT.Layout;

internal static partial class LayoutSanitize
{
    private const int MaxNestingLevel = 64; // HB_MAX_NESTING_LEVEL
    private const int SetDigestSize = 24; // sizeof (hb_set_digest_t): three uint64 masks
    private const int RuleSetDigestSize = 8; // sizeof (hb_ot_layout_ruleset_digest_t)

    // GSUB/GPOS lookup types
    private const int GsubExtension = 7, GposExtension = 9;

    /// <summary><c>GSUB::sanitize</c> / <c>GPOS::sanitize</c> (<c>GSUBGPOS::sanitize&lt;TLookup&gt;</c>).</summary>
    public static bool SanitizeGsubGpos(ReadOnlySpan<byte> table, bool gsub)
    {
        if (table.IsEmpty)
        {
            return true;
        }
        var c = new Sanitizer(table) { LazySomeGpos = true };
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
        if (version >= 0x00010002)
        {
            // scriptList2/featureList2/lookupList2 (beyond 64k): replace the 16-bit lists when set.
            if (c.U32(14) != 0) scriptListOk = true;
            if (c.U32(18) != 0) featureListOk = true;
            if (c.U32(22) != 0) lookupListOk = true;
        }
        if (!(scriptListOk && featureListOk && lookupListOk))
        {
            return false;
        }
        if (version >= 0x00010001)
        {
            long featureList = c.U16(6);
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
        bool ligCaretListOk = Offset16(ref c, 8, 0, static (ref Sanitizer c, long p) => LigCaretList(ref c, p));
        bool markAttachClassDefOk = Offset16(ref c, 10, 0, static (ref Sanitizer c, long p) => ClassDef(ref c, p));
        bool markGlyphSetsOk = version < 0x00010002 || Offset16(ref c, 12, 0, static (ref Sanitizer c, long p) => MarkGlyphSets(ref c, p));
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
            3 => c.CheckStruct(p, 8) && Array24(ref c, p + 5, 2),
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

    private static bool LookupList(ref Sanitizer c, long p, bool gsub)
    {
        if (!Array16(ref c, p, 2))
        {
            return false;
        }
        int count = c.U16(p);
        for (int i = 0; i < count; i++)
        {
            long field = p + 2 + (i * 2L);
            if (!c.CheckStruct(field, 2))
            {
                return false;
            }
            uint o = c.U16(field);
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

    private static bool SubstSubtable(ref Sanitizer c, long p, int type)
    {
        switch (type)
        {
            case 1: // SingleSubst
                if (!c.CheckStruct(p, 2))
                {
                    return false;
                }
                return c.U16(p) switch
                {
                    1 => c.CheckStruct(p, 6) && Cov(ref c, p + 2, p),
                    2 => Cov(ref c, p + 2, p) && Array16(ref c, p + 4, 2),
                    _ => true,
                };
            case 2 or 3: // MultipleSubst (Sequence), AlternateSubst (AlternateSet)
                if (!c.CheckStruct(p, 2))
                {
                    return false;
                }
                return c.U16(p) != 1 || (Cov(ref c, p + 2, p) && OffsetArray16(ref c, p + 4, p, static (ref Sanitizer c, long s) => Array16(ref c, s, 2)));
            case 4: // LigatureSubst
                if (!c.CheckStruct(p, 2))
                {
                    return false;
                }
                return c.U16(p) != 1 || (Cov(ref c, p + 2, p) && OffsetArray16(ref c, p + 4, p, static (ref Sanitizer c, long s) => LigatureSet(ref c, s)));
            case 5:
                return Context(ref c, p);
            case 6:
                return ChainContext(ref c, p);
            case GsubExtension:
                return Extension(ref c, p, gsub: true);
            case 8: // ReverseChainSingleSubst
                if (!c.CheckStruct(p, 2))
                {
                    return false;
                }
                if (c.U16(p) != 1)
                {
                    return true;
                }
                if (!(Cov(ref c, p + 2, p) && CoverageArray(ref c, p + 4, p)))
                {
                    return false;
                }
                long lookahead = p + 6 + (c.U16(p + 4) * 2L);
                if (!CoverageArray(ref c, lookahead, p))
                {
                    return false;
                }
                return Array16(ref c, lookahead + 2 + (c.U16(lookahead) * 2L), 2);
            default:
                return true;
        }
    }

    private static bool LigatureSet(ref Sanitizer c, long p) =>
        OffsetArray16(ref c, p, p, static (ref Sanitizer c, long l) =>
            // Ligature: ligGlyph, HeadlessArrayOf<HBGlyphID16> component
            c.CheckStruct(l, 2) && c.CheckStruct(l + 2, 2) && (c.U16(l + 2) == 0 || c.CheckRange(l + 4, (c.U16(l + 2) - 1) * 2L)));

    private static bool Cov(ref Sanitizer c, long field, long @base) =>
        Offset16(ref c, field, @base, static (ref Sanitizer c, long p) => Coverage(ref c, p));

    private static bool Cd(ref Sanitizer c, long field, long @base) =>
        Offset16(ref c, field, @base, static (ref Sanitizer c, long p) => ClassDef(ref c, p));

    /// <summary><c>Array16Of&lt;Offset16To&lt;Coverage&gt;&gt;::sanitize (c, base)</c>.</summary>
    private static bool CoverageArray(ref Sanitizer c, long p, long @base) =>
        OffsetArray16(ref c, p, @base, static (ref Sanitizer c, long q) => Coverage(ref c, q));

    private static bool CheckLookupCacheSize(ref Sanitizer c, uint count, int digestSize) =>
        count <= uint.MaxValue / (uint)digestSize && c.CheckOps((long)count * digestSize);

    private static bool Context(ref Sanitizer c, long p)
    {
        if (!c.CheckStruct(p, 2))
        {
            return false;
        }
        switch (c.U16(p))
        {
            case 1:
                return Cov(ref c, p + 2, p) && OffsetArray16(ref c, p + 4, p, static (ref Sanitizer c, long rs) => RuleSet(ref c, rs));
            case 2:
                return Cov(ref c, p + 2, p) && Cd(ref c, p + 4, p)
                    && OffsetArray16(ref c, p + 6, p, static (ref Sanitizer c, long rs) => RuleSet(ref c, rs))
                    && CheckLookupCacheSize(ref c, c.U16(p + 6), RuleSetDigestSize);
            case 3:
            {
                if (!c.CheckStruct(p, 6))
                {
                    return false;
                }
                int count = c.U16(p + 2);
                if (count == 0 || !c.CheckArray(p + 6, count, 2))
                {
                    return false;
                }
                for (int i = 0; i < count; i++)
                {
                    if (!Cov(ref c, p + 6 + (i * 2L), p))
                    {
                        return false;
                    }
                }
                return c.CheckArray(p + 6 + (count * 2L), c.U16(p + 4), 4);
            }
            default:
                return true;
        }
    }

    private static bool RuleSet(ref Sanitizer c, long p) =>
        OffsetArray16(ref c, p, p, static (ref Sanitizer c, long r) =>
        {
            // Rule: inputCount, lookupCount, inputZ[inputCount - 1], lookupRecordX[lookupCount]
            if (!c.CheckStruct(r, 4))
            {
                return false;
            }
            int inputCount = c.U16(r);
            return c.CheckRange(r + 4, (2L * (inputCount != 0 ? inputCount - 1 : 0)) + (4L * c.U16(r + 2)));
        });

    private static bool ChainContext(ref Sanitizer c, long p)
    {
        if (!c.CheckStruct(p, 2))
        {
            return false;
        }
        switch (c.U16(p))
        {
            case 1:
                return Cov(ref c, p + 2, p) && OffsetArray16(ref c, p + 4, p, static (ref Sanitizer c, long rs) => ChainRuleSet(ref c, rs));
            case 2:
                return Cov(ref c, p + 2, p) && Cd(ref c, p + 4, p) && Cd(ref c, p + 6, p) && Cd(ref c, p + 8, p)
                    && OffsetArray16(ref c, p + 10, p, static (ref Sanitizer c, long rs) => ChainRuleSet(ref c, rs))
                    && CheckLookupCacheSize(ref c, c.U16(p + 10), RuleSetDigestSize);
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

    private static bool ChainRuleSet(ref Sanitizer c, long p) =>
        OffsetArray16(ref c, p, p, static (ref Sanitizer c, long r) =>
        {
            // ChainRule::sanitize ("hyper-optimized"): only the lengths, then the lookup records.
            if (!c.CheckStruct(r, 2))
            {
                return false;
            }
            long input = r + 2 + (c.U16(r) * 2L);
            if (!c.CheckStruct(input, 2))
            {
                return false;
            }
            int lenP1 = c.U16(input);
            long lookahead = input + 2 + ((lenP1 != 0 ? lenP1 - 1 : 0) * 2L);
            if (!c.CheckStruct(lookahead, 2))
            {
                return false;
            }
            long lookup = lookahead + 2 + (c.U16(lookahead) * 2L);
            return c.CheckOps(lookup - r) && Array16(ref c, lookup, 4);
        });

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
        long sub = p + c.U32(p + 4);
        return gsub ? SubstSubtable(ref c, sub, type) : PosSubtable(ref c, sub, type);
    }

    private static int ValueLen(uint format) => System.Numerics.BitOperations.PopCount(format & 0xFF);

    private static bool PosSubtable(ref Sanitizer c, long p, int type)
    {
        if (type is >= 1 and <= 8 && !c.CheckStruct(p, 2))
        {
            return false;
        }
        int format = c.U16(p);
        switch (type)
        {
            case 1: // SinglePos (value devices are checked lazily)
                return format switch
                {
                    1 => c.CheckStruct(p, 6) && Cov(ref c, p + 2, p) && c.CheckRange(p + 6, ValueLen(c.U16(p + 4)) * 2L),
                    2 => c.CheckStruct(p, 8) && Cov(ref c, p + 2, p) && SanitizeValues(ref c, p + 8, c.U16(p + 6), ValueLen(c.U16(p + 4)) * 2),
                    _ => true,
                };
            case 2: // PairPos
                switch (format)
                {
                    case 1:
                    {
                        if (!c.CheckStruct(p, 10) || !CheckLookupCacheSize(ref c, c.U16(p + 8), SetDigestSize))
                        {
                            return false;
                        }
                        int stride = 2 * (1 + ValueLen(c.U16(p + 4)) + ValueLen(c.U16(p + 6)));
                        if (!Cov(ref c, p + 2, p) || !Array16(ref c, p + 8, 2))
                        {
                            return false;
                        }
                        int count = c.U16(p + 8);
                        for (int i = 0; i < count; i++)
                        {
                            long field = p + 10 + (i * 2L);
                            if (!c.CheckStruct(field, 2))
                            {
                                return false;
                            }
                            uint o = c.U16(field);
                            // PairSet::sanitize (values lazy)
                            if (o != 0 && !(c.CheckStruct(p + o, 2) && c.CheckRange(p + o + 2, c.U16(p + o), stride)))
                            {
                                return false;
                            }
                        }
                        return true;
                    }
                    case 2:
                    {
                        if (!(c.CheckStruct(p, 16) && Cov(ref c, p + 2, p) && Cd(ref c, p + 8, p) && Cd(ref c, p + 10, p)))
                        {
                            return false;
                        }
                        int stride = 2 * (ValueLen(c.U16(p + 4)) + ValueLen(c.U16(p + 6)));
                        long count = (long)c.U16(p + 12) * c.U16(p + 14);
                        return c.CheckRange(p + 16, count, stride) && (stride != 0 || c.CheckOps(count));
                    }
                    default:
                        return true;
                }
            case 3: // CursivePos (anchors lazy)
                return format != 1 || (Cov(ref c, p + 2, p) && Array16(ref c, p + 4, 4));
            case 4 or 6: // MarkBasePos, MarkMarkPos
                return format != 1 || (c.CheckStruct(p, 12) && Cov(ref c, p + 2, p) && Cov(ref c, p + 4, p)
                    && Offset16(ref c, p + 8, p, static (ref Sanitizer c, long a) => MarkArray(ref c, a))
                    && AnchorMatrixAt(ref c, p + 10, p, c.U16(p + 6)));
            case 5: // MarkLigPos
            {
                if (format != 1)
                {
                    return true;
                }
                if (!(c.CheckStruct(p, 12) && Cov(ref c, p + 2, p) && Cov(ref c, p + 4, p)
                    && Offset16(ref c, p + 8, p, static (ref Sanitizer c, long a) => MarkArray(ref c, a))))
                {
                    return false;
                }
                // LigatureArray: Array16Of<Offset16To<AnchorMatrix>> (base = the array)
                if (!c.CheckStruct(p + 10, 2))
                {
                    return false;
                }
                uint o = c.U16(p + 10);
                if (o == 0)
                {
                    return true;
                }
                long array = p + o;
                int cols = c.U16(p + 6);
                if (!Array16(ref c, array, 2))
                {
                    return false;
                }
                int n = c.U16(array);
                for (int i = 0; i < n; i++)
                {
                    if (!AnchorMatrixAt(ref c, array + 2 + (i * 2L), array, cols))
                    {
                        return false;
                    }
                }
                return true;
            }
            case 7:
                return Context(ref c, p);
            case 8:
                return ChainContext(ref c, p);
            case GposExtension:
                return Extension(ref c, p, gsub: false);
            default:
                return true;
        }
    }

    /// <summary><c>ValueFormat::sanitize_values</c> with lazy device checks.</summary>
    private static bool SanitizeValues(ref Sanitizer c, long values, int count, int size) =>
        c.CheckRange(values, count, size) && (size != 0 || c.CheckOps(count));

    private static bool MarkArray(ref Sanitizer c, long p)
    {
        if (!Array16(ref c, p, 4))
        {
            return false;
        }
        int count = c.U16(p);
        for (int i = 0; i < count; i++)
        {
            long record = p + 2 + (i * 4L);
            if (!c.CheckStruct(record, 4) || !Offset16(ref c, record + 2, p, static (ref Sanitizer c, long a) => Anchor(ref c, a)))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary>An <c>Offset16To&lt;AnchorMatrix&gt;</c> with <paramref name="cols"/> columns (anchors lazy).</summary>
    private static bool AnchorMatrixAt(ref Sanitizer c, long field, long @base, int cols)
    {
        if (!c.CheckStruct(field, 2))
        {
            return false;
        }
        uint o = c.U16(field);
        if (o == 0)
        {
            return true;
        }
        long m = @base + o;
        return c.CheckStruct(m, 2) && c.CheckArray(m + 2, (long)c.U16(m) * cols, 2);
    }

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

    private static bool LigCaretList(ref Sanitizer c, long p) =>
        Cov(ref c, p, p) && OffsetArray16(ref c, p + 2, p, static (ref Sanitizer c, long lg) =>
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
