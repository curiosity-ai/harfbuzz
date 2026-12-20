// Port of hb-face.cc and hb-open-file.hh (OpenType/TrueType/TTC face loading).
using HarfBuzz.OT;

namespace HarfBuzz;

/// <summary>
/// A font face: the tables of one font in a file (<c>hb_face_t</c>). Tables are views into the
/// font data, which is never copied; a missing or malformed table reads as empty.
/// Immutable apart from lazily created caches; safe to share between threads.
/// </summary>
public sealed class Face
{
    private readonly ReadOnlyMemory<byte> _data;
    private readonly (uint Tag, int Offset, int Length)[] _tables;
    private OtFace? _ot;
    private OT.Aat.AatFace? _aat;
    internal readonly System.Collections.Concurrent.ConcurrentDictionary<ShapePlanKey, OT.Shape.ShapePlan> ShapePlans = new();

    /// <summary>Opens face <paramref name="index"/> of an sfnt font or TrueType collection.</summary>
    public Face(ReadOnlyMemory<byte> data, int index = 0)
    {
        // hb_face_create sanitizes the blob as an OpenTypeFontFile; one that fails is replaced by the empty blob.
        if (!OpenTypeFontFile.Sanitize(data.Span))
        {
            data = ReadOnlyMemory<byte>.Empty;
        }
        _data = data;
        Index = index;
        ReadOnlySpan<byte> d = data.Span;
        int dir = GetFace(d, index & 0xFFFF, out int baseOffset);
        if (dir < 0 || !R.Has(d, dir, 12))
        {
            _tables = [];
        }
        else
        {
            // The sanitizer checked every reachable directory; the clamp only guards the reads.
            int n = R.U16(d, dir + 4);
            if (!R.Has(d, dir + 12, (long)n * 16))
            {
                n = Math.Max(0, (d.Length - dir - 12) / 16);
            }
            _tables = new (uint, int, int)[n];
            for (int i = 0; i < n; i++)
            {
                int rec = dir + 12 + (i * 16);
                _tables[i] = (R.U32(d, rec), (int)Math.Min(baseOffset + (long)R.U32(d, rec + 8), int.MaxValue), (int)R.U32(d, rec + 12));
            }
        }
        // head::sanitize and maxp::sanitize: a table that fails reads as the Null object (upem 1000, no glyphs).
        ReadOnlySpan<byte> head = Head;
        uint upem = R.U16(head, 18);
        Upem = upem is >= 16 and <= 16384 ? (int)upem : 1000;
        ReadOnlySpan<byte> maxp = Table(OtTags.Maxp);
        uint maxpVersion = R.U32(maxp, 0);
        GlyphCount = maxp.Length >= 6 && ((maxpVersion >> 16 == 1 && maxp.Length >= 32) || maxpVersion == 0x00005000) ? R.U16(maxp, 4) : 0;
    }

    /// <summary>The head table as <c>face->table.head</c> holds it: empty unless it passes <c>head::sanitize</c>.</summary>
    internal ReadOnlySpan<byte> Head
    {
        get
        {
            ReadOnlySpan<byte> head = Table(OtTags.Head);
            return head.Length >= 54 && R.U16(head, 0) == 1 && R.U32(head, 12) == 0x5F0F3CF5 ? head : default;
        }
    }

    /// <summary>Loads face <paramref name="index"/> of a font file.</summary>
    public static Face FromFile(string path, int index = 0) => new(File.ReadAllBytes(path), index);

    /// <summary>The number of faces in a font file (1 for plain sfnt, n for TTC, 0 if unrecognized or malformed; <c>hb_face_count</c>).</summary>
    public static int Count(ReadOnlySpan<byte> data)
    {
        if (!OpenTypeFontFile.Sanitize(data))
        {
            return 0;
        }
        switch (R.U32(data, 0))
        {
            case OpenTypeFontFile.TtcTag:
                return R.U16(data, 4) is 1 or 2 ? (int)Math.Min(R.U32(data, (int)OpenTypeFontFile.TtcDirectoryList(data)), int.MaxValue) : 0;
            case OpenTypeFontFile.CffTag or OpenTypeFontFile.TrueTag or OpenTypeFontFile.Typ1Tag or OpenTypeFontFile.TrueTypeTag:
                return 1;
            case OpenTypeFontFile.DFontTag:
                return ResourceForkFaceCount(data);
            default:
                return 0;
        }
    }

    private const uint SfntTag = 0x73666E74; // 'sfnt'

    /// <summary>
    /// <c>OpenTypeFontFile::get_face</c>: the offset of face <paramref name="index"/>'s table directory
    /// (-1 when there is none) and the base its table offsets are relative to (non-zero for dfont).
    /// </summary>
    private static int GetFace(ReadOnlySpan<byte> d, int index, out int baseOffset)
    {
        baseOffset = 0;
        switch (R.U32(d, 0))
        {
            case OpenTypeFontFile.TtcTag:
                if (R.U16(d, 4) is not (1 or 2))
                {
                    return -1;
                }
                long list = OpenTypeFontFile.TtcDirectoryList(d);
                // An offset of 0 is the Null face (no tables).
                return (uint)index < R.U32(d, (int)list) && In(d, list + 4 + (index * 4L), 4) && R.U32(d, (int)list + 4 + (index * 4)) is uint o and not 0
                    ? (int)Math.Min(o, int.MaxValue) : -1;
            case OpenTypeFontFile.DFontTag:
                int face = ResourceForkFace(d, index);
                baseOffset = Math.Max(face, 0);
                return face;
            case OpenTypeFontFile.CffTag or OpenTypeFontFile.TrueTag or OpenTypeFontFile.Typ1Tag or OpenTypeFontFile.TrueTypeTag:
                // Non-collection sfnt data ignores the index (each sfnt of a dfont is a non-TTC face).
                return 0;
            default:
                return -1;
        }
    }

    /// <summary>
    /// <c>ResourceForkHeader</c> → <c>ResourceMap</c>: the type list and its record count. The blob
    /// passed the sanitizer, so the reads only guard against the empty blob.
    /// </summary>
    private static bool ResourceForkTypes(ReadOnlySpan<byte> d, out int typeList, out int types)
    {
        typeList = types = 0;
        long map = R.U32(d, 4);
        if (!In(d, 0, 16) || !In(d, map, 28))
        {
            return false;
        }
        typeList = (int)(map + R.U16(d, (int)map + 24));
        types = R.U16(d, typeList) + 1;
        return In(d, typeList + 2, types * 8L);
    }

    private static bool In(ReadOnlySpan<byte> d, long o, long length) => o >= 0 && length >= 0 && o + length <= d.Length;

    /// <summary><c>ResourceMap::get_face_count</c>: the resource count of the first 'sfnt' type.</summary>
    private static int ResourceForkFaceCount(ReadOnlySpan<byte> d)
    {
        if (!ResourceForkTypes(d, out int typeList, out int types))
        {
            return 0;
        }
        for (int i = 0; i < types; i++)
        {
            int rec = typeList + 2 + (i * 8);
            if (R.U32(d, rec) == SfntTag)
            {
                return R.U16(d, rec + 4) + 1;
            }
        }
        return 0;
    }

    /// <summary>
    /// <c>ResourceMap::get_face</c>: the face of the first 'sfnt' type with more than
    /// <paramref name="index"/> resources (the bytes of the <c>ResourceRecord</c>'s <c>Array32Of&lt;HBUINT8&gt;</c>).
    /// </summary>
    private static int ResourceForkFace(ReadOnlySpan<byte> d, int index)
    {
        if (!ResourceForkTypes(d, out int typeList, out int types))
        {
            return -1;
        }
        for (int i = 0; i < types; i++)
        {
            int rec = typeList + 2 + (i * 8);
            if (R.U32(d, rec) != SfntTag || (uint)index > R.U16(d, rec + 4))
            {
                continue;
            }
            long res = typeList + R.U16(d, rec + 6) + (index * 12L);
            if (!In(d, res, 12))
            {
                return -1;
            }
            long data = R.U32(d, 0) + ((long)R.U32(d, (int)res + 4) & 0xFFFFFF);
            return In(d, data, 4) && In(d, data + 4, R.U32(d, (int)data)) ? (int)(data + 4) : -1;
        }
        return -1;
    }

    public ReadOnlyMemory<byte> Data => _data;

    public int Index { get; }

    /// <summary>Units per em, from <c>head</c> (1000 when missing or out of range).</summary>
    public int Upem { get; }

    /// <summary>The number of glyphs, from <c>maxp</c>.</summary>
    public int GlyphCount { get; }

    /// <summary>True when the face has a table with <paramref name="tag"/>.</summary>
    public bool HasTable(Tag tag) => FindTable(tag.Value, out _, out _);

    /// <summary>The bytes of table <paramref name="tag"/>, empty when missing or out of range (<c>hb_face_reference_table</c>).</summary>
    public ReadOnlyMemory<byte> ReferenceTable(Tag tag) =>
        FindTable(tag.Value, out int offset, out int length) ? _data.Slice(offset, length) : ReadOnlyMemory<byte>.Empty;

    internal ReadOnlySpan<byte> Table(uint tag) =>
        FindTable(tag, out int offset, out int length) ? _data.Span.Slice(offset, length) : default;

    internal int TableOffset(uint tag) => FindTable(tag, out int offset, out _) ? offset : -1;

    /// <summary>
    /// <c>OpenTypeOffsetTable::find_table_index</c>: a linear search with fewer than 16 tables (some
    /// fonts have unsorted directories), else HarfBuzz's binary search, which relies on sorted tags.
    /// </summary>
    private int FindTableIndex(uint tag)
    {
        (uint Tag, int Offset, int Length)[] tables = _tables;
        if (tables.Length < 16)
        {
            for (int i = 0; i < tables.Length; i++)
            {
                if (tables[i].Tag == tag)
                {
                    return i;
                }
            }
            return -1;
        }
        int min = 0, max = tables.Length - 1;
        while (min <= max)
        {
            int mid = (int)(((uint)min + (uint)max) / 2);
            uint t = tables[mid].Tag;
            if (tag < t)
            {
                max = mid - 1;
            }
            else if (tag > t)
            {
                min = mid + 1;
            }
            else
            {
                return mid;
            }
        }
        return -1;
    }

    private bool FindTable(uint tag, out int offset, out int length)
    {
        int index = FindTableIndex(tag);
        if (index >= 0)
        {
            (_, int o, int l) = _tables[index];
            if (o >= 0 && l >= 0 && (long)o + l <= _data.Length)
            {
                offset = o;
                length = l;
                return true;
            }
            if (o >= 0 && o <= _data.Length)
            {
                // hb_blob_create_sub_blob clamps tables that run past the end of the blob.
                offset = o;
                length = _data.Length - o;
                return true;
            }
        }
        offset = 0;
        length = 0;
        return false;
    }

    /// <summary>The table tags of this face in directory order.</summary>
    public IEnumerable<Tag> TableTags => _tables.Select(t => new Tag(t.Tag));

    /// <summary>Adds the code points the face's cmap maps (<c>hb_face_collect_unicodes</c>).</summary>
    public void CollectUnicodes(Set output) => Ot.Cmap.CollectUnicodes(output, (uint)GlyphCount);

    /// <summary>
    /// Adds every code point the cmap maps to <paramref name="unicodes"/> and its nominal glyph to
    /// <paramref name="mapping"/> (<c>hb_face_collect_nominal_glyph_mapping</c>).
    /// </summary>
    public void CollectNominalGlyphMapping(Map mapping, Set? unicodes = null) =>
        Ot.Cmap.CollectMapping(unicodes ?? new Set(), mapping, (uint)GlyphCount);

    /// <summary>Adds the variation selectors of the cmap's format 14 subtable (<c>hb_face_collect_variation_selectors</c>).</summary>
    public void CollectVariationSelectors(Set output) => Ot.Cmap.CollectVariationSelectors(output);

    /// <summary>Adds the code points with a variant for <paramref name="variationSelector"/> (<c>hb_face_collect_variation_unicodes</c>).</summary>
    public void CollectVariationUnicodes(uint variationSelector, Set output) => Ot.Cmap.CollectVariationUnicodes(variationSelector, output);

    internal OtFace Ot => _ot ?? Interlocked.CompareExchange(ref _ot, new OtFace(this), null) ?? _ot;

    internal OT.Aat.AatFace Aat => _aat ?? Interlocked.CompareExchange(ref _aat, new OT.Aat.AatFace(this), null) ?? _aat;
}
