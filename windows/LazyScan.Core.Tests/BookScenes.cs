namespace LazyScan.Core.Tests;

/// <summary>
/// The spreads for the book vectors (Tests/Fixtures/Book/book-csharp.json, made from the C# gutter search, cut and split of
/// LazyScan main 516caeef): the synthetic spreads of <see cref="TestPages"/>, at 100 dpi except the first, enlarged to 300.
/// </summary>
internal static class BookScenes
{
    public static readonly string[] Names =
    [
        "shadow-300", "shadow", "margin", "blank-facing", "stacked", "title-with-shadow", "title-without-shadow",
        "single-page", "folded-letter", "beside-empty-glass",
    ];

    public static int Dpi(string name) => name == "shadow-300" ? 300 : 100;

    public static RgbaImage Scene(string name) => name switch
    {
        "shadow-300" => TestPages.Enlarged(TestPages.ShadowSpread(), 3),
        "shadow" => TestPages.Enlarged(TestPages.ShadowSpread(), 1),
        "margin" => TestPages.Enlarged(TestPages.MarginSpread(), 1),
        "blank-facing" => TestPages.Enlarged(TestPages.BlankFacingSpread(), 1),
        "stacked" => TestPages.Enlarged(TestPages.QuarterTurned(TestPages.ShadowSpread()), 1),
        "title-with-shadow" => TestPages.Enlarged(TestPages.TitleFacingText(250), 1),
        "title-without-shadow" => TestPages.Enlarged(TestPages.TitleFacingText(0), 1),
        "single-page" => TestPages.Enlarged(TestPages.SinglePageAcross(), 1),
        "folded-letter" => TestPages.Enlarged(TestPages.FoldedLetter(), 1),
        "beside-empty-glass" => TestPages.Enlarged(TestPages.PageBesideEmptyGlass(), 1),
        _ => throw new ArgumentException(name),
    };
}
