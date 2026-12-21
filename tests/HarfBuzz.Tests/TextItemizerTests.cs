using HarfBuzz.Unicode;

namespace HarfBuzz.Tests;

public sealed class TextItemizerTests
{
    private static (int Start, int Length, string Script, int Level)[] Itemize(string text, BidiDirection direction = BidiDirection.Auto) =>
        [.. new TextItemizer().Itemize(text, direction).ToArray().Select(i => (i.Start, i.Length, i.Script.ToString(), (int)i.BidiLevel))];

    [Fact]
    public void LatinIsOneRun() => Assert.Equal([(0, 11, "Latn", 0)], Itemize("Hello, 123!"));

    [Fact]
    public void LeadingCommonTakesTheFirstScript() => Assert.Equal([(0, 7, "Cyrl", 0)], Itemize("12 Мир!"));

    [Fact]
    public void HebrewInsideLatinSplitsByLevelAndScript() => Assert.Equal(
        [(0, 4, "Latn", 0), (4, 4, "Hebr", 1), (8, 1, "Hebr", 0), (9, 3, "Latn", 0)],
        Itemize("abc שלום def"));

    [Fact]
    public void DigitsInArabicKeepArabicScriptAtAnEvenLevel()
    {
        var items = Itemize("عدد 123");
        Assert.Equal([(0, 4, "Arab", 1), (4, 3, "Arab", 2)], items);
    }

    [Fact]
    public void BracketsTakeTheScriptOfTheOpeningBracket()
    {
        Assert.Equal([(0, 5, "Cyrl", 0)], Itemize("(абв)"));
        // The closing parenthesis goes with the Latin opening one, not the Greek inside.
        Assert.Equal([(0, 3, "Latn", 0), (3, 2, "Grek", 0), (5, 1, "Latn", 0)], Itemize("ab(αβ)"));
    }

    [Fact]
    public void SurrogatePairsAreNotSplit()
    {
        var items = Itemize("a😀b");
        Assert.Single(items);
        Assert.Equal(4, items[0].Length);
    }

    [Fact]
    public void ReorderVisualPutsRightToLeftRunsInReverse()
    {
        var itemizer = new TextItemizer();
        TextItem[] items = itemizer.Itemize("abc שלום עולם def").ToArray();
        Span<int> order = stackalloc int[items.Length];
        TextItemizer.ReorderVisual(items, order);
        string visual = string.Join("|", order.ToArray().Select(i => "abc שלום עולם def".Substring(items[i].Start, items[i].Length)));
        // The Hebrew words (one level-1 run including the space between them) stay one run.
        Assert.Equal("abc |שלום עולם| |def", visual);
    }

    [Fact]
    public void RightToLeftParagraph()
    {
        var itemizer = new TextItemizer();
        itemizer.Itemize("hello", BidiDirection.RightToLeft);
        Assert.Equal(1, itemizer.ParagraphLevel);
        Assert.Equal(2, itemizer.Items[0].BidiLevel);
    }
}
