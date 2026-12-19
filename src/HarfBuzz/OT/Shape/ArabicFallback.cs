// Port of hb-ot-shaper-arabic-fallback.hh: synthesizes GSUB lookups from the Arabic Presentation
// Forms in the font's cmap, or, for fonts that look Windows-1256-encoded, uses the hand-coded lookups
// of hb-ot-shaper-arabic-win1256.hh (ArabicWin1256.Generated.cs).
using HarfBuzz.OT.Layout;

namespace HarfBuzz.OT.Shape;

internal sealed class ArabicFallbackPlan
{
    private static readonly uint[] FallbackFeatures =
    [
        OtTags.T("init"), OtTags.T("medi"), OtTags.T("fina"), OtTags.T("isol"), OtTags.T("rlig"), OtTags.T("rlig"), OtTags.T("rlig"),
    ];

    private readonly List<uint> _masks = [];
    private GsubGpos? _table;

    private static bool GetGlyph(Font font, uint u, out uint glyph) => font.TryGetNominalGlyph(u, out glyph);

    /// <summary>Serializes a GSUB SingleSubstFormat2 lookup.</summary>
    private static byte[]? SynthesizeSingle(Font font, int featureIndex)
    {
        var pairs = new List<(ushort Glyph, ushort Substitute)>();
        ReadOnlySpan<ushort> table = ArabicTables.ShapingTable;
        for (uint u = ArabicTables.ShapingTableFirst; u <= ArabicTables.ShapingTableLast; u++)
        {
            uint s = table[(int)((u - ArabicTables.ShapingTableFirst) * 4) + featureIndex];
            if (s == 0 || !GetGlyph(font, u, out uint uGlyph) || !GetGlyph(font, s, out uint sGlyph) ||
                uGlyph == sGlyph || uGlyph > 0xFFFF || sGlyph > 0xFFFF)
            {
                continue;
            }
            pairs.Add(((ushort)uGlyph, (ushort)sGlyph));
        }
        if (pairs.Count == 0)
        {
            return null;
        }
        // Stable sort by glyph.
        pairs = [.. pairs.Select((p, i) => (p, i)).OrderBy(x => x.p.Glyph).ThenBy(x => x.i).Select(x => x.p)];
        var w = new Writer();
        // Lookup: type 1, flag IgnoreMarks, 1 subtable.
        w.U16(1);
        w.U16((ushort)LookupFlag.IgnoreMarks);
        w.U16(1);
        w.U16(8);
        // SingleSubstFormat2 at offset 8.
        int sub = w.Length;
        w.U16(2);
        int covFix = w.Length;
        w.U16(0);
        w.U16((ushort)pairs.Count);
        foreach ((ushort _, ushort s) in pairs)
        {
            w.U16(s);
        }
        w.Patch(covFix, (ushort)(w.Length - sub));
        WriteCoverage(w, pairs.Select(p => p.Glyph).ToList());
        return w.ToArray();
    }

    private static void WriteCoverage(Writer w, List<ushort> glyphs)
    {
        w.U16(1);
        w.U16((ushort)glyphs.Count);
        foreach (ushort g in glyphs)
        {
            w.U16(g);
        }
    }

    /// <summary>Serializes a GSUB LigatureSubstFormat1 lookup from a flattened table.</summary>
    private static byte[]? SynthesizeLigature(Font font, ReadOnlySpan<ushort> table, int componentCount, uint lookupFlags)
    {
        var firsts = new List<(ushort Glyph, int Index, int Offset)>();
        for (int o = 0, idx = 0; o < table.Length; idx++)
        {
            uint firstU = table[o];
            int n = table[o + 1];
            if (GetGlyph(font, firstU, out uint firstGlyph))
            {
                firsts.Add(((ushort)firstGlyph, idx, o));
            }
            o += 2 + (n * (componentCount + 1));
        }
        firsts = [.. firsts.Select((p, i) => (p, i)).OrderBy(x => x.p.Glyph).ThenBy(x => x.i).Select(x => x.p)];
        var sets = new List<List<(ushort Lig, ushort[] Components)>>();
        int numLigatures = 0;
        foreach ((ushort _, int _, int o) in firsts)
        {
            var set = new List<(ushort, ushort[])>();
            int n = table[o + 1];
            for (int k = 0; k < n; k++)
            {
                int e = o + 2 + (k * (componentCount + 1));
                uint ligatureU = table[e + componentCount];
                if (!GetGlyph(font, ligatureU, out uint ligatureGlyph))
                {
                    continue;
                }
                var comps = new ushort[componentCount];
                bool matched = true;
                for (int j = 0; j < componentCount; j++)
                {
                    uint cu = table[e + j];
                    if (cu == 0 || !font.TryGetNominalGlyph(cu, out uint cg))
                    {
                        matched = false;
                        break;
                    }
                    comps[j] = (ushort)cg;
                }
                if (!matched)
                {
                    continue;
                }
                set.Add(((ushort)ligatureGlyph, comps));
                numLigatures++;
            }
            sets.Add(set);
        }
        if (numLigatures == 0)
        {
            return null;
        }
        var w = new Writer();
        w.U16(4);
        w.U16((ushort)lookupFlags);
        w.U16(1);
        w.U16(8);
        int sub = w.Length;
        w.U16(1);
        int covFix = w.Length;
        w.U16(0);
        w.U16((ushort)firsts.Count);
        int setOffsets = w.Length;
        for (int i = 0; i < firsts.Count; i++)
        {
            w.U16(0);
        }
        for (int i = 0; i < sets.Count; i++)
        {
            int setStart = w.Length;
            w.Patch(setOffsets + (i * 2), (ushort)(setStart - sub));
            w.U16((ushort)sets[i].Count);
            int ligOffsets = w.Length;
            for (int k = 0; k < sets[i].Count; k++)
            {
                w.U16(0);
            }
            for (int k = 0; k < sets[i].Count; k++)
            {
                w.Patch(ligOffsets + (k * 2), (ushort)(w.Length - setStart));
                (ushort lig, ushort[] comps) = sets[i][k];
                w.U16(lig);
                w.U16((ushort)(comps.Length + 1));
                foreach (ushort c in comps)
                {
                    w.U16(c);
                }
            }
        }
        w.Patch(covFix, (ushort)(w.Length - sub));
        WriteCoverage(w, firsts.Select(f => f.Glyph).ToList());
        return w.ToArray();
    }

    private static byte[]? Synthesize(Font font, int featureIndex) => featureIndex switch
    {
        < 4 => SynthesizeSingle(font, featureIndex),
        4 => SynthesizeLigature(font, ArabicTables.Ligature3Table, 2, LookupFlag.IgnoreMarks),
        5 => SynthesizeLigature(font, ArabicTables.LigatureTable, 1, LookupFlag.IgnoreMarks),
        _ => SynthesizeLigature(font, ArabicTables.LigatureMarkTable, 1, 0),
    };

    public static ArabicFallbackPlan Create(ShapePlan plan, Font font)
    {
        var fallback = new ArabicFallbackPlan();
        var lookups = new List<byte[]>();
        for (int i = 0; i < FallbackFeatures.Length; i++)
        {
            uint mask = plan.Map.Get1Mask(FallbackFeatures[i]);
            if (mask == 0)
            {
                continue;
            }
            byte[]? lookup = Synthesize(font, i);
            if (lookup is not null)
            {
                fallback._masks.Add(mask);
                lookups.Add(lookup);
            }
        }
        if (lookups.Count > 0)
        {
            fallback._table = new GsubGpos(BuildTable(lookups), gsub: true);
        }
        else
        {
            fallback.InitWin1256(plan, font);
        }
        return fallback;
    }

    /// <summary><c>arabic_fallback_plan_init_win1256</c>.</summary>
    private void InitWin1256(ShapePlan plan, Font font)
    {
        // Does this font look like it's Windows-1256-encoded?
        if (!(GetGlyph(font, 0x0627u, out uint g) && g == 199 /* ALEF */ &&
              GetGlyph(font, 0x0644u, out g) && g == 225 /* LAM */ &&
              GetGlyph(font, 0x0649u, out g) && g == 236 /* ALEF MAKSURA */ &&
              GetGlyph(font, 0x064Au, out g) && g == 237 /* YEH */ &&
              GetGlyph(font, 0x0652u, out g) && g == 250 /* SUKUN */))
        {
            return;
        }
        ReadOnlySpan<byte> blob = ArabicWin1256.GsubLookups;
        int count = R.U16(blob, 0);
        var offsets = new List<int>();
        for (int i = 0; i < count; i++)
        {
            uint mask = plan.Map.Get1Mask(R.U32(blob, 2 + (i * 6)));
            if (mask != 0)
            {
                _masks.Add(mask);
                offsets.Add(R.U16(blob, 2 + (i * 6) + 4));
            }
        }
        if (offsets.Count == 0)
        {
            return;
        }
        // A GSUB table whose LookupList points into a copy of the manifest blob.
        var w = new Writer();
        w.U32(0x00010000);
        w.U16(10);
        w.U16(12);
        w.U16(14);
        w.U16(0);
        w.U16(0);
        int lookupList = w.Length;
        int blobStart = lookupList + 2 + (offsets.Count * 2);
        w.U16((ushort)offsets.Count);
        foreach (int o in offsets)
        {
            w.U16((ushort)(blobStart + o - lookupList));
        }
        w.Bytes(blob.ToArray());
        _table = new GsubGpos(w.ToArray(), gsub: true);
    }

    /// <summary>A minimal GSUB 1.0 table with empty script/feature lists and <paramref name="lookups"/>.</summary>
    private static byte[] BuildTable(List<byte[]> lookups)
    {
        var w = new Writer();
        w.U32(0x00010000);
        w.U16(10);
        w.U16(12);
        w.U16(14);
        w.U16(0); // ScriptList: 0 scripts.
        w.U16(0); // FeatureList: 0 features.
        int lookupList = w.Length;
        w.U16((ushort)lookups.Count);
        int offsets = w.Length;
        foreach (byte[] _ in lookups)
        {
            w.U16(0);
        }
        for (int i = 0; i < lookups.Count; i++)
        {
            w.Patch(offsets + (i * 2), (ushort)(w.Length - lookupList));
            w.Bytes(lookups[i]);
        }
        return w.ToArray();
    }

    public void Shape(Font font, Buffer buffer)
    {
        if (_table is null)
        {
            return;
        }
        var c = new ApplyContext(0, font, buffer, _table);
        for (int i = 0; i < _masks.Count; i++)
        {
            LookupInfo? l = _table.GetLookup(i);
            if (l is null)
            {
                continue;
            }
            c.SetLookupMask(_masks[i]);
            OtLayout.SubstituteLookup(c, l);
        }
    }

    private sealed class Writer
    {
        private readonly List<byte> _bytes = [];

        public int Length => _bytes.Count;

        public void U16(ushort v)
        {
            _bytes.Add((byte)(v >> 8));
            _bytes.Add((byte)v);
        }

        public void U32(uint v)
        {
            U16((ushort)(v >> 16));
            U16((ushort)v);
        }

        public void Bytes(byte[] b) => _bytes.AddRange(b);

        public void Patch(int at, ushort v)
        {
            _bytes[at] = (byte)(v >> 8);
            _bytes[at + 1] = (byte)v;
        }

        public byte[] ToArray() => [.. _bytes];
    }
}
