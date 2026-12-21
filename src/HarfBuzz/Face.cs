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
    private ReadOnlyMemory<byte> _data;
    private (uint Tag, int Offset, int Length)[] _tables;
    private OtFace? _ot;
    private OT.Aat.AatFace? _aat;
    internal readonly System.Collections.Concurrent.ConcurrentDictionary<ShapePlanKey, ShapePlanEntry> ShapePlans = new();

    /// <summary>The plan the last shaping call used: most calls shape with the same one, found without hashing the key.</summary>
    internal ShapePlanEntry? LastShapePlan;

    // hb_face_builder_t: the tables added so far and the order hb_face_builder_sort_tables set.
    private readonly Dictionary<uint, ReadOnlyMemory<byte>>? _builderTables;
    private Dictionary<uint, int>? _builderOrder;
    private int _upemOverride, _glyphCountOverride = -1;

    /// <summary>Opens face <paramref name="index"/> of an sfnt font or TrueType collection.</summary>
    public Face(ReadOnlyMemory<byte> data, int index = 0)
    {
        // hb_face_create sanitizes the blob as an OpenTypeFontFile; one that fails is replaced by the empty blob.
        if (!OpenTypeFontFile.Sanitize(data.Span))
        {
            data = ReadOnlyMemory<byte>.Empty;
        }
        Index = index;
        _tables = [];
        Load(data);
    }

    private Face()
    {
        _builderTables = [];
        _tables = [];
        Load(ReadOnlyMemory<byte>.Empty);
    }

    /// <summary>Reads the table directory of face <see cref="Index"/> and the face-wide values.</summary>
    [System.Diagnostics.CodeAnalysis.MemberNotNull(nameof(_tables))]
    private void Load(ReadOnlyMemory<byte> data)
    {
        _data = data;
        _ot = null;
        _aat = null;
        ShapePlans.Clear();
        LastShapePlan = null;
        ReadOnlySpan<byte> d = data.Span;
        int dir = GetFace(d, Index & 0xFFFF, out int baseOffset);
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
        Upem = _upemOverride != 0 ? _upemOverride : upem is >= 16 and <= 16384 ? (int)upem : 1000;
        GlyphCount = _glyphCountOverride >= 0 ? _glyphCountOverride : LoadGlyphCount();
    }

    /// <summary>
    /// <c>maxp_accelerator_t</c>: the beyond-64k MAXP table (24-bit glyph count) when it sanitizes, else maxp;
    /// a table that fails <c>maxp_MAXP::sanitize</c> counts as absent.
    /// </summary>
    private int LoadGlyphCount()
    {
        ReadOnlySpan<byte> big = Table(OtTags.BigMaxp);
        if (MaxpSanitize(big, 3))
        {
            return (int)R.U24(big, 4);
        }
        ReadOnlySpan<byte> maxp = Table(OtTags.Maxp);
        return MaxpSanitize(maxp, 2) ? R.U16(maxp, 4) : 0;
    }

    internal static bool MaxpSanitize(ReadOnlySpan<byte> t, int countSize)
    {
        int size = 4 + countSize;
        if (t.Length < size)
        {
            return false;
        }
        uint version = R.U32(t, 0);
        return version >> 16 == 1 ? t.Length >= size + 26 : version == 0x00005000;
    }

    /// <summary>
    /// <c>hb_face_builder_create</c>: an empty face that tables are added to with <see cref="BuilderAddTable"/>;
    /// <see cref="ReferenceBlob"/> compiles them into a font file.
    /// </summary>
    public static Face CreateBuilder() => new();

    /// <summary>True for a face made by <see cref="CreateBuilder"/>.</summary>
    public bool IsBuilder => _builderTables is not null;

    /// <summary>
    /// <c>hb_face_builder_add_table</c>: adds (or replaces) table <paramref name="tag"/> of a builder face; false
    /// for other faces, and when the table directory is full.
    /// </summary>
    public bool BuilderAddTable(Tag tag, ReadOnlyMemory<byte> table)
    {
        if (_builderTables is null || tag.Value == uint.MaxValue || IsImmutable)
        {
            return false;
        }
        if (_builderTables.Count >= 0xFFFF && !_builderTables.ContainsKey(tag.Value))
        {
            return false;
        }
        _builderTables[tag.Value] = table;
        // Tables are compiled into a font file of their own, in tag order, when next read.
        _dirty = true;
        return true;
    }

    /// <summary>
    /// <c>hb_face_builder_sort_tables</c>: <see cref="ReferenceBlob"/> writes these tables first, in this
    /// order; the others follow by size, then tag.
    /// </summary>
    public void BuilderSortTables(ReadOnlySpan<Tag> tags)
    {
        if (_builderTables is null)
        {
            return;
        }
        _builderOrder = [];
        int order = 0;
        foreach (Tag tag in tags)
        {
            if (tag.Value == 0)
            {
                break;
            }
            if (_builderTables.ContainsKey(tag.Value) && !_builderOrder.ContainsKey(tag.Value))
            {
                _builderOrder[tag.Value] = order++;
            }
        }
    }

    private uint[] SortedTags()
    {
        uint[] tags = [.. _builderTables!.Keys];
        Array.Sort(tags);
        return tags;
    }

    /// <summary>
    /// <c>hb_face_reference_blob</c>: the font file. For a builder face, the tables compiled into an sfnt
    /// (<c>_hb_face_builder_data_reference_blob</c>: ordered by <see cref="BuilderSortTables"/>, then size,
    /// then tag; 'OTTO' when there is CFF or CFF2); empty when it would not fit in 2 GiB.
    /// </summary>
    public ReadOnlyMemory<byte> ReferenceBlob()
    {
        if (_builderTables is null)
        {
            return _data;
        }
        uint[] tags = [.. _builderTables.Keys];
        Dictionary<uint, int>? order = _builderOrder;
        Dictionary<uint, ReadOnlyMemory<byte>> tables = _builderTables;
        Array.Sort(tags, (a, b) =>
        {
            int oa = order is not null && order.TryGetValue(a, out int x) ? x : int.MaxValue;
            int ob = order is not null && order.TryGetValue(b, out int y) ? y : int.MaxValue;
            if (oa != ob)
            {
                return oa.CompareTo(ob);
            }
            int la = tables[a].Length, lb = tables[b].Length;
            return la != lb ? la.CompareTo(lb) : a.CompareTo(b);
        });
        return Compile(tags, tables);
    }

    /// <summary><c>OpenTypeFontFile::serialize_single</c>: an sfnt with the tables in <paramref name="tags"/> order.</summary>
    private static ReadOnlyMemory<byte> Compile(uint[] tags, Dictionary<uint, ReadOnlyMemory<byte>> tables)
    {
        long length = 12 + (tags.Length * 16L);
        foreach (uint tag in tags)
        {
            length += (tables[tag].Length + 3) & ~3L;
        }
        if (length >= 1L << 31)
        {
            return ReadOnlyMemory<byte>.Empty;
        }
        byte[] buf = new byte[length];
        var w = buf.AsSpan();
        bool cff = tables.ContainsKey(OtTags.Cff) || tables.ContainsKey(OtTags.Cff2);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(w, cff ? OpenTypeFontFile.CffTag : OpenTypeFontFile.TrueTypeTag);
        int n = tags.Length;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(w[4..], (ushort)n);
        // BinSearchHeader: entrySelector = max (1, bit_storage (n)) - 1, in units of 16-byte records.
        int entrySelector = Math.Max(1, 32 - System.Numerics.BitOperations.LeadingZeroCount((uint)n)) - 1;
        int searchRange = 16 << entrySelector;
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(w[6..], (ushort)searchRange);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(w[8..], (ushort)entrySelector);
        System.Buffers.Binary.BinaryPrimitives.WriteUInt16BigEndian(w[10..], (ushort)(n * 16 > searchRange ? (n * 16) - searchRange : 0));
        int dirEnd = 12 + (n * 16);
        int offset = dirEnd;
        var records = new (uint Tag, uint CheckSum, uint Offset, uint Length)[n];
        int checksumAdjustment = -1;
        for (int i = 0; i < n; i++)
        {
            ReadOnlySpan<byte> t = tables[tags[i]].Span;
            int start = offset;
            t.CopyTo(w[offset..]);
            offset += (t.Length + 3) & ~3;
            if (tags[i] == OtTags.Head && offset - start >= 54)
            {
                checksumAdjustment = start + 8;
                w.Slice(checksumAdjustment, 4).Clear();
            }
            records[i] = (tags[i], CalcChecksum(w[start..offset]), (uint)start, (uint)t.Length);
        }
        // The table records are sorted by tag (TableRecord::qsort), the data stays in table order.
        Array.Sort(records, (x, y) => x.Tag.CompareTo(y.Tag));
        for (int i = 0; i < n; i++)
        {
            Span<byte> rec = w.Slice(12 + (i * 16), 16);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(rec, records[i].Tag);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(rec[4..], records[i].CheckSum);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(rec[8..], records[i].Offset);
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(rec[12..], records[i].Length);
        }
        if (checksumAdjustment >= 0)
        {
            uint sum = CalcChecksum(w[..dirEnd]);
            foreach (var r in records)
            {
                sum += r.CheckSum;
            }
            System.Buffers.Binary.BinaryPrimitives.WriteUInt32BigEndian(w[checksumAdjustment..], 0xB1B0AFBAu - sum);
        }
        return buf;
    }

    /// <summary><c>CheckSum::CalcTableChecksum</c>: the sum of the big-endian 32-bit words, zero-padded.</summary>
    internal static uint CalcChecksum(ReadOnlySpan<byte> t)
    {
        uint sum = 0;
        int i = 0;
        for (; i + 4 <= t.Length; i += 4)
        {
            sum += System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(t[i..]);
        }
        if (i < t.Length)
        {
            Span<byte> last = stackalloc byte[4];
            last.Clear();
            t[i..].CopyTo(last);
            sum += System.Buffers.Binary.BinaryPrimitives.ReadUInt32BigEndian(last);
        }
        return sum;
    }

    /// <summary><c>hb_face_make_immutable</c>: later setters are ignored.</summary>
    public void MakeImmutable() => IsImmutable = true;

    /// <summary><c>hb_face_is_immutable</c>.</summary>
    public bool IsImmutable { get; private set; }

    /// <summary><c>hb_face_set_upem</c>: overrides the head table's units per em (ignored once immutable).</summary>
    public void SetUpem(int upem)
    {
        if (!IsImmutable)
        {
            _upemOverride = upem;
            Upem = upem;
        }
    }

    /// <summary><c>hb_face_set_glyph_count</c>: overrides maxp's glyph count (ignored once immutable).</summary>
    public void SetGlyphCount(int glyphCount)
    {
        if (!IsImmutable)
        {
            _glyphCountOverride = glyphCount;
            GlyphCount = glyphCount;
            _ot = null;
            _aat = null;
        }
    }

    /// <summary><c>hb_face_set_index</c>: changes the index reported (ignored once immutable); the tables stay.</summary>
    public void SetIndex(int index)
    {
        if (!IsImmutable)
        {
            Index = index;
        }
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

    /// <summary>The tables a face made by <see cref="CreateForTables"/> lists (<c>hb_face_set_get_table_tags_func</c>).</summary>
    private sealed record TablesFace(Tag[] Tags, Func<Tag, ReadOnlyMemory<byte>> Reference);

    private TablesFace? _tablesFace;

    // The tables HarfBuzz reads, and those its subsetter probes a face that cannot list its tables for
    // (hb-subset.cc known_tables); CreateForTables asks its callback for each of these.
    private static readonly string[] s_knownTables =
    [
        "BASE", "CBDT", "CBLC", "CFF ", "CFF2", "COLR", "CPAL", "DMAP", "EBDT", "EBLC", "EBSC", "GDEF", "GPOS", "GSUB", "HVAR", "JSTF",
        "MATH", "MVAR", "OS/2", "STAT", "SVG ", "VARC", "VORG", "VVAR", "ankr", "avar", "bsln", "cmap", "cvar", "cvt ", "feat", "fpgm",
        "fvar", "gasp", "glyf", "gvar", "hdmx", "head", "hhea", "hmtx", "just", "kern", "kerx", "lcar", "loca", "ltag", "maxp", "meta",
        "mort", "morx", "name", "opbd", "post", "prep", "prop", "sbix", "trak", "vhea", "vmtx",
        "DSIG", "GLYF", "GVAR", "HHEA", "HMTX", "LOCA", "LTSH", "MAXP", "MERG", "PCLT", "VDMX", "VHEA", "VMTX",
    ];

    /// <summary>
    /// <c>hb_face_create_for_tables</c>: a face whose tables come from <paramref name="referenceTable"/> (empty for a
    /// missing table). The callback is asked, once, for every table HarfBuzz reads and every tag
    /// <paramref name="tableTags"/> lists; those tags are what <see cref="GetTableTags"/> returns
    /// (<c>hb_face_set_get_table_tags_func</c>; none without it). <see cref="ReferenceTable"/> asks the callback
    /// again for any other tag.
    /// </summary>
    public static Face CreateForTables(Func<Tag, ReadOnlyMemory<byte>> referenceTable, IEnumerable<Tag>? tableTags = null)
    {
        ArgumentNullException.ThrowIfNull(referenceTable);
        Tag[] listed = tableTags is null ? [] : [.. tableTags];
        var tables = new Dictionary<uint, ReadOnlyMemory<byte>>();
        foreach (Tag tag in s_knownTables.Select(t => Tag.Create(t)).Concat(listed))
        {
            if (!tables.ContainsKey(tag.Value) && referenceTable(tag) is { IsEmpty: false } table)
            {
                tables[tag.Value] = table;
            }
        }
        uint[] tags = [.. tables.Keys];
        Array.Sort(tags);
        var face = new Face(Compile(tags, tables)) { _tablesFace = new TablesFace(listed, referenceTable) };
        return face;
    }

    /// <summary><c>hb_face_create_or_fail</c>: like the constructor, but false when <paramref name="data"/> is not a
    /// font file or has no face <paramref name="index"/> (its low 16 bits; the high bits pick a named instance).</summary>
    public static bool TryCreate(ReadOnlyMemory<byte> data, int index, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Face? face)
    {
        face = (index & 0xFFFF) < Count(data.Span) ? new Face(data, index) : null;
        return face is not null;
    }

    /// <summary><c>hb_face_list_loaders</c>: the face loaders <see cref="TryCreate(ReadOnlyMemory{byte}, int, string?, out Face?)"/>
    /// accepts. HarfBuzz.Net has the OpenType loader only (no FreeType or CoreText).</summary>
    public static IReadOnlyList<string> Loaders { get; } = ["ot"];

    /// <summary><c>hb_face_create_or_fail_using</c>: <see cref="TryCreate(ReadOnlyMemory{byte}, int, out Face?)"/> with a named
    /// loader; a null or empty <paramref name="loader"/> picks the default. False for a loader not in <see cref="Loaders"/>.</summary>
    public static bool TryCreate(ReadOnlyMemory<byte> data, int index, string? loader, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Face? face)
    {
        if (!string.IsNullOrEmpty(loader) && loader != "ot")
        {
            face = null;
            return false;
        }
        return TryCreate(data, index, out face);
    }

    /// <summary><c>hb_face_create_from_file_or_fail_using</c> (and <c>hb_face_create_from_file_or_fail</c> with a null
    /// <paramref name="loader"/>): false when the file cannot be read or has no face <paramref name="index"/>.</summary>
    public static bool TryCreateFromFile(string path, int index, string? loader, [System.Diagnostics.CodeAnalysis.NotNullWhen(true)] out Face? face)
    {
        face = null;
        byte[] data;
        try
        {
            data = File.ReadAllBytes(path);
        }
        catch (IOException)
        {
            return false;
        }
        catch (UnauthorizedAccessException)
        {
            return false;
        }
        return TryCreate(data, index, loader, out face);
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

    public ReadOnlyMemory<byte> Data
    {
        get
        {
            Sync();
            return _data;
        }
    }

    private volatile bool _dirty;

    /// <summary>Compiles a builder face's tables if any were added since they were last read.</summary>
    private void Sync()
    {
        if (!_dirty)
        {
            return;
        }
        lock (_builderTables!)
        {
            if (_dirty)
            {
                _dirty = false;
                Load(Compile(SortedTags(), _builderTables));
            }
        }
    }

    public int Index { get; private set; }

    /// <summary>Units per em, from <c>head</c> (1000 when missing or out of range; <c>hb_face_get_upem</c>).</summary>
    public int Upem
    {
        get
        {
            Sync();
            return _upem;
        }
        private set => _upem = value;
    }

    private int _upem, _glyphCount;

    /// <summary>The number of glyphs, from <c>maxp</c> (<c>hb_face_get_glyph_count</c>).</summary>
    public int GlyphCount
    {
        get
        {
            Sync();
            return _glyphCount;
        }
        private set => _glyphCount = value;
    }

    /// <summary>True when the face has a table with <paramref name="tag"/>.</summary>
    public bool HasTable(Tag tag) => FindTable(tag.Value, out _, out _);

    /// <summary>The bytes of table <paramref name="tag"/>, empty when missing or out of range (<c>hb_face_reference_table</c>).</summary>
    public ReadOnlyMemory<byte> ReferenceTable(Tag tag) =>
        FindTable(tag.Value, out int offset, out int length) ? Data.Slice(offset, length) :
        // A face for tables asks its callback for any other tag, as hb_face_create_for_tables does.
        _tablesFace is { } tf ? tf.Reference(tag) : ReadOnlyMemory<byte>.Empty;

    internal ReadOnlySpan<byte> Table(uint tag) =>
        FindTable(tag, out int offset, out int length) ? Data.Span.Slice(offset, length) : default;

    private Dictionary<uint, bool>? _sanitizedTables;
    private readonly Lock _sanitizedTablesLock = new();

    /// <summary>
    /// The table as <c>hb_sanitize_context_t ().reference_table&lt;T&gt; (face)</c> returns it (the face's sanitized
    /// table loaders, hb-subset's <c>plan-&gt;source_table&lt;T&gt; ()</c>): empty when <see cref="OT.TableSanitize"/> rejects it.
    /// </summary>
    internal ReadOnlyMemory<byte> ReferenceSanitizedTable(uint tag)
    {
        ReadOnlyMemory<byte> table = ReferenceTable(new Tag(tag));
        if (table.IsEmpty)
        {
            return table;
        }
        bool sane;
        lock (_sanitizedTablesLock)
        {
            _sanitizedTables ??= [];
            if (!_sanitizedTables.TryGetValue(tag, out sane))
            {
                sane = OT.TableSanitize.Sanitize(this, tag, table.Span);
                _sanitizedTables[tag] = sane;
            }
        }
        return sane ? table : ReadOnlyMemory<byte>.Empty;
    }

    /// <summary><see cref="ReferenceSanitizedTable"/> as a span.</summary>
    internal ReadOnlySpan<byte> SanitizedTable(uint tag) => ReferenceSanitizedTable(tag).Span;

    internal int TableOffset(uint tag) => FindTable(tag, out int offset, out _) ? offset : -1;

    /// <summary>
    /// <c>OpenTypeOffsetTable::find_table_index</c>: a linear search with fewer than 16 tables (some
    /// fonts have unsorted directories), else HarfBuzz's binary search, which relies on sorted tags.
    /// </summary>
    private int FindTableIndex(uint tag)
    {
        Sync();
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
    public IEnumerable<Tag> TableTags
    {
        get
        {
            Sync();
            return _tables.Select(t => new Tag(t.Tag));
        }
    }

    /// <summary><c>hb_face_get_table_tags</c>: the table tags from <paramref name="start"/>, in directory order; returns the total.</summary>
    public int GetTableTags(int start, Span<Tag> tags, out int count)
    {
        if (_tablesFace is not null)
        {
            Tag[] listed = _tablesFace.Tags;
            count = (uint)start < (uint)listed.Length ? Math.Min(tags.Length, listed.Length - start) : 0;
            listed.AsSpan(Math.Min(Math.Max(start, 0), listed.Length), count).CopyTo(tags);
            return listed.Length;
        }
        count = 0;
        Sync();
        if ((uint)start < (uint)_tables.Length)
        {
            count = Math.Min(tags.Length, _tables.Length - start);
            for (int i = 0; i < count; i++)
            {
                tags[i] = new Tag(_tables[start + i].Tag);
            }
        }
        return _tables.Length;
    }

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

    internal OtFace Ot
    {
        get
        {
            Sync();
            return _ot ?? Interlocked.CompareExchange(ref _ot, new OtFace(this), null) ?? _ot;
        }
    }

    internal OT.Aat.AatFace Aat
    {
        get
        {
            Sync();
            return _aat ?? Interlocked.CompareExchange(ref _aat, new OT.Aat.AatFace(this), null) ?? _aat;
        }
    }
}
