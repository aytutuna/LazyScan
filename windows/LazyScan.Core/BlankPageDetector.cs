namespace LazyScan.Core;

/// <summary>What <see cref="PageScanner.AnalyzeBlank"/> looks for.</summary>
public sealed record BlankPageOptions
{
    /// <summary>How much may be on the page for it to count as blank.</summary>
    public BlankSensitivity Sensitivity { get; init; } = BlankSensitivity.Medium;

    /// <summary>
    /// The band along every edge that is not looked at: edge shadows and staples live there. Punched holes reach past it
    /// and are left out too. Pages whose short side is under 2.5 in use 15 % of it instead.
    /// </summary>
    public double MarginInches { get; init; } = BlankPageDetector.MarginInches;
}

/// <summary>What the blank-page check found on a page.</summary>
/// <param name="InkCoverage">Share of the area looked at covered by marks larger than dust (0...1).</param>
/// <param name="InkComponents">Marks larger than dust.</param>
/// <param name="HasLargeDarkArea">
/// A photo, a dark block or a dark band covers part of the page: such a page is never blank.
/// </param>
/// <param name="IsBlank">The page counts as blank at the sensitivity it was checked with.</param>
public sealed record BlankPageResult(double InkCoverage, int InkComponents, bool HasLargeDarkArea, bool IsBlank)
{
    /// <summary>Whether the page counts as blank at <paramref name="sensitivity"/>.</summary>
    public bool IsBlankAt(BlankSensitivity sensitivity) =>
        !HasLargeDarkArea && InkCoverage < BlankPageDetector.Threshold(sensitivity);
}

/// <summary>
/// Tells blank pages (the empty back of a one-sided sheet in a two-sided scan, a separator left in the stack) from pages with
/// something on them; the check is the Rust scanner's (<see cref="PageScanner.AnalyzeBlank"/>). The decision only flags a page: the
/// app leaves flagged pages out at save time, and the user can keep any of them (<see cref="PageFilter"/>).
/// </summary>
public static class BlankPageDetector
{
    /// <summary>Edge band left out on normal pages, in inches.</summary>
    public const double MarginInches = 0.3;

    /// <summary>
    /// The largest ink coverage a blank page may have: Low 0.008 %, Medium 0.024 %, High 0.08 %. A
    /// lone page number (about 0.01 %) is blank at Medium; one line of text or a signature (about
    /// 0.12 % and more) is never blank.
    /// </summary>
    public static double Threshold(BlankSensitivity sensitivity) => sensitivity switch
    {
        BlankSensitivity.Low => 0.00008,
        BlankSensitivity.High => 0.0008,
        _ => 0.00024,
    };
}
