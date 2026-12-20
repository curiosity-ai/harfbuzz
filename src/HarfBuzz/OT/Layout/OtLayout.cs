// Port of hb-ot-layout.cc: script/language selection, glyph props, the lookup application loops
// (apply_forward / apply_backward / apply_string / hb_ot_map_t::apply) and GPOS start/finish.
using HarfBuzz.OT.Shape;

namespace HarfBuzz.OT.Layout;

internal static class OtLayout
{
    public const int NoScriptIndex = 0xFFFF;
    public static readonly uint DefaultScriptTag = OtTags.T("DFLT");
    public static readonly uint DefaultLanguageTag = OtTags.T("dflt");
    public static readonly uint LatinScriptTag = OtTags.T("latn");

    /// <summary><c>hb_ot_layout_table_select_script</c>.</summary>
    public static bool TableSelectScript(GsubGpos g, ReadOnlySpan<uint> scriptTags, out int scriptIndex, out uint chosenScript)
    {
        foreach (uint tag in scriptTags)
        {
            int i = g.FindScriptIndex(tag);
            if (i >= 0)
            {
                scriptIndex = i;
                chosenScript = tag;
                return true;
            }
        }
        foreach (uint tag in (ReadOnlySpan<uint>)[DefaultScriptTag, DefaultLanguageTag, LatinScriptTag])
        {
            int i = g.FindScriptIndex(tag);
            if (i >= 0)
            {
                scriptIndex = i;
                chosenScript = tag;
                return false;
            }
        }
        scriptIndex = NoScriptIndex;
        chosenScript = 0;
        return false;
    }

    /// <summary><c>hb_ot_layout_script_select_language</c>.</summary>
    public static bool ScriptSelectLanguage(GsubGpos g, int scriptIndex, ReadOnlySpan<uint> languageTags, out int languageIndex)
    {
        int si = scriptIndex == NoScriptIndex ? -1 : scriptIndex;
        foreach (uint tag in languageTags)
        {
            int i = g.FindLanguageIndex(si, tag);
            if (i >= 0)
            {
                languageIndex = i;
                return true;
            }
        }
        int d = g.FindLanguageIndex(si, DefaultLanguageTag);
        if (d >= 0)
        {
            languageIndex = d;
            return false;
        }
        languageIndex = GsubGpos.DefaultLanguageIndex;
        return false;
    }

    /// <summary><c>hb_ot_layout_collect_features_map</c>: earlier entries win.</summary>
    public static Dictionary<uint, int> CollectFeaturesMap(GsubGpos g, int scriptIndex, int languageIndex)
    {
        var map = new Dictionary<uint, int>();
        int ls = g.LangSysOffset(scriptIndex == NoScriptIndex ? -1 : scriptIndex, languageIndex);
        if (ls == 0)
        {
            return map;
        }
        ReadOnlySpan<byte> t = g.Table;
        int count = R.U16(t, ls + 4);
        for (int i = count; i > 0; i--)
        {
            int featureIndex = R.U16(t, ls + 6 + ((i - 1) * 2));
            map[g.FeatureTag(featureIndex)] = featureIndex;
        }
        return map;
    }

    /// <summary><c>hb_ot_layout_substitute_start</c>: initializes glyph props from GDEF.</summary>
    public static void SubstituteStart(Font font, Buffer buffer)
    {
        Gdef gdef = font.Face.Ot.Gdef;
        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < buffer.Len; i++)
        {
            info[i].GlyphProps = gdef.GetGlyphProps(info[i].Codepoint);
            info[i].LigProps = 0;
        }
    }

    public static void PositionStart(Buffer buffer)
    {
        for (int i = 0; i < buffer.Len; i++)
        {
            buffer.Pos[i].AttachChain = 0;
            buffer.Pos[i].AttachType = 0;
        }
    }

    private static void PropagateAttachmentOffsets(Buffer buffer, GlyphPosition[] pos, int len, int i, Direction direction, int nestingLevel = ApplyContext.MaxNestingLevel)
    {
        int chain = pos[i].AttachChain;
        int type = pos[i].AttachType;
        pos[i].AttachChain = 0;
        int j = i + chain;
        if ((uint)j >= (uint)len)
        {
            return;
        }
        if (nestingLevel == 0)
        {
            return;
        }
        if (pos[j].AttachChain != 0)
        {
            PropagateAttachmentOffsets(buffer, pos, len, j, direction, nestingLevel - 1);
        }
        if ((type & AttachType.Cursive) != 0)
        {
            if (direction.IsHorizontal())
            {
                pos[i].YOffset = Buffer.SaturateAdd(pos[i].YOffset, pos[j].YOffset);
            }
            else
            {
                pos[i].XOffset = Buffer.SaturateAdd(pos[i].XOffset, pos[j].XOffset);
            }
            return;
        }
        if (direction.IsHorizontal())
        {
            pos[i].XOffset = Buffer.SaturateAdd(pos[i].XOffset, pos[j].XOffset);
        }
        else
        {
            pos[i].YOffset = Buffer.SaturateAdd(pos[i].YOffset, pos[j].YOffset);
        }
        buffer.MaxOps -= j < i ? i - j : j - i;
        if (buffer.MaxOps < 0)
        {
            buffer.Successful = false;
            return;
        }
        if (j < i)
        {
            if (direction.IsForward())
            {
                for (int k = j; k < i; k++)
                {
                    pos[i].XOffset = Buffer.SaturateSub(pos[i].XOffset, pos[k].XAdvance);
                    pos[i].YOffset = Buffer.SaturateSub(pos[i].YOffset, pos[k].YAdvance);
                }
            }
            else
            {
                for (int k = j + 1; k < i + 1; k++)
                {
                    pos[i].XOffset = Buffer.SaturateAdd(pos[i].XOffset, pos[k].XAdvance);
                    pos[i].YOffset = Buffer.SaturateAdd(pos[i].YOffset, pos[k].YAdvance);
                }
            }
        }
        else
        {
            if (direction.IsForward())
            {
                for (int k = i; k < j; k++)
                {
                    pos[i].XOffset = Buffer.SaturateAdd(pos[i].XOffset, pos[k].XAdvance);
                    pos[i].YOffset = Buffer.SaturateAdd(pos[i].YOffset, pos[k].YAdvance);
                }
            }
            else
            {
                for (int k = i + 1; k < j + 1; k++)
                {
                    pos[i].XOffset = Buffer.SaturateSub(pos[i].XOffset, pos[k].XAdvance);
                    pos[i].YOffset = Buffer.SaturateSub(pos[i].YOffset, pos[k].YAdvance);
                }
            }
        }
    }

    public static void PositionFinishOffsets(Font font, Buffer buffer)
    {
        int len = buffer.Len;
        GlyphPosition[] pos = buffer.Pos;
        Direction direction = buffer.Direction;
        if ((buffer.ScratchFlags & ScratchFlags.HasGposAttachment) != 0)
        {
            if (direction.IsForward())
            {
                for (int i = 0; i < len && buffer.Successful; i++)
                {
                    if (pos[i].AttachChain != 0)
                    {
                        PropagateAttachmentOffsets(buffer, pos, len, i, direction);
                    }
                }
            }
            else
            {
                for (int i = len; i-- > 0 && buffer.Successful;)
                {
                    if (pos[i].AttachChain != 0)
                    {
                        PropagateAttachmentOffsets(buffer, pos, len, i, direction);
                    }
                }
            }
        }
        if (font.SlantXY != 0 && direction.IsHorizontal())
        {
            for (int i = 0; i < len; i++)
            {
                if (pos[i].YOffset != 0)
                {
                    pos[i].XOffset = Font.ClampToInt(pos[i].XOffset + (double)HbMath.RoundF(font.SlantXY * pos[i].YOffset));
                }
            }
        }
    }

    // ---- Lookup application.

    private static bool ApplyForward(ApplyContext c, LookupInfo l)
    {
        bool useClassCache = l.HasCacheUser && c.EnterClassCache(l);
        bool ret = false;
        Buffer buffer = c.Buffer;
        while (buffer.Successful)
        {
            // The scan over every glyph for every lookup (the subtables do not change the mask or props).
            ReadOnlySpan<GlyphInfo> info = buffer.Info.AsSpan(0, buffer.Len);
            int j = buffer.Idx;
            while ((j = l.Digest.FindFirst(info, j, c.LookupMask)) < info.Length && !c.CheckGlyphProperty(info[j], c.LookupProps))
            {
                j++;
            }
            if (j > buffer.Idx && !buffer.NextGlyphs(j - buffer.Idx))
            {
                break;
            }
            if (buffer.Idx >= buffer.Len)
            {
                break;
            }
            if (c.ApplyLookupSubtables(l))
            {
                ret = true;
            }
            else
            {
                buffer.NextGlyph();
            }
        }
        if (useClassCache)
        {
            c.LeaveClassCache();
        }
        return ret;
    }

    private static bool ApplyBackward(ApplyContext c, LookupInfo l)
    {
        bool ret = false;
        Buffer buffer = c.Buffer;
        do
        {
            ref GlyphInfo cur = ref buffer.Cur();
            if (l.Digest.MayHave(cur.Codepoint) && (cur.Mask & c.LookupMask) != 0 && c.CheckGlyphProperty(cur, c.LookupProps))
            {
                ret |= c.ApplyLookupSubtables(l);
            }
            buffer.Idx--;
        }
        while (buffer.Idx >= 0 && buffer.Successful);
        return ret;
    }

    private static bool ApplyString(ApplyContext c, LookupInfo l, bool alwaysInplace)
    {
        Buffer buffer = c.Buffer;
        if (buffer.Len == 0 || c.LookupMask == 0)
        {
            return false;
        }
        buffer.MaxOps -= buffer.Len / 16;
        if (buffer.MaxOps < 0)
        {
            buffer.Successful = false;
            return false;
        }
        bool ret;
        c.SetLookupProps(l.Props);
        if (!c.IsReverse(l))
        {
            if (!alwaysInplace)
            {
                buffer.ClearOutput();
            }
            buffer.Idx = 0;
            ret = ApplyForward(c, l);
            if (!alwaysInplace)
            {
                buffer.Sync();
            }
        }
        else
        {
            buffer.Idx = buffer.Len - 1;
            ret = ApplyBackward(c, l);
        }
        return ret;
    }

    /// <summary><c>hb_ot_layout_substitute_lookup</c>.</summary>
    public static void SubstituteLookup(ApplyContext c, LookupInfo l) => ApplyString(c, l, alwaysInplace: false);

    /// <summary><c>hb_ot_map_t::apply</c> for GSUB (0) or GPOS (1).</summary>
    public static void Apply(Shape.Map map, int tableIndex, ShapePlan plan, Font font, Buffer buffer)
    {
        GsubGpos table = tableIndex == 0 ? font.Face.Ot.Gsub : font.Face.Ot.Gpos;
        if (tableIndex == 0)
        {
            buffer.SyllableAllocated = false;
        }
        ApplyContext c = ApplyContext.Rent(tableIndex, font, buffer, table);
        c.FeatureMaskStarts = map.FeatureMaskStarts;
        try
        {
            ApplyStages(map, tableIndex, plan, font, buffer, table, c);
        }
        finally
        {
            ApplyContext.Return(c);
        }
    }

    private static void ApplyStages(Shape.Map map, int tableIndex, ShapePlan plan, Font font, Buffer buffer, GsubGpos table, ApplyContext c)
    {
        int i = 0;
        List<Shape.Map.LookupMap> lookups = map.Lookups[tableIndex];
        foreach (Shape.Map.StageMap stage in map.Stages[tableIndex])
        {
            for (; i < stage.LastLookup && buffer.Successful; i++)
            {
                Shape.Map.LookupMap lookup = lookups[i];
                LookupInfo? l = table.GetLookup(lookup.Index);
                if (l is null)
                {
                    continue;
                }
                string? featureName = null;
                if (buffer.Messaging)
                {
                    featureName = new Tag(lookup.FeatureTag).ToString();
                    if (!buffer.Message(font, $"start lookup {lookup.Index} feature '{featureName}'"))
                    {
                        continue;
                    }
                }
                // Only try applying the lookup if some glyph may be covered and, unless unsafe-to-concat
                // flags are wanted, some glyph may be its second glyph (hb_ot_map_t::apply).
                if (!l.Digest.MayIntersect(buffer.Digest) ||
                    ((buffer.Flags & BufferFlags.ProduceUnsafeToConcat) == 0 && !l.DigestSecond.MayIntersect(buffer.Digest)))
                {
                    if (featureName is not null)
                    {
                        buffer.Message(font, $"skipped lookup {lookup.Index} feature '{featureName}' because no glyph matches");
                        buffer.Message(font, $"end lookup {lookup.Index} feature '{featureName}'");
                    }
                    continue;
                }
                c.LookupIndex = lookup.Index;
                c.SetLookupMask(lookup.Mask, init: false);
                c.AutoZwj = lookup.AutoZwj;
                c.AutoZwnj = lookup.AutoZwnj;
                c.RandomShift = lookup.RandomShift;
                c.PerSyllable = lookup.PerSyllable;
                ApplyString(c, l, alwaysInplace: tableIndex == 1);
                if (featureName is not null)
                {
                    buffer.Message(font, $"end lookup {lookup.Index} feature '{featureName}'");
                }
            }
            if (stage.PauseFunc is not null && stage.PauseFunc(plan, font, buffer))
            {
                buffer.UpdateDigest();
            }
        }
    }

    /// <summary>
    /// The GPOS <c>kern</c>-feature adjustment of <paramref name="left"/>'s advance when followed by
    /// <paramref name="right"/> in left-to-right Latin text, in font units; null when GPOS has no kern lookups.
    /// </summary>
    public static int? GetPairKerning(Font font, uint left, uint right)
    {
        Face face = font.Face;
        var props = new SegmentProperties(Direction.LeftToRight, Script.Latin, Language.Default);
        ShapePlan plan = face.ShapePlans.GetOrAdd(
            new ShapePlanKey(props.Direction, props.Script, props.Language, PlanFeatures.None, GsubGpos.NoVariationsIndex, GsubGpos.NoVariationsIndex),
            k => new ShapePlanEntry(k, ShapePlan.Create(face, props, default, [GsubGpos.NoVariationsIndex, GsubGpos.NoVariationsIndex]))).Plan;
        uint kernTag = OtTags.T("kern");
        GsubGpos gpos = face.Ot.Gpos;
        bool any = false;
        foreach (Shape.Map.LookupMap l in plan.Map.Lookups[1])
        {
            any |= l.FeatureTag == kernTag;
        }
        if (!any)
        {
            return null;
        }
        var buffer = new Buffer();
        buffer.Add(left, 0);
        buffer.Add(right, 1);
        buffer.ContentType = ContentType.Glyphs;
        buffer.SegmentProperties = props;
        buffer.Enter();
        for (int i = 0; i < 2; i++)
        {
            buffer.Info[i].Mask = plan.Map.GlobalMask;
        }
        SubstituteStart(font, buffer);
        buffer.ClearPositions();
        int advance = font.GetGlyphHAdvance(left);
        buffer.Pos[0].XAdvance = advance;
        buffer.Pos[1].XAdvance = font.GetGlyphHAdvance(right);
        PositionStart(buffer);
        var c = new ApplyContext(1, font, buffer, gpos) { FeatureMaskStarts = plan.Map.FeatureMaskStarts };
        foreach (Shape.Map.LookupMap lookup in plan.Map.Lookups[1])
        {
            if (lookup.FeatureTag != kernTag || gpos.GetLookup(lookup.Index) is not { } l)
            {
                continue;
            }
            c.LookupIndex = lookup.Index;
            c.SetLookupMask(lookup.Mask, init: false);
            ApplyString(c, l, alwaysInplace: true);
        }
        int kerning = buffer.Pos[0].XAdvance - advance;
        buffer.Leave();
        return kerning;
    }
}
