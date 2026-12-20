// Port of hb-ot-meta.h / hb-ot-meta.cc / hb-ot-meta-table.hh: the metadata table API.
using System.Runtime.CompilerServices;
using HarfBuzz.OT;

namespace HarfBuzz;

/// <summary>Known 'meta' table tags (<c>hb_ot_meta_tag_t</c>); any other tag can be cast.</summary>
public enum OtMetaTag : uint
{
    /// <summary>'appl'.</summary>
    Appl = 0x6170706C,
    /// <summary>'bild'.</summary>
    Bild = 0x62696C64,
    /// <summary>'dlng': the languages the font was designed for.</summary>
    DesignLanguages = 0x646C6E67,
    /// <summary>'slng': the languages the font supports.</summary>
    SupportedLanguages = 0x736C6E67,
}

/// <summary>The OpenType 'meta' table API (<c>hb_ot_meta_*</c>).</summary>
public static class OtMeta
{
    private static readonly ConditionalWeakTable<Face, StrongBox<ReadOnlyMemory<byte>>> s_tables = [];

    /// <summary>The face's sanitized 'meta' table (<c>meta::accelerator_t</c>).</summary>
    private static ReadOnlyMemory<byte> Table(Face face) => s_tables.GetValue(face, static f =>
    {
        ReadOnlyMemory<byte> t = f.ReferenceTable(Tag.Create("meta"));
        return new StrongBox<ReadOnlyMemory<byte>>(Sanitize(t.Span) ? t : ReadOnlyMemory<byte>.Empty);
    }).Value;

    /// <summary><c>meta::sanitize</c>.</summary>
    private static bool Sanitize(ReadOnlySpan<byte> t)
    {
        if (t.IsEmpty)
        {
            return true;
        }
        var c = new Sanitizer(t);
        if (!c.CheckStruct(0, 16) || R.U32(t, 0) != 1 || !c.CheckArray(16, R.U32(t, 12), 12))
        {
            return false;
        }
        for (uint i = 0, n = R.U32(t, 12); i < n; i++)
        {
            int m = 16 + ((int)i * 12);
            if (!c.CheckRange(R.U32(t, m + 4), R.U32(t, m + 8)))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary><c>hb_ot_meta_get_entry_tags</c>: fills <paramref name="entries"/> with the tags from
    /// <paramref name="start"/>; returns the total number of entries.</summary>
    public static int GetEntryTags(Face face, int start, Span<OtMetaTag> entries, out int count)
    {
        ReadOnlySpan<byte> t = Table(face).Span;
        int total = (int)Math.Min(R.U32(t, 12), int.MaxValue);
        count = (uint)start < (uint)total ? Math.Min(entries.Length, total - start) : 0;
        for (int i = 0; i < count; i++)
        {
            entries[i] = (OtMetaTag)R.U32(t, 16 + ((start + i) * 12));
        }
        return total;
    }

    /// <summary><c>hb_ot_meta_reference_entry</c>: the data of the first entry with
    /// <paramref name="tag"/> (empty if none).</summary>
    public static ReadOnlyMemory<byte> ReferenceEntry(Face face, OtMetaTag tag)
    {
        ReadOnlyMemory<byte> table = Table(face);
        ReadOnlySpan<byte> t = table.Span;
        for (uint i = 0, n = R.U32(t, 12); i < n; i++)
        {
            int m = 16 + ((int)i * 12);
            if (R.U32(t, m) == (uint)tag)
            {
                return table.Slice((int)R.U32(t, m + 4), (int)R.U32(t, m + 8));
            }
        }
        return ReadOnlyMemory<byte>.Empty;
    }
}
