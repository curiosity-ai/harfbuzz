// Port of OT/Color/CPAL/CPAL.hh: color palettes.
namespace HarfBuzz.OT.Color;

/// <summary>Reads over a CPAL table span (<c>OT::CPAL</c>).</summary>
internal readonly ref struct Cpal(ReadOnlySpan<byte> t)
{
    private readonly ReadOnlySpan<byte> _t = t;

    public int Version => R.U16(_t, 0);

    public int EntryCount => R.U16(_t, 2);

    public int PaletteCount => R.U16(_t, 4);

    private int ColorRecordCount => R.U16(_t, 6);

    private int ColorRecordsOffset => (int)R.U32(_t, 8);

    /// <summary>The palette's colors (<c>get_palette_colors</c>); empty when out of range.</summary>
    public ReadOnlySpan<byte> PaletteColors(int palette)
    {
        if ((uint)palette >= (uint)PaletteCount)
        {
            return default;
        }
        int start = R.U16(_t, 12 + (palette * 2));
        int count = Math.Clamp(ColorRecordCount - start, 0, EntryCount);
        return R.Slice(_t, ColorRecordsOffset + (start * 4), count * 4);
    }

    /// <summary>The color at <paramref name="index"/> of a palette span, or transparent black (HarfBuzz's Null color) past its end.</summary>
    public static HarfBuzz.Color ColorAt(ReadOnlySpan<byte> palette, int index) => new(R.U32(palette, index * 4));

    private int V1Offset(int field) => Version >= 1 ? (int)R.U32(_t, 12 + (PaletteCount * 2) + (field * 4)) : 0;

    public uint PaletteFlags(int palette)
    {
        int types = V1Offset(0);
        return types == 0 || (uint)palette >= (uint)PaletteCount ? 0 : R.U32(_t, types + (palette * 4));
    }

    public uint PaletteNameId(int palette)
    {
        int labels = V1Offset(1);
        return labels == 0 || (uint)palette >= (uint)PaletteCount ? 0xFFFFu : R.U16(_t, labels + (palette * 2));
    }

    public uint ColorNameId(int color)
    {
        int labels = V1Offset(2);
        return labels == 0 || (uint)color >= (uint)EntryCount ? 0xFFFFu : R.U16(_t, labels + (color * 2));
    }
}
