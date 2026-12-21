// Port of OT/name/name.hh: the name table, its sanitize method and name::accelerator_t.
using System.Runtime.CompilerServices;

namespace HarfBuzz.OT;

/// <summary><c>OT::name_accelerator_t</c>: the face's names sorted by id and language.</summary>
internal sealed class NameAccelerator
{
    private const int Unsupported = 42;

    private static readonly ConditionalWeakTable<Face, NameAccelerator> s_cache = [];

    private readonly ReadOnlyMemory<byte> _table;
    private readonly int _pool;
    private readonly OtNameEntry[] _names;
    private readonly ushort[] _scores;
    private readonly ushort[] _indexes;

    public static NameAccelerator Get(Face face) => s_cache.GetValue(face, static f => new NameAccelerator(f));

    public ReadOnlySpan<OtNameEntry> Names => _names;

    private NameAccelerator(Face face)
    {
        ReadOnlyMemory<byte> table = face.ReferenceTable(Tag.Create("name"));
        if (!Sanitize(table.Span))
        {
            table = ReadOnlyMemory<byte>.Empty;
        }
        _table = table;
        ReadOnlySpan<byte> t = table.Span;
        _pool = R.U16(t, 4);
        int count = R.U16(t, 2);
        ReadOnlySpan<byte> ltag = face.ReferenceTable(Tag.Create("ltag")).Span;
        var entries = new (OtNameEntry Entry, ushort Score, ushort Index)[count];
        for (int i = 0; i < count; i++)
        {
            int r = 6 + (i * 12);
            uint p = R.U16(t, r), e = R.U16(t, r + 2), l = R.U16(t, r + 4);
            Language language = p switch
            {
                3 => NameLanguage.ForMsCode(l),
                1 => NameLanguage.ForMacCode(l),
                0 => LtagLanguage(ltag, l),
                _ => Language.Invalid,
            };
            entries[i] = (new OtNameEntry((OtNameId)R.U16(t, r + 6), language), Score(p, e), (ushort)i);
        }
        // _hb_ot_name_entry_cmp: name id, language, score, index (a total order: a stable sort is not needed).
        Array.Sort(entries, static (a, b) =>
        {
            int v = CompareKey(a.Entry, b.Entry, exact: true);
            if (v != 0)
            {
                return v;
            }
            return a.Score != b.Score ? a.Score - b.Score : a.Index - b.Index;
        });
        // Keep the best per (name id, language), dropping unsupported encodings.
        int j = 0;
        for (int i = 0; i < entries.Length; i++)
        {
            if (entries[i].Score == Unsupported || entries[i].Entry.Language.IsInvalid)
            {
                continue;
            }
            if (i != 0 && entries[i - 1].Entry.NameId == entries[i].Entry.NameId && entries[i - 1].Entry.Language == entries[i].Entry.Language)
            {
                continue;
            }
            entries[j++] = entries[i];
        }
        _names = new OtNameEntry[j];
        _scores = new ushort[j];
        _indexes = new ushort[j];
        for (int i = 0; i < j; i++)
        {
            (_names[i], _scores[i], _indexes[i]) = entries[i];
        }
    }

    /// <summary><c>ltag::get_language</c> (the table sanitized as <c>ltag::sanitize</c> does).</summary>
    private static Language LtagLanguage(ReadOnlySpan<byte> t, uint i)
    {
        if (t.Length < 12 || R.U32(t, 0) < 1)
        {
            return Language.Invalid;
        }
        uint count = R.U32(t, 8);
        if (count > (uint)(t.Length - 12) / 4)
        {
            return Language.Invalid;
        }
        for (uint k = 0; k < count; k++)
        {
            int range = 12 + ((int)k * 4);
            if (R.U16(t, range) + R.U16(t, range + 2) > t.Length)
            {
                return Language.Invalid;
            }
        }
        if (i >= count)
        {
            return Language.Invalid;
        }
        int r = 12 + ((int)i * 4);
        ReadOnlySpan<byte> tag = R.Slice(t, R.U16(t, r), Math.Min((int)R.U16(t, r + 2), 255));
        Span<char> chars = stackalloc char[tag.Length];
        for (int k = 0; k < tag.Length; k++)
        {
            chars[k] = (char)tag[k];
        }
        return Language.FromString(chars);
    }

    /// <summary><c>name::sanitize</c>.</summary>
    internal static bool Sanitize(ReadOnlySpan<byte> t)
    {
        if (t.IsEmpty)
        {
            return true;
        }
        var c = new Sanitizer(t);
        if (!c.CheckStruct(0, 6) || R.U16(t, 0) > 1)
        {
            return false;
        }
        int count = R.U16(t, 2), pool = R.U16(t, 4);
        if (!c.CheckRange(6, count * 12L) || !c.CheckRange(0, pool))
        {
            return false;
        }
        for (int i = 0; i < count; i++)
        {
            int r = 6 + (i * 12);
            if (!c.CheckRange(pool + R.U16(t, r + 10), R.U16(t, r + 8)))
            {
                return false;
            }
        }
        return true;
    }

    /// <summary><c>NameRecord::score</c>: the same order as <c>cmap::find_best_subtable</c>.</summary>
    private static ushort Score(uint p, uint e) => (p, e) switch
    {
        (3, 10) => 0,
        (0, 6) => 1,
        (0, 4) => 2,
        (3, 1) => 3,
        (0, 3) => 4,
        (0, 2) => 5,
        (0, 1) => 6,
        (0, 0) => 7,
        (3, 0) => 8,
        (1, 0) => 10, // Mac Roman names are read as ASCII.
        _ => Unsupported,
    };

    /// <summary><c>_hb_ot_name_entry_cmp_key</c>; <paramref name="a"/> is the request.</summary>
    private static int CompareKey(OtNameEntry a, OtNameEntry b, bool exact)
    {
        if (a.NameId != b.NameId)
        {
            return (int)a.NameId - (int)b.NameId;
        }
        if (a.Language == b.Language)
        {
            return 0;
        }
        if (a.Language.IsInvalid)
        {
            return -1;
        }
        if (b.Language.IsInvalid)
        {
            return +1;
        }
        int c = Math.Sign(string.CompareOrdinal(a.Language.Value, b.Language.Value));
        // If the request is "en-us" and the font has "en", approve.
        if (!exact && c != 0 && b.Language.Matches(a.Language))
        {
            return 0;
        }
        return c;
    }

    private int Bsearch(OtNameEntry key, bool exact)
    {
        int lo = 0, hi = _names.Length - 1;
        while (lo <= hi)
        {
            int mid = (int)(((uint)lo + (uint)hi) / 2);
            int c = CompareKey(key, _names[mid], exact);
            if (c < 0)
            {
                hi = mid - 1;
            }
            else if (c > 0)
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

    /// <summary><c>get_index</c> + <c>get_name</c>: the string's bytes and whether they are UTF-16BE.</summary>
    public bool TryGetName(OtNameId nameId, Language language, out ReadOnlySpan<byte> bytes, out bool utf16)
    {
        bytes = default;
        utf16 = false;
        var key = new OtNameEntry(nameId, language);
        int i = Bsearch(key, exact: true);
        if (i < 0)
        {
            i = Bsearch(key, exact: false);
        }
        if (i < 0)
        {
            return false;
        }
        utf16 = _scores[i] < 10;
        ReadOnlySpan<byte> t = _table.Span;
        int r = 6 + (_indexes[i] * 12);
        bytes = R.Slice(t, _pool + R.U16(t, r + 10), R.U16(t, r + 8));
        return true;
    }
}
