namespace LazyScan.Core;

/// <summary>An edge of a page.</summary>
public enum PageEdge
{
    Left,
    Top,
    Right,
    Bottom,
}

/// <summary>What softening the spine's shadow did to a page (<see cref="ScannedPage.SpineShadow"/>; in memory only).</summary>
/// <param name="Edge">The page's edge along the spine.</param>
/// <param name="Depth">How much the shadow darkened the paper where it was deepest, 0...1 (0.3: to 70 %).</param>
/// <param name="WidthInches">How far from the edge the shadow reached.</param>
/// <param name="MaxGain">The most any pixel was brightened by (a factor, at most 2.5).</param>
/// <param name="ProtectedFraction">The share of the band along the spine left as it was because it holds a picture.</param>
public sealed record SpineShadowResult(PageEdge Edge, double Depth, double WidthInches, double MaxGain, double ProtectedFraction);

/// <summary>A page with its spine's shadow softened, and what was done.</summary>
public sealed record SpineShadowCorrection(RgbaImage Image, SpineShadowResult Result);

/// <summary>
/// The spine's shadow on a page cut from a book or magazine spread is softened by the Rust scanner
/// (<see cref="PageScanner.SoftenSpineShadow"/>): measured from the paper itself, the paper brought back to white and the text
/// kept dark, with pictures beside the spine left as they are.
/// </summary>
public static class SpineShadow
{
    /// <summary>The tooltip of "Soften spine shadow", on (<paramref name="on"/>) or off: what it does.</summary>
    public static string Hint(bool on) => Loc.T("Lightens the dark band along the spine");
}
