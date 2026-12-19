using System.Diagnostics.CodeAnalysis;
using System.Text;
using HarfBuzz.Tables;
using static HarfBuzz.BigEndian;

namespace HarfBuzz;

/// <summary>
/// One face of an OpenType/TrueType font file (a TTC collection holds several). Parsing reads
/// directly from <see cref="Data"/> without copying; queries do not allocate. Instances are
/// immutable apart from internal caches and are safe to share between threads.
/// </summary>
public sealed class FontFace
{
    private readonly ReadOnlyMemory<byte> _data;
    private readonly HheaTable _hhea;
    private readonly int _hmtx, _hmtxLength;
    private readonly int _glyf, _glyfLength, _loca, _locaLength;
    private readonly bool _longLoca;
    private readonly int _cff, _cffLength;
    private readonly CffTable? _cffTable;
    private readonly CmapTable _cmap;
    private readonly KernTable _kern;

    private FontFace(ReadOnlyMemory<byte> data, int faceIndex)
    {
        _data = data;
        FaceIndex = faceIndex;
        var f = data.Span;
        int dir = GetDirectoryOffset(f, faceIndex);
        uint version = U32(f, dir);
        if (version is not (0x00010000 or 0x4F54544F /* OTTO */ or 0x74727565 /* true */))
        {
            throw new FontFormatException($"Unsupported sfnt version 0x{version:X8}.");
        }
        int numTables = U16(f, dir + 4);
        var tables = new TableDirectory(f, dir + 12, numTables);

        var head = HeadTable.Parse(tables.Get(f, Tags.Head));
        _hhea = HheaTable.Parse(tables.Get(f, Tags.Hhea));
        GlyphCount = MaxpTable.NumGlyphs(tables.Get(f, Tags.Maxp));
        var os2 = Os2Table.TryParse(tables.Get(f, Tags.Os2));
        var post = PostTable.TryParse(tables.Get(f, Tags.Post));
        UnitsPerEm = head.UnitsPerEm;

        (_hmtx, _hmtxLength) = tables.Find(Tags.Hmtx);
        if (_hmtxLength < _hhea.NumberOfHMetrics * 4 || _hhea.NumberOfHMetrics == 0)
        {
            throw new FontFormatException("hmtx table is missing or too short.");
        }
        (_glyf, _glyfLength) = tables.Find(Tags.Glyf);
        (_loca, _locaLength) = tables.Find(Tags.Loca);
        _longLoca = head.IndexToLocFormat != 0;
        (_cff, _cffLength) = tables.Find(Tags.Cff);
        if (_glyfLength > 0 && _locaLength > 0)
        {
            OutlineFormat = OutlineFormat.TrueType;
        }
        else if (_cffLength > 0)
        {
            _cffTable = CffTable.Parse(f.Slice(_cff, _cffLength));
            OutlineFormat = OutlineFormat.Cff;
        }
        else if (tables.Find(Tags.Cff2).Length > 0)
        {
            // CFF2 outlines are drawn by the port (hb-ot-cff2), like glyf.
            OutlineFormat = OutlineFormat.Cff;
        }
        var (cmap, cmapLength) = tables.Find(Tags.Cmap);
        _cmap = CmapTable.Select(f, cmap, cmapLength);
        var (kern, kernLength) = tables.Find(Tags.Kern);
        _kern = KernTable.Parse(f, kern, kernLength);

        HasColorGlyphs = tables.Find(Tags.Colr).Length > 0 || tables.Find(Tags.Cbdt).Length > 0 || tables.Find(Tags.Sbix).Length > 0;
        IsVariable = tables.Find(Tags.Fvar).Length > 0;

        var name = tables.Get(f, Tags.Name);
        FamilyName = NameTable.Get(name, NameId.TypographicFamilyName) ?? NameTable.Get(name, NameId.FamilyName) ?? string.Empty;
        SubfamilyName = NameTable.Get(name, NameId.TypographicSubfamilyName) ?? NameTable.Get(name, NameId.SubfamilyName) ?? string.Empty;
        LegacyFamilyName = NameTable.Get(name, NameId.FamilyName) ?? FamilyName;
        FullName = NameTable.Get(name, NameId.FullName) ?? FamilyName;
        PostScriptName = NameTable.Get(name, NameId.PostScriptName) ?? string.Empty;

        Weight = DescribeWeight(os2, head);
        Style = DescribeStyle(os2, head);
        Stretch = new FontStretch((byte)Math.Clamp((int)(os2?.WidthClass ?? 5), 1, 9));
        IsMonospace = post is { IsFixedPitch: true } || os2 is { PanoseFamilyType: 2, PanoseProportion: 9 };
        ItalicAngle = post?.ItalicAngle ?? 0;
        Metrics = ComputeMetrics(head, os2, post);
    }

    /// <summary>The font file data this face reads from.</summary>
    public ReadOnlyMemory<byte> Data => _data;

    /// <summary>Index of this face in its file (0 unless the file is a TTC collection).</summary>
    public int FaceIndex { get; }

    public int UnitsPerEm { get; }

    public int GlyphCount { get; }

    /// <summary>Typographic family name (name ID 16, falling back to ID 1).</summary>
    public string FamilyName { get; }

    /// <summary>The legacy family name (name ID 1), which groups at most four styles.</summary>
    public string LegacyFamilyName { get; }

    /// <summary>Typographic subfamily (style) name, such as "Bold Italic".</summary>
    public string SubfamilyName { get; }

    public string FullName { get; }

    public string PostScriptName { get; }

    public FontWeight Weight { get; private set; }

    public FontStyle Style { get; }

    public FontStretch Stretch { get; }

    public bool IsItalic => Style != FontStyle.Normal;

    public bool IsMonospace { get; }

    public float ItalicAngle { get; }

    public FontMetrics Metrics { get; }

    public OutlineFormat OutlineFormat { get; }

    /// <summary>True when the font has color glyph tables (COLR, CBDT or sbix); see <see cref="Raster.ColorGlyphRasterizer"/>.</summary>
    public bool HasColorGlyphs { get; }

    /// <summary>True for variable fonts (an fvar table); <see cref="WithVariations"/> makes instances.</summary>
    public bool IsVariable { get; }

    private Font? _hbFont;
    private Variation[] _variations = [];
    private bool _isInstance;

    /// <summary>The HarfBuzz font for this face at a scale of one unit per em (positions in font units).</summary>
    internal Font HbFont => _hbFont ?? Interlocked.CompareExchange(ref _hbFont, new Font(new Face(_data, FaceIndex)), null) ?? _hbFont;

    /// <summary>The variation settings of this instance (empty for the default instance).</summary>
    public ReadOnlySpan<Variation> Variations => _variations;

    /// <summary>The fvar axes (<c>hb_ot_var_get_axis_infos</c>): tag, minimum, default and maximum in design units.</summary>
    public IReadOnlyList<VariationAxis> VariationAxes
    {
        get
        {
            var fvar = new OT.Var.Fvar(HbFont.Face);
            var axes = new VariationAxis[fvar.AxisCount];
            for (int a = 0; a < axes.Length; a++)
            {
                fvar.GetAxis(a, out float min, out float def, out float max);
                axes[a] = new VariationAxis(fvar.AxisTag(a), min, def, max);
            }
            return axes;
        }
    }

    /// <summary>
    /// An instance of this variable face at <paramref name="variations"/> (axis values in design
    /// units, clamped to the axes): shaping uses the varied metrics (HVAR, gvar phantom points),
    /// outlines and bounds of glyf fonts follow gvar, and <see cref="Weight"/> follows the wght
    /// axis. CFF2 outlines are not varied. Returns this face when it is not variable.
    /// </summary>
    public FontFace WithVariations(ReadOnlySpan<Variation> variations)
    {
        if (!IsVariable || variations.IsEmpty)
        {
            return this;
        }
        var instance = (FontFace)MemberwiseClone();
        var font = new Font(HbFont.Face);
        font.SetVariations(variations);
        instance._hbFont = font;
        instance._variations = variations.ToArray();
        instance._isInstance = true;
        foreach (VariationAxis axis in VariationAxes)
        {
            foreach (Variation v in variations)
            {
                if (v.Tag == axis.Tag && axis.Tag == Tag.Create('w', 'g', 'h', 't'))
                {
                    instance.Weight = new FontWeight((ushort)Math.Clamp(MathF.Round(Math.Clamp(v.Value, axis.Min, axis.Max)), 1, 1000));
                }
            }
        }
        return instance;
    }

    // ---------------------------------------------------------------- loading

    /// <summary>Parses face <paramref name="faceIndex"/> of the font in <paramref name="data"/>.</summary>
    /// <exception cref="FontFormatException">The data is not a supported font.</exception>
    public static FontFace Load(ReadOnlyMemory<byte> data, int faceIndex = 0)
    {
        try
        {
            return new FontFace(data, faceIndex);
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or IndexOutOfRangeException or ArgumentException)
        {
            throw new FontFormatException("The font data is truncated or malformed.", e);
        }
    }

    /// <summary>Tries to parse a face, returning false for malformed or unsupported data.</summary>
    public static bool TryLoad(ReadOnlyMemory<byte> data, int faceIndex, [NotNullWhen(true)] out FontFace? face)
    {
        try
        {
            face = Load(data, faceIndex);
            return true;
        }
        catch (FontFormatException)
        {
            face = null;
            return false;
        }
    }

    /// <summary>Loads a face from a file, either reading it into memory or memory-mapping it.</summary>
    public static FontFace Load(string path, int faceIndex = 0, FontDataLoading loading = FontDataLoading.ReadAll) =>
        Load(FontData.Open(path, loading), faceIndex);

    /// <summary>Reads a font file asynchronously and parses face <paramref name="faceIndex"/>.</summary>
    public static async Task<FontFace> LoadAsync(string path, int faceIndex = 0, CancellationToken cancellationToken = default)
    {
        var data = await FontData.ReadAsync(path, cancellationToken).ConfigureAwait(false);
        return Load(data, faceIndex);
    }

    /// <summary>Loads every face of a font file or collection.</summary>
    public static FontFace[] LoadAll(ReadOnlyMemory<byte> data)
    {
        int count = GetFaceCount(data.Span);
        var faces = new FontFace[count];
        for (int i = 0; i < count; i++)
        {
            faces[i] = Load(data, i);
        }
        return faces;
    }

    /// <summary>Returns the number of faces in a font file: 1 for plain sfnt files, n for TTC, 0 if unrecognized.</summary>
    public static int GetFaceCount(ReadOnlySpan<byte> data)
    {
        if (data.Length < 12)
        {
            return 0;
        }
        uint tag = U32(data, 0);
        return tag switch
        {
            0x74746366 => (int)Math.Min(U32(data, 8), (uint)((data.Length - 12) / 4)), // 'ttcf'
            0x00010000 or 0x4F54544F or 0x74727565 => 1,
            _ => 0,
        };
    }

    internal static int GetDirectoryOffset(ReadOnlySpan<byte> f, int faceIndex)
    {
        if (f.Length < 12)
        {
            throw new FontFormatException("Font data is too short.");
        }
        if (U32(f, 0) == 0x74746366)
        {
            uint count = U32(f, 8);
            if ((uint)faceIndex >= count)
            {
                throw new FontFormatException("Face index is out of range.");
            }
            return (int)U32(f, 12 + faceIndex * 4);
        }
        if (faceIndex != 0)
        {
            throw new FontFormatException("Face index is out of range.");
        }
        return 0;
    }

    // ---------------------------------------------------------------- descriptive properties

    internal static FontWeight DescribeWeight(Os2Table? os2, HeadTable head)
    {
        int w = os2?.WeightClass ?? 0;
        if (w is >= 1 and <= 9)
        {
            w *= 100; // Some old fonts use 1..9.
        }
        if (w == 0)
        {
            w = (head.MacStyle & 1) != 0 ? 700 : 400;
        }
        return new FontWeight((ushort)Math.Clamp(w, 1, 1000));
    }

    internal static FontStyle DescribeStyle(Os2Table? os2, HeadTable head)
    {
        if (os2 is { } o)
        {
            if ((o.FsSelection & Os2Table.FsSelectionOblique) != 0)
            {
                return FontStyle.Oblique;
            }
            if ((o.FsSelection & Os2Table.FsSelectionItalic) != 0)
            {
                return FontStyle.Italic;
            }
        }
        return (head.MacStyle & 2) != 0 ? FontStyle.Italic : FontStyle.Normal;
    }

    private FontMetrics ComputeMetrics(HeadTable head, Os2Table? os2, PostTable? post)
    {
        float ascent, descent, lineGap;
        if (os2 is { HasTypoMetricsFlag: true } typo)
        {
            (ascent, descent, lineGap) = (typo.TypoAscender, typo.TypoDescender, typo.TypoLineGap);
        }
        else if (_hhea.Ascender != 0 || _hhea.Descender != 0)
        {
            (ascent, descent, lineGap) = (_hhea.Ascender, _hhea.Descender, _hhea.LineGap);
        }
        else if (os2 is { } o)
        {
            (ascent, descent, lineGap) = o.TypoAscender != 0 || o.TypoDescender != 0
                ? ((float)o.TypoAscender, (float)o.TypoDescender, (float)o.TypoLineGap)
                : ((float)o.WinAscent, -(float)o.WinDescent, 0f);
        }
        else
        {
            (ascent, descent, lineGap) = (head.YMax, head.YMin, 0f);
        }

        float capHeight = os2?.CapHeight ?? 0;
        if (capHeight <= 0)
        {
            capHeight = HeightOf('H', 0.7f);
        }
        float xHeight = os2?.XHeight ?? 0;
        if (xHeight <= 0)
        {
            xHeight = HeightOf('x', 0.5f);
        }
        float underlineThickness = post is { UnderlineThickness: > 0 } p ? p.UnderlineThickness : UnitsPerEm / 14f;
        float underlinePosition = post?.UnderlinePosition ?? -UnitsPerEm / 10f;
        float strikeoutThickness = os2 is { StrikeoutSize: > 0 } s ? s.StrikeoutSize : underlineThickness;
        float strikeoutPosition = os2 is { StrikeoutPosition: > 0 } s2 ? s2.StrikeoutPosition : xHeight / 2;
        var bbox = new GlyphBounds(head.XMin, head.YMin, head.XMax, head.YMax);
        return new FontMetrics(UnitsPerEm, ascent, descent, lineGap, underlinePosition, underlineThickness,
            strikeoutPosition, strikeoutThickness, capHeight, xHeight, bbox);
    }

    private float HeightOf(char c, float fallbackEm)
    {
        var g = GetGlyphIndex(c);
        if (!g.IsNotDef && TryGetGlyphBounds(g, out var b) && !b.IsEmpty)
        {
            return b.YMax;
        }
        return fallbackEm * UnitsPerEm;
    }

    // ---------------------------------------------------------------- character mapping and metrics

    /// <summary>Maps a Unicode scalar value to a glyph; <see cref="GlyphId.NotDef"/> when the font lacks it.</summary>
    public GlyphId GetGlyphIndex(int codepoint) => new(_cmap.Map(_data.Span, codepoint));

    public GlyphId GetGlyphIndex(Rune rune) => GetGlyphIndex(rune.Value);

    /// <summary>Returns true when the font maps <paramref name="codepoint"/> to a real glyph.</summary>
    public bool HasGlyph(int codepoint) => _cmap.Map(_data.Span, codepoint) != 0;

    /// <summary>Horizontal advance in font units.</summary>
    public int GetAdvanceWidth(GlyphId glyph)
    {
        if (_isInstance)
        {
            return HbFont.GetGlyphHAdvance(glyph.Value);
        }
        var f = _data.Span;
        int n = _hhea.NumberOfHMetrics;
        int index = glyph.Value < n ? glyph.Value : n - 1;
        return U16(f, _hmtx + index * 4);
    }

    /// <summary>Left side bearing in font units.</summary>
    public int GetLeftSideBearing(GlyphId glyph)
    {
        var f = _data.Span;
        int n = _hhea.NumberOfHMetrics;
        if (glyph.Value < n)
        {
            return I16(f, _hmtx + glyph.Value * 4 + 2);
        }
        int at = _hmtx + n * 4 + (glyph.Value - n) * 2;
        return at + 2 <= _hmtx + _hmtxLength ? I16(f, at) : 0;
    }

    /// <summary>
    /// Kerning between two glyphs in font units, from GPOS <c>kern</c> pair adjustments when the
    /// font has them, otherwise from the legacy <c>kern</c> table.
    /// </summary>
    public int GetKerning(GlyphId left, GlyphId right)
    {
        Font font = HbFont;
        if (font.Face.Ot.Gpos.HasData)
        {
            int? k = OT.Layout.OtLayout.GetPairKerning(font, left.Value, right.Value);
            if (k is { } kerning)
            {
                return kerning;
            }
        }
        return _kern.IsEmpty ? 0 : GetLegacyKerning(left.Value, right.Value);
    }

    internal bool HasLegacyKerning => !_kern.IsEmpty;

    internal int GetLegacyKerning(ushort left, ushort right)
    {
        try
        {
            return _kern.Get(_data.Span, left, right);
        }
        catch (ArgumentOutOfRangeException)
        {
            return 0;
        }
    }

    // ---------------------------------------------------------------- outlines

    /// <summary>
    /// Streams the outline of <paramref name="glyph"/> in font units (y up) into <paramref name="sink"/>.
    /// Returns false when the glyph is out of range or the font has no supported outlines; blank
    /// glyphs such as spaces succeed and emit nothing.
    /// </summary>
    public bool GetGlyphOutline<TSink>(GlyphId glyph, ref TSink sink)
        where TSink : IGlyphOutlineSink =>
        GetGlyphOutline(glyph, ref sink, OutlineTransform.Identity);

    /// <summary>Streams the outline with <paramref name="transform"/> applied to every point.</summary>
    public bool GetGlyphOutline<TSink>(GlyphId glyph, ref TSink sink, in OutlineTransform transform)
        where TSink : IGlyphOutlineSink
    {
        if (glyph.Value >= GlyphCount)
        {
            return false;
        }
        if (OutlineFormat == OutlineFormat.TrueType || _cffTable is null)
        {
            // hb_font_draw_glyph (OT/glyf, CFF2): glyf points shifted so that xMin = lsb, variations at instances.
            return HbFont.DrawGlyph(glyph.Value, ref sink, transform);
        }
        var f = _data.Span;
        try
        {
            return OutlineFormat switch
            {
                OutlineFormat.TrueType => GlyfTable.Decode(f.Slice(_glyf, _glyfLength), f.Slice(_loca, _locaLength), _longLoca, GlyphCount, glyph.Value, ref sink, transform, 0),
                OutlineFormat.Cff => _cffTable!.Decode(f.Slice(_cff, _cffLength), glyph.Value, ref sink, transform),
                OutlineFormat.None => false,
            };
        }
        catch (Exception e) when (e is ArgumentOutOfRangeException or IndexOutOfRangeException or FontFormatException)
        {
            // A malformed glyph renders as whatever was emitted before the error.
            return false;
        }
    }

    /// <summary>
    /// Bounding box of the glyph outline in font units (y up). Blank glyphs give empty bounds.
    /// Returns false when the glyph is out of range or has no outline source.
    /// </summary>
    public bool TryGetGlyphBounds(GlyphId glyph, out GlyphBounds bounds)
    {
        bounds = default;
        if (glyph.Value >= GlyphCount)
        {
            return false;
        }
        if (OutlineFormat == OutlineFormat.TrueType && !_isInstance)
        {
            var f = _data.Span;
            var data = GlyfTable.GetGlyphData(f.Slice(_glyf, _glyfLength), f.Slice(_loca, _locaLength), _longLoca, GlyphCount, glyph.Value);
            if (data.IsEmpty)
            {
                return true;
            }
            // The glyph header box, moved so that xMin = lsb like the outline (hb glyf get_extents).
            if (GlyfTable.TryGetBounds(data, out _) && HbFont.Ot.TryGetGlyfExtents(glyph.Value, out int xb, out int yb, out int w, out int h))
            {
                bounds = new GlyphBounds(xb, yb + h, xb + w, yb);
                return true;
            }
        }
        var sink = new BoundsSink();
        if (!GetGlyphOutline(glyph, ref sink))
        {
            return false;
        }
        bounds = sink.Bounds;
        return true;
    }

    /// <summary>True for TrueType composite glyphs.</summary>
    public bool IsCompositeGlyph(GlyphId glyph)
    {
        if (OutlineFormat != OutlineFormat.TrueType)
        {
            return false;
        }
        var f = _data.Span;
        return GlyfTable.IsComposite(GlyfTable.GetGlyphData(f.Slice(_glyf, _glyfLength), f.Slice(_loca, _locaLength), _longLoca, GlyphCount, glyph.Value));
    }

    public override string ToString() => $"{FullName} ({Weight.Value}, {Style})";

    /// <summary>The sfnt table directory of one face.</summary>
    private readonly ref struct TableDirectory(ReadOnlySpan<byte> f, int records, int count)
    {
        private readonly ReadOnlySpan<byte> _f = f;

        public (int Offset, int Length) Find(Tag tag)
        {
            for (int i = 0; i < count; i++)
            {
                int rec = records + i * 16;
                if (U32(_f, rec) == tag.Value)
                {
                    uint offset = U32(_f, rec + 8);
                    uint length = U32(_f, rec + 12);
                    if (offset > (uint)_f.Length || length > (uint)_f.Length - offset)
                    {
                        throw new FontFormatException($"Table '{tag}' lies outside the font data.");
                    }
                    return ((int)offset, (int)length);
                }
            }
            return (0, 0);
        }

        public ReadOnlySpan<byte> Get(ReadOnlySpan<byte> data, Tag tag)
        {
            var (offset, length) = Find(tag);
            return data.Slice(offset, length);
        }
    }
}
