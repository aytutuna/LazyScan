namespace LazyScan.Core;

/// <summary>Which way the lines of text on a page run (<see cref="FlatbedScanner.EstimateTextLayout"/>).</summary>
public enum TextAxis
{
    /// <summary>Not enough text, or no clear direction.</summary>
    Unknown,
    /// <summary>Lines run across the page, as on an upright or upside-down page.</summary>
    Horizontal,
    /// <summary>Lines run down the page: the page lies on its side.</summary>
    Vertical,
}

/// <summary>What the lines of text on a page say about how it lies.</summary>
/// <param name="Axis">Which way the lines run.</param>
/// <param name="SkewDegrees">
/// How far the lines are turned, clockwise on screen positive (the <see cref="DetectedPhotoRegion"/>
/// convention): turning the page back by this much straightens them.
/// </param>
/// <param name="Confidence">How much the best angle stands out from the others ((best − mean) / mean of the sweep).</param>
/// <param name="InkPoints">The ink pixels measured.</param>
public sealed record TextLayout(TextAxis Axis, double SkewDegrees, double Confidence, int InkPoints)
{
    /// <summary>Clear enough to straighten the page by: a direction, enough ink, a clear best angle.</summary>
    public bool IsConfident =>
        Axis != TextAxis.Unknown
        && InkPoints >= DocumentGeometry.MinInkPoints
        && Confidence >= DocumentGeometry.MinConfidence;

    public static TextLayout Nothing { get; } = new(TextAxis.Unknown, 0, 0, 0);
}

/// <summary>What told the page's angle.</summary>
public enum GeometryBasis
{
    /// <summary>The edges of the sheet against the scanner's background.</summary>
    PageEdges,
    /// <summary>The lines of text on the page.</summary>
    TextLines,
    /// <summary>
    /// The page's four corners in a photo of it (<see cref="PhotoImport"/>): the page was cut out and
    /// its perspective corrected (<see cref="PerspectiveCorrector"/>).
    /// </summary>
    Perspective,
}

/// <summary>
/// What crop and straighten did to a page, for the page strip and for undoing it. Not stored in
/// settings files.
/// </summary>
/// <param name="Cropped">The page was cut out of the scanner's background.</param>
/// <param name="AngleDegrees">The turn taken out, clockwise positive; 0 when the page was not turned.</param>
/// <param name="Basis">What the angle (or the crop) was found from.</param>
public sealed record PageGeometry(bool Cropped, double AngleDegrees, GeometryBasis Basis)
{
    /// <summary>
    /// For <see cref="GeometryBasis.Perspective"/>: the corners the page was cut out along, in the
    /// continuous pixels of its other version (the photo) as it was taken, before any turn; null for
    /// other pages and when they are not known.
    /// </summary>
    public Quad? Quad { get; init; }

    /// <summary>The page was turned.</summary>
    public bool Straightened => AngleDegrees != 0;

    /// <summary>"Cropped and straightened 2.4°", "Straightened 1.5°" or "Cropped"; "Corrected from photo" for a page taken from a photo.</summary>
    public string Caption
    {
        get
        {
            if (Basis == GeometryBasis.Perspective) return PhotoImport.CorrectedCaption;
            string angle = DocumentGeometry.AngleText(AngleDegrees);
            if (Cropped && Straightened) return Loc.T("Cropped and straightened {0}", angle);
            return Straightened ? Loc.T("Straightened {0}", angle) : Loc.T("Cropped");
        }
    }
}

/// <summary>What a page's text and turn are called, and how much text it takes to tell. The analysis itself is the Rust scanner's (<see cref="FlatbedScanner"/>).</summary>
public static class DocumentGeometry
{
    /// <summary>Fewer ink pixels than this are not enough text to tell.</summary>
    public const int MinInkPoints = 2000;
    /// <summary>The best angle stands out from the sweep by at least this ((best − mean) / mean).</summary>
    public const double MinConfidence = 0.15;

    /// <summary>"2.4°": the size of a turn, one decimal (halves rounded up).</summary>
    public static string AngleText(double degrees) =>
        Loc.Decimal(Math.Round(Math.Abs(degrees) * 10, MidpointRounding.AwayFromZero) / 10, 1, 1) + "°";
}
