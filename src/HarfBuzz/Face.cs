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
        _data = data;
        Index = index;
        ReadOnlySpan<byte> d = data.Span;
        int dir = 0;
        uint tag = R.U32(d, 0);
        if (tag == 0x74746366) // 'ttcf'
        {
            uint count = R.U32(d, 8);
            dir = (uint)index < count ? (int)R.U32(d, 12 + (index * 4)) : -1;
        }
        else if (index != 0)
        {
            dir = -1;
        }
        uint sfnt = dir >= 0 ? R.U32(d, dir) : 0;
        if (dir < 0 || sfnt is not (0x00010000 or 0x4F54544F or 0x74727565 or 0x74797031))
        {
            _tables = [];
        }
        else
        {
            int n = R.U16(d, dir + 4);
            if (!R.Has(d, dir + 12, (long)n * 16))
            {
                n = Math.Max(0, (d.Length - dir - 12) / 16);
            }
            _tables = new (uint, int, int)[n];
            for (int i = 0; i < n; i++)
            {
                int rec = dir + 12 + (i * 16);
                _tables[i] = (R.U32(d, rec), (int)R.U32(d, rec + 8), (int)R.U32(d, rec + 12));
            }
        }
        ReadOnlySpan<byte> head = Table(OtTags.Head);
        uint upem = R.U32(head, 0) >> 16 == 1 && R.U32(head, 12) == 0x5F0F3CF5 ? R.U16(head, 18) : 0u;
        Upem = upem is >= 16 and <= 16384 ? (int)upem : 1000;
        ReadOnlySpan<byte> maxp = Table(OtTags.Maxp);
        uint maxpVersion = R.U32(maxp, 0);
        GlyphCount = (maxpVersion == 0x00005000 && maxp.Length >= 6) || (maxpVersion == 0x00010000 && maxp.Length >= 32) ? R.U16(maxp, 4) : 0;
    }

    /// <summary>Loads face <paramref name="index"/> of a font file.</summary>
    public static Face FromFile(string path, int index = 0) => new(File.ReadAllBytes(path), index);

    /// <summary>The number of faces in a font file (1 for plain sfnt, n for TTC, 0 if unrecognized).</summary>
    public static int Count(ReadOnlySpan<byte> data) => R.U32(data, 0) switch
    {
        0x74746366 => (int)Math.Min(R.U32(data, 8), (uint)Math.Max(0, (data.Length - 12) / 4)),
        0x00010000 or 0x4F54544F or 0x74727565 or 0x74797031 => 1,
        _ => 0,
    };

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

    private bool FindTable(uint tag, out int offset, out int length)
    {
        foreach ((uint t, int o, int l) in _tables)
        {
            if (t == tag)
            {
                if (o >= 0 && l >= 0 && (long)o + l <= _data.Length)
                {
                    offset = o;
                    length = l;
                    return true;
                }
                if (o >= 0 && o <= _data.Length)
                {
                    // HarfBuzz clamps tables that run past the end of the blob.
                    offset = o;
                    length = _data.Length - o;
                    return true;
                }
                break;
            }
        }
        offset = 0;
        length = 0;
        return false;
    }

    /// <summary>The table tags of this face in directory order.</summary>
    public IEnumerable<Tag> TableTags => _tables.Select(t => new Tag(t.Tag));

    internal OtFace Ot => _ot ?? Interlocked.CompareExchange(ref _ot, new OtFace(this), null) ?? _ot;

    internal OT.Aat.AatFace Aat => _aat ?? Interlocked.CompareExchange(ref _aat, new OT.Aat.AatFace(this), null) ?? _aat;
}
