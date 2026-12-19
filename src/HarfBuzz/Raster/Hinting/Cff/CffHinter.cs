// Port of skrifa 0.40 outline/cff/hint.rs: FreeType's (Adobe's) CFF hinter. Blue zones, stem hints
// and hint maps; only y coordinates are hinted, x is scaled. Darkening is off (as in skrifa).
namespace HarfBuzz.Raster.Hinting.Cff;

/// <summary>Per-subfont hinting state (skrifa's <c>HintState</c>): scale and device-space blue zones.</summary>
internal sealed class CffHintState
{
    private const int IcfTop = 880 << 16;
    private const int IcfBottom = -120 << 16;
    private const int MaxBlues = 7;
    private const int MaxOtherBlues = 5;
    private const int MaxBlueZones = MaxBlues + MaxOtherBlues;
    public const int One = 0x10000;

    internal struct BlueZone
    {
        public bool IsBottom;
        public int CsBottomEdge, CsTopEdge, CsFlatEdge, DsFlatEdge;
    }

    public int Scale;
    public int BlueScale, BlueShift, BlueFuzz;
    public int LanguageGroup;
    public bool SuppressOvershoot;
    public bool DoEmBoxHints;
    public int Boost;
    public int DarkenY;
    public readonly BlueZone[] Zones = new BlueZone[MaxBlueZones];
    public int ZoneCount;

    public void Setup(in CffHintParams p, int scale)
    {
        Scale = scale;
        BlueScale = p.BlueScale;
        BlueShift = p.BlueShift;
        BlueFuzz = p.BlueFuzz;
        LanguageGroup = p.LanguageGroup;
        SuppressOvershoot = false;
        DoEmBoxHints = false;
        Boost = 0;
        DarkenY = 0;
        Array.Clear(Zones);
        ZoneCount = 0;
        BuildZones(p);
    }

    private static int Twice(int v) => unchecked(v * 2);

    private static int Abs(int v) => v == int.MinValue ? v : Math.Abs(v);

    private void BuildZones(in CffHintParams p)
    {
        DoEmBoxHints = false;
        if (LanguageGroup == 1)
        {
            if (p.BlueCount == 2)
            {
                if (p.Blues[0] < IcfBottom && p.Blues[1] < IcfBottom && p.Blues[2] > IcfTop && p.Blues[3] > IcfTop)
                {
                    DoEmBoxHints = true;
                    return;
                }
            }
            else if (p.BlueCount == 0)
            {
                DoEmBoxHints = true;
                return;
            }
        }
        Span<BlueZone> zones = stackalloc BlueZone[MaxBlueZones];
        zones.Clear();
        int maxZoneHeight = 0;
        int zoneIx = 0;
        for (int b = 0; b < Math.Min(p.BlueCount, MaxBlues); b++)
        {
            int bottom = p.Blues[2 * b], top = p.Blues[2 * b + 1];
            int zoneHeight = unchecked(top - bottom);
            if (zoneHeight < 0)
            {
                continue;
            }
            maxZoneHeight = Math.Max(maxZoneHeight, zoneHeight);
            ref BlueZone zone = ref zones[zoneIx];
            zone.CsBottomEdge = bottom;
            zone.CsTopEdge = top;
            if (zoneIx == 0)
            {
                zone.IsBottom = true;
                zone.CsFlatEdge = top;
            }
            else
            {
                zone.IsBottom = false;
                zone.CsTopEdge = unchecked(zone.CsTopEdge + Twice(DarkenY));
                zone.CsBottomEdge = unchecked(zone.CsBottomEdge + Twice(DarkenY));
                zone.CsFlatEdge = zone.CsBottomEdge;
            }
            zoneIx++;
        }
        for (int b = 0; b < Math.Min(p.OtherBlueCount, MaxOtherBlues); b++)
        {
            int bottom = p.OtherBlues[2 * b], top = p.OtherBlues[2 * b + 1];
            int zoneHeight = unchecked(top - bottom);
            if (zoneHeight < 0)
            {
                continue;
            }
            maxZoneHeight = Math.Max(maxZoneHeight, zoneHeight);
            ref BlueZone zone = ref zones[zoneIx];
            zone.IsBottom = true;
            zone.CsBottomEdge = bottom;
            zone.CsTopEdge = top;
            zone.CsFlatEdge = top;
            zoneIx++;
        }
        int unitsPerPixel = HintMath.Div(One, Scale);
        for (int z = 0; z < zoneIx; z++)
        {
            ref BlueZone zone = ref zones[z];
            int flat = zone.CsFlatEdge;
            int minDiff = int.MaxValue;
            if (zone.IsBottom)
            {
                for (int b = 0; b < p.FamilyOtherBlueCount; b++)
                {
                    int familyFlat = p.FamilyOtherBlues[2 * b + 1];
                    int diff = Abs(unchecked(flat - familyFlat));
                    if (diff < minDiff && diff < unitsPerPixel)
                    {
                        zone.CsFlatEdge = familyFlat;
                        minDiff = diff;
                        if (diff == 0)
                        {
                            break;
                        }
                    }
                }
                if (p.FamilyBlueCount > 0)
                {
                    int familyFlat = p.FamilyBlues[1];
                    int diff = Abs(unchecked(flat - familyFlat));
                    if (diff < minDiff && diff < unitsPerPixel)
                    {
                        zone.CsFlatEdge = familyFlat;
                    }
                }
            }
            else
            {
                for (int b = 1; b < p.FamilyBlueCount; b++)
                {
                    int familyFlat = unchecked(p.FamilyBlues[2 * b] + Twice(DarkenY));
                    int diff = Abs(unchecked(flat - familyFlat));
                    if (diff < minDiff && diff < unitsPerPixel)
                    {
                        zone.CsFlatEdge = familyFlat;
                        minDiff = diff;
                        if (diff == 0)
                        {
                            break;
                        }
                    }
                }
            }
        }
        if (maxZoneHeight > 0 && BlueScale > HintMath.Div(One, maxZoneHeight))
        {
            BlueScale = HintMath.Div(One, maxZoneHeight);
        }
        if (Scale < BlueScale)
        {
            SuppressOvershoot = true;
            int sixTenths = TtOutlinesFixed.FromF64(0.6);
            Boost = unchecked(sixTenths - HintMath.MulDiv(sixTenths, Scale, BlueScale));
            Boost = Math.Min(Boost, 0x7FFF);
        }
        if (DarkenY != 0)
        {
            Boost = 0;
        }
        for (int z = 0; z < zoneIx; z++)
        {
            ref BlueZone zone = ref zones[z];
            int boost = zone.IsBottom ? -Boost : Boost;
            zone.DsFlatEdge = HintMath.RoundFixed(unchecked(HintMath.Mul(zone.CsFlatEdge, Scale) + boost));
        }
        zones.CopyTo(Zones);
        ZoneCount = zoneIx;
    }

    public bool Capture(ref CffHint bottomEdge, ref CffHint topEdge)
    {
        int fuzz = BlueFuzz;
        bool captured = false;
        int adjustment = 0;
        for (int z = 0; z < ZoneCount; z++)
        {
            ref BlueZone zone = ref Zones[z];
            if (zone.IsBottom && bottomEdge.IsBottom
                && unchecked(zone.CsBottomEdge - fuzz) <= bottomEdge.CsCoord
                && bottomEdge.CsCoord <= unchecked(zone.CsTopEdge + fuzz))
            {
                if (SuppressOvershoot)
                {
                    adjustment = zone.DsFlatEdge;
                }
                else if (unchecked(zone.CsTopEdge - bottomEdge.CsCoord) >= BlueShift)
                {
                    adjustment = Math.Min(HintMath.RoundFixed(bottomEdge.DsCoord), unchecked(zone.DsFlatEdge - One));
                }
                else
                {
                    adjustment = HintMath.RoundFixed(bottomEdge.DsCoord);
                }
                adjustment = unchecked(adjustment - bottomEdge.DsCoord);
                captured = true;
                break;
            }
            if (!zone.IsBottom && topEdge.IsTop
                && unchecked(zone.CsBottomEdge - fuzz) <= topEdge.CsCoord
                && topEdge.CsCoord <= unchecked(zone.CsTopEdge + fuzz))
            {
                if (SuppressOvershoot)
                {
                    adjustment = zone.DsFlatEdge;
                }
                else if (unchecked(topEdge.CsCoord - zone.CsBottomEdge) >= BlueShift)
                {
                    adjustment = Math.Max(HintMath.RoundFixed(topEdge.DsCoord), unchecked(zone.DsFlatEdge + One));
                }
                else
                {
                    adjustment = HintMath.RoundFixed(topEdge.DsCoord);
                }
                adjustment = unchecked(adjustment - topEdge.DsCoord);
                captured = true;
                break;
            }
        }
        if (captured)
        {
            if (bottomEdge.IsValid)
            {
                bottomEdge.DsCoord = unchecked(bottomEdge.DsCoord + adjustment);
                bottomEdge.Lock();
            }
            if (topEdge.IsValid)
            {
                topEdge.DsCoord = unchecked(topEdge.DsCoord + adjustment);
                topEdge.Lock();
            }
        }
        return captured;
    }
}

internal struct CffStemHint
{
    public bool IsUsed;
    public int Min, Max;
    public int DsMin, DsMax;
}

internal struct CffHint
{
    public const byte GhostBottom = 0x1;
    public const byte GhostTop = 0x2;
    public const byte PairBottom = 0x4;
    public const byte PairTop = 0x8;
    public const byte Locked = 0x10;
    public const byte Synthetic = 0x20;

    public byte Flags;
    public byte Index;
    public int CsCoord;
    public int DsCoord;
    public int Scale;

    public readonly bool IsValid => Flags != 0;

    public readonly bool IsBottom => (Flags & (GhostBottom | PairBottom)) != 0;

    public readonly bool IsTop => (Flags & (GhostTop | PairTop)) != 0;

    public readonly bool IsPair => (Flags & (PairBottom | PairTop)) != 0;

    public readonly bool IsPairTop => (Flags & PairTop) != 0;

    public readonly bool IsLocked => (Flags & Locked) != 0;

    public readonly bool IsSynthetic => (Flags & Synthetic) != 0;

    public void Lock() => Flags |= Locked;

    public void Setup(in CffStemHint stem, byte index, int origin, int scale, int darkenY, bool isBottom)
    {
        const int GhostBottomWidth = -21 << 16;
        const int GhostTopWidth = -20 << 16;
        int width = unchecked(stem.Max - stem.Min);
        if (width == GhostBottomWidth)
        {
            if (isBottom)
            {
                CsCoord = stem.Max;
                Flags = GhostBottom;
            }
            else
            {
                Flags = 0;
            }
        }
        else if (width == GhostTopWidth)
        {
            if (!isBottom)
            {
                CsCoord = stem.Min;
                Flags = GhostTop;
            }
            else
            {
                Flags = 0;
            }
        }
        else if (width < 0)
        {
            if (isBottom)
            {
                CsCoord = stem.Max;
                Flags = PairBottom;
            }
            else
            {
                CsCoord = stem.Min;
                Flags = PairTop;
            }
        }
        else if (isBottom)
        {
            CsCoord = stem.Min;
            Flags = PairBottom;
        }
        else
        {
            CsCoord = stem.Max;
            Flags = PairTop;
        }
        if (IsTop)
        {
            CsCoord = unchecked(CsCoord + darkenY * 2);
        }
        CsCoord = unchecked(CsCoord + origin);
        Scale = scale;
        Index = index;
        if (Flags != 0 && stem.IsUsed)
        {
            DsCoord = IsTop ? stem.DsMax : stem.DsMin;
            Lock();
        }
        else
        {
            DsCoord = HintMath.Mul(CsCoord, scale);
        }
    }
}

/// <summary>skrifa's <c>HintMask</c>: one bit per stem, most significant bit first.</summary>
internal struct CffHintMask
{
    public const int Size = (CffHintMap.MaxHints + 7) / 8;
    private ulong _lo, _hi;   // 96 bits
    public bool IsValid;

    public static CffHintMask All => new() { _lo = ulong.MaxValue, _hi = ulong.MaxValue, IsValid = true };

    public static CffHintMask FromBytes(ReadOnlySpan<byte> bytes)
    {
        if (bytes.Length > Size)
        {
            return All;
        }
        var mask = new CffHintMask { IsValid = true };
        for (int i = 0; i < bytes.Length; i++)
        {
            mask.SetByte(i, bytes[i]);
        }
        return mask;
    }

    private void SetByte(int i, byte b)
    {
        if (i < 8)
        {
            _lo |= (ulong)b << (8 * i);
        }
        else
        {
            _hi |= (ulong)b << (8 * (i - 8));
        }
    }

    private readonly byte GetByte(int i) => (byte)(i < 8 ? _lo >> (8 * i) : _hi >> (8 * (i - 8)));

    public readonly bool Get(int bit) => (GetByte(bit >> 3) & (1 << (7 - (bit & 7)))) != 0;

    public void Clear(int bit)
    {
        int i = bit >> 3;
        ulong m = (ulong)(byte)(1 << (7 - (bit & 7)));
        if (i < 8)
        {
            _lo &= ~(m << (8 * i));
        }
        else
        {
            _hi &= ~(m << (8 * (i - 8)));
        }
    }

    public readonly bool Equals(in CffHintMask other) => _lo == other._lo && _hi == other._hi && IsValid == other.IsValid;
}

/// <summary>skrifa's <c>HintMap</c>: sorted edges mapping character space y to device space.</summary>
internal sealed class CffHintMap
{
    public const int MaxHints = 96;
    private const int MinCounter = 0x8000;
    private const int Epsilon = 1;
    private const int IcfTop = 880 << 16;
    private const int IcfBottom = -120 << 16;

    public readonly CffHint[] Edges = new CffHint[MaxHints];
    public int Length;
    public bool IsValid;
    public int Scale;
    private readonly (int Index, int Adjustment)[] _saved = new (int, int)[MaxHints];

    public void Reset(int scale)
    {
        Array.Clear(Edges);
        Length = 0;
        IsValid = false;
        Scale = scale;
    }

    private void Clear()
    {
        Length = 0;
        IsValid = false;
    }

    public int Transform(int coord)
    {
        if (Length == 0)
        {
            return HintMath.Mul(coord, Scale);
        }
        int limit = Length - 1;
        int i = 0;
        while (i < limit && coord >= Edges[i + 1].CsCoord)
        {
            i++;
        }
        while (i > 0 && coord < Edges[i].CsCoord)
        {
            i--;
        }
        ref CffHint first = ref Edges[0];
        if (i == 0 && coord < first.CsCoord)
        {
            return unchecked(HintMath.Mul(unchecked(coord - first.CsCoord), Scale) + first.DsCoord);
        }
        ref CffHint edge = ref Edges[i];
        return unchecked(HintMath.Mul(unchecked(coord - edge.CsCoord), edge.Scale) + edge.DsCoord);
    }

    private static int Half(int v) => v / 2;

    private void Insert(in CffHint bottom, in CffHint top, CffHintMap? initial)
    {
        bool isPair;
        CffHint firstEdge;
        if (!bottom.IsValid)
        {
            isPair = false;
            firstEdge = top;
        }
        else if (!top.IsValid)
        {
            isPair = false;
            firstEdge = bottom;
        }
        else
        {
            isPair = true;
            firstEdge = bottom;
        }
        CffHint secondEdge = top;
        if (isPair && top.CsCoord < bottom.CsCoord)
        {
            return;
        }
        int edgeCount = isPair ? 2 : 1;
        if (Length + edgeCount > MaxHints)
        {
            return;
        }
        int insertIx = 0;
        while (insertIx < Length)
        {
            if (Edges[insertIx].CsCoord >= firstEdge.CsCoord)
            {
                break;
            }
            insertIx++;
        }
        if (insertIx < Length)
        {
            ref CffHint current = ref Edges[insertIx];
            if (current.CsCoord == firstEdge.CsCoord || (isPair && current.CsCoord <= secondEdge.CsCoord) || current.IsPairTop)
            {
                return;
            }
        }
        if (!firstEdge.IsLocked && initial is not null)
        {
            if (isPair)
            {
                int mid = initial.Transform(unchecked(firstEdge.CsCoord + Half(unchecked(secondEdge.CsCoord - firstEdge.CsCoord))));
                int halfWidth = HintMath.Mul(Half(unchecked(secondEdge.CsCoord - firstEdge.CsCoord)), Scale);
                firstEdge.DsCoord = unchecked(mid - halfWidth);
                secondEdge.DsCoord = unchecked(mid + halfWidth);
            }
            else
            {
                firstEdge.DsCoord = initial.Transform(firstEdge.CsCoord);
            }
        }
        if (insertIx > 0 && firstEdge.DsCoord < Edges[insertIx - 1].DsCoord)
        {
            return;
        }
        if (insertIx < Length && ((isPair && secondEdge.DsCoord > Edges[insertIx].DsCoord) || firstEdge.DsCoord > Edges[insertIx].DsCoord))
        {
            return;
        }
        if (insertIx != Length)
        {
            int src = Length - 1;
            int dst = Length + edgeCount - 1;
            while (true)
            {
                Edges[dst] = Edges[src];
                if (src == insertIx)
                {
                    break;
                }
                src--;
                dst--;
            }
        }
        Edges[insertIx] = firstEdge;
        if (isPair)
        {
            Edges[insertIx + 1] = secondEdge;
        }
        Length += edgeCount;
    }

    private static int Fract(int v) => v - (v & ~0xFFFF);

    private void Adjust()
    {
        int savedCount = 0;
        int i = 0;
        int limit = Length;
        while (i < limit)
        {
            bool isPair = Edges[i].IsPair;
            int j = isPair ? i + 1 : i;
            if (!Edges[i].IsLocked)
            {
                int fracDown = Fract(Edges[i].DsCoord);
                int fracUp = Fract(Edges[j].DsCoord);
                int downMoveDown = -fracDown;
                int upMoveDown = -fracUp;
                int downMoveUp = fracDown == 0 ? 0 : CffHintState.One - fracDown;
                int upMoveUp = fracUp == 0 ? 0 : CffHintState.One - fracUp;
                int moveUp = Math.Min(downMoveUp, upMoveUp);
                int moveDown = Math.Max(downMoveDown, upMoveDown);
                bool saveEdge = false;
                int adjustment;
                if (j >= Length - 1 || Edges[j + 1].DsCoord >= unchecked(Edges[j].DsCoord + moveUp + MinCounter))
                {
                    if (i == 0 || Edges[i - 1].DsCoord <= unchecked(Edges[i].DsCoord + moveDown - MinCounter))
                    {
                        adjustment = -moveDown < moveUp ? moveDown : moveUp;
                    }
                    else
                    {
                        adjustment = moveUp;
                    }
                }
                else if (i == 0 || Edges[i - 1].DsCoord <= unchecked(Edges[i].DsCoord + moveDown - MinCounter))
                {
                    adjustment = moveDown;
                    saveEdge = moveUp < -moveDown;
                }
                else
                {
                    adjustment = 0;
                    saveEdge = true;
                }
                if (saveEdge && j < Length - 1 && !Edges[j + 1].IsLocked)
                {
                    _saved[savedCount++] = (j, moveUp - adjustment);
                }
                Edges[i].DsCoord = unchecked(Edges[i].DsCoord + adjustment);
                if (isPair)
                {
                    Edges[j].DsCoord = unchecked(Edges[j].DsCoord + adjustment);
                }
            }
            if (i > 0 && Edges[i].CsCoord != Edges[i - 1].CsCoord)
            {
                CffHint a = Edges[i], b = Edges[i - 1];
                Edges[i - 1].Scale = HintMath.Div(unchecked(a.DsCoord - b.DsCoord), unchecked(a.CsCoord - b.CsCoord));
            }
            if (isPair)
            {
                if (Edges[j].CsCoord != Edges[j - 1].CsCoord)
                {
                    CffHint a = Edges[j], b = Edges[j - 1];
                    Edges[j - 1].Scale = HintMath.Div(unchecked(a.DsCoord - b.DsCoord), unchecked(a.CsCoord - b.CsCoord));
                }
                i++;
            }
            i++;
        }
        for (int k = savedCount - 1; k >= 0; k--)
        {
            var (j, adjustment) = _saved[k];
            if (Edges[j + 1].DsCoord >= unchecked(Edges[j].DsCoord + adjustment + MinCounter))
            {
                Edges[j].DsCoord = unchecked(Edges[j].DsCoord + adjustment);
                if (Edges[j].IsPair)
                {
                    Edges[j - 1].DsCoord = unchecked(Edges[j - 1].DsCoord + adjustment);
                }
            }
        }
    }

    public void Build(CffHintState state, CffHintMask? maskArg, CffHintMap? initialMap, Span<CffStemHint> stems, int origin, bool isInitial)
    {
        int scale = state.Scale;
        const int darkenY = 0;
        if (!isInitial && initialMap is not null && !initialMap.IsValid)
        {
            initialMap.Build(state, CffHintMask.All, null, stems, origin, true);
        }
        Clear();
        CffHintMask mask = maskArg ?? CffHintMask.All;
        if (!mask.IsValid)
        {
            mask = CffHintMask.All;
        }
        if (state.DoEmBoxHints)
        {
            var bottom = new CffHint { CsCoord = IcfBottom - Epsilon };
            bottom.DsCoord = HintMath.RoundFixed(HintMath.Mul(bottom.CsCoord, scale)) - MinCounter;
            bottom.Scale = scale;
            bottom.Flags = CffHint.GhostBottom | CffHint.Locked | CffHint.Synthetic;
            var top = new CffHint { CsCoord = unchecked(IcfTop + Epsilon + state.DarkenY * 2) };
            top.DsCoord = HintMath.RoundFixed(HintMath.Mul(top.CsCoord, scale)) + MinCounter;
            top.Scale = scale;
            top.Flags = CffHint.GhostTop | CffHint.Locked | CffHint.Synthetic;
            var invalid = default(CffHint);
            Insert(bottom, invalid, initialMap);
            Insert(invalid, top, initialMap);
        }
        CffHintMask tmpMask = mask;
        for (int i = 0; i < stems.Length; i++)
        {
            if (!tmpMask.Get(i))
            {
                continue;
            }
            var bottom = default(CffHint);
            var top = default(CffHint);
            bottom.Setup(stems[i], (byte)i, origin, scale, darkenY, true);
            top.Setup(stems[i], (byte)i, origin, scale, darkenY, false);
            if (bottom.IsLocked || top.IsLocked || state.Capture(ref bottom, ref top))
            {
                Insert(bottom, top, isInitial ? null : initialMap);
                tmpMask.Clear(i);
            }
        }
        if (isInitial)
        {
            if (Length == 0 || Edges[0].CsCoord > 0 || Edges[Length - 1].CsCoord < 0)
            {
                var edge = new CffHint { Flags = CffHint.GhostBottom | CffHint.Locked | CffHint.Synthetic, Scale = scale };
                Insert(edge, default, null);
            }
        }
        else
        {
            for (int i = 0; i < stems.Length; i++)
            {
                if (!tmpMask.Get(i))
                {
                    continue;
                }
                var bottom = default(CffHint);
                var top = default(CffHint);
                bottom.Setup(stems[i], (byte)i, origin, scale, darkenY, true);
                top.Setup(stems[i], (byte)i, origin, scale, darkenY, false);
                Insert(bottom, top, initialMap);
            }
        }
        Adjust();
        if (!isInitial)
        {
            for (int e = 0; e < Length; e++)
            {
                ref CffHint edge = ref Edges[e];
                if (edge.IsSynthetic)
                {
                    continue;
                }
                ref CffStemHint stem = ref stems[edge.Index];
                if (edge.IsTop)
                {
                    stem.DsMax = edge.DsCoord;
                }
                else
                {
                    stem.DsMin = edge.DsCoord;
                }
                stem.IsUsed = true;
            }
        }
        IsValid = true;
    }
}

/// <summary>skrifa's <c>HintingSink</c>: hints y through the hint map and scales x, for an inner sink in 16.16 pixels.</summary>
internal sealed class CffHintingSink : ICffSink
{
    private CffHintState _state = null!;
    private ICffSink _sink = null!;
    private readonly CffStemHint[] _stems = new CffStemHint[CffHintMap.MaxHints];
    private int _stemCount;
    private CffHintMask _mask;
    private readonly CffHintMap _initialMap = new();
    private readonly CffHintMap _map = new();
    private readonly CffHintMap _counterMap = new();
    private bool _hasStart;
    private int _startX, _startY;
    private bool _hasPendingLine;
    private int _lineCsX, _lineCsY, _lineDsX, _lineDsY;

    public void Reset(CffHintState state, ICffSink sink)
    {
        _state = state;
        _sink = sink;
        Array.Clear(_stems);
        _stemCount = 0;
        _mask = CffHintMask.All;
        _initialMap.Reset(state.Scale);
        _map.Reset(state.Scale);
        _hasStart = false;
        _hasPendingLine = false;
    }

    public void Finish() => MaybeCloseSubpath();

    private void MaybeCloseSubpath()
    {
        bool hadStart = _hasStart, hadLine = _hasPendingLine;
        _hasStart = false;
        _hasPendingLine = false;
        if (hadStart && hadLine)
        {
            if (_startX != _lineCsX || _startY != _lineCsY)
            {
                _sink.LineTo(_lineDsX, _lineDsY);
            }
            _sink.Close();
        }
        else if (hadStart)
        {
            _sink.Close();
        }
    }

    private void FlushPendingLine()
    {
        if (_hasPendingLine)
        {
            _hasPendingLine = false;
            _sink.LineTo(_lineDsX, _lineDsY);
        }
    }

    private static int Trunc(int value) => value & ~0x3FF;

    private int Hint(int coord)
    {
        if (!_map.IsValid)
        {
            _map.Build(_state, _mask, _initialMap, _stems.AsSpan(0, _stemCount), 0, false);
        }
        return Trunc(_map.Transform(coord));
    }

    private int Scale(int coord) => Trunc(HintMath.Mul(coord, _state.Scale));

    public void HStem(int min, int max)
    {
        int index = _stemCount;
        if (index >= CffHintMap.MaxHints || _map.IsValid)
        {
            return;
        }
        ref CffStemHint stem = ref _stems[index];
        stem.Min = min;
        stem.Max = max;
        stem.IsUsed = false;
        stem.DsMin = 0;
        stem.DsMax = 0;
        _stemCount = index + 1;
    }

    public void VStem(int x, int dx)
    {
    }

    public void HintMask(ReadOnlySpan<byte> bytes)
    {
        CffHintMask mask = CffHintMask.FromBytes(bytes);
        if (!mask.Equals(_mask))
        {
            _mask = mask;
            _map.IsValid = false;
        }
    }

    public void CounterMask(ReadOnlySpan<byte> bytes)
    {
        CffHintMask mask = CffHintMask.FromBytes(bytes);
        _counterMap.Reset(_state.Scale);
        _counterMap.Build(_state, mask, _initialMap, _stems.AsSpan(0, _stemCount), 0, false);
    }

    public void ClearHints()
    {
        _stemCount = 0;
        _map.Reset(_state.Scale);
        _initialMap.Reset(_state.Scale);
        _mask = CffHintMask.All;
    }

    public void MoveTo(int x, int y)
    {
        MaybeCloseSubpath();
        _hasStart = true;
        _startX = x;
        _startY = y;
        int dx = Scale(x);
        int dy = Hint(y);
        _sink.MoveTo(dx, dy);
    }

    public void LineTo(int x, int y)
    {
        FlushPendingLine();
        int dsX = Scale(x);
        int dsY = Hint(y);
        _hasPendingLine = true;
        _lineCsX = x;
        _lineCsY = y;
        _lineDsX = dsX;
        _lineDsY = dsY;
    }

    public void CurveTo(int cx1, int cy1, int cx2, int cy2, int x, int y)
    {
        FlushPendingLine();
        int a = Scale(cx1);
        int b = Hint(cy1);
        int c = Scale(cx2);
        int d = Hint(cy2);
        int e = Scale(x);
        int f = Hint(y);
        _sink.CurveTo(a, b, c, d, e, f);
    }

    public void Close()
    {
    }
}
