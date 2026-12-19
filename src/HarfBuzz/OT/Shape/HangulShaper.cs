// Port of hb-ot-shaper-hangul.cc.
using HarfBuzz.OT.Layout;

namespace HarfBuzz.OT.Shape;

internal sealed class HangulShaper : OtShaper
{
    private const byte Ljmo = 1, Vjmo = 2, Tjmo = 3;
    private static readonly uint[] Features = [0, OtTags.T("ljmo"), OtTags.T("vjmo"), OtTags.T("tjmo")];

    private const uint LBase = 0x1100u, VBase = 0x1161u, TBase = 0x11A7u, LCount = 19u, VCount = 21u, TCount = 28u, SBase = 0xAC00u;
    private const uint NCount = VCount * TCount, SCount = LCount * NCount;

    private static bool IsCombiningL(uint u) => u >= LBase && u <= LBase + LCount - 1;

    private static bool IsCombiningV(uint u) => u >= VBase && u <= VBase + VCount - 1;

    private static bool IsCombiningT(uint u) => u >= TBase + 1 && u <= TBase + TCount - 1;

    private static bool IsCombinedS(uint u) => u >= SBase && u <= SBase + SCount - 1;

    private static bool IsL(uint u) => u is (>= 0x1100u and <= 0x115Fu) or (>= 0xA960u and <= 0xA97Cu);

    private static bool IsV(uint u) => u is (>= 0x1160u and <= 0x11A7u) or (>= 0xD7B0u and <= 0xD7C6u);

    private static bool IsT(uint u) => u is (>= 0x11A8u and <= 0x11FFu) or (>= 0xD7CBu and <= 0xD7FBu);

    private static bool IsHangulTone(uint u) => u is >= 0x302Eu and <= 0x302Fu;

    private sealed class HangulPlan
    {
        public readonly uint[] MaskArray = new uint[4];
        public uint CaltMask;
    }

    public override bool HasCollectFeatures => true;

    public override void CollectFeatures(ShapePlanner planner)
    {
        for (int i = 1; i < 4; i++)
        {
            planner.Map.AddFeature(Features[i]);
        }
    }

    public override void OverrideFeatures(ShapePlanner planner) => planner.Map.AddFeature("calt");

    public override object? DataCreate(ShapePlan plan)
    {
        var p = new HangulPlan();
        for (int i = 0; i < 4; i++)
        {
            p.MaskArray[i] = plan.Map.Get1Mask(Features[i]);
        }
        p.CaltMask = plan.Map.Get1Mask(OtTags.T("calt"));
        return p;
    }

    private static bool IsZeroWidthChar(Font font, uint unicode) =>
        font.TryGetNominalGlyph(unicode, out uint glyph) && font.GetGlyphHAdvance(glyph) == 0;

    public override bool HasPreprocessText => true;

    public override void PreprocessText(ShapePlan plan, Buffer buffer, Font font)
    {
        buffer.ClearOutput();
        int start = 0, end = 0;
        int count = buffer.Len;
        Span<uint> chars = stackalloc uint[3];
        for (buffer.Idx = 0; buffer.Idx < count && buffer.Successful;)
        {
            uint u = buffer.Cur().Codepoint;
            if (IsHangulTone(u))
            {
                if (start < end && end == buffer.OutLen)
                {
                    buffer.UnsafeToBreakFromOutBuffer(start, buffer.Idx);
                    if (!buffer.NextGlyph())
                    {
                        break;
                    }
                    if (!IsZeroWidthChar(font, u))
                    {
                        buffer.MergeOutClusters(start, end + 1);
                        GlyphInfo[] info = buffer.OutInfo;
                        GlyphInfo tone = info[end];
                        Array.Copy(info, start, info, start + 1, end - start);
                        info[start] = tone;
                    }
                }
                else
                {
                    if ((buffer.Flags & BufferFlags.DoNotInsertDottedCircle) == 0 && font.HasGlyph(0x25CCu))
                    {
                        if (!IsZeroWidthChar(font, u))
                        {
                            chars[0] = u;
                            chars[1] = 0x25CCu;
                        }
                        else
                        {
                            chars[0] = 0x25CCu;
                            chars[1] = u;
                        }
                        if (!buffer.ReplaceGlyphs(1, 2, chars[..2]))
                        {
                            break;
                        }
                        int dottedCircle = buffer.OutLen - (chars[0] == 0x25CCu ? 2 : 1);
                        GlyphInfoProps.SetUnicodeProps(ref buffer.OutInfo[dottedCircle], buffer);
                    }
                    else
                    {
                        buffer.NextGlyph();
                    }
                }
                start = end = buffer.OutLen;
                continue;
            }

            start = buffer.OutLen;
            if (IsL(u) && buffer.Idx + 1 < count)
            {
                uint l = u;
                uint v = buffer.Cur(1).Codepoint;
                if (IsV(v))
                {
                    uint t = 0;
                    uint tindex = 0;
                    if (buffer.Idx + 2 < count)
                    {
                        t = buffer.Cur(2).Codepoint;
                        if (IsT(t))
                        {
                            tindex = t - TBase;
                        }
                        else
                        {
                            t = 0;
                        }
                    }
                    buffer.UnsafeToBreak(buffer.Idx, buffer.Idx + (t != 0 ? 3 : 2));
                    if (IsCombiningL(l) && IsCombiningV(v) && (t == 0 || IsCombiningT(t)))
                    {
                        uint s = SBase + ((l - LBase) * NCount) + ((v - VBase) * TCount) + tindex;
                        if (font.HasGlyph(s))
                        {
                            chars[0] = s;
                            buffer.ReplaceGlyphs(t != 0 ? 3 : 2, 1, chars[..1]);
                            end = start + 1;
                            continue;
                        }
                    }
                    buffer.Cur().ShaperAuxiliary = Ljmo;
                    buffer.NextGlyph();
                    buffer.Cur().ShaperAuxiliary = Vjmo;
                    buffer.NextGlyph();
                    if (t != 0)
                    {
                        buffer.Cur().ShaperAuxiliary = Tjmo;
                        buffer.NextGlyph();
                        end = start + 3;
                    }
                    else
                    {
                        end = start + 2;
                    }
                    if (!buffer.Successful)
                    {
                        break;
                    }
                    buffer.MergeOutGraphemeClusters(start, end);
                    continue;
                }
            }
            else if (IsCombinedS(u))
            {
                uint s = u;
                bool hasGlyph = font.HasGlyph(s);
                uint lindex = (s - SBase) / NCount;
                uint nindex = (s - SBase) % NCount;
                uint vindex = nindex / TCount;
                uint tindex = nindex % TCount;
                if (tindex == 0 && buffer.Idx + 1 < count && IsCombiningT(buffer.Cur(1).Codepoint))
                {
                    uint newTindex = buffer.Cur(1).Codepoint - TBase;
                    uint newS = s + newTindex;
                    if (font.HasGlyph(newS))
                    {
                        chars[0] = newS;
                        buffer.ReplaceGlyphs(2, 1, chars[..1]);
                        end = start + 1;
                        continue;
                    }
                    buffer.UnsafeToBreak(buffer.Idx, buffer.Idx + 2);
                }
                if (!hasGlyph || (tindex == 0 && buffer.Idx + 1 < count && IsT(buffer.Cur(1).Codepoint)))
                {
                    chars[0] = LBase + lindex;
                    chars[1] = VBase + vindex;
                    chars[2] = TBase + tindex;
                    if (font.HasGlyph(chars[0]) && font.HasGlyph(chars[1]) && (tindex == 0 || font.HasGlyph(chars[2])))
                    {
                        int sLen = tindex != 0 ? 3 : 2;
                        buffer.ReplaceGlyphs(1, sLen, chars[..sLen]);
                        if (hasGlyph && tindex == 0)
                        {
                            buffer.NextGlyph();
                            sLen++;
                        }
                        if (!buffer.Successful)
                        {
                            break;
                        }
                        GlyphInfo[] info = buffer.OutInfo;
                        end = start + sLen;
                        int i = start;
                        info[i++].ShaperAuxiliary = Ljmo;
                        info[i++].ShaperAuxiliary = Vjmo;
                        if (i < end)
                        {
                            info[i++].ShaperAuxiliary = Tjmo;
                        }
                        buffer.MergeOutGraphemeClusters(start, end);
                        continue;
                    }
                    if (tindex == 0 && buffer.Idx + 1 < count && IsT(buffer.Cur(1).Codepoint))
                    {
                        buffer.UnsafeToBreak(buffer.Idx, buffer.Idx + 2);
                    }
                }
                if (hasGlyph)
                {
                    end = start + 1;
                }
            }
            else if (u == 0x25CCu)
            {
                end = start + 1;
            }
            buffer.NextGlyph();
        }
        buffer.Sync();
    }

    public override void SetupMasks(ShapePlan plan, Buffer buffer, Font font)
    {
        var p = (HangulPlan)plan.Data!;
        GlyphInfo[] info = buffer.Info;
        for (int i = 0; i < buffer.Len; i++)
        {
            info[i].Mask |= p.MaskArray[info[i].ShaperAuxiliary & 3];
            uint u = info[i].Codepoint;
            if (IsL(u) || IsV(u) || IsT(u))
            {
                info[i].Mask &= ~p.CaltMask;
            }
        }
    }

    public override NormalizationMode NormalizationPreference => NormalizationMode.None;

    public override ZeroWidthMarks ZeroWidthMarks => ZeroWidthMarks.None;
}
