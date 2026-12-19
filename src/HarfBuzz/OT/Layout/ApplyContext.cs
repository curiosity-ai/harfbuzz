// Port of hb-ot-layout-gsubgpos.hh: hb_ot_apply_context_t, matcher_t, skipping_iterator_t,
// match_input/backtrack/lookahead, ligate_input, apply_lookup and the (chain) context lookups.
namespace HarfBuzz.OT.Layout;

internal enum MatchKind : byte
{
    None,
    Always,
    Glyph,
    Class,
    Coverage,
}

/// <summary><c>matcher_t</c> plus <c>skipping_iterator_t</c>.</summary>
internal sealed class SkippyIter
{
    public enum MatchResult : byte
    {
        Match,
        NotMatch,
        Skip,
    }

    public enum MaySkip : byte
    {
        No,
        Yes,
        Maybe,
    }

    private enum MayMatch : byte
    {
        No,
        Yes,
        Maybe,
    }

    public int Idx;
    private ApplyContext _c = null!;
    private int _end;
    private uint _lookupProps;
    private uint _mask = uint.MaxValue;
    private bool _ignoreZwnj, _ignoreZwj, _ignoreHidden, _perSyllable;
    private byte _syllable;
    public MatchKind Kind;
    public int MatchData;

    public void Init(ApplyContext c, bool contextMatch)
    {
        _c = c;
        _end = c.Buffer.Len;
        Kind = MatchKind.None;
        MatchData = 0;
        _lookupProps = c.LookupProps;
        _ignoreZwnj = c.TableIndex == 1 || (contextMatch && c.AutoZwnj);
        _ignoreZwj = contextMatch || c.AutoZwj;
        _ignoreHidden = c.TableIndex == 1;
        _mask = contextMatch ? uint.MaxValue : c.LookupMask;
        _perSyllable = c.TableIndex == 0 && c.PerSyllable;
        _syllable = 0;
    }

    public void SetLookupProps(uint props) => _lookupProps = props;

    public void SetMatchFunc(MatchKind kind, int data)
    {
        Kind = kind;
        MatchData = data;
    }

    public void Reset(int startIndex)
    {
        Idx = startIndex;
        _end = _c.Buffer.Len;
        _syllable = _c.Buffer.Cur().Syllable;
    }

    public void ResetBack(int startIndex)
    {
        Idx = startIndex;
        _syllable = _c.Buffer.Cur().Syllable;
    }

    public void ResetFast(int startIndex) => Idx = startIndex;

    private MayMatch DoMayMatch(in GlyphInfo info, uint glyphData)
    {
        if ((info.Mask & _mask) == 0)
        {
            return MayMatch.No;
        }
        if (Kind == MatchKind.None)
        {
            return MayMatch.Maybe;
        }
        return _c.Match(Kind, MatchData, info, glyphData) ? MayMatch.Yes : MayMatch.No;
    }

    public MaySkip DoMaySkip(in GlyphInfo info)
    {
        if (!_c.CheckGlyphProperty(info, _lookupProps))
        {
            return MaySkip.Yes;
        }
        if (GlyphInfoProps.IsDefaultIgnorable(info) &&
            (_ignoreZwnj || !GlyphInfoProps.IsZwnj(info)) &&
            (_ignoreZwj || !GlyphInfoProps.IsZwj(info)) &&
            (_ignoreHidden || !GlyphInfoProps.IsHidden(info)))
        {
            return MaySkip.Maybe;
        }
        return MaySkip.No;
    }

    public MatchResult Match(in GlyphInfo info, uint glyphData = 0)
    {
        if (_perSyllable && _syllable != 0 && _syllable != info.Syllable)
        {
            return MatchResult.NotMatch;
        }
        MaySkip skip = DoMaySkip(info);
        if (skip == MaySkip.Yes)
        {
            return MatchResult.Skip;
        }
        MayMatch match = DoMayMatch(info, glyphData);
        if (match == MayMatch.Yes || (match == MayMatch.Maybe && skip == MaySkip.No))
        {
            return MatchResult.Match;
        }
        if (skip == MaySkip.No)
        {
            return MatchResult.NotMatch;
        }
        return MatchResult.Skip;
    }

    public bool Next(out int unsafeTo, uint glyphData = 0)
    {
        Buffer b = _c.Buffer;
        int start = Idx;
        while (Idx < _end - 1)
        {
            Idx++;
            switch (Match(b.Info[Idx], glyphData))
            {
                case MatchResult.Match:
                    ChargeSkipped(Idx - start - 1);
                    unsafeTo = 0;
                    return true;
                case MatchResult.NotMatch:
                    ChargeSkipped(Idx - start - 1);
                    unsafeTo = Idx + 1;
                    return false;
                case MatchResult.Skip:
                    continue;
            }
        }
        ChargeSkipped(Idx - start);
        unsafeTo = _end;
        return false;
    }

    public bool Next() => Next(out _);

    public bool Prev(out int unsafeFrom, uint glyphData = 0)
    {
        Buffer b = _c.Buffer;
        int start = Idx;
        while (Idx > 0)
        {
            Idx--;
            switch (Match(b.OutInfo[Idx], glyphData))
            {
                case MatchResult.Match:
                    ChargeSkipped(start - Idx - 1);
                    unsafeFrom = 0;
                    return true;
                case MatchResult.NotMatch:
                    ChargeSkipped(start - Idx - 1);
                    unsafeFrom = Math.Max(1, Idx) - 1;
                    return false;
                case MatchResult.Skip:
                    continue;
            }
        }
        ChargeSkipped(start - Idx);
        unsafeFrom = 0;
        return false;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    private void ChargeSkipped(int count)
    {
        Buffer b = _c.Buffer;
        b.MaxOps -= count / 32;
        b.Successful &= b.MaxOps >= 0;
    }
}

/// <summary>Accessors for the glyph-info bit fields of hb-ot-layout.hh.</summary>
internal static class GlyphInfoProps
{
    public const ushort MaskGenCat = 0x001F;
    public const ushort MaskIgnorable = 0x0020;
    public const ushort MaskHidden = 0x0040;
    public const ushort MaskContinuation = 0x0080;
    public const ushort MaskCfZwj = 0x0100;
    public const ushort MaskCfZwnj = 0x0200;
    public const ushort MaskCfVs = 0x0400;
    public const ushort MaskCfAatDeleted = 0x0800;
    public const byte IsLigBase = 0x10;

    public static Unicode.GeneralCategory GeneralCategory(in GlyphInfo info) => (Unicode.GeneralCategory)(info.UnicodeProps & MaskGenCat);

    public static void SetGeneralCategory(ref GlyphInfo info, Unicode.GeneralCategory gc) =>
        info.UnicodeProps = (ushort)((uint)gc | (info.UnicodeProps & 0xE0u));

    public static bool IsMarkCategory(Unicode.GeneralCategory gc) =>
        gc is Unicode.GeneralCategory.SpacingMark or Unicode.GeneralCategory.EnclosingMark or Unicode.GeneralCategory.NonSpacingMark;

    public static bool IsLetterCategory(Unicode.GeneralCategory gc) =>
        gc is Unicode.GeneralCategory.LowercaseLetter or Unicode.GeneralCategory.ModifierLetter or Unicode.GeneralCategory.OtherLetter
            or Unicode.GeneralCategory.TitlecaseLetter or Unicode.GeneralCategory.UppercaseLetter;

    public static bool IsUnicodeMark(in GlyphInfo info) => IsMarkCategory(GeneralCategory(info));

    public static uint GetModifiedCombiningClass(in GlyphInfo info) => IsUnicodeMark(info) ? (uint)(info.UnicodeProps >> 8) : 0;

    public static void SetModifiedCombiningClass(ref GlyphInfo info, uint cc)
    {
        if (!IsUnicodeMark(info))
        {
            return;
        }
        info.UnicodeProps = (ushort)((cc << 8) | (info.UnicodeProps & 0xFFu));
    }

    public static bool IsUnicodeSpace(in GlyphInfo info) => GeneralCategory(info) == Unicode.GeneralCategory.SpaceSeparator;

    public static void SetUnicodeSpaceFallbackType(ref GlyphInfo info, UnicodeFuncs.Space s)
    {
        if (!IsUnicodeSpace(info))
        {
            return;
        }
        info.UnicodeProps = (ushort)(((uint)s << 8) | (info.UnicodeProps & 0xFFu));
    }

    public static UnicodeFuncs.Space GetUnicodeSpaceFallbackType(in GlyphInfo info) =>
        IsUnicodeSpace(info) ? (UnicodeFuncs.Space)(info.UnicodeProps >> 8) : UnicodeFuncs.Space.NotSpace;

    public static bool IsVariationSelector(in GlyphInfo info) =>
        GeneralCategory(info) == Unicode.GeneralCategory.Format && (info.UnicodeProps & MaskCfVs) != 0;

    public static void SetVariationSelector(ref GlyphInfo info, bool customize)
    {
        if (customize)
        {
            SetGeneralCategory(ref info, Unicode.GeneralCategory.Format);
            info.UnicodeProps |= MaskCfVs;
        }
        else
        {
            SetGeneralCategory(ref info, Unicode.GeneralCategory.NonSpacingMark);
        }
    }

    public static bool IsDefaultIgnorable(in GlyphInfo info) => (info.UnicodeProps & MaskIgnorable) != 0 && !Substituted(info);

    public static void SetDefaultIgnorable(ref GlyphInfo info) => info.UnicodeProps |= MaskIgnorable;

    public static void ClearDefaultIgnorable(ref GlyphInfo info) => info.UnicodeProps &= unchecked((ushort)~MaskIgnorable);

    public static bool IsHidden(in GlyphInfo info) => (info.UnicodeProps & MaskHidden) != 0;

    public static void Unhide(ref GlyphInfo info) => info.UnicodeProps &= unchecked((ushort)~MaskHidden);

    public static void SetContinuation(ref GlyphInfo info, Buffer buffer)
    {
        buffer.ScratchFlags |= ScratchFlags.HasContinuations;
        info.UnicodeProps |= MaskContinuation;
    }

    public static void ClearContinuation(ref GlyphInfo info) => info.UnicodeProps &= unchecked((ushort)~MaskContinuation);

    public static bool IsContinuation(in GlyphInfo info) => (info.UnicodeProps & MaskContinuation) != 0;

    public static bool IsUnicodeFormat(in GlyphInfo info) => GeneralCategory(info) == Unicode.GeneralCategory.Format;

    public static bool IsZwnj(in GlyphInfo info) => IsUnicodeFormat(info) && (info.UnicodeProps & MaskCfZwnj) != 0;

    public static bool IsZwj(in GlyphInfo info) => IsUnicodeFormat(info) && (info.UnicodeProps & MaskCfZwj) != 0;

    public static bool IsAatDeleted(in GlyphInfo info) => IsUnicodeFormat(info) && (info.UnicodeProps & MaskCfAatDeleted) != 0;

    public static void SetAatDeleted(ref GlyphInfo info)
    {
        SetGeneralCategory(ref info, Unicode.GeneralCategory.Format);
        info.UnicodeProps |= MaskCfAatDeleted;
        info.UnicodeProps |= MaskHidden;
    }

    // lig_props
    public static void ClearLigProps(ref GlyphInfo info) => info.LigProps = 0;

    public static void SetLigPropsForLigature(ref GlyphInfo info, uint ligId, uint numComps) =>
        info.LigProps = (byte)((ligId << 5) | IsLigBase | (numComps & 0x0F));

    public static void SetLigPropsForMark(ref GlyphInfo info, uint ligId, uint ligComp) =>
        info.LigProps = (byte)((ligId << 5) | (ligComp & 0x0F));

    public static void SetLigPropsForComponent(ref GlyphInfo info, uint comp) => SetLigPropsForMark(ref info, 0, comp);

    public static uint GetLigId(in GlyphInfo info) => (uint)info.LigProps >> 5;

    public static bool LigatedInternal(in GlyphInfo info) => (info.LigProps & IsLigBase) != 0;

    public static uint GetLigComp(in GlyphInfo info) => LigatedInternal(info) ? 0 : info.LigProps & 0x0Fu;

    public static uint GetLigNumComps(in GlyphInfo info) =>
        (info.GlyphProps & GlyphPropsFlags.Ligature) != 0 && LigatedInternal(info) ? info.LigProps & 0x0Fu : 1;

    public static uint GetLigNumCompsInLigation(in GlyphInfo info) =>
        Multiplied(info) && GetLigComp(info) != 0 ? 0 : GetLigNumComps(info);

    public static byte AllocateLigId(Buffer buffer)
    {
        byte ligId = (byte)(buffer.NextSerial() & 0x07);
        return ligId == 0 ? AllocateLigId(buffer) : ligId;
    }

    // glyph_props
    public static bool IsBaseGlyph(in GlyphInfo info) => (info.GlyphProps & GlyphPropsFlags.BaseGlyph) != 0;

    public static bool IsLigature(in GlyphInfo info) => (info.GlyphProps & GlyphPropsFlags.Ligature) != 0;

    public static bool IsMark(in GlyphInfo info) => (info.GlyphProps & GlyphPropsFlags.Mark) != 0;

    public static bool Substituted(in GlyphInfo info) => (info.GlyphProps & GlyphPropsFlags.Substituted) != 0;

    public static bool Ligated(in GlyphInfo info) => (info.GlyphProps & GlyphPropsFlags.Ligated) != 0;

    public static bool Multiplied(in GlyphInfo info) => (info.GlyphProps & GlyphPropsFlags.Multiplied) != 0;

    public static bool LigatedAndDidntMultiply(in GlyphInfo info) => Ligated(info) && !Multiplied(info);

    public static void ClearLigatedAndMultiplied(ref GlyphInfo info) =>
        info.GlyphProps &= unchecked((ushort)~(GlyphPropsFlags.Ligated | GlyphPropsFlags.Multiplied));

    public static void ClearSubstituted(ref GlyphInfo info) => info.GlyphProps &= unchecked((ushort)~GlyphPropsFlags.Substituted);

    /// <summary><c>_hb_glyph_info_set_unicode_props</c>.</summary>
    public static void SetUnicodeProps(ref GlyphInfo info, Buffer buffer)
    {
        uint u = info.Codepoint;
        Unicode.GeneralCategory genCat = Unicode.UnicodeProperties.GetGeneralCategory(u);
        uint props = (uint)genCat;
        if (u >= 0x80)
        {
            if (UnicodeFuncs.IsDefaultIgnorable(u))
            {
                buffer.ScratchFlags |= ScratchFlags.HasDefaultIgnorables;
                props |= MaskIgnorable;
                if (u == 0x200C)
                {
                    props |= MaskCfZwnj;
                }
                else if (u == 0x200D)
                {
                    props |= MaskCfZwj;
                }
                else if ((u >= 0x180B && u <= 0x180D) || u == 0x180F)
                {
                    props |= MaskHidden;
                }
                else if (u >= 0xE0020 && u <= 0xE007F)
                {
                    props |= MaskHidden;
                }
                else if (u == 0x034F)
                {
                    buffer.ScratchFlags |= ScratchFlags.HasCgj;
                    props |= MaskHidden;
                }
            }
            if (IsMarkCategory(genCat))
            {
                buffer.ScratchFlags |= ScratchFlags.HasContinuations;
                props |= MaskContinuation;
                props |= UnicodeFuncs.ModifiedCombiningClass(u) << 8;
            }
        }
        info.UnicodeProps = (ushort)props;
    }
}

/// <summary>Port of <c>hb_ot_apply_context_t</c>.</summary>
internal sealed partial class ApplyContext
{
    public const int MaxNestingLevel = 64;
    public const int MaxContextLength = 64;

    public readonly SkippyIter IterInput = new();
    public readonly SkippyIter IterContext = new();
    public int TableIndex { get; private set; }
    public Font Font { get; private set; } = null!;
    public Face Face { get; private set; } = null!;
    public Buffer Buffer { get; private set; } = null!;
    public GsubGpos Gsubgpos { get; private set; } = null!;
    public Gdef Gdef { get; private set; } = null!;
    public Direction Direction { get; private set; }
    public uint LookupMask = 1;
    public uint FeatureMaskStarts;
    public int LookupIndex = -1;
    public uint LookupProps;
    public int NestingLevelLeft = MaxNestingLevel;
    public bool HasGlyphClasses { get; private set; }
    public bool AutoZwnj = true;
    public bool AutoZwj = true;
    public bool PerSyllable;
    public byte RandomShift = 0xFF;
    public int NewSyllables = -1;
    public int LastBase = -1;
    public int LastBaseUntil;
    public int[] MatchPositions = new int[MaxContextLength + 8];
    private readonly int[]?[] _recursionPositions = new int[]?[MaxNestingLevel + 1];

    [ThreadStatic]
    private static ApplyContext? t_free0;
    [ThreadStatic]
    private static ApplyContext? t_free1;

    public ApplyContext(int tableIndex, Font font, Buffer buffer, GsubGpos table) => Reset(tableIndex, font, buffer, table);

    /// <summary>
    /// Takes this thread's cached context for <paramref name="tableIndex"/> (or a new one when it is
    /// in use by an outer shaping call) so steady-state shaping does not allocate. Pair with <see cref="Return"/>.
    /// </summary>
    public static ApplyContext Rent(int tableIndex, Font font, Buffer buffer, GsubGpos table)
    {
        ApplyContext? c;
        if (tableIndex == 0)
        {
            c = t_free0;
            t_free0 = null;
        }
        else
        {
            c = t_free1;
            t_free1 = null;
        }
        if (c is null)
        {
            return new ApplyContext(tableIndex, font, buffer, table);
        }
        c.Reset(tableIndex, font, buffer, table);
        return c;
    }

    /// <summary>Gives a context from <see cref="Rent"/> back to the thread cache, dropping its font and buffer references.</summary>
    public static void Return(ApplyContext c)
    {
        c.Font = null!;
        c.Face = null!;
        c.Buffer = null!;
        c.Gsubgpos = null!;
        c.Gdef = null!;
        if (c.TableIndex == 0)
        {
            t_free0 = c;
        }
        else
        {
            t_free1 = c;
        }
    }

    private void Reset(int tableIndex, Font font, Buffer buffer, GsubGpos table)
    {
        TableIndex = tableIndex;
        Font = font;
        Face = font.Face;
        Buffer = buffer;
        Gsubgpos = table;
        Gdef = font.Face.Ot.Gdef;
        Direction = buffer.Direction;
        HasGlyphClasses = Gdef.HasGlyphClasses;
        LookupMask = 1;
        FeatureMaskStarts = 0;
        LookupIndex = -1;
        LookupProps = 0;
        NestingLevelLeft = MaxNestingLevel;
        AutoZwnj = true;
        AutoZwj = true;
        PerSyllable = false;
        RandomShift = 0xFF;
        NewSyllables = -1;
        LastBase = -1;
        LastBaseUntil = 0;
        InitIters();
    }

    public ReadOnlySpan<byte> T
    {
        [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
        get => Gsubgpos.Table;
    }

    public void InitIters()
    {
        IterInput.Init(this, contextMatch: false);
        IterContext.Init(this, contextMatch: true);
    }

    public void SetLookupMask(uint mask, bool init = true)
    {
        LookupMask = mask;
        LastBase = -1;
        LastBaseUntil = 0;
        if (init)
        {
            InitIters();
        }
    }

    public void SetLookupProps(uint props)
    {
        LookupProps = Gdef.SanitizeLookupProps(props);
        InitIters();
    }

    public uint RandomNumber()
    {
        Buffer.RandomState = unchecked(Buffer.RandomState * 48271u) % 2147483647u;
        return Buffer.RandomState;
    }

    public bool Match(MatchKind kind, int data, in GlyphInfo info, uint value) => kind switch
    {
        MatchKind.None => true,
        MatchKind.Always => true,
        MatchKind.Glyph => info.Codepoint == value,
        MatchKind.Class => ClassDef.Get(T, data, info.Codepoint) == value,
        MatchKind.Coverage => Coverage.Get(T, value == 0 ? 0 : data + (int)value, info.Codepoint) != Coverage.NotCovered,
    };

    private bool MatchPropertiesMark(in GlyphInfo info, uint glyphProps, uint matchProps)
    {
        if ((matchProps & LookupFlag.UseMarkFilteringSet) != 0)
        {
            return Gdef.MarkSetCovers(matchProps >> 16, info.Codepoint);
        }
        if ((matchProps & LookupFlag.MarkAttachmentType) != 0)
        {
            return (matchProps & LookupFlag.MarkAttachmentType) == (glyphProps & LookupFlag.MarkAttachmentType);
        }
        return true;
    }

    [System.Runtime.CompilerServices.MethodImpl(System.Runtime.CompilerServices.MethodImplOptions.AggressiveInlining)]
    public bool CheckGlyphProperty(in GlyphInfo info, uint matchProps)
    {
        uint glyphProps = info.GlyphProps;
        if ((glyphProps & matchProps & LookupFlag.IgnoreFlags) != 0)
        {
            return false;
        }
        if ((glyphProps & GlyphPropsFlags.Mark) != 0)
        {
            return MatchPropertiesMark(info, glyphProps, matchProps);
        }
        return true;
    }

    private void SetGlyphClass(uint glyphIndex, uint classGuess = 0, bool ligature = false, bool component = false)
    {
        Buffer.Digest.Add(glyphIndex);
        if (NewSyllables != -1)
        {
            Buffer.Cur().Syllable = (byte)NewSyllables;
        }
        uint props = Buffer.Cur().GlyphProps;
        props |= GlyphPropsFlags.Substituted;
        if (ligature)
        {
            props |= GlyphPropsFlags.Ligated;
            props &= ~(uint)GlyphPropsFlags.Multiplied;
        }
        if (component)
        {
            props |= GlyphPropsFlags.Multiplied;
        }
        if (HasGlyphClasses)
        {
            props &= GlyphPropsFlags.Preserve;
            Buffer.Cur().GlyphProps = (ushort)(props | Gdef.GetGlyphProps(glyphIndex));
        }
        else if (classGuess != 0)
        {
            props &= GlyphPropsFlags.Preserve;
            Buffer.Cur().GlyphProps = (ushort)(props | classGuess);
        }
        else
        {
            Buffer.Cur().GlyphProps = (ushort)props;
        }
    }

    public void ReplaceGlyph(uint glyphIndex)
    {
        SetGlyphClass(glyphIndex);
        Buffer.ReplaceGlyph(glyphIndex);
    }

    public void ReplaceGlyphInplace(uint glyphIndex)
    {
        SetGlyphClass(glyphIndex);
        Buffer.Cur().Codepoint = glyphIndex;
    }

    public void ReplaceGlyphWithLigature(uint glyphIndex, uint classGuess)
    {
        SetGlyphClass(glyphIndex, classGuess, ligature: true);
        Buffer.ReplaceGlyph(glyphIndex);
    }

    public void OutputGlyphForComponent(uint glyphIndex, uint classGuess)
    {
        SetGlyphClass(glyphIndex, classGuess, ligature: false, component: true);
        Buffer.OutputGlyph(glyphIndex);
    }

    /// <summary>Recurses into another lookup of the same table (<c>recurse</c>).</summary>
    public bool Recurse(int subLookupIndex)
    {
        if (NestingLevelLeft == 0)
        {
            Buffer.Successful = false;
            return false;
        }
        Buffer.MaxOps--;
        if (Buffer.MaxOps < 0)
        {
            Buffer.Successful = false;
            return false;
        }
        NestingLevelLeft--;
        bool ret = RecurseFunc(subLookupIndex);
        NestingLevelLeft++;
        return ret;
    }

    /// <summary><c>dispatch_recurse_func</c> for GSUB/GPOS.</summary>
    private bool RecurseFunc(int lookupIndex)
    {
        LookupInfo? l = Gsubgpos.GetLookup(lookupIndex);
        if (l is null)
        {
            return false;
        }
        int savedLookupIndex = LookupIndex;
        uint savedLookupProps = LookupProps;
        LookupIndex = lookupIndex;
        SetLookupProps(l.Props);

        // The recursed lookup gets its own match positions (hb_swap with saved_match_positions);
        // spare arrays are kept per nesting depth so recursion does not allocate in steady state.
        int depth = MaxNestingLevel - NestingLevelLeft;
        int[] saved = MatchPositions;
        MatchPositions = _recursionPositions[depth] ?? new int[MaxContextLength + 8];
        bool ret;
        if (TableIndex == 0)
        {
            // SubstLookup::dispatch_recurse_func: reverse lookups don't recurse.
            ret = !IsReverse(l) && ApplyLookupSubtables(l);
        }
        else
        {
            ret = ApplyLookupSubtables(l);
        }
        _recursionPositions[depth] = MatchPositions;
        MatchPositions = saved;

        LookupIndex = savedLookupIndex;
        SetLookupProps(savedLookupProps);
        return ret;
    }

    public bool IsReverse(LookupInfo l) => TableIndex == 0 && l.SubtableTypes.Length > 0 && l.SubtableTypes[0] == 8;

    /// <summary>Applies the subtables of a lookup at the current position until one applies.</summary>
    public bool ApplyLookupSubtables(LookupInfo l)
    {
        uint glyph = Buffer.Cur().Codepoint;
        for (int i = 0; i < l.Subtables.Length; i++)
        {
            int sub = l.Subtables[i];
            if (sub == 0 || !l.SubtableDigests[i].MayHave(glyph))
            {
                continue;
            }
            bool applied = TableIndex == 0 ? ApplySubst(l.SubtableTypes[i], sub, l.SubtableCaches[i], l.SetDigests[i]) : ApplyPos(l.SubtableTypes[i], sub, l.SubtableCaches[i], l.SetDigests[i]);
            if (applied)
            {
                return true;
            }
        }
        return false;
    }

    // ---- Matching helpers.

    /// <summary><c>match_input</c>. <paramref name="input"/> is the offset of a HBUINT16 array of count-1 values.</summary>
    public bool MatchInput(int count, int input, MatchKind kind, int matchData, out int endPosition, out uint totalComponentCount, bool wantComponents = false)
    {
        totalComponentCount = 0;
        Buffer buffer = Buffer;
        ReadOnlySpan<byte> t = T;
        if (count == 1)
        {
            endPosition = buffer.Idx + 1;
            MatchPositions[0] = buffer.Idx;
            if (wantComponents)
            {
                totalComponentCount = GlyphInfoProps.GetLigNumComps(buffer.Cur());
            }
            return true;
        }
        endPosition = 0;
        if (count > MaxContextLength)
        {
            return false;
        }
        SkippyIter skippy = IterInput;
        skippy.Reset(buffer.Idx);
        skippy.SetMatchFunc(kind, matchData);
        uint firstLigId = GlyphInfoProps.GetLigId(buffer.Cur());
        uint firstLigComp = GlyphInfoProps.GetLigComp(buffer.Cur());
        int ligbase = 0; // 0 not checked, 1 may not skip, 2 may skip
        for (int i = 1; i < count; i++)
        {
            if (!skippy.Next(out int unsafeTo, R.U16(t, input + ((i - 1) * 2))))
            {
                endPosition = unsafeTo;
                return false;
            }
            EnsureMatchPositions(i + 1);
            MatchPositions[i] = skippy.Idx;
            ref GlyphInfo info = ref buffer.Info[skippy.Idx];
            uint thisLigId = GlyphInfoProps.GetLigId(info);
            uint thisLigComp = GlyphInfoProps.GetLigComp(info);
            if (firstLigId != 0 && firstLigComp != 0)
            {
                if (firstLigId != thisLigId || firstLigComp != thisLigComp)
                {
                    if (ligbase == 0)
                    {
                        bool found = false;
                        GlyphInfo[] o = buffer.OutInfo;
                        int j = buffer.OutLen;
                        while (j > 0 && GlyphInfoProps.GetLigId(o[j - 1]) == firstLigId)
                        {
                            if (GlyphInfoProps.GetLigComp(o[j - 1]) == 0)
                            {
                                j--;
                                found = true;
                                break;
                            }
                            j--;
                        }
                        buffer.MaxOps -= buffer.OutLen - j;
                        if (buffer.MaxOps < 0)
                        {
                            buffer.Successful = false;
                        }
                        ligbase = found && skippy.DoMaySkip(o[j]) == SkippyIter.MaySkip.Yes ? 2 : 1;
                    }
                    if (ligbase == 1)
                    {
                        return false;
                    }
                }
            }
            else if (thisLigId != 0 && thisLigComp != 0 && thisLigId != firstLigId)
            {
                return false;
            }
            totalComponentCount += GlyphInfoProps.GetLigNumCompsInLigation(info);
        }
        endPosition = skippy.Idx + 1;
        if (wantComponents)
        {
            totalComponentCount += GlyphInfoProps.GetLigNumComps(buffer.Cur());
        }
        MatchPositions[0] = buffer.Idx;
        return true;
    }

    private void EnsureMatchPositions(int n)
    {
        if (n > MatchPositions.Length)
        {
            Array.Resize(ref MatchPositions, Math.Max(n, MatchPositions.Length * 2));
        }
    }

    /// <summary><c>ligate_input</c>.</summary>
    public void LigateInput(int count, int matchEnd, uint ligGlyph, uint totalComponentCount)
    {
        Buffer buffer = Buffer;
        buffer.MergeClusters(buffer.Idx, matchEnd);
        bool isBaseLigature = GlyphInfoProps.IsBaseGlyph(buffer.Info[MatchPositions[0]]);
        bool isMarkLigature = GlyphInfoProps.IsMark(buffer.Info[MatchPositions[0]]);
        for (int i = 1; i < count; i++)
        {
            if (!GlyphInfoProps.IsMark(buffer.Info[MatchPositions[i]]))
            {
                isBaseLigature = false;
                isMarkLigature = false;
                break;
            }
        }
        bool isLigature = !isBaseLigature && !isMarkLigature;
        uint klass = isLigature ? GlyphPropsFlags.Ligature : 0u;
        uint ligId = isLigature ? GlyphInfoProps.AllocateLigId(buffer) : 0u;
        uint lastLigId = GlyphInfoProps.GetLigId(buffer.Cur());
        uint lastNumComponents = GlyphInfoProps.GetLigNumComps(buffer.Cur());
        uint componentsSoFar = lastNumComponents;
        if (isLigature)
        {
            GlyphInfoProps.SetLigPropsForLigature(ref buffer.Cur(), ligId, totalComponentCount);
            if (GlyphInfoProps.GeneralCategory(buffer.Cur()) == Unicode.GeneralCategory.NonSpacingMark)
            {
                GlyphInfoProps.SetGeneralCategory(ref buffer.Cur(), Unicode.GeneralCategory.OtherLetter);
            }
        }
        ReplaceGlyphWithLigature(ligGlyph, klass);
        for (int i = 1; i < count; i++)
        {
            while (buffer.Idx < MatchPositions[i] && buffer.Successful)
            {
                if (isLigature)
                {
                    uint thisComp = GlyphInfoProps.GetLigComp(buffer.Cur());
                    if (thisComp == 0)
                    {
                        thisComp = lastNumComponents;
                    }
                    uint newLigComp = componentsSoFar - lastNumComponents + Math.Min(thisComp, lastNumComponents);
                    GlyphInfoProps.SetLigPropsForMark(ref buffer.Cur(), ligId, newLigComp);
                }
                buffer.NextGlyph();
            }
            lastLigId = GlyphInfoProps.GetLigId(buffer.Cur());
            lastNumComponents = GlyphInfoProps.GetLigNumCompsInLigation(buffer.Cur());
            componentsSoFar += lastNumComponents;
            buffer.Idx++;
        }
        if (!isMarkLigature && lastLigId != 0)
        {
            int i = buffer.Idx;
            for (; i < buffer.Len; ++i)
            {
                if (lastLigId != GlyphInfoProps.GetLigId(buffer.Info[i]))
                {
                    break;
                }
                uint thisComp = GlyphInfoProps.GetLigComp(buffer.Info[i]);
                if (thisComp == 0)
                {
                    break;
                }
                uint newLigComp = componentsSoFar - lastNumComponents + Math.Min(thisComp, lastNumComponents);
                GlyphInfoProps.SetLigPropsForMark(ref buffer.Info[i], ligId, newLigComp);
            }
            buffer.MaxOps -= i - buffer.Idx;
            if (buffer.MaxOps < 0)
            {
                buffer.Successful = false;
            }
        }
    }

    /// <summary><c>match_backtrack</c>.</summary>
    public bool MatchBacktrack(int count, int backtrack, MatchKind kind, int matchData, out int matchStart)
    {
        if (count == 0)
        {
            matchStart = Buffer.BacktrackLen;
            return true;
        }
        ReadOnlySpan<byte> t = T;
        SkippyIter skippy = IterContext;
        skippy.ResetBack(Buffer.BacktrackLen);
        skippy.SetMatchFunc(kind, matchData);
        for (int i = 0; i < count; i++)
        {
            if (!skippy.Prev(out int unsafeFrom, R.U16(t, backtrack + (i * 2))))
            {
                matchStart = unsafeFrom;
                return false;
            }
        }
        matchStart = skippy.Idx;
        return true;
    }

    /// <summary><c>match_lookahead</c>.</summary>
    public bool MatchLookahead(int count, int lookahead, MatchKind kind, int matchData, int startIndex, out int endIndex)
    {
        if (count == 0)
        {
            endIndex = startIndex;
            return true;
        }
        ReadOnlySpan<byte> t = T;
        SkippyIter skippy = IterContext;
        skippy.Reset(startIndex - 1);
        skippy.SetMatchFunc(kind, matchData);
        for (int i = 0; i < count; i++)
        {
            if (!skippy.Next(out int unsafeTo, R.U16(t, lookahead + (i * 2))))
            {
                endIndex = unsafeTo;
                return false;
            }
        }
        endIndex = skippy.Idx + 1;
        return true;
    }

    /// <summary><c>apply_lookup</c>. <paramref name="lookupRecords"/> points at (sequenceIndex, lookupListIndex) pairs.</summary>
    public void ApplyLookup(int count, int lookupCount, int lookupRecords, int matchEnd)
    {
        Buffer buffer = Buffer;
        int end;
        {
            int bl = buffer.BacktrackLen;
            end = bl + matchEnd - buffer.Idx;
            int delta = bl - buffer.Idx;
            for (int j = 0; j < count; j++)
            {
                MatchPositions[j] += delta;
            }
        }
        for (int i = 0; i < lookupCount && buffer.Successful; i++)
        {
            ReadOnlySpan<byte> t = T;
            int idx = R.U16(t, lookupRecords + (i * 4));
            int lookupIndex = R.U16(t, lookupRecords + (i * 4) + 2);
            if (idx >= count)
            {
                if (--buffer.MaxOps < 0)
                {
                    buffer.Successful = false;
                }
                continue;
            }
            int origLen = buffer.BacktrackLen + buffer.LookaheadLen;
            if (MatchPositions[idx] >= origLen)
            {
                if (--buffer.MaxOps < 0)
                {
                    buffer.Successful = false;
                }
                continue;
            }
            if (!buffer.MoveTo(MatchPositions[idx]))
            {
                break;
            }
            if (buffer.MaxOps <= 0)
            {
                break;
            }
            if (!Recurse(lookupIndex))
            {
                continue;
            }
            int newLen = buffer.BacktrackLen + buffer.LookaheadLen;
            int delta2 = newLen - origLen;
            if (delta2 == 0)
            {
                continue;
            }
            end += delta2;
            if (end < MatchPositions[idx])
            {
                delta2 += MatchPositions[idx] - end;
                end = MatchPositions[idx];
            }
            int next = idx + 1;
            if (delta2 > 0)
            {
                if (delta2 + count > MaxContextLength)
                {
                    break;
                }
                EnsureMatchPositions(count + delta2);
            }
            else
            {
                delta2 = Math.Max(delta2, next - count);
                next -= delta2;
            }
            Array.Copy(MatchPositions, next, MatchPositions, next + delta2, count - next);
            next += delta2;
            count += delta2;
            for (int j = idx + 1; j < next; j++)
            {
                MatchPositions[j] = MatchPositions[j - 1] + 1;
            }
            for (; next < count; next++)
            {
                MatchPositions[next] += delta2;
            }
        }
        buffer.MoveTo(end);
    }

    /// <summary><c>context_apply_lookup</c>.</summary>
    public bool ContextApplyLookup(int inputCount, int input, int lookupCount, int lookupRecords, MatchKind kind, int matchData)
    {
        if (inputCount > MaxContextLength || !Buffer.Successful)
        {
            return false;
        }
        if (MatchInput(inputCount, input, kind, matchData, out int matchEnd, out _))
        {
            Buffer.UnsafeToBreak(Buffer.Idx, matchEnd);
            ApplyLookup(inputCount, lookupCount, lookupRecords, matchEnd);
            return true;
        }
        Buffer.UnsafeToConcat(Buffer.Idx, matchEnd);
        return false;
    }

    /// <summary>Match kinds and data for the three sequences of a chain rule.</summary>
    public readonly record struct ChainMatch(MatchKind Backtrack, int BacktrackData, MatchKind Input, int InputData, MatchKind Lookahead, int LookaheadData);

    /// <summary><c>chain_context_apply_lookup</c>.</summary>
    public bool ChainContextApplyLookup(int backtrackCount, int backtrack, int inputCount, int input, int lookaheadCount, int lookahead,
        int lookupCount, int lookupRecords, in ChainMatch m)
    {
        if (inputCount > MaxContextLength || !Buffer.Successful)
        {
            return false;
        }
        int startIndex = Buffer.OutLen;
        int endIndex = Buffer.Idx;
        int matchEnd = 0;
        bool ok = MatchInput(inputCount, input, m.Input, m.InputData, out matchEnd, out _);
        if (ok)
        {
            // A failed input match keeps end_index at buffer->idx (unsafe_to_concat of nothing).
            endIndex = matchEnd;
            ok = MatchLookahead(lookaheadCount, lookahead, m.Lookahead, m.LookaheadData, matchEnd, out endIndex);
        }
        if (!ok)
        {
            Buffer.UnsafeToConcat(Buffer.Idx, endIndex);
            return false;
        }
        if (!MatchBacktrack(backtrackCount, backtrack, m.Backtrack, m.BacktrackData, out startIndex))
        {
            Buffer.UnsafeToConcatFromOutBuffer(startIndex, endIndex);
            return false;
        }
        Buffer.UnsafeToBreakFromOutBuffer(startIndex, endIndex);
        ApplyLookup(inputCount, lookupCount, lookupRecords, matchEnd);
        return true;
    }

    // ---- Context and ChainContext subtables (shared by GSUB 5/6 and GPOS 7/8).

    /// <summary>Rule::apply: rule = inputCount, lookupCount, input[inputCount-1], lookupRecords.</summary>
    private bool RuleApply(int rule, MatchKind kind, int matchData)
    {
        ReadOnlySpan<byte> t = T;
        int inputCount = R.U16(t, rule);
        int lookupCount = R.U16(t, rule + 2);
        int input = rule + 4;
        int records = input + (Math.Max(0, inputCount - 1) * 2);
        return ContextApplyLookup(inputCount, input, lookupCount, records, kind, matchData);
    }

    /// <summary>RuleSet::apply with HarfBuzz's fast path over the first two input glyphs.</summary>
    private bool RuleSetApply(int ruleSet, MatchKind kind, int matchData)
    {
        if (ruleSet == 0)
        {
            return false;
        }
        ReadOnlySpan<byte> t = T;
        int numRules = R.U16(t, ruleSet);
        if (numRules <= 4)
        {
            return RuleSetApplySlow(ruleSet, numRules, kind, matchData);
        }
        SkippyIter skippy = IterContext;
        skippy.Reset(Buffer.Idx);
        skippy.SetMatchFunc(MatchKind.Always, 0);
        int unsafeTo = -1, unsafeTo2 = 0;
        bool hasFirst = false, hasSecond = false;
        GlyphInfo first = default, second = default;
        bool matched = skippy.Next(out int unsafeTo1);
        if (matched)
        {
            if (skippy.DoMaySkip(Buffer.Info[skippy.Idx]) != SkippyIter.MaySkip.No)
            {
                return RuleSetApplySlow(ruleSet, numRules, kind, matchData);
            }
            first = Buffer.Info[skippy.Idx];
            hasFirst = true;
            unsafeTo1 = skippy.Idx + 1;
        }
        else
        {
            bool unsafeToConcat = false;
            bool ret = false;
            for (int i = 0; i < numRules && !ret; i++)
            {
                int o = R.U16(t, ruleSet + 2 + (i * 2));
                int r = o == 0 ? 0 : ruleSet + o;
                if (R.U16(t, r) <= 1)
                {
                    ret = RuleApply(r, kind, matchData);
                }
                else
                {
                    unsafeToConcat = true;
                }
            }
            if (unsafeToConcat)
            {
                Buffer.UnsafeToConcat(Buffer.Idx, unsafeTo1);
            }
            return ret;
        }
        matched = skippy.Next();
        if (matched)
        {
            if (skippy.DoMaySkip(Buffer.Info[skippy.Idx]) != SkippyIter.MaySkip.No)
            {
                return RuleSetApplySlow(ruleSet, numRules, kind, matchData);
            }
            second = Buffer.Info[skippy.Idx];
            hasSecond = true;
            unsafeTo2 = skippy.Idx + 1;
        }
        for (int i = 0; i < numRules; i++)
        {
            int o = R.U16(t, ruleSet + 2 + (i * 2));
            int r = o == 0 ? 0 : ruleSet + o;
            int inputCount = R.U16(t, r);
            int input = r + 4;
            if (inputCount <= 1 || (kind == MatchKind.None || (hasFirst && Match(kind, matchData, first, R.U16(t, input)))))
            {
                if (!hasSecond || inputCount <= 2 || kind == MatchKind.None || Match(kind, matchData, second, R.U16(t, input + 2)))
                {
                    if (RuleApply(r, kind, matchData))
                    {
                        if (unsafeTo != -1)
                        {
                            Buffer.UnsafeToConcat(Buffer.Idx, unsafeTo);
                        }
                        return true;
                    }
                }
                else
                {
                    unsafeTo = unsafeTo2;
                }
            }
            else
            {
                if (unsafeTo == -1)
                {
                    unsafeTo = unsafeTo1;
                }
                for (; i + 1 < numRules; i++)
                {
                    int o2 = R.U16(t, ruleSet + 2 + ((i + 1) * 2));
                    int r2 = o2 == 0 ? 0 : ruleSet + o2;
                    if (R.U16(t, r2) <= 1 || R.U16(t, r2 + 4) != R.U16(t, input))
                    {
                        break;
                    }
                }
            }
        }
        if (unsafeTo != -1)
        {
            Buffer.UnsafeToConcat(Buffer.Idx, unsafeTo);
        }
        return false;
    }

    private bool RuleSetApplySlow(int ruleSet, int numRules, MatchKind kind, int matchData)
    {
        ReadOnlySpan<byte> t = T;
        for (int i = 0; i < numRules; i++)
        {
            int o = R.U16(t, ruleSet + 2 + (i * 2));
            if (RuleApply(o == 0 ? 0 : ruleSet + o, kind, matchData))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>Context subtable formats 1–3 (GSUB 5 / GPOS 7).</summary>
    public bool ContextApply(int sub, ushort[]? cache)
    {
        ReadOnlySpan<byte> t = T;
        uint glyph = Buffer.Cur().Codepoint;
        switch (R.U16(t, sub))
        {
            case 1:
            {
                int index = Coverage.Get(t, Off16(sub, 2), glyph, cache, 0);
                if (index == Coverage.NotCovered)
                {
                    return false;
                }
                int count = R.U16(t, sub + 4);
                int rs = index < count ? Off16(sub, 6 + (index * 2)) : 0;
                return RuleSetApply(rs, MatchKind.Glyph, 0);
            }
            case 2:
            {
                int index = Coverage.Get(t, Off16(sub, 2), glyph, cache, 0);
                if (index == Coverage.NotCovered)
                {
                    return false;
                }
                int classDef = Off16(sub, 4);
                uint klass = ClassDef.Get(t, classDef, glyph);
                int count = R.U16(t, sub + 6);
                int rs = klass < count ? Off16(sub, 8 + ((int)klass * 2)) : 0;
                return RuleSetApply(rs, MatchKind.Class, classDef);
            }
            case 3:
            {
                int glyphCount = R.U16(t, sub + 2);
                int lookupCount = R.U16(t, sub + 4);
                int index = Coverage.Get(t, Off16(sub, 6), glyph, cache, 0);
                if (index == Coverage.NotCovered)
                {
                    return false;
                }
                int records = sub + 6 + (glyphCount * 2);
                return ContextApplyLookup(glyphCount, sub + 8, lookupCount, records, MatchKind.Coverage, sub);
            }
            default:
                return false;
        }
    }

    /// <summary>ChainRule::apply.</summary>
    private bool ChainRuleApply(int rule, in ChainMatch m)
    {
        ReadOnlySpan<byte> t = T;
        int backtrackCount = R.U16(t, rule);
        int backtrack = rule + 2;
        int inputAt = backtrack + (backtrackCount * 2);
        int inputCount = R.U16(t, inputAt);
        int input = inputAt + 2;
        int lookaheadAt = input + (Math.Max(0, inputCount - 1) * 2);
        int lookaheadCount = R.U16(t, lookaheadAt);
        int lookahead = lookaheadAt + 2;
        int lookupAt = lookahead + (lookaheadCount * 2);
        int lookupCount = R.U16(t, lookupAt);
        return ChainContextApplyLookup(backtrackCount, backtrack, inputCount, input, lookaheadCount, lookahead, lookupCount, lookupAt + 2, m);
    }

    /// <summary>ChainRuleSet::apply with HarfBuzz's fast path.</summary>
    private bool ChainRuleSetApply(int ruleSet, in ChainMatch m)
    {
        if (ruleSet == 0)
        {
            return false;
        }
        ReadOnlySpan<byte> t = T;
        int numRules = R.U16(t, ruleSet);
        if (numRules <= 4)
        {
            return ChainRuleSetApplySlow(ruleSet, numRules, m);
        }
        SkippyIter skippy = IterContext;
        skippy.Reset(Buffer.Idx);
        skippy.SetMatchFunc(MatchKind.Always, 0);
        int unsafeTo = -1, unsafeTo2 = 0;
        bool hasSecond = false;
        GlyphInfo first, second = default;
        bool matched = skippy.Next(out int unsafeTo1);
        if (matched)
        {
            if (skippy.DoMaySkip(Buffer.Info[skippy.Idx]) != SkippyIter.MaySkip.No)
            {
                return ChainRuleSetApplySlow(ruleSet, numRules, m);
            }
            first = Buffer.Info[skippy.Idx];
            unsafeTo1 = skippy.Idx + 1;
        }
        else
        {
            bool unsafeToConcat = false;
            bool ret = false;
            for (int i = 0; i < numRules && !ret; i++)
            {
                int r = Off16(ruleSet, 2 + (i * 2));
                ChainRuleLayout(t, r, out _, out int inputCount, out _, out int lookaheadCount, out _);
                if (inputCount <= 1 && lookaheadCount == 0)
                {
                    ret = ChainRuleApply(r, m);
                }
                else
                {
                    unsafeToConcat = true;
                }
            }
            if (unsafeToConcat)
            {
                Buffer.UnsafeToConcat(Buffer.Idx, unsafeTo1);
            }
            return ret;
        }
        matched = skippy.Next();
        if (matched)
        {
            if (skippy.DoMaySkip(Buffer.Info[skippy.Idx]) != SkippyIter.MaySkip.No)
            {
                return ChainRuleSetApplySlow(ruleSet, numRules, m);
            }
            second = Buffer.Info[skippy.Idx];
            hasSecond = true;
            unsafeTo2 = skippy.Idx + 1;
        }
        for (int i = 0; i < numRules; i++)
        {
            int r = Off16(ruleSet, 2 + (i * 2));
            ChainRuleLayout(t, r, out _, out int lenP1, out int input, out int lookaheadLen, out int lookahead);
            bool firstOk = lenP1 > 1
                ? (m.Input == MatchKind.None || Match(m.Input, m.InputData, first, R.U16(t, input)))
                : (lookaheadLen == 0 || m.Lookahead == MatchKind.None || Match(m.Lookahead, m.LookaheadData, first, R.U16(t, lookahead)));
            if (firstOk)
            {
                lenP1 = Math.Max(lenP1, 1);
                bool secondOk = !hasSecond || (lenP1 > 2
                    ? (m.Input == MatchKind.None || Match(m.Input, m.InputData, second, R.U16(t, input + 2)))
                    : (lookaheadLen <= 2 - lenP1 || m.Lookahead == MatchKind.None || Match(m.Lookahead, m.LookaheadData, second, R.U16(t, lookahead + ((2 - lenP1) * 2)))));
                if (secondOk)
                {
                    if (ChainRuleApply(r, m))
                    {
                        if (unsafeTo != -1)
                        {
                            Buffer.UnsafeToConcat(Buffer.Idx, unsafeTo);
                        }
                        return true;
                    }
                }
                else
                {
                    unsafeTo = unsafeTo2;
                }
            }
            else
            {
                if (unsafeTo == -1)
                {
                    unsafeTo = unsafeTo1;
                }
                if (lenP1 > 1)
                {
                    for (; i + 1 < numRules; i++)
                    {
                        int r2 = Off16(ruleSet, 2 + ((i + 1) * 2));
                        ChainRuleLayout(t, r2, out _, out int lenP1b, out int input2, out _, out _);
                        if (lenP1b <= 1 || R.U16(t, input2) != R.U16(t, input))
                        {
                            break;
                        }
                    }
                }
            }
        }
        if (unsafeTo != -1)
        {
            Buffer.UnsafeToConcat(Buffer.Idx, unsafeTo);
        }
        return false;
    }

    private static void ChainRuleLayout(ReadOnlySpan<byte> t, int rule, out int backtrackCount, out int inputCount, out int input, out int lookaheadCount, out int lookahead)
    {
        backtrackCount = R.U16(t, rule);
        int inputAt = rule + 2 + (backtrackCount * 2);
        inputCount = R.U16(t, inputAt);
        input = inputAt + 2;
        int lookaheadAt = input + (Math.Max(0, inputCount - 1) * 2);
        lookaheadCount = R.U16(t, lookaheadAt);
        lookahead = lookaheadAt + 2;
    }

    private bool ChainRuleSetApplySlow(int ruleSet, int numRules, in ChainMatch m)
    {
        for (int i = 0; i < numRules; i++)
        {
            if (ChainRuleApply(Off16(ruleSet, 2 + (i * 2)), m))
            {
                return true;
            }
        }
        return false;
    }

    /// <summary>ChainContext subtable formats 1–3 (GSUB 6 / GPOS 8).</summary>
    public bool ChainContextApply(int sub, ushort[]? cache)
    {
        ReadOnlySpan<byte> t = T;
        uint glyph = Buffer.Cur().Codepoint;
        switch (R.U16(t, sub))
        {
            case 1:
            {
                int index = Coverage.Get(t, Off16(sub, 2), glyph, cache, 0);
                if (index == Coverage.NotCovered)
                {
                    return false;
                }
                int count = R.U16(t, sub + 4);
                int rs = index < count ? Off16(sub, 6 + (index * 2)) : 0;
                return ChainRuleSetApply(rs, new ChainMatch(MatchKind.Glyph, 0, MatchKind.Glyph, 0, MatchKind.Glyph, 0));
            }
            case 2:
            {
                int index = Coverage.Get(t, Off16(sub, 2), glyph, cache, 0);
                if (index == Coverage.NotCovered)
                {
                    return false;
                }
                int backtrackClassDef = Off16(sub, 4);
                int inputClassDef = Off16(sub, 6);
                int lookaheadClassDef = Off16(sub, 8);
                uint klass = ClassDef.Get(t, inputClassDef, glyph);
                int count = R.U16(t, sub + 10);
                int rs = klass < count ? Off16(sub, 12 + ((int)klass * 2)) : 0;
                return ChainRuleSetApply(rs, new ChainMatch(MatchKind.Class, backtrackClassDef, MatchKind.Class, inputClassDef, MatchKind.Class, lookaheadClassDef));
            }
            case 3:
            {
                int backtrackCount = R.U16(t, sub + 2);
                int backtrack = sub + 4;
                int inputAt = backtrack + (backtrackCount * 2);
                int inputCount = R.U16(t, inputAt);
                int input = inputAt + 2;
                int index = Coverage.Get(t, Off16(sub, inputAt - sub + 2), glyph, cache, 0);
                if (index == Coverage.NotCovered)
                {
                    return false;
                }
                int lookaheadAt = input + (inputCount * 2);
                int lookaheadCount = R.U16(t, lookaheadAt);
                int lookahead = lookaheadAt + 2;
                int lookupAt = lookahead + (lookaheadCount * 2);
                int lookupCount = R.U16(t, lookupAt);
                return ChainContextApplyLookup(backtrackCount, backtrack, inputCount, input + 2, lookaheadCount, lookahead, lookupCount, lookupAt + 2,
                    new ChainMatch(MatchKind.Coverage, sub, MatchKind.Coverage, sub, MatchKind.Coverage, sub));
            }
            default:
                return false;
        }
    }

    /// <summary>Resolves a 16-bit offset at <paramref name="baseOffset"/> + <paramref name="at"/>; 0 when null.</summary>
    public int Off16(int baseOffset, int at)
    {
        if (baseOffset == 0)
        {
            return 0;
        }
        int o = R.U16(T, baseOffset + at);
        return o == 0 ? 0 : baseOffset + o;
    }
}
