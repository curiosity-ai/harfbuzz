// Port of hb-ot-layout-base-table.hh (BASE: baselines and min/max extents) and
// hb-ot-layout-jstf-table.hh (JSTF: extender glyphs), with their sanitize methods.
// Beyond 64k: BaseCoord format 4 (24-bit reference glyph; only its coordinate is read, like format 2) and
// JSTF 1.1's scriptList2 (JstfScriptList<MediumTypes>: Offset32 script and extender offsets, 24-bit extender
// glyphs), which replaces the 16-bit list when it has scripts.
using System.Runtime.CompilerServices;

namespace HarfBuzz.OT.Layout;

internal static partial class LayoutSanitize
{
    /// <summary><c>BASE::sanitize</c>.</summary>
    public static bool SanitizeBase(ReadOnlySpan<byte> table)
    {
        if (table.IsEmpty)
        {
            return true;
        }
        var c = new Sanitizer(table);
        if (!c.CheckStruct(0, 8) || c.U16(0) != 1)
        {
            return false;
        }
        uint version = c.U32(0);
        return Offset16(ref c, 4, 0, static (ref Sanitizer c, long p) => BaseAxis(ref c, p))
            && Offset16(ref c, 6, 0, static (ref Sanitizer c, long p) => BaseAxis(ref c, p))
            && (version < 0x00010001 || Offset32(ref c, 8, 0, static (ref Sanitizer c, long p) => ItemVariationStore(ref c, p)));
    }

    private static bool BaseAxis(ref Sanitizer c, long p) =>
        c.CheckStruct(p, 4)
        && Offset16(ref c, p, p, static (ref Sanitizer c, long t) => Array16(ref c, t, 4))
        && Offset16(ref c, p + 2, p, static (ref Sanitizer c, long l) => BaseScriptList(ref c, l));

    private static bool BaseScriptList(ref Sanitizer c, long p)
    {
        if (!Array16(ref c, p, 6))
        {
            return false;
        }
        for (int i = 0, n = c.U16(p); i < n; i++)
        {
            if (!Offset16(ref c, p + 2 + (i * 6L) + 4, p, static (ref Sanitizer c, long s) => BaseScript(ref c, s)))
            {
                return false;
            }
        }
        return true;
    }

    private static bool BaseScript(ref Sanitizer c, long p)
    {
        if (!c.CheckStruct(p, 6)
            || !Offset16(ref c, p, p, static (ref Sanitizer c, long v) =>
                c.CheckStruct(v, 4) && OffsetArray16(ref c, v + 2, v, static (ref Sanitizer c, long bc) => BaseCoord(ref c, bc)))
            || !Offset16(ref c, p + 2, p, static (ref Sanitizer c, long m) => MinMax(ref c, m))
            || !Array16(ref c, p + 4, 6))
        {
            return false;
        }
        for (int i = 0, n = c.U16(p + 4); i < n; i++)
        {
            if (!Offset16(ref c, p + 6 + (i * 6L) + 4, p, static (ref Sanitizer c, long m) => MinMax(ref c, m)))
            {
                return false;
            }
        }
        return true;
    }

    private static bool MinMax(ref Sanitizer c, long p)
    {
        if (!c.CheckStruct(p, 6)
            || !Offset16(ref c, p, p, static (ref Sanitizer c, long bc) => BaseCoord(ref c, bc))
            || !Offset16(ref c, p + 2, p, static (ref Sanitizer c, long bc) => BaseCoord(ref c, bc))
            || !Array16(ref c, p + 4, 8))
        {
            return false;
        }
        for (int i = 0, n = c.U16(p + 4); i < n; i++)
        {
            long r = p + 6 + (i * 8L);
            if (!Offset16(ref c, r + 4, p, static (ref Sanitizer c, long bc) => BaseCoord(ref c, bc))
                || !Offset16(ref c, r + 6, p, static (ref Sanitizer c, long bc) => BaseCoord(ref c, bc)))
            {
                return false;
            }
        }
        return true;
    }

    private static bool BaseCoord(ref Sanitizer c, long p)
    {
        if (!c.CheckStruct(p, 2))
        {
            return false;
        }
        return c.U16(p) switch
        {
            1 => c.CheckStruct(p, 4),
            2 => c.CheckStruct(p, 8),
            3 => c.CheckStruct(p, 6) && Offset16(ref c, p + 4, p, static (ref Sanitizer c, long d) => Device(ref c, d)),
            4 => c.CheckStruct(p, 9),
            _ => false,
        };
    }

    /// <summary><c>JSTF::sanitize</c>: the 16-bit script list, and from version 1.1 the scriptList2 after it.</summary>
    public static bool SanitizeJstf(ReadOnlySpan<byte> table)
    {
        if (table.IsEmpty)
        {
            return true;
        }
        var c = new Sanitizer(table);
        if (!c.CheckStruct(0, 4) || c.U16(0) != 1 || !Array16(ref c, 4, 6))
        {
            return false;
        }
        for (int i = 0, n = c.U16(4); i < n; i++)
        {
            if (!Offset16(ref c, 6 + (i * 6L) + 4, 0, static (ref Sanitizer c, long s) => JstfScript(ref c, s)))
            {
                return false;
            }
        }
        if (c.U16(2) >= 1)
        {
            long list2 = 6 + (c.U16(4) * 6L);
            if (!Array16(ref c, list2, 8))
            {
                return false;
            }
            for (int i = 0, n = c.U16(list2); i < n; i++)
            {
                if (!Offset32(ref c, list2 + 2 + (i * 8L) + 4, 0, static (ref Sanitizer c, long s) => JstfScript2(ref c, s)))
                {
                    return false;
                }
            }
        }
        return true;
    }

    /// <summary><c>JstfScript&lt;MediumTypes&gt;::sanitize</c>.</summary>
    private static bool JstfScript2(ref Sanitizer c, long p)
    {
        if (!Offset32(ref c, p, p, static (ref Sanitizer c, long e) => Array16(ref c, e, 3))
            || !Offset32(ref c, p + 4, p, static (ref Sanitizer c, long l) => JstfLangSys(ref c, l))
            || !Array16(ref c, p + 8, 6))
        {
            return false;
        }
        for (int i = 0, n = c.U16(p + 8); i < n; i++)
        {
            if (!Offset16(ref c, p + 10 + (i * 6L) + 4, p, static (ref Sanitizer c, long l) => JstfLangSys(ref c, l)))
            {
                return false;
            }
        }
        return true;
    }

    private static bool JstfScript(ref Sanitizer c, long p)
    {
        if (!Offset16(ref c, p, p, static (ref Sanitizer c, long e) => Array16(ref c, e, 2))
            || !Offset16(ref c, p + 2, p, static (ref Sanitizer c, long l) => JstfLangSys(ref c, l))
            || !Array16(ref c, p + 4, 6))
        {
            return false;
        }
        for (int i = 0, n = c.U16(p + 4); i < n; i++)
        {
            if (!Offset16(ref c, p + 6 + (i * 6L) + 4, p, static (ref Sanitizer c, long l) => JstfLangSys(ref c, l)))
            {
                return false;
            }
        }
        return true;
    }

    private static bool JstfLangSys(ref Sanitizer c, long p) =>
        OffsetArray16(ref c, p, p, static (ref Sanitizer c, long pr) => JstfPriority(ref c, pr));

    private static bool JstfPriority(ref Sanitizer c, long p)
    {
        if (!c.CheckStruct(p, 20))
        {
            return false;
        }
        for (int i = 0; i < 10; i++)
        {
            bool max = i is 4 or 9;
            bool ok = max
                ? Offset16(ref c, p + (i * 2), p, static (ref Sanitizer c, long m) =>
                    OffsetArray16(ref c, m, m, static (ref Sanitizer c, long l) => Lookup(ref c, l, false)))
                : Offset16(ref c, p + (i * 2), p, static (ref Sanitizer c, long m) => Array16(ref c, m, 2));
            if (!ok)
            {
                return false;
            }
        }
        return true;
    }
}

/// <summary>The sanitized BASE and JSTF tables of a face (<c>face->table.BASE</c>, <c>face->table.JSTF</c>).</summary>
internal sealed class BaseJstfTables
{
    private static readonly ConditionalWeakTable<Face, BaseJstfTables> s_tables = [];

    public readonly ReadOnlyMemory<byte> Base;
    public readonly ReadOnlyMemory<byte> Jstf;

    private BaseJstfTables(Face face)
    {
        ReadOnlyMemory<byte> b = face.ReferenceTable(Tag.Create("BASE"));
        Base = LayoutSanitize.SanitizeBase(b.Span) ? b : ReadOnlyMemory<byte>.Empty;
        ReadOnlyMemory<byte> j = face.ReferenceTable(Tag.Create("JSTF"));
        Jstf = LayoutSanitize.SanitizeJstf(j.Span) ? j : ReadOnlyMemory<byte>.Empty;
    }

    public static BaseJstfTables Get(Face face) => s_tables.GetValue(face, static f => new BaseJstfTables(f));
}

/// <summary>BASE lookups (<c>OT::BASE</c>).</summary>
internal static class BaseTable
{
    private static int Off16(ReadOnlySpan<byte> t, int b, int at) => LayoutClosure.Off16(t, b, at);

    /// <summary>An Offset16 from the start of the table (where 0 is the header, not Null).</summary>
    private static int RootOff16(ReadOnlySpan<byte> t, int at) => R.U16(t, at);

    /// <summary><c>BASE::get_axis</c>: the absolute offset of the axis for <paramref name="direction"/> (0 = Null).</summary>
    public static int Axis(ReadOnlySpan<byte> t, Direction direction) =>
        t.Length < 8 ? 0 : RootOff16(t, direction.IsVertical() ? 6 : 4);

    private static int VarStore(ReadOnlySpan<byte> t) => R.U32(t, 0) >= 0x00010001 ? (int)R.U32(t, 8) : 0;

    private static int BsearchTag(ReadOnlySpan<byte> t, int array, int recordSize, uint tag)
    {
        if (array == 0)
        {
            return -1;
        }
        int lo = 0, hi = R.U16(t, array) - 1;
        while (lo <= hi)
        {
            int mid = (lo + hi) >>> 1;
            uint v = R.U32(t, array + 2 + (mid * recordSize));
            if (tag < v)
            {
                hi = mid - 1;
            }
            else if (tag > v)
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

    private static bool HasScript(ReadOnlySpan<byte> t, int axis, uint script)
    {
        int list = Off16(t, axis, 2);
        int i = BsearchTag(t, list, 6, script);
        return i >= 0 && R.U32(t, list + 2 + (i * 6)) != 0;
    }

    /// <summary><c>Axis::select_script</c>: the first tag the axis has, else the last (or 'DFLT').</summary>
    public static uint SelectScript(ReadOnlySpan<byte> t, int axis, ReadOnlySpan<uint> scriptTags)
    {
        foreach (uint tag in scriptTags)
        {
            if (HasScript(t, axis, tag))
            {
                return tag;
            }
        }
        return scriptTags.Length != 0 ? scriptTags[^1] : OtTag.DefaultScript;
    }

    /// <summary><c>BaseScriptList::get_base_script</c>, falling back to 'DFLT' (0 = Null).</summary>
    private static int BaseScript(ReadOnlySpan<byte> t, int axis, uint script)
    {
        int list = Off16(t, axis, 2);
        int i = BsearchTag(t, list, 6, script);
        if (i < 0 || R.U32(t, list + 2 + (i * 6)) == 0)
        {
            i = BsearchTag(t, list, 6, OtTag.DefaultScript);
        }
        if (i < 0 || R.U32(t, list + 2 + (i * 6)) == 0)
        {
            return 0;
        }
        return Off16(t, list, 2 + (i * 6) + 4);
    }

    private static int BaseCoordValue(ReadOnlySpan<byte> t, int coord, Font font, Direction direction)
    {
        bool h = direction.IsHorizontal();
        switch (R.U16(t, coord))
        {
            case 1 or 2 or 4:
            {
                int v = (short)R.U16(t, coord + 2);
                return h ? font.EmScaleY(v) : font.EmScaleX(v);
            }
            case 3:
            {
                int v = (short)R.U16(t, coord + 2);
                int device = Off16(t, coord, 4);
                return h
                    ? SaturateAdd(font.EmScaleY(v), Device.GetYDelta(t, device, font, t, VarStore(t)))
                    : SaturateAdd(font.EmScaleX(v), Device.GetXDelta(t, device, font, t, VarStore(t)));
            }
            default:
                return 0;
        }
    }

    internal static int SaturateAdd(int a, int b) => (int)Math.Clamp((long)a + b, int.MinValue, int.MaxValue);

    private static bool CoordHasData(ReadOnlySpan<byte> t, int coord) => coord != 0 && R.U16(t, coord) != 0;

    /// <summary><c>BASE::get_baseline</c>.</summary>
    public static bool GetBaseline(ReadOnlySpan<byte> t, Font font, uint baselineTag, Direction direction, uint script, out int coord)
    {
        coord = 0;
        int axis = Axis(t, direction);
        int baseScript = BaseScript(t, axis, script);
        int values = Off16(t, baseScript, 0);
        if (values == 0)
        {
            return false;
        }
        int tagList = Off16(t, axis, 0);
        int tagIndex = BsearchTag(t, tagList, 4, baselineTag);
        if (tagIndex < 0)
        {
            return false;
        }
        // BaseValues::get_base_coord.
        int n = R.U16(t, values + 2);
        int c = tagIndex < n ? Off16(t, values, 4 + (tagIndex * 2)) : 0;
        if (!CoordHasData(t, c))
        {
            return false;
        }
        coord = BaseCoordValue(t, c, font, direction);
        return true;
    }

    /// <summary><c>MinMax::get_min_max</c>: the feature's record, else the table defaults.</summary>
    private static void MinMaxCoords(ReadOnlySpan<byte> t, int minMax, uint featureTag, out int min, out int max)
    {
        int i = minMax == 0 ? -1 : BsearchTag(t, minMax + 4, 8, featureTag);
        if (i >= 0 && R.U32(t, minMax + 6 + (i * 8)) != 0)
        {
            int rec = minMax + 6 + (i * 8);
            min = Off16(t, minMax, rec - minMax + 4);
            max = Off16(t, minMax, rec - minMax + 6);
            return;
        }
        min = Off16(t, minMax, 0);
        max = Off16(t, minMax, 2);
    }

    /// <summary><c>BASE::get_min_max</c>.</summary>
    public static bool GetMinMax(ReadOnlySpan<byte> t, Font font, Direction direction, uint script, uint language, uint feature, out int min, out int max)
    {
        min = max = 0;
        int axis = Axis(t, direction);
        int baseScript = BaseScript(t, axis, script);
        if (baseScript == 0 || (R.U16(t, baseScript + 2) == 0 && R.U16(t, baseScript + 4) == 0))
        {
            return false;
        }
        MinMaxCoords(t, Off16(t, baseScript, 2), feature, out int minCoord, out int maxCoord);
        int li = BsearchTag(t, baseScript + 4, 6, language);
        if (li >= 0 && R.U32(t, baseScript + 6 + (li * 6)) != 0)
        {
            MinMaxCoords(t, Off16(t, baseScript, 6 + (li * 6) + 4), feature, out int langMin, out int langMax);
            if (CoordHasData(t, langMin))
            {
                minCoord = langMin;
            }
            if (CoordHasData(t, langMax))
            {
                maxCoord = langMax;
            }
        }
        if (!CoordHasData(t, minCoord) || !CoordHasData(t, maxCoord))
        {
            return false;
        }
        min = BaseCoordValue(t, minCoord, font, direction);
        max = BaseCoordValue(t, maxCoord, font, direction);
        return true;
    }

    /// <summary>
    /// <c>JSTF::get_extender_glyphs</c>: the ExtenderGlyph array of the script (absolute offset, 0 = none) and
    /// its glyph id size (2, or 3 in a JSTF 1.1 scriptList2, which wins when it has scripts).
    /// </summary>
    public static int JstfExtenders(ReadOnlySpan<byte> jstf, uint script, out int glyphSize)
    {
        glyphSize = 2;
        if (jstf.Length < 6)
        {
            return 0;
        }
        int list2 = 6 + (R.U16(jstf, 4) * 6);
        if (R.U16(jstf, 2) >= 1 && R.U16(jstf, list2) != 0)
        {
            glyphSize = 3;
            int j = BsearchTag(jstf, list2, 8, script);
            if (j < 0)
            {
                return 0;
            }
            int s2 = (int)Math.Min(R.U32(jstf, list2 + 2 + (j * 8) + 4), int.MaxValue);
            if (s2 == 0)
            {
                return 0;
            }
            uint e = R.U32(jstf, s2);
            return e == 0 ? 0 : (int)Math.Min(s2 + (long)e, int.MaxValue);
        }
        int i = BsearchTag(jstf, 4, 6, script);
        if (i < 0)
        {
            return 0;
        }
        int s = RootOff16(jstf, 6 + (i * 6) + 4);
        return Off16(jstf, s, 0);
    }
}
