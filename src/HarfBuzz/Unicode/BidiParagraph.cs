using System.Buffers;
using System.Text;

namespace HarfBuzz.Unicode;

/// <summary>The base direction of a paragraph.</summary>
public enum BidiDirection : byte
{
    LeftToRight,
    RightToLeft,
    /// <summary>From the first strong character (rules P2–P3), left-to-right if there is none.</summary>
    Auto,
}

/// <summary>
/// The Unicode Bidirectional Algorithm (UAX #9) for one paragraph that is laid out as one line:
/// P2–P3, X1–X10, W1–W7, N0–N2, I1–I2 and L1, with L2 reordering. Characters removed by X9
/// (embedding controls, PDF, BN) get the level of the character before them so they stay next
/// to it when reordered. Instances reuse their buffers and are not thread-safe; use
/// <see cref="Shared"/> for a per-thread instance.
/// </summary>
public sealed class BidiParagraph
{
    /// <summary>The deepest explicit embedding level (BD2).</summary>
    public const int MaxDepth = 125;

    private const int MaxBracketPairingDepth = 63;

    [ThreadStatic]
    private static BidiParagraph? t_shared;

    private int[] _codepoints = [];
    private BidiClass[] _initial = [];
    private BidiClass[] _types = [];
    private byte[] _levels = [];
    private byte[] _explicitLevels = [];
    private int[] _matchingPdi = [];
    private int[] _matchingInitiator = [];
    private int[] _runOf = [];
    private int[] _sequence = [];
    private BidiClass[] _sequenceTypes = [];
    private int[] _runStarts = [];
    private int[] _runEnds = [];
    private byte[] _utf16Levels = [];
    private int[] _utf16ToCodepoint = [];
    private (int Open, int Close)[] _pairs = [];
    private int _length;
    private int _utf16Length;

    public static BidiParagraph Shared => t_shared ??= new BidiParagraph();

    /// <summary>The resolved paragraph embedding level: 0 for left-to-right, 1 for right-to-left.</summary>
    public byte ParagraphLevel { get; private set; }

    /// <summary>Resolved levels per code point of the last <see cref="Compute(ReadOnlySpan{int}, BidiDirection)"/>.</summary>
    public ReadOnlySpan<byte> Levels => _levels.AsSpan(0, _length);

    /// <summary>Resolved levels per UTF-16 code unit of the last <see cref="Compute(ReadOnlySpan{char}, BidiDirection)"/>.</summary>
    public ReadOnlySpan<byte> Utf16Levels => _utf16Levels.AsSpan(0, _utf16Length);

    /// <summary>True when code point <paramref name="index"/> was removed by rule X9 (it has no level of its own).</summary>
    public bool IsRemovedByX9(int index) => IsRemoved(_initial[index]);

    /// <summary>Resolves levels for UTF-16 text; both halves of a surrogate pair get the same level.</summary>
    public void Compute(ReadOnlySpan<char> text, BidiDirection direction)
    {
        Rent(ref _utf16Levels, text.Length);
        Rent(ref _utf16ToCodepoint, text.Length);
        int count = 0;
        Span<int> cps = Rent(ref _codepoints, text.Length);
        for (int i = 0; i < text.Length;)
        {
            if (Rune.DecodeFromUtf16(text[i..], out Rune rune, out int consumed) != OperationStatus.Done)
            {
                rune = Rune.ReplacementChar;
                consumed = 1;
            }
            for (int k = 0; k < consumed; k++)
            {
                _utf16ToCodepoint[i + k] = count;
            }
            cps[count++] = rune.Value;
            i += consumed;
        }
        ComputeCore(count, direction);
        _utf16Length = text.Length;
        for (int i = 0; i < text.Length; i++)
        {
            _utf16Levels[i] = _levels[_utf16ToCodepoint[i]];
        }
    }

    /// <summary>Resolves levels for a paragraph of code points.</summary>
    public void Compute(ReadOnlySpan<int> codepoints, BidiDirection direction)
    {
        codepoints.CopyTo(Rent(ref _codepoints, codepoints.Length));
        ComputeCore(codepoints.Length, direction);
        _utf16Length = 0;
    }

    /// <summary>
    /// Rule L2: writes into <paramref name="order"/> the logical index shown at each visual
    /// position for the given levels (one entry per level).
    /// </summary>
    public static void ReorderVisual(ReadOnlySpan<byte> levels, Span<int> order)
    {
        int n = levels.Length;
        int max = 0;
        int minOdd = int.MaxValue;
        for (int i = 0; i < n; i++)
        {
            order[i] = i;
            int l = levels[i];
            max = Math.Max(max, l);
            if ((l & 1) != 0)
            {
                minOdd = Math.Min(minOdd, l);
            }
        }
        for (int level = max; level >= minOdd; level--)
        {
            for (int i = 0; i < n;)
            {
                if (levels[order[i]] < level)
                {
                    i++;
                    continue;
                }
                int start = i;
                while (i < n && levels[order[i]] >= level)
                {
                    i++;
                }
                order[start..i].Reverse();
            }
        }
    }

    private void ComputeCore(int n, BidiDirection direction)
    {
        _length = n;
        Span<int> cps = _codepoints.AsSpan(0, n);
        Span<BidiClass> initial = Rent(ref _initial, n);
        Span<BidiClass> types = Rent(ref _types, n);
        Rent(ref _levels, n);
        for (int i = 0; i < n; i++)
        {
            initial[i] = UnicodeProperties.GetBidiClass(cps[i]);
        }
        initial.CopyTo(types);
        MatchIsolates(n);

        // P2–P3.
        ParagraphLevel = direction switch
        {
            BidiDirection.LeftToRight => 0,
            BidiDirection.RightToLeft => 1,
            BidiDirection.Auto => FirstStrongIsRtl(0, n) ? (byte)1 : (byte)0,
        };
        if (n == 0)
        {
            return;
        }

        ResolveExplicit(n);
        // sos and eos come from the explicit levels, before earlier sequences resolve theirs.
        _levels.AsSpan(0, n).CopyTo(Rent(ref _explicitLevels, n));
        ResolveSequences(n);
        AssignRemovedLevels(n);
        ApplyL1(n);
    }

    private static bool IsRemoved(BidiClass c) => c is BidiClass.RLE or BidiClass.LRE or BidiClass.RLO or BidiClass.LRO or BidiClass.PDF or BidiClass.BN;

    private static bool IsIsolateInitiator(BidiClass c) => c is BidiClass.LRI or BidiClass.RLI or BidiClass.FSI;

    private static bool IsNeutralOrIsolate(BidiClass c) =>
        c is BidiClass.B or BidiClass.S or BidiClass.WS or BidiClass.ON or BidiClass.LRI or BidiClass.RLI or BidiClass.FSI or BidiClass.PDI;

    /// <summary>BD9: pairs each isolate initiator with its matching PDI.</summary>
    private void MatchIsolates(int n)
    {
        Span<int> pdi = Rent(ref _matchingPdi, n);
        Span<int> initiator = Rent(ref _matchingInitiator, n);
        pdi.Fill(-1);
        initiator.Fill(-1);
        // The stack of open initiators reuses _runOf, which is not needed yet.
        Span<int> stack = Rent(ref _runOf, n);
        int depth = 0;
        for (int i = 0; i < n; i++)
        {
            BidiClass c = _initial[i];
            if (IsIsolateInitiator(c))
            {
                stack[depth++] = i;
            }
            else if (c == BidiClass.PDI && depth > 0)
            {
                int open = stack[--depth];
                pdi[open] = i;
                initiator[i] = open;
            }
            else if (c == BidiClass.B)
            {
                depth = 0;
            }
        }
    }

    /// <summary>P2: whether the first strong character in [start, end), skipping isolates, is R or AL.</summary>
    private bool FirstStrongIsRtl(int start, int end)
    {
        for (int i = start; i < end; i++)
        {
            switch (_initial[i])
            {
                case BidiClass.L:
                    return false;
                case BidiClass.R or BidiClass.AL:
                    return true;
                case BidiClass.LRI or BidiClass.RLI or BidiClass.FSI:
                    int match = _matchingPdi[i];
                    if (match < 0)
                    {
                        return false;
                    }
                    i = match;
                    break;
                case BidiClass.B:
                    return false;
                default:
                    break;
            }
        }
        return false;
    }

    private enum Override : byte
    {
        Neutral,
        LeftToRight,
        RightToLeft,
    }

    /// <summary>X1–X8: explicit levels and directions.</summary>
    private void ResolveExplicit(int n)
    {
        Span<byte> stackLevel = stackalloc byte[MaxDepth + 2];
        Span<Override> stackOverride = stackalloc Override[MaxDepth + 2];
        Span<bool> stackIsolate = stackalloc bool[MaxDepth + 2];
        stackLevel[0] = ParagraphLevel;
        stackOverride[0] = Override.Neutral;
        stackIsolate[0] = false;
        int depth = 1;
        int overflowIsolates = 0;
        int overflowEmbeddings = 0;
        int validIsolates = 0;
        Span<BidiClass> types = _types.AsSpan(0, n);
        Span<byte> levels = _levels.AsSpan(0, n);

        for (int i = 0; i < n; i++)
        {
            BidiClass c = _initial[i];
            byte current = stackLevel[depth - 1];
            switch (c)
            {
                case BidiClass.RLE or BidiClass.LRE or BidiClass.RLO or BidiClass.LRO:
                {
                    bool rtl = c is BidiClass.RLE or BidiClass.RLO;
                    int next = rtl ? (current + 1) | 1 : (current + 2) & ~1;
                    if (next <= MaxDepth && overflowIsolates == 0 && overflowEmbeddings == 0)
                    {
                        stackLevel[depth] = (byte)next;
                        stackOverride[depth] = c switch
                        {
                            BidiClass.RLO => Override.RightToLeft,
                            BidiClass.LRO => Override.LeftToRight,
                            _ => Override.Neutral,
                        };
                        stackIsolate[depth] = false;
                        depth++;
                    }
                    else if (overflowIsolates == 0)
                    {
                        overflowEmbeddings++;
                    }
                    levels[i] = current;
                    break;
                }
                case BidiClass.RLI or BidiClass.LRI or BidiClass.FSI:
                {
                    levels[i] = current;
                    ApplyOverride(ref types[i], stackOverride[depth - 1]);
                    bool rtl = c == BidiClass.RLI
                        || (c == BidiClass.FSI && FirstStrongIsRtl(i + 1, _matchingPdi[i] < 0 ? n : _matchingPdi[i]));
                    int next = rtl ? (current + 1) | 1 : (current + 2) & ~1;
                    if (next <= MaxDepth && overflowIsolates == 0 && overflowEmbeddings == 0)
                    {
                        validIsolates++;
                        stackLevel[depth] = (byte)next;
                        stackOverride[depth] = Override.Neutral;
                        stackIsolate[depth] = true;
                        depth++;
                    }
                    else
                    {
                        overflowIsolates++;
                    }
                    break;
                }
                case BidiClass.PDI:
                    if (overflowIsolates > 0)
                    {
                        overflowIsolates--;
                    }
                    else if (validIsolates > 0)
                    {
                        overflowEmbeddings = 0;
                        while (!stackIsolate[depth - 1])
                        {
                            depth--;
                        }
                        depth--;
                        validIsolates--;
                    }
                    levels[i] = stackLevel[depth - 1];
                    ApplyOverride(ref types[i], stackOverride[depth - 1]);
                    break;
                case BidiClass.PDF:
                    if (overflowIsolates == 0)
                    {
                        if (overflowEmbeddings > 0)
                        {
                            overflowEmbeddings--;
                        }
                        else if (!stackIsolate[depth - 1] && depth >= 2)
                        {
                            depth--;
                        }
                    }
                    levels[i] = current;
                    break;
                case BidiClass.B:
                    levels[i] = ParagraphLevel;
                    break;
                case BidiClass.BN:
                    levels[i] = current;
                    break;
                default:
                    levels[i] = current;
                    ApplyOverride(ref types[i], stackOverride[depth - 1]);
                    break;
            }
        }
    }

    private static void ApplyOverride(ref BidiClass type, Override value)
    {
        switch (value)
        {
            case Override.Neutral:
                break;
            case Override.LeftToRight:
                type = BidiClass.L;
                break;
            case Override.RightToLeft:
                type = BidiClass.R;
                break;
        }
    }

    /// <summary>X10: builds isolating run sequences and resolves each one (W1–I2).</summary>
    private void ResolveSequences(int n)
    {
        // Level runs over the characters X9 keeps.
        Span<int> runOf = Rent(ref _runOf, n);
        Span<int> runStarts = Rent(ref _runStarts, n);
        Span<int> runEnds = Rent(ref _runEnds, n);
        int runCount = 0;
        int previous = -1;
        for (int i = 0; i < n; i++)
        {
            if (IsRemoved(_initial[i]))
            {
                runOf[i] = -1;
                continue;
            }
            if (previous < 0 || _levels[previous] != _levels[i])
            {
                runStarts[runCount] = i;
                runCount++;
            }
            runEnds[runCount - 1] = i;
            runOf[i] = runCount - 1;
            previous = i;
        }

        Span<int> sequence = Rent(ref _sequence, n);
        Rent(ref _sequenceTypes, n);
        for (int r = 0; r < runCount; r++)
        {
            int first = runStarts[r];
            if (_initial[first] == BidiClass.PDI && _matchingInitiator[first] >= 0)
            {
                // Continues the sequence of its initiator.
                continue;
            }
            int m = 0;
            int run = r;
            while (true)
            {
                for (int i = runStarts[run]; i <= runEnds[run]; i++)
                {
                    if (runOf[i] == run)
                    {
                        sequence[m++] = i;
                    }
                }
                int last = runEnds[run];
                int pdi = IsIsolateInitiator(_initial[last]) ? _matchingPdi[last] : -1;
                if (pdi < 0 || runOf[pdi] < 0)
                {
                    break;
                }
                run = runOf[pdi];
            }
            ResolveSequence(sequence[..m], n);
        }
    }

    private void ResolveSequence(ReadOnlySpan<int> indices, int n)
    {
        int m = indices.Length;
        Span<BidiClass> t = _sequenceTypes.AsSpan(0, m);
        for (int k = 0; k < m; k++)
        {
            t[k] = _types[indices[k]];
        }
        byte level = _levels[indices[0]];

        int before = indices[0] - 1;
        while (before >= 0 && IsRemoved(_initial[before]))
        {
            before--;
        }
        byte beforeLevel = before >= 0 ? _explicitLevels[before] : ParagraphLevel;
        int lastIndex = indices[m - 1];
        byte afterLevel;
        if (IsIsolateInitiator(_initial[lastIndex]))
        {
            afterLevel = ParagraphLevel;
        }
        else
        {
            int after = lastIndex + 1;
            while (after < n && IsRemoved(_initial[after]))
            {
                after++;
            }
            afterLevel = after < n ? _explicitLevels[after] : ParagraphLevel;
        }
        BidiClass sos = (Math.Max(level, beforeLevel) & 1) != 0 ? BidiClass.R : BidiClass.L;
        BidiClass eos = (Math.Max(level, afterLevel) & 1) != 0 ? BidiClass.R : BidiClass.L;
        BidiClass embedding = (level & 1) != 0 ? BidiClass.R : BidiClass.L;

        // W1.
        for (int k = 0; k < m; k++)
        {
            if (t[k] == BidiClass.NSM)
            {
                t[k] = k == 0 ? sos : t[k - 1] is BidiClass.LRI or BidiClass.RLI or BidiClass.FSI or BidiClass.PDI ? BidiClass.ON : t[k - 1];
            }
        }
        // W2, W3.
        BidiClass lastStrong = sos;
        for (int k = 0; k < m; k++)
        {
            switch (t[k])
            {
                case BidiClass.L or BidiClass.R or BidiClass.AL:
                    lastStrong = t[k];
                    break;
                case BidiClass.EN when lastStrong == BidiClass.AL:
                    t[k] = BidiClass.AN;
                    break;
                default:
                    break;
            }
        }
        for (int k = 0; k < m; k++)
        {
            if (t[k] == BidiClass.AL)
            {
                t[k] = BidiClass.R;
            }
        }
        // W4.
        for (int k = 1; k + 1 < m; k++)
        {
            if (t[k] == BidiClass.ES && t[k - 1] == BidiClass.EN && t[k + 1] == BidiClass.EN)
            {
                t[k] = BidiClass.EN;
            }
            else if (t[k] == BidiClass.CS && t[k - 1] == t[k + 1] && t[k - 1] is BidiClass.EN or BidiClass.AN)
            {
                t[k] = t[k - 1];
            }
        }
        // W5.
        for (int k = 0; k < m;)
        {
            if (t[k] != BidiClass.ET)
            {
                k++;
                continue;
            }
            int e = k;
            while (e < m && t[e] == BidiClass.ET)
            {
                e++;
            }
            if ((k > 0 && t[k - 1] == BidiClass.EN) || (e < m && t[e] == BidiClass.EN))
            {
                t[k..e].Fill(BidiClass.EN);
            }
            k = e;
        }
        // W6.
        for (int k = 0; k < m; k++)
        {
            if (t[k] is BidiClass.ES or BidiClass.ET or BidiClass.CS)
            {
                t[k] = BidiClass.ON;
            }
        }
        // W7.
        lastStrong = sos;
        for (int k = 0; k < m; k++)
        {
            if (t[k] is BidiClass.L or BidiClass.R)
            {
                lastStrong = t[k];
            }
            else if (t[k] == BidiClass.EN && lastStrong == BidiClass.L)
            {
                t[k] = BidiClass.L;
            }
        }

        ResolveBrackets(indices, t, sos, embedding);

        // N1, N2.
        for (int k = 0; k < m;)
        {
            if (!IsNeutralOrIsolate(t[k]))
            {
                k++;
                continue;
            }
            int e = k;
            while (e < m && IsNeutralOrIsolate(t[e]))
            {
                e++;
            }
            BidiClass leading = k == 0 ? sos : StrongForNeutrals(t[k - 1]);
            BidiClass trailing = e == m ? eos : StrongForNeutrals(t[e]);
            t[k..e].Fill(leading == trailing ? leading : embedding);
            k = e;
        }

        // I1, I2.
        for (int k = 0; k < m; k++)
        {
            int i = indices[k];
            int l = _levels[i];
            _types[i] = t[k];
            if ((l & 1) == 0)
            {
                l += t[k] switch
                {
                    BidiClass.R => 1,
                    BidiClass.AN or BidiClass.EN => 2,
                    _ => 0,
                };
            }
            else if (t[k] is BidiClass.L or BidiClass.EN or BidiClass.AN)
            {
                l++;
            }
            _levels[i] = (byte)l;
        }
    }

    private static BidiClass StrongForNeutrals(BidiClass c) => c is BidiClass.EN or BidiClass.AN ? BidiClass.R : c;

    private static int CanonicalBracket(int cp) => cp switch
    {
        0x2329 => 0x3008,
        0x232A => 0x3009,
        _ => cp,
    };

    /// <summary>BD16 and N0: paired brackets take the direction of their content or context.</summary>
    private void ResolveBrackets(ReadOnlySpan<int> indices, Span<BidiClass> t, BidiClass sos, BidiClass embedding)
    {
        int m = indices.Length;
        Span<int> openPair = stackalloc int[MaxBracketPairingDepth];
        Span<int> openPos = stackalloc int[MaxBracketPairingDepth];
        int depth = 0;
        int pairCount = 0;
        for (int k = 0; k < m; k++)
        {
            if (t[k] != BidiClass.ON)
            {
                continue;
            }
            int cp = _codepoints[indices[k]];
            BidiBracketType type = UnicodeProperties.GetPairedBracket(cp, out int pair);
            if (type == BidiBracketType.Open)
            {
                if (depth == MaxBracketPairingDepth)
                {
                    break;
                }
                openPair[depth] = CanonicalBracket(pair);
                openPos[depth] = k;
                depth++;
            }
            else if (type == BidiBracketType.Close)
            {
                int canonical = CanonicalBracket(cp);
                for (int s = depth - 1; s >= 0; s--)
                {
                    if (openPair[s] == canonical)
                    {
                        if (_pairs.Length <= pairCount)
                        {
                            Array.Resize(ref _pairs, Math.Max(8, _pairs.Length * 2));
                        }
                        _pairs[pairCount++] = (openPos[s], k);
                        depth = s;
                        break;
                    }
                }
            }
        }
        if (pairCount == 0)
        {
            return;
        }
        Span<(int Open, int Close)> pairs = _pairs.AsSpan(0, pairCount);
        pairs.Sort(static (a, b) => a.Open.CompareTo(b.Open));

        BidiClass opposite = embedding == BidiClass.L ? BidiClass.R : BidiClass.L;
        foreach ((int open, int close) in pairs)
        {
            bool foundEmbedding = false;
            bool foundOpposite = false;
            for (int k = open + 1; k < close; k++)
            {
                BidiClass strong = StrongForBrackets(t[k]);
                if (strong == embedding)
                {
                    foundEmbedding = true;
                    break;
                }
                if (strong == opposite)
                {
                    foundOpposite = true;
                }
            }
            BidiClass resolved;
            if (foundEmbedding)
            {
                resolved = embedding;
            }
            else if (foundOpposite)
            {
                BidiClass context = sos;
                for (int k = open - 1; k >= 0; k--)
                {
                    BidiClass strong = StrongForBrackets(t[k]);
                    if (strong is BidiClass.L or BidiClass.R)
                    {
                        context = strong;
                        break;
                    }
                }
                resolved = context == opposite ? opposite : embedding;
            }
            else
            {
                continue;
            }
            SetBracket(indices, t, open, resolved);
            SetBracket(indices, t, close, resolved);
        }
    }

    private void SetBracket(ReadOnlySpan<int> indices, Span<BidiClass> t, int k, BidiClass value)
    {
        t[k] = value;
        for (int j = k + 1; j < indices.Length && _initial[indices[j]] == BidiClass.NSM; j++)
        {
            t[j] = value;
        }
    }

    private static BidiClass StrongForBrackets(BidiClass c) => c switch
    {
        BidiClass.L => BidiClass.L,
        BidiClass.R or BidiClass.EN or BidiClass.AN => BidiClass.R,
        _ => BidiClass.ON,
    };

    /// <summary>Characters removed by X9 take the level of the character before them.</summary>
    private void AssignRemovedLevels(int n)
    {
        byte previous = ParagraphLevel;
        for (int i = 0; i < n; i++)
        {
            if (IsRemoved(_initial[i]))
            {
                _levels[i] = previous;
            }
            else
            {
                previous = _levels[i];
            }
        }
    }

    /// <summary>L1 for the whole paragraph as one line.</summary>
    private void ApplyL1(int n)
    {
        bool trailing = true;
        for (int i = n - 1; i >= 0; i--)
        {
            BidiClass c = _initial[i];
            if (c is BidiClass.S or BidiClass.B)
            {
                _levels[i] = ParagraphLevel;
                trailing = true;
            }
            else if (trailing && (c is BidiClass.WS or BidiClass.LRI or BidiClass.RLI or BidiClass.FSI or BidiClass.PDI || IsRemoved(c)))
            {
                _levels[i] = ParagraphLevel;
            }
            else
            {
                trailing = false;
            }
        }
    }

    private static Span<T> Rent<T>(ref T[] buffer, int length)
    {
        if (buffer.Length < length)
        {
            buffer = new T[Math.Max(length, Math.Max(16, buffer.Length * 2))];
        }
        return buffer.AsSpan(0, length);
    }
}
