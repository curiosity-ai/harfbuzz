using System.Buffers;
using System.Text;

namespace HarfBuzz.Unicode;

/// <summary>
/// A run of UTF-16 text with one script and one bidi embedding level, in logical order.
/// Shape it with <see cref="Direction"/> and <see cref="Script"/>.
/// </summary>
public readonly record struct TextItem(int Start, int Length, Script Script, byte BidiLevel)
{
    public int End => Start + Length;

    public bool IsRightToLeft => (BidiLevel & 1) != 0;

    public Direction Direction => IsRightToLeft ? Direction.RightToLeft : Direction.LeftToRight;
}

/// <summary>
/// Splits a paragraph into runs that can each be shaped with one direction and script: bidi
/// levels from <see cref="BidiParagraph"/> (UAX #9) and the Script property (UAX #24) with
/// Common and Inherited characters resolved to the surrounding script, paired brackets taking
/// the script of their opening bracket (as ICU's and Pango's script itemizers do). Instances
/// reuse their buffers and are not thread-safe; use <see cref="Shared"/> for a per-thread instance.
/// </summary>
public sealed class TextItemizer
{
    private const int MaxBracketDepth = 64;

    [ThreadStatic]
    private static TextItemizer? t_shared;

    private readonly BidiParagraph _bidi = new();
    private TextItem[] _items = [];
    private UnicodeScript[] _scripts = [];
    private int _count;

    public static TextItemizer Shared => t_shared ??= new TextItemizer();

    /// <summary>The paragraph level of the last call: 0 for left-to-right, 1 for right-to-left.</summary>
    public byte ParagraphLevel => _bidi.ParagraphLevel;

    /// <summary>The runs of the last <see cref="Itemize"/> call.</summary>
    public ReadOnlySpan<TextItem> Items => _items.AsSpan(0, _count);

    /// <summary>Resolved bidi level of every UTF-16 code unit of the last call.</summary>
    public ReadOnlySpan<byte> Levels => _bidi.Utf16Levels;

    /// <summary>
    /// Itemizes <paramref name="text"/> (one paragraph, no line breaks expected). Runs are in
    /// logical order and cover the text; the returned span is valid until the next call.
    /// </summary>
    public ReadOnlySpan<TextItem> Itemize(ReadOnlySpan<char> text, BidiDirection direction = BidiDirection.Auto)
    {
        _count = 0;
        if (text.IsEmpty)
        {
            _bidi.Compute(text, direction);
            return default;
        }
        _bidi.Compute(text, direction);
        ResolveScripts(text);
        ReadOnlySpan<byte> levels = _bidi.Utf16Levels;
        UnicodeScript[] scripts = _scripts;
        int start = 0;
        for (int i = 1; i <= text.Length; i++)
        {
            if (i == text.Length || levels[i] != levels[start] || scripts[i] != scripts[start])
            {
                // Never split a surrogate pair (both halves carry the same level and script).
                Add(new TextItem(start, i - start, Script.FromUnicode(scripts[start]), levels[start]));
                start = i;
            }
        }
        return Items;
    }

    /// <summary>
    /// Rule L2 over runs: writes into <paramref name="visualOrder"/> the index of the item shown at
    /// each visual position, left to right.
    /// </summary>
    public static void ReorderVisual(ReadOnlySpan<TextItem> items, Span<int> visualOrder)
    {
        byte[]? rented = null;
        Span<byte> levels = items.Length <= 256 ? stackalloc byte[items.Length] : (rented = ArrayPool<byte>.Shared.Rent(items.Length));
        levels = levels[..items.Length];
        for (int i = 0; i < items.Length; i++)
        {
            levels[i] = items[i].BidiLevel;
        }
        BidiParagraph.ReorderVisual(levels, visualOrder[..items.Length]);
        if (rented is not null)
        {
            ArrayPool<byte>.Shared.Return(rented);
        }
    }

    private void Add(TextItem item)
    {
        if (_count == _items.Length)
        {
            Array.Resize(ref _items, Math.Max(8, _items.Length * 2));
        }
        _items[_count++] = item;
    }

    /// <summary>Writes the resolved script of every UTF-16 code unit into <see cref="_scripts"/>.</summary>
    private void ResolveScripts(ReadOnlySpan<char> text)
    {
        if (_scripts.Length < text.Length)
        {
            _scripts = new UnicodeScript[Math.Max(text.Length, _scripts.Length * 2)];
        }
        UnicodeScript[] scripts = _scripts;
        Span<int> openPairs = stackalloc int[MaxBracketDepth];
        Span<UnicodeScript> openScripts = stackalloc UnicodeScript[MaxBracketDepth];
        int depth = 0;
        int runStart = 0;
        UnicodeScript current = UnicodeScript.Common;
        for (int i = 0; i < text.Length;)
        {
            if (Rune.DecodeFromUtf16(text[i..], out Rune rune, out int consumed) != OperationStatus.Done)
            {
                rune = Rune.ReplacementChar;
                consumed = 1;
            }
            int cp = rune.Value;
            UnicodeScript sc = UnicodeProperties.GetScript(cp);
            if (sc is UnicodeScript.Common or UnicodeScript.Inherited or UnicodeScript.Unknown)
            {
                sc = current;
                BidiBracketType bracket = UnicodeProperties.GetPairedBracket(cp, out int pair);
                if (bracket == BidiBracketType.Open)
                {
                    if (depth < MaxBracketDepth)
                    {
                        openPairs[depth] = pair;
                        openScripts[depth] = current;
                        depth++;
                    }
                }
                else if (bracket == BidiBracketType.Close)
                {
                    // Pop to the matching opening bracket; the closing one takes its script.
                    int k = depth - 1;
                    while (k >= 0 && openPairs[k] != cp && !(IsAngleBracketPair(openPairs[k], cp)))
                    {
                        k--;
                    }
                    if (k >= 0)
                    {
                        sc = openScripts[k];
                        depth = k;
                    }
                }
            }
            else if (current == UnicodeScript.Common)
            {
                // The first real script: everything before it in this run takes it too.
                current = sc;
                scripts.AsSpan(runStart, i - runStart).Fill(sc);
                for (int k = 0; k < depth; k++)
                {
                    if (openScripts[k] == UnicodeScript.Common)
                    {
                        openScripts[k] = sc;
                    }
                }
            }
            else if (sc != current)
            {
                current = sc;
                runStart = i;
            }
            scripts.AsSpan(i, consumed).Fill(sc);
            i += consumed;
        }
    }

    // U+2329/U+232A and U+3008/U+3009 are canonically equivalent bracket pairs (BD16).
    private static bool IsAngleBracketPair(int open, int close) =>
        (open == 0x232A && close == 0x3009) || (open == 0x3009 && close == 0x232A);
}
