using static HarfBuzz.BigEndian;

namespace HarfBuzz.Raster.Hinting;

/// <summary>Locates the raw sfnt tables of a <see cref="FontFace"/> for the hinters (zero-copy slices of its data).</summary>
internal readonly struct SfntTables
{
    private readonly ReadOnlyMemory<byte> _data;
    private readonly int _records;
    private readonly int _count;

    public SfntTables(FontFace face)
    {
        _data = face.Data;
        var f = _data.Span;
        int dir = FontFace.GetDirectoryOffset(f, face.FaceIndex);
        _count = U16(f, dir + 4);
        _records = dir + 12;
    }

    public ReadOnlyMemory<byte> Data => _data;

    /// <summary>The table with <paramref name="tag"/> (four ASCII characters), or empty when absent or out of bounds.</summary>
    public ReadOnlyMemory<byte> Get(string tag)
    {
        uint value = (uint)(tag[0] << 24 | tag[1] << 16 | tag[2] << 8 | tag[3]);
        var f = _data.Span;
        for (int i = 0; i < _count; i++)
        {
            int rec = _records + i * 16;
            if (rec + 16 > f.Length)
            {
                break;
            }
            if (U32(f, rec) == value)
            {
                uint offset = U32(f, rec + 8);
                uint length = U32(f, rec + 12);
                if (offset > (uint)f.Length || length > (uint)f.Length - offset)
                {
                    return default;
                }
                return _data.Slice((int)offset, (int)length);
            }
        }
        return default;
    }
}
