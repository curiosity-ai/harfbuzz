// Port of the sanitize methods of hb-open-file.hh: OpenTypeFontFile, OpenTypeFontFace (the table
// directory), TTCHeader and the Mac resource fork (dfont). hb_face_create and hb_face_count sanitize
// the whole blob as an OpenTypeFontFile; a blob that fails reads as empty (no faces, no tables).
namespace HarfBuzz.OT;

internal static class OpenTypeFontFile
{
    public const uint CffTag = 0x4F54544F; // 'OTTO'
    public const uint TrueTypeTag = 0x00010000;
    public const uint TtcTag = 0x74746366; // 'ttcf'
    public const uint DFontTag = 0x00000100;
    public const uint TrueTag = 0x74727565; // 'true'
    public const uint Typ1Tag = 0x74797031; // 'typ1'
    private const uint SfntTag = 0x73666E74; // 'sfnt'

    /// <summary><c>OpenTypeFontFile::sanitize</c>.</summary>
    public static bool Sanitize(ReadOnlySpan<byte> d)
    {
        if (d.IsEmpty)
        {
            return true; // sanitize_blob passes an empty blob through.
        }
        var c = new Sanitizer(d);
        if (!c.CheckStruct(0, 4))
        {
            return false;
        }
        return c.U32(0) switch
        {
            CffTag or TrueTag or Typ1Tag or TrueTypeTag => FontFace(ref c, 0),
            TtcTag => TtcHeader(ref c),
            DFontTag => ResourceFork(ref c),
            _ => true,
        };
    }

    /// <summary><c>OpenTypeOffsetTable::sanitize</c>: the header and the table records (<c>BinSearchArrayOf&lt;TableRecord&gt;</c>).</summary>
    private static bool FontFace(ref Sanitizer c, long p) =>
        c.CheckStruct(p, 12) && c.CheckStruct(p + 4, 8) && c.CheckArray(p + 12, c.U16(p + 4), 16);

    /// <summary>The offset of the directory list of a TTC header (version 1.1+ moves it past a beyond-64k list).</summary>
    public static long TtcDirectoryList(ReadOnlySpan<byte> d)
    {
        if (R.U16(d, 6) >= 1)
        {
            long extra = R.U16(d, 4) == 2 ? 12 : 0;
            return 8 + 4 + (R.U32(d, 8) * 4L) + extra;
        }
        return 8;
    }

    /// <summary><c>TTCHeader::sanitize</c>.</summary>
    private static bool TtcHeader(ref Sanitizer c)
    {
        if (!c.CheckStruct(4, 4))
        {
            return false;
        }
        int major = c.U16(4);
        if (major is not (1 or 2))
        {
            return true;
        }
        long list = 8;
        if (c.U16(6) >= 1)
        {
            // table.sanitize_shallow, then the extra version 2 fields, then the second list.
            if (!Array32Shallow(ref c, 8, 4))
            {
                return false;
            }
            long size = 4 + (c.U32(8) * 4L);
            long extra = major == 2 ? 12 : 0;
            if (!c.CheckRange(8, size + extra))
            {
                return false;
            }
            list = 8 + size + extra;
        }
        if (!Array32Shallow(ref c, list, 4))
        {
            return false;
        }
        uint count = c.U32(list);
        for (uint i = 0; i < count; i++)
        {
            long field = list + 4 + (i * 4L);
            if (!c.CheckStruct(field, 4))
            {
                return false;
            }
            uint offset = c.U32(field);
            if (offset != 0 && !FontFace(ref c, offset))
            {
                return false;
            }
        }
        return true;
    }

    private static bool Array32Shallow(ref Sanitizer c, long p, int itemSize) => c.CheckStruct(p, 4) && c.CheckArray(p + 4, c.U32(p), itemSize);

    /// <summary><c>ResourceForkHeader::sanitize</c> → <c>ResourceMap</c> → <c>ResourceTypeRecord</c> → <c>ResourceRecord</c>.</summary>
    private static bool ResourceFork(ref Sanitizer c)
    {
        if (!c.CheckStruct(0, 16))
        {
            return false;
        }
        long data = c.U32(0);
        if (!c.CheckStruct(0, 4) || !c.CheckArray(data, c.U32(8), 1))
        {
            return false;
        }
        long map = c.U32(4);
        if (!c.CheckStruct(4, 4) || !c.CheckStruct(map, 28))
        {
            return false;
        }
        // typeList: NNOffset16To<ArrayOfM1<ResourceTypeRecord>> from the map.
        if (!c.CheckStruct(map + 24, 2))
        {
            return false;
        }
        long typeList = map + c.U16(map + 24);
        if (!c.CheckStruct(typeList, 2))
        {
            return false;
        }
        int types = c.U16(typeList) + 1;
        if (!c.CheckArray(typeList + 2, types, 8))
        {
            return false;
        }
        for (int i = 0; i < types; i++)
        {
            long type = typeList + 2 + (i * 8L);
            if (!c.CheckStruct(type, 8))
            {
                return false;
            }
            int resources = c.U32(type) == SfntTag ? c.U16(type + 4) + 1 : 0;
            if (!c.CheckStruct(type + 6, 2))
            {
                return false;
            }
            long records = typeList + c.U16(type + 6);
            if (!c.CheckArray(records, resources, 12))
            {
                return false;
            }
            for (int r = 0; r < resources; r++)
            {
                long record = records + (r * 12L);
                if (!c.CheckStruct(record, 12) || !c.CheckStruct(record + 5, 3))
                {
                    return false;
                }
                long array = data + c.U24(record + 5);
                if (!c.CheckStruct(array, 4) || !c.CheckArray(array + 4, c.U32(array), 1) || !FontFace(ref c, array + 4))
                {
                    return false;
                }
            }
        }
        return true;
    }
}
