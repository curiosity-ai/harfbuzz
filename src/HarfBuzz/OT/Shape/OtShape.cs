// Port of hb-ot-shape.cc: the OpenType shaping pipeline (hb_ot_shape_internal and helpers).
using HarfBuzz.OT.Layout;
using HarfBuzz.Unicode;

namespace HarfBuzz.OT.Shape;

internal static class OtShape
{
    private readonly ref struct Context(ShapePlan plan, Font font, Buffer buffer, ReadOnlySpan<Feature> userFeatures)
    {
        public readonly ShapePlan Plan = plan;
        public readonly Font Font = font;
        public readonly Buffer Buffer = buffer;
        public readonly ReadOnlySpan<Feature> UserFeatures = userFeatures;
        public readonly Direction TargetDirection = buffer.Direction;
    }

    private static bool IsRegionalIndicator(uint u) => u is >= 0x1F1E6u and <= 0x1F1FFu;

    private static void SetUnicodeProps(Buffer buffer, uint globalMask)
    {
        int count = buffer.Len;
        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < count; i++)
        {
            info[i].Mask = globalMask;
            GlyphInfoProps.SetUnicodeProps(ref info[i], buffer);
            if (info[i].Codepoint < 0x80)
            {
                continue;
            }
            GeneralCategory genCat = GlyphInfoProps.GeneralCategory(info[i]);
            if (genCat is GeneralCategory.LowercaseLetter or GeneralCategory.UppercaseLetter or GeneralCategory.TitlecaseLetter
                or GeneralCategory.OtherLetter or GeneralCategory.SpaceSeparator)
            {
                continue;
            }
            if (genCat == GeneralCategory.ModifierSymbol && info[i].Codepoint is >= 0x1F3FBu and <= 0x1F3FFu)
            {
                GlyphInfoProps.SetContinuation(ref info[i], buffer);
            }
            else if (i != 0 && IsRegionalIndicator(info[i].Codepoint))
            {
                if (IsRegionalIndicator(info[i - 1].Codepoint) && !GlyphInfoProps.IsContinuation(info[i - 1]))
                {
                    GlyphInfoProps.SetContinuation(ref info[i], buffer);
                }
            }
            else if (GlyphInfoProps.IsZwj(info[i]))
            {
                GlyphInfoProps.SetContinuation(ref info[i], buffer);
                if (i + 1 < count && UnicodeFuncs.IsEmojiExtendedPictographic(info[i + 1].Codepoint))
                {
                    i++;
                    info[i].Mask = globalMask;
                    GlyphInfoProps.SetUnicodeProps(ref info[i], buffer);
                    GlyphInfoProps.SetContinuation(ref info[i], buffer);
                }
            }
            else if (info[i].Codepoint is (>= 0xFF9Eu and <= 0xFF9Fu) or (>= 0xE0020u and <= 0xE007Fu))
            {
                GlyphInfoProps.SetContinuation(ref info[i], buffer);
            }
            else if (info[i].Codepoint == 0x2044u)
            {
                buffer.ScratchFlags |= ScratchFlags.HasFractionSlash;
            }
        }
    }

    private static void InsertDottedCircle(Buffer buffer, Font font)
    {
        if ((buffer.Flags & BufferFlags.DoNotInsertDottedCircle) != 0)
        {
            return;
        }
        if ((buffer.Flags & BufferFlags.BeginningOfText) == 0 || buffer.ContextLen[0] != 0 || !GlyphInfoProps.IsUnicodeMark(buffer.Info[0]))
        {
            return;
        }
        if (!font.HasGlyph(0x25CCu))
        {
            return;
        }
        var dottedCircle = new GlyphInfo { Codepoint = 0x25CCu };
        GlyphInfoProps.SetUnicodeProps(ref dottedCircle, buffer);
        buffer.ClearOutput();
        buffer.Idx = 0;
        GlyphInfo info = dottedCircle;
        info.Cluster = buffer.Cur().Cluster;
        info.Mask = buffer.Cur().Mask;
        buffer.OutputInfo(info);
        buffer.Sync();
    }

    private static bool GraphemeGroup(in GlyphInfo a, in GlyphInfo b) => GlyphInfoProps.IsContinuation(b);

    private static void FormClusters(Buffer buffer)
    {
        if ((buffer.ScratchFlags & ScratchFlags.HasContinuations) == 0)
        {
            return;
        }
        int count = buffer.Len;
        for (int start = 0, end = buffer.GroupEnd(0, GraphemeGroup); start < count; start = end, end = buffer.GroupEnd(start, GraphemeGroup))
        {
            buffer.MergeGraphemeClusters(start, end);
        }
    }

    private static void EnsureNativeDirection(Buffer buffer)
    {
        Direction direction = buffer.Direction;
        Direction horizDir = buffer.Script.HorizontalDirection;
        if (horizDir == Direction.RightToLeft && direction == Direction.LeftToRight)
        {
            bool foundNumber = false, foundLetter = false, foundRi = false;
            for (int i = 0; i < buffer.Len; i++)
            {
                GeneralCategory gc = GlyphInfoProps.GeneralCategory(buffer.Info[i]);
                if (GlyphInfoProps.IsLetterCategory(gc))
                {
                    foundLetter = true;
                    break;
                }
                if (gc == GeneralCategory.DecimalNumber)
                {
                    foundNumber = true;
                }
                else if (IsRegionalIndicator(buffer.Info[i].Codepoint))
                {
                    foundRi = true;
                }
            }
            if ((foundNumber || foundRi) && !foundLetter)
            {
                horizDir = Direction.LeftToRight;
            }
        }
        if ((direction.IsHorizontal() && direction != horizDir && horizDir.IsValid()) ||
            (direction.IsVertical() && direction != Direction.TopToBottom))
        {
            buffer.ReverseGroups(GraphemeGroup, buffer.ClusterLevel == ClusterLevel.MonotoneCharacters);
            buffer.Direction = direction.Reverse();
        }
    }

    private static void RotateChars(Context c)
    {
        Buffer buffer = c.Buffer;
        GlyphInfo[] info = buffer.Info;
        if (c.TargetDirection.IsBackward())
        {
            uint rtlmMask = c.Plan.RtlmMask;
            for (int i = 0; i < buffer.Len; i++)
            {
                uint codepoint = UnicodeFuncs.Mirroring(info[i].Codepoint);
                if (codepoint != info[i].Codepoint && c.Font.HasGlyph(codepoint))
                {
                    info[i].Codepoint = codepoint;
                }
                else
                {
                    info[i].Mask |= rtlmMask;
                }
            }
        }
        if (c.TargetDirection.IsVertical() && !c.Plan.HasVert)
        {
            for (int i = 0; i < buffer.Len; i++)
            {
                uint codepoint = UnicodeFuncs.VerticalCharFor(info[i].Codepoint);
                if (codepoint != info[i].Codepoint && c.Font.HasGlyph(codepoint))
                {
                    info[i].Codepoint = codepoint;
                }
            }
        }
    }

    private static void SetupMasksFraction(Context c)
    {
        Buffer buffer = c.Buffer;
        if ((buffer.ScratchFlags & ScratchFlags.HasFractionSlash) == 0 || !c.Plan.HasFrac)
        {
            return;
        }
        uint preMask, postMask;
        if (buffer.Direction.IsForward())
        {
            preMask = c.Plan.NumrMask | c.Plan.FracMask;
            postMask = c.Plan.FracMask | c.Plan.DnomMask;
        }
        else
        {
            preMask = c.Plan.FracMask | c.Plan.DnomMask;
            postMask = c.Plan.NumrMask | c.Plan.FracMask;
        }
        const int maxFractionDigits = 126;
        int count = buffer.Len;
        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < count; i++)
        {
            if (info[i].Codepoint != 0x2044u)
            {
                continue;
            }
            int start = i, end = i + 1;
            while (start != 0 && i - start < maxFractionDigits && GlyphInfoProps.GeneralCategory(info[start - 1]) == GeneralCategory.DecimalNumber)
            {
                start--;
            }
            while (end < count && end - (i + 1) < maxFractionDigits && GlyphInfoProps.GeneralCategory(info[end]) == GeneralCategory.DecimalNumber)
            {
                end++;
            }
            if (buffer.Direction == c.TargetDirection)
            {
                buffer.UnsafeToConcat(start, end < count ? end + 1 : end);
            }
            else
            {
                buffer.UnsafeToConcat(start != 0 ? start - 1 : 0, end);
            }
            if (start == i || end == i + 1)
            {
                continue;
            }
            buffer.UnsafeToBreak(start, end);
            for (int j = start; j < i; j++)
            {
                info[j].Mask |= preMask;
            }
            info[i].Mask |= c.Plan.FracMask;
            for (int j = i + 1; j < end; j++)
            {
                info[j].Mask |= postMask;
            }
            i = end - 1;
        }
    }

    private static bool IsGlobalRequest(in Feature f) => f.Start == Feature.GlobalStart && f.End == Feature.GlobalEnd;

    private static void SetupMasks(Context c)
    {
        Map map = c.Plan.Map;
        Buffer buffer = c.Buffer;
        SetupMasksFraction(c);
        c.Plan.Shaper.SetupMasks(c.Plan, buffer, c.Font);

        ReadOnlySpan<Feature> features = c.UserFeatures;
        while (features.Length > 0 && IsGlobalRequest(features[0]))
        {
            features = features[1..];
        }
        if (features.Length == 0)
        {
            return;
        }
        Span<int> lastGlobal = stackalloc int[32];
        lastGlobal.Clear();
        for (int i = 1; i < features.Length; i++)
        {
            if (IsGlobalRequest(features[i]) && map.GetMask(features[i].Tag.Value, out int shift, out _) != 0)
            {
                lastGlobal[shift] = i;
            }
        }
        bool checkOrder = c.UserFeatures.Length >= 4 && buffer.Len >= 64;
        Buffer.ClusterOrder order = Buffer.ClusterOrder.Unsorted;
        for (int i = 0; i < features.Length; i++)
        {
            Feature feature = features[i];
            if (IsGlobalRequest(feature))
            {
                continue;
            }
            uint mask = map.GetMask(feature.Tag.Value, out int shift, out bool isGlobal);
            if (!isGlobal && mask != 0 && i >= lastGlobal[shift])
            {
                if (checkOrder)
                {
                    order = buffer.GetClusterOrder();
                    checkOrder = false;
                }
                uint value = feature.Value <= Map.MaxValue ? feature.Value : 0;
                buffer.SetMasks(value << shift, mask, feature.Start, feature.End, order);
            }
        }
    }

    private static void ZeroWidthDefaultIgnorables(Buffer buffer)
    {
        if ((buffer.ScratchFlags & ScratchFlags.HasDefaultIgnorables) == 0 ||
            (buffer.Flags & BufferFlags.PreserveDefaultIgnorables) != 0 ||
            (buffer.Flags & BufferFlags.RemoveDefaultIgnorables) != 0)
        {
            return;
        }
        GlyphInfo[] info = buffer.Info;
        GlyphPosition[] pos = buffer.Pos;
        for (int i = 0; i < buffer.Len; i++)
        {
            if (GlyphInfoProps.IsDefaultIgnorable(info[i]))
            {
                pos[i].XAdvance = pos[i].YAdvance = 0;
                if (buffer.Direction.IsHorizontal())
                {
                    pos[i].XOffset = 0;
                }
                else
                {
                    pos[i].YOffset = 0;
                }
            }
        }
    }

    private static void DealWithVariationSelectors(Buffer buffer)
    {
        if ((buffer.ScratchFlags & ScratchFlags.HasVariationSelectorFallback) == 0 || buffer.NotFoundVariationSelectorGlyph == uint.MaxValue)
        {
            return;
        }
        GlyphInfo[] info = buffer.Info;
        GlyphPosition[] pos = buffer.Pos;
        for (int i = 0; i < buffer.Len; i++)
        {
            if (GlyphInfoProps.IsVariationSelector(info[i]))
            {
                info[i].Codepoint = buffer.NotFoundVariationSelectorGlyph;
                pos[i].XAdvance = pos[i].YAdvance = pos[i].XOffset = pos[i].YOffset = 0;
                GlyphInfoProps.SetVariationSelector(ref info[i], false);
            }
        }
    }

    private static bool IsDefaultIgnorableFilter(in GlyphInfo info) => GlyphInfoProps.IsDefaultIgnorable(info);

    private static void HideDefaultIgnorables(Buffer buffer, Font font)
    {
        if ((buffer.ScratchFlags & ScratchFlags.HasDefaultIgnorables) == 0 || (buffer.Flags & BufferFlags.PreserveDefaultIgnorables) != 0)
        {
            return;
        }
        GlyphInfo[] info = buffer.Info;
        uint invisible = buffer.InvisibleGlyph;
        if ((buffer.Flags & BufferFlags.RemoveDefaultIgnorables) == 0 && (invisible != 0 || font.TryGetNominalGlyph(' ', out invisible)))
        {
            for (int i = 0; i < buffer.Len; i++)
            {
                if (GlyphInfoProps.IsDefaultIgnorable(info[i]))
                {
                    info[i].Codepoint = invisible;
                }
            }
        }
        else
        {
            buffer.DeleteGlyphsInplace(IsDefaultIgnorableFilter);
        }
    }

    private static void MapGlyphsFast(Buffer buffer)
    {
        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < buffer.Len; i++)
        {
            info[i].Codepoint = info[i].NormalizerGlyphIndex;
        }
        buffer.ContentType = ContentType.Glyphs;
    }

    private static void SynthesizeGlyphClasses(Buffer buffer)
    {
        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < buffer.Len; i++)
        {
            ushort klass = GlyphInfoProps.GeneralCategory(info[i]) != GeneralCategory.NonSpacingMark || GlyphInfoProps.IsDefaultIgnorable(info[i])
                ? GlyphPropsFlags.BaseGlyph
                : GlyphPropsFlags.Mark;
            info[i].GlyphProps = klass;
        }
    }

    private static void SubstituteDefault(Context c)
    {
        Buffer buffer = c.Buffer;
        RotateChars(c);
        Normalizer.Normalize(c.Plan, buffer, c.Font);
        SetupMasks(c);
        if (c.Plan.FallbackMarkPositioning)
        {
            Fallback.RecategorizeMarks(buffer);
        }
        MapGlyphsFast(buffer);
    }

    private static void SubstitutePlan(Context c)
    {
        Buffer buffer = c.Buffer;
        if (c.Plan.ApplyMorx)
        {
            OtLayout.SubstituteStart(c.Font, buffer);
            if (c.Plan.FallbackGlyphClasses)
            {
                SynthesizeGlyphClasses(buffer);
            }
            Aat.AatLayout.Substitute(c.Plan, c.Font, buffer, c.UserFeatures);
            // The buffer digest is only used by the OT lookup-apply loop; without GPOS ahead, nothing consumes it.
            if (c.Plan.ApplyGpos)
            {
                buffer.UpdateDigest();
            }
            return;
        }
        buffer.Digest = default;
        OtLayout.SubstituteStart(c.Font, buffer);
        buffer.UpdateDigest();
        if (c.Plan.FallbackGlyphClasses)
        {
            SynthesizeGlyphClasses(buffer);
        }
        c.Plan.Substitute(c.Font, buffer);
    }

    private static void SubstitutePre(Context c)
    {
        SubstituteDefault(c);
        SubstitutePlan(c);
        if (c.Plan.ApplyMorx && c.Plan.ApplyGpos)
        {
            Aat.AatLayout.RemoveDeletedGlyphs(c.Buffer);
        }
    }

    private static void SubstitutePost(Context c)
    {
        if (c.Plan.ApplyMorx && !c.Plan.ApplyGpos)
        {
            Aat.AatLayout.RemoveDeletedGlyphs(c.Buffer);
        }
        DealWithVariationSelectors(c.Buffer);
        HideDefaultIgnorables(c.Buffer, c.Font);
        if (c.Plan.Shaper.HasPostprocessGlyphs)
        {
            c.Plan.Shaper.PostprocessGlyphs(c.Plan, c.Buffer, c.Font);
        }
    }

    private static void ZeroMarkWidthsByGdef(Buffer buffer, bool adjustOffsets)
    {
        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < buffer.Len; i++)
        {
            if (GlyphInfoProps.IsMark(info[i]))
            {
                ref GlyphPosition pos = ref buffer.Pos[i];
                if (adjustOffsets)
                {
                    pos.XOffset = Buffer.SaturateSub(pos.XOffset, pos.XAdvance);
                    pos.YOffset = Buffer.SaturateSub(pos.YOffset, pos.YAdvance);
                }
                pos.XAdvance = 0;
                pos.YAdvance = 0;
            }
        }
    }

    private static void PositionDefault(Context c)
    {
        Buffer buffer = c.Buffer;
        Direction direction = buffer.Direction;
        int count = buffer.Len;
        GlyphInfo[] info = buffer.Info;
        GlyphPosition[] pos = buffer.Pos;
        if (direction.IsHorizontal())
        {
            for (int i = 0; i < count; i++)
            {
                pos[i].XAdvance = c.Font.GetGlyphHAdvance(info[i].Codepoint);
            }
        }
        else
        {
            for (int i = 0; i < count; i++)
            {
                pos[i].YAdvance = c.Font.GetGlyphVAdvance(info[i].Codepoint);
            }
            c.Font.ApplyGlyphOrigins(buffer, vertical: true, mult: -1);
        }
        if ((buffer.ScratchFlags & ScratchFlags.HasSpaceFallback) != 0)
        {
            Fallback.Spaces(c.Font, buffer);
        }
    }

    private static void PositionPlan(Context c)
    {
        Buffer buffer = c.Buffer;
        bool adjustOffsetsWhenZeroing = c.Plan.AdjustMarkPositioningWhenZeroing && buffer.Direction.IsForward();
        OtLayout.PositionStart(buffer);
        if (c.Plan.ZeroMarks && c.Plan.Shaper.ZeroWidthMarks == ZeroWidthMarks.ByGdefEarly)
        {
            ZeroMarkWidthsByGdef(buffer, adjustOffsetsWhenZeroing);
        }
        c.Plan.Position(c.Font, buffer);
        if (c.Plan.ZeroMarks && c.Plan.Shaper.ZeroWidthMarks == ZeroWidthMarks.ByGdefLate)
        {
            ZeroMarkWidthsByGdef(buffer, adjustOffsetsWhenZeroing);
        }
        ZeroWidthDefaultIgnorables(buffer);
        OtLayout.PositionFinishOffsets(c.Font, buffer);
        if (c.Plan.FallbackMarkPositioning)
        {
            Fallback.MarkPosition(c.Plan, c.Font, buffer, adjustOffsetsWhenZeroing);
        }
    }

    private static void Position(Context c)
    {
        c.Buffer.ClearPositions();
        PositionDefault(c);
        PositionPlan(c);
        if (c.Buffer.Direction.IsBackward())
        {
            c.Buffer.Reverse();
        }
    }

    private static void PropagateFlags(Buffer buffer)
    {
        uint andMask = (uint)GlyphFlags.Defined;
        if ((buffer.Flags & BufferFlags.ProduceUnsafeToConcat) == 0)
        {
            andMask &= ~(uint)GlyphFlags.UnsafeToConcat;
        }
        GlyphInfo[] info = buffer.Info;
        int count = buffer.Len;
        bool tatweel = (buffer.Flags & BufferFlags.ProduceSafeToInsertTatweel) != 0;
        for (int start = 0, end = buffer.ClusterEnd(0); start < count; start = end, end = buffer.ClusterEnd(start))
        {
            if (!tatweel && end - start == 1)
            {
                info[start].Mask &= andMask;
                continue;
            }
            uint mask = 0;
            for (int i = start; i < end; i++)
            {
                mask |= info[i].Mask;
            }
            if (tatweel)
            {
                if ((mask & (uint)GlyphFlags.UnsafeToBreak) != 0)
                {
                    mask &= ~(uint)GlyphFlags.SafeToInsertTatweel;
                }
                if ((mask & (uint)GlyphFlags.SafeToInsertTatweel) != 0)
                {
                    mask |= (uint)(GlyphFlags.UnsafeToBreak | GlyphFlags.UnsafeToConcat);
                }
            }
            mask &= andMask;
            for (int i = start; i < end; i++)
            {
                info[i].Mask = mask;
            }
        }
    }

    /// <summary><c>_hb_ot_shape</c>.</summary>
    public static void Shape(ShapePlan plan, Font font, Buffer buffer, ReadOnlySpan<Feature> features)
    {
        var c = new Context(plan, font, buffer, features);
        SetUnicodeProps(buffer, plan.Map.GlobalMask);
        InsertDottedCircle(buffer, font);
        FormClusters(buffer);
        EnsureNativeDirection(buffer);
        if (plan.Shaper.HasPreprocessText)
        {
            plan.Shaper.PreprocessText(plan, buffer, font);
        }
        SubstitutePre(c);
        Position(c);
        SubstitutePost(c);
        PropagateFlags(buffer);
        buffer.Direction = c.TargetDirection;
    }
}
