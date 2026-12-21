// Port of hb-depend.cc / hb-depend.hh / hb-subset-depend.h (hb_subset_depend_t), HB_EXPERIMENTAL_API in 15.2
// (HB_NO_SUBSET_DEPEND without it): the glyph dependency graph of a face, from GSUB, MATH, COLR, glyf, CFF (seac)
// and VARC, and the non-GSUB tables' depend (hb-ot-math-table.hh, COLR.hh / colrv1-depend.hh, glyf.hh,
// hb-ot-cff1-table.hh, VARC.cc).
using System.Diagnostics.CodeAnalysis;
using HarfBuzz.OT;
using HarfBuzz.Subset.Tables;

namespace HarfBuzz.Subset.Depend;

/// <summary><c>hb_subset_depend_edge_flags_t</c>: how an edge may over-approximate the closure.</summary>
[Flags]
public enum SubsetDependEdgeFlags : byte
{
    None = 0x00,

    /// <summary>The edge comes from a position of a multi-position contextual rule.</summary>
    FromContextPosition = 0x01,

    /// <summary>The edge comes from a contextual lookup called by another contextual rule (whose context is lost).</summary>
    FromNestedContext = 0x02,
}

/// <summary><c>hb_subset_depend_entry_t</c>: one dependency edge of a glyph.</summary>
/// <param name="TableTag">The table the edge comes from (GSUB, glyf, GLYF, CFF, COLR, MATH or VARC).</param>
/// <param name="Dependent">The glyph depended on.</param>
/// <param name="LayoutTag">The GSUB feature tag, or <see cref="uint.MaxValue"/> for other tables.</param>
/// <param name="LigatureSetIndex">The set of a ligature's glyphs (<see cref="SubsetDepend.LookupSet"/>), or <see cref="uint.MaxValue"/>.</param>
/// <param name="ContextSetIndex">The set of a contextual rule's other requirements, or <see cref="uint.MaxValue"/>.</param>
/// <param name="Flags">The edge flags.</param>
public readonly record struct SubsetDependEntry(uint TableTag, uint Dependent, uint LayoutTag, uint LigatureSetIndex, uint ContextSetIndex,
    SubsetDependEdgeFlags Flags);

/// <summary>
/// <c>hb_subset_depend_t</c>: the glyph dependency graph of a face (experimental, as HarfBuzz's HB_EXPERIMENTAL_API).
/// Context sets hold glyphs and, with the high bit set (<see cref="ContextSetFlag"/>), indices of other sets of which
/// one glyph is required. Unicode variation sequences are not edges (use the cmap).
/// </summary>
[Experimental(SubsetExperimental.DiagnosticId)]
public sealed class SubsetDepend
{
    /// <summary>The high bit of a context set element marks the index of another set (<c>HB_DEPEND_CONTEXT_SET_FLAG</c>).</summary>
    public const uint ContextSetFlag = DependBuilder.ContextSetFlag;

    private readonly List<DependEdge>[] _glyphDependencies;
    private readonly List<Set> _sets;

    private SubsetDepend(DependBuilder data)
    {
        _glyphDependencies = data.GlyphDependencies;
        _sets = data.Sets;
    }

    /// <summary>
    /// <c>hb_subset_depend_from_face_or_fail</c>: the graph of <paramref name="face"/>, or null when it cannot be built
    /// completely (a budget, edge or recursion limit was hit, or a table is broken in a way that fails it).
    /// </summary>
    public static SubsetDepend? FromFaceOrFail(Face face)
    {
        var builder = new DependBuilder(face.GlyphCount);
        return Compile(builder, face) ? new SubsetDepend(builder) : null;
    }

    /// <summary>The number of dependency edges of <paramref name="gid"/> (0 out of range).</summary>
    public int GetEntryCount(uint gid) => gid < (uint)_glyphDependencies.Length ? _glyphDependencies[gid].Count : 0;

    /// <summary>
    /// <c>hb_subset_depend_lookup_glyph</c>: copies the edges of <paramref name="gid"/> from
    /// <paramref name="startOffset"/> into <paramref name="entries"/>, sets <paramref name="written"/> and returns the
    /// total number of edges of the glyph.
    /// </summary>
    public int LookupGlyph(uint gid, int startOffset, Span<SubsetDependEntry> entries, out int written)
    {
        int total = GetEntryCount(gid);
        written = Math.Min(entries.Length, startOffset >= 0 && startOffset < total ? total - startOffset : 0);
        for (int i = 0; i < written; i++)
        {
            DependEdge d = _glyphDependencies[gid][startOffset + i];
            entries[i] = new SubsetDependEntry(d.TableTag, d.Dependent, d.LayoutTag, d.LigatureSet, d.ContextSet, d.Flags);
        }
        return total;
    }

    /// <summary>The edges of <paramref name="gid"/>, in order.</summary>
    public SubsetDependEntry[] GetEntries(uint gid)
    {
        var entries = new SubsetDependEntry[GetEntryCount(gid)];
        LookupGlyph(gid, 0, entries, out _);
        return entries;
    }

    /// <summary><c>hb_subset_depend_lookup_set</c>: copies set <paramref name="index"/> (a ligature or context set) into <paramref name="output"/>.</summary>
    public bool LookupSet(uint index, Set output)
    {
        if (index >= (uint)_sets.Count)
        {
            return false;
        }
        output.SetFrom(_sets[(int)index]);
        return true;
    }

    /// <summary><c>hb_depend_data_builder_t::compile</c>.</summary>
    private static bool Compile(DependBuilder b, Face face)
    {
        // hb_ot_layout_has_substitution forces the GSUB accelerator first.
        if (face.Ot.Gsub.HasData)
        {
            OT.Layout.LayoutClosure.GsubDepend(b, face);
        }
        MathDepend(b, face);
        ColrDepend(b, face);
        GlyfDepend(b, face);
        CffDepend(b, face);
        if (!VarcSubset.Depend(face, b.AddDepend, ref b.BudgetRemaining))
        {
            b.Fail();
        }
        return b.Successful;
    }

    /// <summary><c>MATH::depend</c> → <c>MathVariants::depend</c>: each construction's variants and assembly parts.</summary>
    private static void MathDepend(DependBuilder b, Face face)
    {
        ReadOnlySpan<byte> t = face.SanitizedTable(OtTags.Math);
        if (t.Length < 10 || R.U32(t, 0) == 0)
        {
            return;
        }
        int mv = R.U16(t, 8);
        if (mv == 0)
        {
            return;
        }
        int vertCoverage = R.U16(t, mv + 2), horizCoverage = R.U16(t, mv + 4);
        int vertCount = R.U16(t, mv + 6), horizCount = R.U16(t, mv + 8);
        var glyphs = new List<uint>();
        MathPart(b, t, mv, vertCoverage, 0, vertCount, glyphs);
        MathPart(b, t, mv, horizCoverage, vertCount, horizCount, glyphs);
    }

    private static void MathPart(DependBuilder b, ReadOnlySpan<byte> t, int mv, int coverage, int first, int count, List<uint> glyphs)
    {
        if (coverage == 0)
        {
            return;
        }
        OT.Layout.CoverageSet.Iterate(t, mv + coverage, glyphs, count);
        for (int i = 0; i < glyphs.Count; i++)
        {
            uint source = glyphs[i];
            int o = R.U16(t, mv + 10 + ((first + i) * 2));
            if (o == 0)
            {
                continue;
            }
            int mgc = mv + o;
            // MathGlyphConstruction: the assembly's parts, then the variants.
            int assembly = R.U16(t, mgc);
            if (assembly != 0)
            {
                int a = mgc + assembly;
                int parts = R.U16(t, a + 4);
                for (int k = 0; k < parts; k++)
                {
                    b.AddDepend(source, OtTags.Math, R.U16(t, a + 6 + (k * 10)));
                }
            }
            int variants = R.U16(t, mgc + 2);
            for (int k = 0; k < variants; k++)
            {
                b.AddDepend(source, OtTags.Math, R.U16(t, mgc + 4 + (k * 4)));
            }
        }
    }

    private const int SanitizeMaxOpsFactor = 64, SanitizeMaxOpsMin = 16384, SanitizeMaxOpsMax = 0x3FFFFFFF;

    /// <summary><c>hb_colrv1_depend_context_t</c>.</summary>
    private sealed class ColrContext(ColrTable colr, DependBuilder b)
    {
        public readonly ColrTable Colr = colr;
        public readonly DependBuilder B = b;
        public readonly Set VisitedPaint = new();
        public int MaxOps = (int)Math.Clamp((ulong)colr.T.Length * SanitizeMaxOpsFactor, SanitizeMaxOpsMin, SanitizeMaxOpsMax);
        public int NestingLevelLeft = 64;
        public uint SourceGid;

        public bool SpendOps(uint count = 1)
        {
            MaxOps -= (int)count;
            if (MaxOps < 0)
            {
                MaxOps = -1;
                return B.Fail();
            }
            return true;
        }
    }

    /// <summary><c>COLR::depend</c>: v0 layers, then the v1 paint graph of each base glyph.</summary>
    private static void ColrDepend(DependBuilder b, Face face)
    {
        byte[] t = face.ReferenceSanitizedTable(OtTags.Colr).ToArray();
        var colr = new ColrTable(t);
        // COLR::has_data: v0 data or a non-zero version.
        if (!colr.Valid || (colr.NumBaseGlyphs == 0 && colr.Version == 0))
        {
            return;
        }
        var c = new ColrContext(colr, b);
        for (int i = 0; i < colr.NumBaseGlyphs; i++)
        {
            int rec = colr.BaseGlyphs + (i * 6);
            uint glyph = R.U16(t, rec);
            uint firstLayer = R.U16(t, rec + 2), numLayers = R.U16(t, rec + 4);
            // sub_array (firstLayerIdx, numLayers) of the numLayers layer records.
            uint total = (uint)colr.NumLayers;
            uint start = Math.Min(firstLayer, total);
            uint count = Math.Min(numLayers, total - start);
            if (!c.SpendOps(count))
            {
                return;
            }
            for (uint k = 0; k < count; k++)
            {
                b.AddDepend(glyph, OtTags.Colr, R.U16(t, colr.Layers + (int)((start + k) * 4)));
            }
        }
        // has_v1_data
        if (colr.Version < 1 || colr.BaseGlyphListCount == 0)
        {
            return;
        }
        int list = colr.BaseGlyphList;
        for (int i = 0; i < colr.BaseGlyphListCount; i++)
        {
            if (!b.Successful)
            {
                return;
            }
            int rec = list + 4 + (i * 6);
            c.SourceGid = R.U16(t, rec);
            c.VisitedPaint.Clear();
            uint o = R.U32(t, rec + 2);
            ColrDispatch(c, o == 0 ? 0 : list + (int)o);
        }
    }

    /// <summary><c>hb_colrv1_depend_context_t::dispatch</c> of a Paint (Null and unknown formats are not dispatched).</summary>
    private static void ColrDispatch(ColrContext c, int paint)
    {
        byte[] t = c.Colr.T;
        if (paint == 0 || paint >= t.Length || t[paint] is 0 or > 33)
        {
            return;
        }
        if (!c.SpendOps() || c.NestingLevelLeft == 0)
        {
            return;
        }
        if (c.VisitedPaint.Has((uint)paint))
        {
            return;
        }
        c.VisitedPaint.Add((uint)paint);
        c.NestingLevelLeft--;
        PaintDepend(c, paint);
        c.NestingLevelLeft++;
    }

    private static int Off24(byte[] t, int b, int at)
    {
        uint o = R.U24(t, b + at);
        return o == 0 ? 0 : b + (int)o;
    }

    private static void PaintDepend(ColrContext c, int p)
    {
        byte[] t = c.Colr.T;
        int format = t[p];
        switch (format)
        {
            case 1:
            {
                // PaintColrLayers: the whole layer run is charged.
                uint num = t[p + 1];
                uint first = R.U32(t, p + 2);
                if (!c.SpendOps(num))
                {
                    return;
                }
                for (uint i = first; i < unchecked(first + num); i++)
                {
                    ColrDispatch(c, c.Colr.LayerPaint(i));
                }
                return;
            }
            case 10 or 33:
            {
                // PaintGlyph: a glyph filling its own outline is not a dependency.
                uint gid = format == 10 ? R.U16(t, p + 4) : R.U24(t, p + 4);
                if (gid != c.SourceGid)
                {
                    c.B.AddDepend(c.SourceGid, OtTags.Colr, gid);
                }
                ColrDispatch(c, Off24(t, p, 1));
                return;
            }
            case 11:
            {
                uint gid = R.U16(t, p + 1);
                if (!c.Colr.HasBaseGlyphPaint(gid))
                {
                    return;
                }
                c.B.AddDepend(c.SourceGid, OtTags.Colr, gid);
                ColrDispatch(c, c.Colr.BaseGlyphPaint(gid));
                return;
            }
            case 12 or 13:
                ColrDispatch(c, Off24(t, p, 1));
                return;
            case 32:
                ColrDispatch(c, Off24(t, p, 1));
                ColrDispatch(c, Off24(t, p, 5));
                return;
            case >= 14 and <= 31:
                ColrDispatch(c, Off24(t, p, 1));
                return;
            default:
                return;
        }
    }

    /// <summary><c>glyf_accelerator_t::depend</c>: the components of every composite glyph.</summary>
    private static void GlyfDepend(DependBuilder b, Face face)
    {
        OtFace ot = face.Ot;
        if (!ot.HasGlyf)
        {
            return;
        }
        uint tag = ot.GlyfExtended ? OtTags.BigGlyf : OtTags.Glyf;
        for (uint gid = 0; gid < (uint)ot.GlyfGlyphCount; gid++)
        {
            ReadOnlySpan<byte> g = ot.GlyphData(gid);
            if (g.Length < 10 || R.I16(g, 0) > -1)
            {
                continue;
            }
            foreach (Glyf.Component item in Glyf.Components(g, ot.GlyfExtended))
            {
                b.AddDepend(gid, tag, item.Glyph);
            }
        }
    }

    /// <summary><c>cff1_subset_accelerator_t::depend</c>: the base and accent of every seac glyph.</summary>
    private static void CffDepend(DependBuilder b, Face face)
    {
        ReadOnlySpan<byte> table = face.Table(OtTags.Cff);
        if (table.Length == 0)
        {
            return;
        }
        var cff = new Cff.Cff1Accelerator(table.ToArray(), (uint)face.GlyphCount);
        if (!cff.IsValid)
        {
            return;
        }
        long budget = Cff.Cff1CsOpset.GetSubsetBudget(table.Length);
        for (uint gid = 0; gid < cff.NumGlyphs; gid++)
        {
            if (cff.GetSeacComponents(gid, out uint baseGlyph, out uint accent, ref budget))
            {
                b.AddDepend(gid, OtTags.Cff, baseGlyph);
                b.AddDepend(gid, OtTags.Cff, accent);
            }
        }
        // Exhaustion leaves the budget at exactly 0.
        if (budget <= 0)
        {
            b.Fail();
        }
    }
}
