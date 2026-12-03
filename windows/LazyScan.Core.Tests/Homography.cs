namespace LazyScan.Core.Tests;

// Draws the test photos: where a page lands in a photo of it.

/// <summary>
/// A plane-to-plane projective map (3 × 3, row-major): (x, y) goes to
/// ((M00 x + M01 y + M02) / w, (M10 x + M11 y + M12) / w) with w = M20 x + M21 y + M22.
/// Coordinates are continuous pixels (see <see cref="Quad"/>).
/// </summary>
internal readonly record struct Homography(
    double M00, double M01, double M02,
    double M10, double M11, double M12,
    double M20, double M21, double M22)
{
    /// <summary>Where <paramref name="p"/> lands (infinite or NaN when it maps to the line at infinity).</summary>
    public PointD Map(PointD p)
    {
        double w = M20 * p.X + M21 * p.Y + M22;
        return new PointD((M00 * p.X + M01 * p.Y + M02) / w, (M10 * p.X + M11 * p.Y + M12) / w);
    }

    /// <summary>The determinant of the matrix.</summary>
    public double Determinant =>
        M00 * (M11 * M22 - M12 * M21) - M01 * (M10 * M22 - M12 * M20) + M02 * (M10 * M21 - M11 * M20);

    /// <summary>The map back (the adjugate over the determinant); null when the matrix is singular.</summary>
    public Homography? Inverse()
    {
        double det = Determinant;
        if (det == 0 || !double.IsFinite(det)) return null;
        return new Homography(
            (M11 * M22 - M12 * M21) / det, (M02 * M21 - M01 * M22) / det, (M01 * M12 - M02 * M11) / det,
            (M12 * M20 - M10 * M22) / det, (M00 * M22 - M02 * M20) / det, (M02 * M10 - M00 * M12) / det,
            (M10 * M21 - M11 * M20) / det, (M01 * M20 - M00 * M21) / det, (M00 * M11 - M01 * M10) / det);
    }

    /// <summary>
    /// The map of the unit square onto <paramref name="quad"/>: (0, 0) to the top-left corner,
    /// (1, 0) top-right, (1, 1) bottom-right, (0, 1) bottom-left (Heckbert's closed form). Null
    /// when three corners are in line.
    /// </summary>
    public static Homography? SquareToQuad(Quad quad)
    {
        double x0 = quad.TopLeft.X, y0 = quad.TopLeft.Y;
        double x1 = quad.TopRight.X, y1 = quad.TopRight.Y;
        double x2 = quad.BottomRight.X, y2 = quad.BottomRight.Y;
        double x3 = quad.BottomLeft.X, y3 = quad.BottomLeft.Y;
        double sx = x0 - x1 + x2 - x3, sy = y0 - y1 + y2 - y3;
        double dx1 = x1 - x2, dx2 = x3 - x2, dy1 = y1 - y2, dy2 = y3 - y2;
        double den = dx1 * dy2 - dx2 * dy1;
        if (den == 0 || !double.IsFinite(den)) return null;
        double g = (sx * dy2 - dx2 * sy) / den;
        double h = (dx1 * sy - sx * dy1) / den;
        var m = new Homography(
            x1 - x0 + g * x1, x3 - x0 + h * x3, x0,
            y1 - y0 + g * y1, y3 - y0 + h * y3, y0,
            g, h, 1);
        double det = m.Determinant;
        return det == 0 || !double.IsFinite(det) ? null : m;
    }

    /// <summary>
    /// The map of the upright rectangle (0, 0)–(<paramref name="width"/>, <paramref name="height"/>)
    /// onto <paramref name="quad"/>, corner to corner; null for a degenerate quad or size.
    /// </summary>
    public static Homography? RectToQuad(double width, double height, Quad quad)
    {
        if (!(width > 0) || !(height > 0)) return null;
        if (SquareToQuad(quad) is not { } s) return null;
        return new Homography(
            s.M00 / width, s.M01 / height, s.M02,
            s.M10 / width, s.M11 / height, s.M12,
            s.M20 / width, s.M21 / height, s.M22);
    }
}
