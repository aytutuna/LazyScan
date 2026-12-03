namespace LazyScan.Core;

// Twin of Sources/LazyScanKit/Pipeline/PerspectiveCorrector.swift: + − × ÷ and square roots
// on doubles in the same order, so the same quad gives the same shape on both platforms.

/// <summary>The shape of the sheet a quad shows, worked out from the photo (<see cref="PerspectiveCorrector.EstimateAspect(Quad, double, double)"/>).</summary>
/// <param name="WidthOverHeight">The sheet's width (top edge) over its height (left edge), as it lies in the photo.</param>
/// <param name="FocalLength">
/// The camera's focal length in pixels that explains the quad, when the quad says (a sheet seen
/// at an angle); null when it does not (seen straight on, or the quad fits no camera centered on
/// the photo), and the shape then comes from the edge lengths.
/// </param>
public readonly record struct AspectEstimate(double WidthOverHeight, double? FocalLength)
{
    /// <summary>The long side over the short side (at least 1).</summary>
    public double LongOverShort => WidthOverHeight >= 1 ? WidthOverHeight : 1 / WidthOverHeight;
}

/// <summary>A known sheet whose shape matched (<see cref="PerspectiveCorrector.MatchPaper"/>).</summary>
/// <param name="Size">The size taken for the match. A4 stands for every √2 sheet (A4, A5, A6).</param>
/// <param name="LongOverShort">That size's long side over its short side.</param>
public sealed record PaperMatch(PaperSize Size, double LongOverShort);

/// <summary>
/// What the app works out about a page's shape from the quad it was outlined with: the sheet's aspect as the camera saw it
/// (<see cref="EstimateAspect(Quad, double, double)"/>) and the known paper size it matches (<see cref="MatchPaper"/>). The cut itself
/// is the Rust scanner's (<see cref="PageScanner.Warp"/>).
/// </summary>
public static class PerspectiveCorrector
{
    /// <summary>A shape matches a known size when the long-over-short ratios differ by at most this share (3 %).</summary>
    public const double PaperAspectTolerance = 0.03;
    /// <summary>The resolution taken for a page whose size is unknown.</summary>
    public const double NominalDpi = 200;
    /// <summary>A focal length explains a quad only between these multiples of the photo's diagonal…</summary>
    public const double MinFocalDiagonals = 0.3;
    /// <summary>…and this many.</summary>
    public const double MaxFocalDiagonals = 4.0;
    /// <summary>The output's long side is at most this many times the photo's diagonal (a corner dragged far outside the photo)…</summary>
    public const double MaxPhotoDiagonals = 2.0;
    /// <summary>
    /// …and at most this many pixels, so that any output's RGBA bytes fit in one array (23170² × 4
    /// is less than <see cref="Array.MaxLength"/>).
    /// </summary>
    public const int MaxOutputSide = 23170;

    /// <summary>The sizes a camera page is matched against, in this order (the nearest wins).</summary>
    public static IReadOnlyList<PaperSize> MatchedSizes { get; } = [PaperSize.A4, PaperSize.Letter, PaperSize.Legal, PaperSize.IdCard];

    /// <summary>The sizes a page of a document is made at: <see cref="MatchedSizes"/> without the card, which a sheet such as half letter (1.545) is nearer to than to Legal.</summary>
    public static IReadOnlyList<PaperSize> DocumentSizes { get; } = [PaperSize.A4, PaperSize.Letter, PaperSize.Legal];

    /// <summary>
    /// The shape of the flat rectangle seen as <paramref name="quad"/> in a photo of
    /// <paramref name="imageWidth"/> × <paramref name="imageHeight"/> taken by a camera centered on
    /// the photo with square pixels (Zhang and He, "Whiteboard scanning and image enhancement",
    /// 2007). When the quad is seen straight on, or no focal length between
    /// <see cref="MinFocalDiagonals"/> and <see cref="MaxFocalDiagonals"/> diagonals explains it,
    /// the shape is the mean of the opposite edge lengths' ratio.
    /// </summary>
    public static AspectEstimate EstimateAspect(Quad quad, double imageWidth, double imageHeight)
    {
        double fallback = EdgeAspect(quad);
        if (Rays(quad, imageWidth, imageHeight) is not { } r) return new AspectEstimate(fallback, null);
        double n2x = r.N2X, n2y = r.N2Y, n2z = r.N2Z, n3x = r.N3X, n3y = r.N3Y, n3z = r.N3Z;
        double diagonal = Math.Sqrt(imageWidth * imageWidth + imageHeight * imageHeight);
        double zz = n2z * n3z;
        // Seen straight on (opposite edges parallel), the camera's distance cannot be told.
        double scale = Math.Abs(n2x) + Math.Abs(n2y) + Math.Abs(n3x) + Math.Abs(n3y);
        if (Math.Abs(n2z) * diagonal > 1e-3 * scale || Math.Abs(n3z) * diagonal > 1e-3 * scale)
        {
            double f2 = -(n2x * n3x + n2y * n3y) / zz;
            if (zz != 0 && f2 > 0 && double.IsFinite(f2))
            {
                double f = Math.Sqrt(f2);
                if (f >= MinFocalDiagonals * diagonal && f <= MaxFocalDiagonals * diagonal)
                {
                    double num = n2x * n2x + n2y * n2y + f2 * n2z * n2z;
                    double den = n3x * n3x + n3y * n3y + f2 * n3z * n3z;
                    if (num > 0 && den > 0) return new AspectEstimate(Math.Sqrt(num / den), f);
                }
            }
        }
        return new AspectEstimate(fallback, null);
    }

    /// <summary>
    /// The shape of the flat rectangle seen as <paramref name="quad"/> by a camera of known
    /// <paramref name="focalLength"/> (in pixels of this photo) centered on the photo with square
    /// pixels: the construction of <see cref="EstimateAspect(Quad, double, double)"/> with the focal
    /// length given rather than worked out, so a sheet tilted about an axis along one of its edges
    /// (where the quad alone tells no focal length) gets its shape as well. A focal length that is not
    /// a positive number gives <see cref="EstimateAspect(Quad, double, double)"/>; a quad that gives
    /// no shape the mean of the opposite edge lengths' ratio (with no focal length).
    /// </summary>
    public static AspectEstimate EstimateAspect(Quad quad, double imageWidth, double imageHeight, double focalLength)
    {
        if (!(focalLength > 0) || !double.IsFinite(focalLength)) return EstimateAspect(quad, imageWidth, imageHeight);
        double fallback = EdgeAspect(quad);
        if (Rays(quad, imageWidth, imageHeight) is not { } r) return new AspectEstimate(fallback, null);
        double f2 = focalLength * focalLength;
        double num = r.N2X * r.N2X + r.N2Y * r.N2Y + f2 * r.N2Z * r.N2Z;
        double den = r.N3X * r.N3X + r.N3Y * r.N3Y + f2 * r.N3Z * r.N3Z;
        if (num > 0 && den > 0 && double.IsFinite(num / den)) return new AspectEstimate(Math.Sqrt(num / den), focalLength);
        return new AspectEstimate(fallback, null);
    }

    /// <summary>
    /// The known size (of <paramref name="sizes"/>, <see cref="MatchedSizes"/> by default) whose long-over-short ratio is nearest to
    /// <paramref name="longOverShort"/>, when within <paramref name="tolerance"/> of it (as a share
    /// of the size's ratio); null otherwise.
    /// </summary>
    public static PaperMatch? MatchPaper(double longOverShort, double tolerance = PaperAspectTolerance, IReadOnlyList<PaperSize>? sizes = null)
    {
        PaperMatch? best = null;
        double bestDiff = double.MaxValue;
        foreach (var size in sizes ?? MatchedSizes)
        {
            if (PaperSizes.Inches(size) is not { } inches) continue;
            double ratio = Math.Max(inches.Width, inches.Height) / Math.Min(inches.Width, inches.Height);
            double diff = Math.Abs(longOverShort - ratio) / ratio;
            if (diff <= tolerance && diff < bestDiff)
            {
                bestDiff = diff;
                best = new PaperMatch(size, ratio);
            }
        }
        return best;
    }

    /// <summary>
    /// The Catmull-Rom weights of the taps at −1, 0, 1 and 2 from the pixel <paramref name="t"/>
    /// (0 to 1) before the point; at t = 0 they are exactly 0, 1, 0, 0.
    /// </summary>
    internal static void CatmullRom(double t, Span<double> k)
    {
        k[0] = ((-0.5 * t + 1) * t - 0.5) * t;
        k[1] = (1.5 * t - 2.5) * t * t + 1;
        k[2] = ((-1.5 * t + 2) * t + 0.5) * t;
        k[3] = (0.5 * t - 0.5) * t * t;
    }

    /// <summary>Zhang and He's n2 and n3: the directions of the rectangle's top and left edges in camera space.</summary>
    private readonly record struct PlaneRays(double N2X, double N2Y, double N2Z, double N3X, double N3Y, double N3Z);

    /// <summary>
    /// The edge directions (<see cref="PlaneRays"/>) of the rectangle seen as <paramref name="quad"/>,
    /// up to the focal length, for a camera centered on the photo; null when the quad gives none.
    /// </summary>
    private static PlaneRays? Rays(Quad quad, double imageWidth, double imageHeight)
    {
        double cx = imageWidth / 2, cy = imageHeight / 2;
        // m1 top-left, m2 top-right, m3 bottom-left, m4 bottom-right, centered, homogeneous.
        double m1x = quad.TopLeft.X - cx, m1y = quad.TopLeft.Y - cy;
        double m2x = quad.TopRight.X - cx, m2y = quad.TopRight.Y - cy;
        double m3x = quad.BottomLeft.X - cx, m3y = quad.BottomLeft.Y - cy;
        double m4x = quad.BottomRight.X - cx, m4y = quad.BottomRight.Y - cy;
        // (m1 × m4): the cross product of (m1x, m1y, 1) and (m4x, m4y, 1).
        var c14 = Cross(m1x, m1y, 1, m4x, m4y, 1);
        var c24 = Cross(m2x, m2y, 1, m4x, m4y, 1);
        var c34 = Cross(m3x, m3y, 1, m4x, m4y, 1);
        double k2den = Dot(c24, m3x, m3y, 1), k3den = Dot(c34, m2x, m2y, 1);
        if (k2den == 0 || k3den == 0) return null;
        double k2 = Dot(c14, m3x, m3y, 1) / k2den;
        double k3 = Dot(c14, m2x, m2y, 1) / k3den;
        return new PlaneRays(k2 * m2x - m1x, k2 * m2y - m1y, k2 - 1, k3 * m3x - m1x, k3 * m3y - m1y, k3 - 1);
    }

    /// <summary>The mean of the top and bottom edges over the mean of the left and right edges (1 for a quad without height).</summary>
    private static double EdgeAspect(Quad quad)
    {
        double top = quad.EdgeLength(0), right = quad.EdgeLength(1), bottom = quad.EdgeLength(2), left = quad.EdgeLength(3);
        double sides = (left + right) / 2;
        return sides > 0 ? (top + bottom) / 2 / sides : 1;
    }

    private static (double X, double Y, double Z) Cross(double ax, double ay, double az, double bx, double by, double bz) =>
        (ay * bz - az * by, az * bx - ax * bz, ax * by - ay * bx);

    private static double Dot((double X, double Y, double Z) a, double bx, double by, double bz) =>
        a.X * bx + a.Y * by + a.Z * bz;
}
