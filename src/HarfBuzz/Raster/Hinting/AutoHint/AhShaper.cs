// Port of skrifa 0.40 outline/autohint/shape.rs in its ShaperMode::BestEffort (the `autohint_shaping` feature, on
// in skrifa's default features, off in the swash build GPUI uses): GSUB-based glyph style coverage (FreeType's
// afshaper.c without HarfBuzz' full shaping) and single substitutions of a style's feature for the blue and
// standard-width characters. The GSUB is read the way read-fonts reads it: a subtable or array that does not fit
// is skipped (ReadError), a null offset is skipped.
using static HarfBuzz.BigEndian;

namespace HarfBuzz.Raster.Hinting.AutoHint;

/// <summary>skrifa's <c>Shaper</c> in best-effort mode.</summary>
internal sealed class AhShaper
{
    private const int MaxNestingDepth = 64;
    private readonly byte[] _gsub;
    private readonly AhCharmap _charmap;
    private readonly int _scriptList, _featureList, _lookupList;

    public AhShaper(ReadOnlySpan<byte> gsub, AhCharmap charmap)
    {
        _charmap = charmap;
        _gsub = [];
        // read-fonts Gsub: version 1.0 (10 bytes) or 1.1 (14 bytes, with the feature variations offset).
        if (gsub.Length < 10 || U16(gsub, 0) != 1 || (U16(gsub, 2) >= 1 && gsub.Length < 14))
        {
            return;
        }
        _gsub = gsub.ToArray();
        _scriptList = ListOffset(U16(gsub, 4), 2, 6);
        _featureList = ListOffset(U16(gsub, 6), 2, 6);
        _lookupList = ListOffset(U16(gsub, 8), 2, 2);
    }

    /// <summary>A Script/Feature/Lookup list at <paramref name="o"/> that fits (count then records), else -1.</summary>
    private int ListOffset(int o, int countSize, int recordSize)
    {
        if (o == 0 || !Fits(o, countSize))
        {
            return -1;
        }
        return Fits(o + countSize, U16(_gsub, o) * recordSize) ? o : -1;
    }

    private bool Fits(long o, long length) => o >= 0 && length >= 0 && o + length <= _gsub.Length;

    private bool HasLists => _scriptList > 0 && _featureList > 0 && _lookupList > 0;

    /// <summary><c>lookup_count</c> (0 without a GSUB).</summary>
    public int LookupCount => _lookupList > 0 ? U16(_gsub, _lookupList) : 0;

    // ---- Script selection (read-fonts ScriptList / ScriptTags).

    /// <summary><c>ScriptTags::from_unicode</c>: the new tag's version 3, the new tag, the old tag.</summary>
    private static int ScriptTagsFromUnicode(string unicodeScript, Span<uint> tags)
    {
        int n = 0;
        uint? newTag = unicodeScript switch
        {
            "Beng" => T("bng2"),
            "Deva" => T("dev2"),
            "Gujr" => T("gjr2"),
            "Guru" => T("gur2"),
            "Knda" => T("knd2"),
            "Mlym" => T("mlm2"),
            "Mymr" => T("mym2"),
            "Orya" => T("ory2"),
            "Taml" => T("tml2"),
            "Telu" => T("tel2"),
            _ => null,
        };
        if (newTag is uint nt)
        {
            // Myanmar maps to mym2 but there is no mym3.
            if (nt != T("mym2"))
            {
                tags[n++] = (nt & 0xFFFFFF00u) | '3';
            }
            tags[n++] = nt;
        }
        tags[n++] = unicodeScript switch
        {
            "Zmth" => T("math"),
            "Hira" => T("kana"),
            "Laoo" => T("lao "),
            "Yiii" => T("yi  "),
            "Nkoo" => T("nko "),
            "Vaii" => T("vai "),
            _ => T(char.ToLowerInvariant(unicodeScript[0]) + unicodeScript[1..]),
        };
        return n;
    }

    private static uint T(string s) => ((uint)s[0] << 24) | ((uint)s[1] << 16) | ((uint)s[2] << 8) | s[3];

    /// <summary><c>ScriptList::index_for_tag</c>: a binary search of the script records by tag.</summary>
    private int ScriptIndexForTag(uint tag)
    {
        int count = U16(_gsub, _scriptList);
        int lo = 0, hi = count;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            uint t = U32(_gsub, _scriptList + 2 + (mid * 6));
            if (t < tag)
            {
                lo = mid + 1;
            }
            else if (t > tag)
            {
                hi = mid;
            }
            else
            {
                return mid;
            }
        }
        return -1;
    }

    /// <summary>The Script table of record <paramref name="index"/> if it parses (count and records fit), else -1.</summary>
    private int ScriptAt(int index)
    {
        int o = U16(_gsub, _scriptList + 2 + (index * 6) + 4);
        if (o == 0)
        {
            return -1;
        }
        int s = _scriptList + o;
        return Fits(s, 4) && Fits(s + 4, U16(_gsub, s + 2) * 6L) ? s : -1;
    }

    /// <summary>A LangSys at <paramref name="o"/> from <paramref name="b"/> if it parses, else -1.</summary>
    private int LangSysAt(int b, int o)
    {
        if (o == 0)
        {
            return -1;
        }
        int l = b + o;
        return Fits(l, 6) && Fits(l + 6, U16(_gsub, l + 4) * 2L) ? l : -1;
    }

    /// <summary>A Feature table of feature record <paramref name="index"/> if it parses, else -1.</summary>
    private int FeatureAt(int index)
    {
        if ((uint)index >= U16(_gsub, _featureList))
        {
            return -1;
        }
        int o = U16(_gsub, _featureList + 2 + (index * 6) + 4);
        if (o == 0)
        {
            return -1;
        }
        int f = _featureList + o;
        return Fits(f, 4) && Fits(f + 4, U16(_gsub, f + 2) * 2L) ? f : -1;
    }

    private uint FeatureTag(int index) => U32(_gsub, _featureList + 2 + (index * 6));

    // ---- compute_coverage.

    /// <summary>
    /// <c>Shaper::compute_coverage</c>: marks the outputs of the lookups of the style's scripts (and feature) in
    /// <paramref name="styles"/> and assigns the style to those still unassigned; true if any was.
    /// </summary>
    public bool ComputeCoverage(StyleClass style, bool defaultKind, GlyphStyle[] styles, byte[] visited)
    {
        if (!HasLists)
        {
            return false;
        }
        Span<uint> found = stackalloc uint[3];
        int n = ScriptTagsFromUnicode(style.Script.Tag, found);
        Span<uint> scriptTags = stackalloc uint[3];
        Span<bool> present = stackalloc bool[3];
        scriptTags.Clear();
        present.Clear();
        for (int i = 0; i < n; i++)
        {
            scriptTags[i] = found[i];
            present[i] = true;
        }
        uint dflt = T("Dflt"); // FreeType's (sic) default script tag
        if (defaultKind)
        {
            if (!present[0])
            {
                (scriptTags[0], present[0]) = (dflt, true);
            }
            else if (!present[1])
            {
                (scriptTags[1], present[1]) = (dflt, true);
            }
            else if (scriptTags[1] != dflt)
            {
                (scriptTags[2], present[2]) = (dflt, true);
            }
        }
        else if (scriptTags[0] == T("Khms") || scriptTags[0] == T("Latb") || scriptTags[0] == T("Latp"))
        {
            // Non-standard script classes (Khmer symbols, Latin sub/superscript fallbacks).
            return false;
        }
        uint? feature = style.Feature is { } f ? T(f) : null;
        var handler = new GsubHandler(this, style, styles, visited);
        for (int k = 0; k < 3; k++)
        {
            if (!present[k])
            {
                continue;
            }
            int ix = ScriptIndexForTag(scriptTags[k]);
            int script = ix >= 0 ? ScriptAt(ix) : -1;
            if (script < 0)
            {
                continue;
            }
            // Every language system, then the default one.
            int langSysCount = U16(_gsub, script + 2);
            for (int l = 0; l <= langSysCount; l++)
            {
                int langSys = l < langSysCount ? LangSysAt(script, U16(_gsub, script + 4 + (l * 6) + 4)) : LangSysAt(script, U16(_gsub, script));
                if (langSys < 0)
                {
                    continue;
                }
                int featureCount = U16(_gsub, langSys + 4);
                for (int fi = 0; fi < featureCount; fi++)
                {
                    int featureIndex = U16(_gsub, langSys + 6 + (fi * 2));
                    if ((uint)featureIndex >= U16(_gsub, _featureList) || (feature is uint want && FeatureTag(featureIndex) != want))
                    {
                        continue;
                    }
                    int feat = FeatureAt(featureIndex);
                    if (feat < 0)
                    {
                        continue;
                    }
                    int lookups = U16(_gsub, feat + 2);
                    for (int li = 0; li < lookups; li++)
                    {
                        handler.ProcessLookup(U16(_gsub, feat + 4 + (li * 2)));
                    }
                }
            }
        }
        if (!handler.Finish(out int min, out int max))
        {
            return false;
        }
        bool result = false;
        for (int g = min; g <= max; g++)
        {
            result |= styles[g].MaybeAssignGsubOutputStyle(style, out styles[g]);
        }
        return result;
    }

    // ---- Lookup and subtable parsing (read-fonts' validation).

    /// <summary>
    /// The lookup's type and subtables (<c>SubstitutionLookup::subtables</c>): an extension lookup takes the type of
    /// its first extension subtable. Returns 0 for a lookup that does not parse.
    /// </summary>
    private int LookupSubtables(int lookupIndex, List<int> subtables)
    {
        subtables.Clear();
        if ((uint)lookupIndex >= LookupCount)
        {
            return 0;
        }
        int o = U16(_gsub, _lookupList + 2 + (lookupIndex * 2));
        if (o == 0)
        {
            return 0;
        }
        int l = _lookupList + o;
        if (!Fits(l, 6))
        {
            return 0;
        }
        int flag = U16(_gsub, l + 2);
        int count = U16(_gsub, l + 4);
        // Lookup: type, flag, count, offsets, then the mark filtering set when flagged.
        if (!Fits(l + 6, (count * 2L) + ((flag & 0x10) != 0 ? 2 : 0)))
        {
            return 0;
        }
        int type = U16(_gsub, l);
        bool ext = type == 7;
        if (ext)
        {
            if (count == 0)
            {
                return 0;
            }
            int first = U16(_gsub, l + 6);
            if (first == 0 || !Fits(l + first, 8) || U16(_gsub, l + first) != 1)
            {
                return 0;
            }
            type = U16(_gsub, l + first + 2);
        }
        for (int i = 0; i < count; i++)
        {
            int so = U16(_gsub, l + 6 + (i * 2));
            if (so == 0)
            {
                continue;
            }
            int s = l + so;
            if (ext)
            {
                // ExtensionSubstFormat1: format 1, the type, an Offset32 to the subtable.
                if (!Fits(s, 8) || U16(_gsub, s) != 1)
                {
                    continue;
                }
                uint eo = U32(_gsub, s + 4);
                if (eo == 0 || !Fits(s + (long)eo, 2))
                {
                    continue;
                }
                s += (int)eo;
            }
            subtables.Add(s);
        }
        return type;
    }

    /// <summary>The format of a subtable whose fixed part and first array fit, else 0.</summary>
    private int SubtableFormat(int type, int s)
    {
        if (!Fits(s, 2))
        {
            return 0;
        }
        int format = U16(_gsub, s);
        bool ok = (type, format) switch
        {
            (1, 1) => Fits(s, 6),
            (1, 2) or (2, 1) or (3, 1) or (4, 1) => Fits(s, 6) && Fits(s + 6, U16(_gsub, s + 4) * 2L),
            (5, 1) => Fits(s, 6) && Fits(s + 6, U16(_gsub, s + 4) * 2L),
            (5, 2) => Fits(s, 8) && Fits(s + 8, U16(_gsub, s + 6) * 2L),
            (5, 3) => Fits(s, 6) && Fits(s + 6, (U16(_gsub, s + 2) * 2L) + (U16(_gsub, s + 4) * 4L)),
            (6, 1) => Fits(s, 6) && Fits(s + 6, U16(_gsub, s + 4) * 2L),
            (6, 2) => Fits(s, 12) && Fits(s + 12, U16(_gsub, s + 10) * 2L),
            (6, 3) => ChainFormat3Fits(s),
            (8, 1) => ReverseFits(s),
            _ => false,
        };
        return ok ? format : 0;
    }

    private bool ChainFormat3Fits(int s)
    {
        int p = s + 2;
        for (int part = 0; part < 3; part++)
        {
            if (!Fits(p, 2))
            {
                return false;
            }
            p += 2 + (U16(_gsub, p) * 2);
        }
        return Fits(p, 2) && Fits(p + 2, U16(_gsub, p) * 4L);
    }

    private bool ReverseFits(int s)
    {
        int p = s + 4;
        for (int part = 0; part < 2; part++)
        {
            if (!Fits(p, 2))
            {
                return false;
            }
            p += 2 + (U16(_gsub, p) * 2);
        }
        return Fits(p, 2) && Fits(p + 2, U16(_gsub, p) * 2L);
    }

    /// <summary>The coverage at offset field <paramref name="at"/> of <paramref name="b"/> if it parses, else -1.</summary>
    private int CoverageAt(int b, int at)
    {
        int o = U16(_gsub, at);
        if (o == 0)
        {
            return -1;
        }
        int c = b + o;
        if (!Fits(c, 4))
        {
            return -1;
        }
        return U16(_gsub, c) switch
        {
            1 => Fits(c + 4, U16(_gsub, c + 2) * 2L) ? c : -1,
            2 => Fits(c + 4, U16(_gsub, c + 2) * 6L) ? c : -1,
            _ => -1,
        };
    }

    /// <summary><c>CoverageTable::get</c>: a binary search (format 1 glyphs, format 2 ranges); -1 when not covered.</summary>
    private int CoverageGet(int c, uint glyph)
    {
        if (glyph > 0xFFFF)
        {
            return -1;
        }
        int count = U16(_gsub, c + 2);
        int lo = 0, hi = count;
        bool ranges = U16(_gsub, c) == 2;
        while (lo < hi)
        {
            int mid = lo + ((hi - lo) >> 1);
            uint first = U16(_gsub, c + 4 + (mid * (ranges ? 6 : 2)));
            uint last = ranges ? U16(_gsub, c + 4 + (mid * 6) + 2) : first;
            if (last < glyph)
            {
                lo = mid + 1;
            }
            else if (first > glyph)
            {
                hi = mid;
            }
            else
            {
                return ranges ? (ushort)(U16(_gsub, c + 4 + (mid * 6) + 4) + glyph - first) : mid;
            }
        }
        return -1;
    }

    /// <summary>A nullable child at offset field <paramref name="at"/> of <paramref name="b"/>: a count then <paramref name="itemSize"/>-byte items.</summary>
    private int ChildArray(int b, int at, int itemSize, int countAt = 0, int headerSize = 2)
    {
        int o = U16(_gsub, at);
        if (o == 0)
        {
            return -1;
        }
        int c = b + o;
        return Fits(c, headerSize) && Fits(c + headerSize, U16(_gsub, c + countAt) * (long)itemSize) ? c : -1;
    }

    /// <summary>The lookup indices of a (Chained) SequenceRule's records, if the rule parses.</summary>
    private bool RuleRecords(int rule, bool chain, out int records, out int count)
    {
        records = count = 0;
        if (!chain)
        {
            // SequenceRule: glyphCount, seqLookupCount, inputSequence[glyphCount - 1], seqLookupRecords.
            if (!Fits(rule, 4))
            {
                return false;
            }
            int glyphCount = U16(_gsub, rule);
            count = U16(_gsub, rule + 2);
            records = rule + 4 + (Math.Max(glyphCount - 1, 0) * 2);
            return Fits(records, count * 4L);
        }
        int p = rule;
        for (int part = 0; part < 3; part++)
        {
            if (!Fits(p, 2))
            {
                return false;
            }
            int n = U16(_gsub, p);
            p += 2 + ((part == 1 ? Math.Max(n - 1, 0) : n) * 2);
        }
        if (!Fits(p, 2))
        {
            return false;
        }
        count = U16(_gsub, p);
        records = p + 2;
        return Fits(records, count * 4L);
    }

    /// <summary><c>GsubHandler</c>: captures the outputs of lookups and checks the blue characters' substitutions.</summary>
    private sealed class GsubHandler(AhShaper shaper, StyleClass style, GlyphStyle[] styles, byte[] visited)
    {
        private bool _needBlueSubsts = style.Feature is not null;
        private int _minGid = styles.Length, _maxGid;
        private int _depth;
        private readonly List<int> _scratch = [];

        private bool Insert(int lookupIndex)
        {
            int b = lookupIndex >> 3;
            byte mask = (byte)(1 << (lookupIndex & 7));
            if ((uint)b >= (uint)visited.Length || (visited[b] & mask) != 0)
            {
                return false;
            }
            visited[b] |= mask;
            return true;
        }

        /// <summary><c>process_lookup</c>: false when the nesting limit was exceeded (the error unwinds).</summary>
        public bool ProcessLookup(int lookupIndex)
        {
            if (_depth == MaxNestingDepth)
            {
                return false;
            }
            if (!Insert(lookupIndex))
            {
                return true;
            }
            _depth++;
            bool ok = ProcessLookupInner(lookupIndex);
            _depth--;
            return ok;
        }

        private bool ProcessLookupInner(int lookupIndex)
        {
            byte[] t = shaper._gsub;
            var subtables = new List<int>();
            int type = shaper.LookupSubtables(lookupIndex, subtables);
            foreach (int s in subtables)
            {
                int format = shaper.SubtableFormat(type, s);
                if (format == 0)
                {
                    continue;
                }
                switch (type)
                {
                    case 1 when format == 1:
                    {
                        int cov = shaper.CoverageAt(s, s + 2);
                        if (cov < 0)
                        {
                            continue;
                        }
                        int delta = (short)U16(t, s + 4);
                        foreach (uint g in Iterate(cov))
                        {
                            Capture((ushort)(g + delta));
                        }
                        if (_needBlueSubsts && _depth == 1)
                        {
                            CheckBlueCoverage(cov);
                        }
                        break;
                    }
                    case 1:
                    {
                        int n = U16(t, s + 4);
                        for (int i = 0; i < n; i++)
                        {
                            Capture(U16(t, s + 6 + (i * 2)));
                        }
                        if (_needBlueSubsts && _depth == 1)
                        {
                            CheckBlueCoverage(shaper.CoverageAt(s, s + 2));
                        }
                        break;
                    }
                    case 2 or 3:
                    {
                        // Sequences / AlternateSets: their glyphs.
                        int n = U16(t, s + 4);
                        for (int i = 0; i < n; i++)
                        {
                            int seq = shaper.ChildArray(s, s + 6 + (i * 2), 2);
                            if (seq < 0)
                            {
                                continue;
                            }
                            int m = U16(t, seq);
                            for (int k = 0; k < m; k++)
                            {
                                Capture(U16(t, seq + 2 + (k * 2)));
                            }
                        }
                        if (type == 2 && _needBlueSubsts && _depth == 1)
                        {
                            CheckBlueCoverage(shaper.CoverageAt(s, s + 2));
                        }
                        break;
                    }
                    case 4:
                    {
                        int n = U16(t, s + 4);
                        for (int i = 0; i < n; i++)
                        {
                            int set = shaper.ChildArray(s, s + 6 + (i * 2), 2);
                            if (set < 0)
                            {
                                continue;
                            }
                            int m = U16(t, set);
                            for (int k = 0; k < m; k++)
                            {
                                // Ligature: ligatureGlyph, componentCount, components[componentCount - 1].
                                int lo = U16(t, set + 2 + (k * 2));
                                int lig = set + lo;
                                if (lo == 0 || !shaper.Fits(lig, 4) || !shaper.Fits(lig + 4, Math.Max(U16(t, lig + 2) - 1, 0) * 2L))
                                {
                                    continue;
                                }
                                Capture(U16(t, lig));
                            }
                        }
                        break;
                    }
                    case 5 or 6:
                        if (!ContextLookups(t, s, format, chain: type == 6))
                        {
                            return false;
                        }
                        break;
                    case 8:
                    {
                        int p = s + 4;
                        p += 2 + (U16(t, p) * 2);
                        p += 2 + (U16(t, p) * 2);
                        int n = U16(t, p);
                        for (int i = 0; i < n; i++)
                        {
                            Capture(U16(t, p + 2 + (i * 2)));
                        }
                        break;
                    }
                    default:
                        break;
                }
            }
            return true;
        }

        /// <summary>The nested lookups of a (chained) context subtable's rules.</summary>
        private bool ContextLookups(byte[] t, int s, int format, bool chain)
        {
            if (format == 3)
            {
                int records, count;
                if (!chain)
                {
                    records = s + 6 + (U16(t, s + 2) * 2);
                    count = U16(t, s + 4);
                }
                else
                {
                    int p = s + 2;
                    for (int part = 0; part < 3; part++)
                    {
                        p += 2 + (U16(t, p) * 2);
                    }
                    count = U16(t, p);
                    records = p + 2;
                }
                return Records(t, records, count);
            }
            // Formats 1 and 2: the (class) rule sets, null ones skipped, then their rules.
            int countAt = chain ? (format == 1 ? s + 4 : s + 10) : (format == 1 ? s + 4 : s + 6);
            int n = U16(t, countAt);
            for (int i = 0; i < n; i++)
            {
                int set = shaper.ChildArray(s, countAt + 2 + (i * 2), 2);
                if (set < 0)
                {
                    continue;
                }
                int m = U16(t, set);
                for (int k = 0; k < m; k++)
                {
                    int ro = U16(t, set + 2 + (k * 2));
                    if (ro == 0 || !shaper.RuleRecords(set + ro, chain, out int records, out int count))
                    {
                        continue;
                    }
                    if (!Records(t, records, count))
                    {
                        return false;
                    }
                }
            }
            return true;
        }

        private bool Records(byte[] t, int records, int count)
        {
            for (int i = 0; i < count; i++)
            {
                if (!ProcessLookup(U16(t, records + (i * 4) + 2)))
                {
                    return false;
                }
            }
            return true;
        }

        /// <summary><c>CoverageTable::iter</c>: format 1 glyphs, then every glyph of each format 2 range.</summary>
        private IEnumerable<uint> Iterate(int c)
        {
            byte[] t = shaper._gsub;
            int count = U16(t, c + 2);
            if (U16(t, c) == 1)
            {
                for (int i = 0; i < count; i++)
                {
                    yield return U16(t, c + 4 + (i * 2));
                }
                yield break;
            }
            for (int i = 0; i < count; i++)
            {
                uint first = U16(t, c + 4 + (i * 6)), last = U16(t, c + 4 + (i * 6) + 2);
                for (uint g = first; g <= last; g++)
                {
                    yield return g;
                }
            }
        }

        /// <summary><c>check_blue_coverage</c>: some character of the style's blue strings is covered.</summary>
        private void CheckBlueCoverage(int cov)
        {
            if (cov < 0)
            {
                return;
            }
            foreach (BlueString blue in style.Script.Blues)
            {
                // The blue string's characters, spaces between the clusters included.
                for (int c = 0; c < blue.Clusters.Length; c++)
                {
                    if (c > 0 && Covered(cov, ' '))
                    {
                        _needBlueSubsts = false;
                        return;
                    }
                    foreach (int ch in blue.Clusters[c])
                    {
                        if (Covered(cov, ch))
                        {
                            _needBlueSubsts = false;
                            return;
                        }
                    }
                }
            }
        }

        private bool Covered(int cov, int ch)
        {
            uint gid = shaper._charmap.Map((uint)ch);
            return gid != 0 && shaper.CoverageGet(cov, gid) >= 0;
        }

        private void Capture(uint gid)
        {
            if (gid < (uint)styles.Length)
            {
                styles[gid] = styles[gid].WithFromGsubOutput();
                _minGid = Math.Min(_minGid, (int)gid);
                _maxGid = Math.Max(_maxGid, (int)gid);
            }
        }

        /// <summary><c>finish</c>: the range of touched glyphs, none when the blue characters have no substitution.</summary>
        public bool Finish(out int min, out int max)
        {
            visited.AsSpan().Clear();
            (min, max) = (_minGid, _maxGid);
            if (_minGid > _maxGid)
            {
                return false;
            }
            if (_needBlueSubsts)
            {
                for (int g = _minGid; g <= _maxGid; g++)
                {
                    styles[g] = styles[g].WithoutFromGsubOutput();
                }
                return false;
            }
            return true;
        }
    }

    // ---- ClusterShaper.

    /// <summary>
    /// <c>Shaper::cluster_shaper</c>: the lookups of the style's feature in the default language system of its
    /// script (with read-fonts' DFLT/dflt/latn fallbacks); null for a style without a feature or a font without it.
    /// </summary>
    public int[]? FeatureLookups(StyleClass style)
    {
        if (style.Feature is not { } featureName || !HasLists)
        {
            return null;
        }
        Span<uint> tags = stackalloc uint[3];
        int n = ScriptTagsFromUnicode(style.Script.Tag, tags);
        int index = -1;
        for (int i = 0; i < n && index < 0; i++)
        {
            index = ScriptIndexForTag(tags[i]);
        }
        foreach (string fallback in (ReadOnlySpan<string>)["DFLT", "dflt", "latn"])
        {
            if (index >= 0)
            {
                break;
            }
            index = ScriptIndexForTag(T(fallback));
        }
        if (index < 0)
        {
            return null;
        }
        int script = ScriptAt(index);
        int langSys = script < 0 ? -1 : LangSysAt(script, U16(_gsub, script));
        if (langSys < 0)
        {
            return null;
        }
        uint want = T(featureName);
        int featureCount = U16(_gsub, langSys + 4);
        for (int fi = 0; fi < featureCount; fi++)
        {
            int featureIndex = U16(_gsub, langSys + 6 + (fi * 2));
            if ((uint)featureIndex >= U16(_gsub, _featureList) || FeatureTag(featureIndex) != want)
            {
                continue;
            }
            int feat = FeatureAt(featureIndex);
            if (feat < 0)
            {
                return null;
            }
            var lookups = new int[U16(_gsub, feat + 2)];
            for (int li = 0; li < lookups.Length; li++)
            {
                lookups[li] = U16(_gsub, feat + 4 + (li * 2));
            }
            return lookups;
        }
        return null;
    }

    /// <summary><c>ClusterShaper::apply_lookup</c>: the first single substitution of the lookup that covers the glyph.</summary>
    public bool ApplySingle(int lookupIndex, ref uint glyph)
    {
        var subtables = new List<int>();
        int type = LookupSubtables(lookupIndex, subtables);
        if (type != 1)
        {
            return false;
        }
        foreach (int s in subtables)
        {
            int format = SubtableFormat(1, s);
            if (format == 0)
            {
                continue;
            }
            int cov = CoverageAt(s, s + 2);
            int ix = cov < 0 ? -1 : CoverageGet(cov, glyph);
            if (ix < 0)
            {
                continue;
            }
            if (format == 1)
            {
                glyph = (ushort)(glyph + (short)U16(_gsub, s + 4));
                return true;
            }
            if (ix >= U16(_gsub, s + 4))
            {
                continue;
            }
            glyph = U16(_gsub, s + 6 + (ix * 2));
            return true;
        }
        return false;
    }
}
