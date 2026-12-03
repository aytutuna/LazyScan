using uniffi.lazy_scan_ffi;

namespace LazyScan.Core;

/// <summary>How the photos on the glass are looked for.</summary>
public sealed class PhotoDetectorOptions
{
    public double MinPhotoSideInches { get; set; } = 1.0;
    public int MaxPhotoCount { get; set; } = 20;
    /// <summary>Pixels (at full scan resolution) shaved off each edge of the detected rect before extraction.</summary>
    public int EdgeInsetPixels { get; set; } = 0;
}

/// <summary>
/// One scan of the glass in the Rust scanner, copied across once for every question asked of it: the photos on it, the sheet,
/// the way its text runs, the page cut to the sheet and straightened. Each question gives the answer the code gave before the
/// move when the call fails (no photos found, nothing to correct, no text), never an exception.
/// </summary>
public sealed class FlatbedScanner : IDisposable
{
    private readonly FlatbedScan? _native;

    internal FlatbedScan? Native => _native;

    private FlatbedScanner(FlatbedScan? native) => _native = native;

    /// <summary>The scan <paramref name="image"/> at <paramref name="dpi"/>. The image is not changed.</summary>
    public static FlatbedScanner Open(RgbaImage image, int dpi)
    {
        try
        {
            return new FlatbedScanner(new FlatbedScan(ScanEngine.Image(image), (uint)Math.Max(dpi, 1)));
        }
        catch (Exception)
        {
            return new FlatbedScanner(null);
        }
    }

    /// <summary>One photo of <paramref name="region"/> cut out of <paramref name="image"/>; the cut does not depend on the resolution.</summary>
    public static RgbaImage? Extract(RgbaImage image, DetectedPhotoRegion region, bool deskew)
    {
        using var scan = Open(image, 300);
        return scan.ExtractPhoto(region, deskew);
    }

    /// <summary>The photos lying on the glass, top to bottom and left to right; none when the search fails.</summary>
    public IReadOnlyList<DetectedPhotoRegion> DetectPhotoRegions(PhotoDetectorOptions options)
    {
        try
        {
            var search = new PhotoSearch(options.MinPhotoSideInches, (uint)Math.Max(options.MaxPhotoCount, 0),
                                         (uint)Math.Max(options.EdgeInsetPixels, 0));
            return _native?.DetectPhotoRegions(search).Select(Region).ToList() ?? [];
        }
        catch (Exception)
        {
            return [];
        }
    }

    /// <summary>The photo of <paramref name="region"/> cut out (turned upright when <paramref name="deskew"/>); null when it cannot be.</summary>
    public RgbaImage? ExtractPhoto(DetectedPhotoRegion region, bool deskew)
    {
        try
        {
            return _native?.ExtractPhoto(Region(region), deskew) is { } cut ? ScanEngine.Image(cut) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Which way the lines of text run and how slanted they are; <see cref="TextLayout.Nothing"/> when the analysis fails.</summary>
    public TextLayout EstimateTextLayout()
    {
        try
        {
            if (_native?.EstimateTextLayout() is not { } layout) return TextLayout.Nothing;
            var axis = layout.Direction switch
            {
                TextDirection.Horizontal => TextAxis.Horizontal,
                TextDirection.Vertical => TextAxis.Vertical,
                _ => TextAxis.Unknown,
            };
            return new TextLayout(axis, layout.SkewDegrees, layout.Confidence, (int)layout.InkPoints);
        }
        catch (Exception)
        {
            return TextLayout.Nothing;
        }
    }

    /// <summary>
    /// The scan cropped to the sheet (<paramref name="crop"/>) and straightened (<paramref name="straighten"/>), with what was done
    /// to it; null when the page stays as it is (nothing asked, nothing found, not sure, or the call failed).
    /// </summary>
    public (RgbaImage Image, PageGeometry Geometry)? Correct(bool crop, bool straighten)
    {
        if (!crop && !straighten) return null;
        try
        {
            if (_native?.CorrectPage(crop, straighten) is not { } done) return null;
            var basis = done.Basis switch
            {
                CorrectionBasis.TextLines => GeometryBasis.TextLines,
                CorrectionBasis.Perspective => GeometryBasis.Perspective,
                _ => GeometryBasis.PageEdges,
            };
            return (ScanEngine.Image(done.Image), new PageGeometry(done.Cropped, done.AngleDegrees, basis));
        }
        catch (Exception)
        {
            return null;
        }
    }

    public void Dispose() => _native?.Dispose();

    private static DetectedPhotoRegion Region(ScanRegion r) =>
        new(new PointD(r.CenterX, r.CenterY), new SizeD(r.Width, r.Height), r.AngleDegrees);

    private static ScanRegion Region(DetectedPhotoRegion r) =>
        new(r.Center.X, r.Center.Y, r.Size.Width, r.Size.Height, r.AngleDegrees);
}
