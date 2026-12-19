// Port of hb-ot-shaper.hh (hb_ot_shaper_t and hb_ot_shaper_categorize) and hb-ot-shaper-default.cc.
namespace HarfBuzz.OT.Shape;

internal enum NormalizationMode : byte
{
    None,
    Decomposed,
    ComposedDiacritics,
    ComposedDiacriticsNoShortCircuit,
    Auto,
    Default = Auto,
}

internal enum ZeroWidthMarks : byte
{
    None,
    ByGdefEarly,
    ByGdefLate,
}

/// <summary>A complex shaper (<c>hb_ot_shaper_t</c>); the default implementation does nothing.</summary>
internal abstract class OtShaper
{
    public virtual bool HasCollectFeatures => false;

    public virtual void CollectFeatures(ShapePlanner planner)
    {
    }

    public virtual void OverrideFeatures(ShapePlanner planner)
    {
    }

    public virtual object? DataCreate(ShapePlan plan) => null;

    public virtual bool HasPreprocessText => false;

    public virtual void PreprocessText(ShapePlan plan, Buffer buffer, Font font)
    {
    }

    public virtual bool HasPostprocessGlyphs => false;

    public virtual void PostprocessGlyphs(ShapePlan plan, Buffer buffer, Font font)
    {
    }

    public virtual bool HasDecompose => false;

    public virtual bool Decompose(NormalizeContext c, uint ab, out uint a, out uint b) => UnicodeFuncs.Decompose(ab, out a, out b);

    public virtual bool HasCompose => false;

    public virtual bool Compose(NormalizeContext c, uint a, uint b, out uint ab) => UnicodeFuncs.Compose(a, b, out ab);

    public virtual void SetupMasks(ShapePlan plan, Buffer buffer, Font font)
    {
    }

    public virtual bool HasReorderMarks => false;

    public virtual void ReorderMarks(ShapePlan plan, Buffer buffer, int start, int end)
    {
    }

    public virtual uint GposTag => 0;

    public virtual NormalizationMode NormalizationPreference => NormalizationMode.Default;

    public virtual ZeroWidthMarks ZeroWidthMarks => ZeroWidthMarks.ByGdefLate;

    public virtual bool FallbackPosition => true;

    /// <summary><c>hb_ot_shaper_categorize</c>.</summary>
    public static OtShaper Categorize(Script script, Direction direction, uint gsubScript)
    {
        uint dflt = OtTags.T("DFLT"), latn = OtTags.T("latn");
        switch (ScriptTag.ToString(script.Tag))
        {
            case "Arab" or "Syrc":
                return (gsubScript != dflt || script == Script.Arabic) && direction.IsHorizontal()
                    ? Shapers.Arabic
                    : Shapers.Default;
            case "Thai" or "Laoo":
                return Shapers.Thai;
            case "Hang":
                return Shapers.Hangul;
            case "Hebr":
                return Shapers.Hebrew;
            case "Beng" or "Deva" or "Gujr" or "Guru" or "Knda" or "Mlym" or "Orya" or "Taml" or "Telu":
                if (gsubScript == dflt || gsubScript == latn)
                {
                    return Shapers.Default;
                }
                return (gsubScript & 0xFF) == '3' ? Shapers.Use : Shapers.Indic;
            case "Khmr":
                return Shapers.Khmer;
            case "Mymr":
                return gsubScript == dflt || gsubScript == latn || gsubScript == OtTags.T("mymr")
                    ? Shapers.Default
                    : Shapers.Myanmar;
            case "Qaag":
                return Shapers.MyanmarZawgyi;
            default:
                if (UseScripts.Contains(script.Tag))
                {
                    return gsubScript == dflt || gsubScript == latn ? Shapers.Default : Shapers.Use;
                }
                return Shapers.Default;
        }
    }

    private static readonly HashSet<uint> UseScripts = BuildUseScripts();

    private static HashSet<uint> BuildUseScripts()
    {
        string[] tags =
        [
            "Tibt", "Mong", "Sinh", "Buhd", "Hano", "Tglg", "Tagb", "Limb", "Tale", "Bugi", "Khar", "Sylo", "Tfng",
            "Bali", "Nkoo", "Phag", "Cham", "Kali", "Lepc", "Rjng", "Saur", "Sund", "Egyp", "Java", "Kthi", "Mtei",
            "Lana", "Tavt", "Batk", "Brah", "Mand", "Cakm", "Plrd", "Shrd", "Takr", "Dupl", "Gran", "Khoj", "Sind",
            "Mahj", "Mani", "Modi", "Hmng", "Phlp", "Sidd", "Tirh", "Ahom", "Mult", "Adlm", "Bhks", "Marc", "Newa",
            "Gonm", "Soyo", "Zanb", "Dogr", "Gong", "Rohg", "Maka", "Medf", "Sogo", "Sogd", "Elym", "Nand", "Hmnp",
            "Wcho", "Chrs", "Diak", "Kits", "Yezi", "Cpmn", "Ougr", "Tnsa", "Toto", "Vith", "Kawi", "Nagm", "Gara",
            "Gukh", "Krai", "Onao", "Sunu", "Todr", "Tutg", "Berf", "Sidt", "Tayo", "Tols", "Jurc", "Pcun", "Seal",
        ];
        var set = new HashSet<uint>(tags.Length);
        foreach (string t in tags)
        {
            set.Add(OtTags.T(t));
        }
        return set;
    }
}

internal static class ScriptTag
{
    public static string ToString(uint tag) => string.Create(4, tag, static (span, t) =>
    {
        span[0] = (char)(byte)(t >> 24);
        span[1] = (char)(byte)(t >> 16);
        span[2] = (char)(byte)(t >> 8);
        span[3] = (char)(byte)t;
    });
}

internal sealed class DefaultShaper : OtShaper
{
}

/// <summary>Same as default but no mark advance zeroing / fallback positioning (used with morx).</summary>
internal sealed class DumberShaper : OtShaper
{
    public override ZeroWidthMarks ZeroWidthMarks => ZeroWidthMarks.None;

    public override bool FallbackPosition => false;
}

/// <summary>The shaper singletons; complex shapers not yet ported fall back to the default shaper.</summary>
internal static class Shapers
{
    public static readonly OtShaper Default = new DefaultShaper();
    public static readonly OtShaper Dumber = new DumberShaper();
    public static readonly OtShaper Arabic = new ArabicShaper();
    public static readonly OtShaper Thai = new ThaiShaper();
    public static readonly OtShaper Hangul = new HangulShaper();
    public static readonly OtShaper Hebrew = new HebrewShaper();
    public static readonly OtShaper Indic = new IndicShaper();
    public static readonly OtShaper Khmer = new KhmerShaper();
    public static readonly OtShaper Myanmar = new MyanmarShaper();
    public static readonly OtShaper MyanmarZawgyi = new MyanmarZawgyiShaper();
    public static readonly OtShaper Use = new UseShaper();
}
