using uniffi.lazy_scan_ffi;

namespace LazyScan.Core;

/// <summary>
/// One upright photo in the Rust scanner, copied across once for its plan and for every cut of its page (a review that moves the
/// corners cuts again). <see cref="PhotoImport.Oriented"/> turns a photo upright first.
/// </summary>
public sealed class PhotoScanner : IDisposable
{
    private readonly RgbaImage _photo;
    private readonly PhotoScan? _native;

    /// <summary>A photo for <paramref name="engine"/>; with none (the scanner did not load) every plan asks for the corners and no page is cut.</summary>
    public static PhotoScanner Open(ScanEngine? engine, RgbaImage photo) => new(engine, photo);

    internal PhotoScanner(ScanEngine? engine, RgbaImage photo)
    {
        _photo = photo;
        if (engine is null) return;
        try
        {
            _native = new PhotoScan(engine.Native, ScanEngine.Image(photo));
        }
        catch (Exception)
        {
            // Left without one, the plan asks the user for the corners and no page is cut.
        }
    }

    /// <summary>What to do with the photo: the corner model's page, else the page search's.</summary>
    public PhotoImportPlan Plan()
    {
        try
        {
            if (_native?.Plan() is { } plan)
            {
                return new PhotoImportPlan(plan.Action == ImportAction.Correct ? PhotoImportAction.Correct : PhotoImportAction.Review,
                                           ScanEngine.Corners(plan.Corners), Reason(plan.Reason), plan.Confidence, plan.ByModel);
            }
        }
        catch (Exception)
        {
        }
        return new PhotoImportPlan(PhotoImportAction.Review, PhotoImport.StartCorners(_photo.Width, _photo.Height),
                                   PhotoReviewReason.NothingFound, 0, false);
    }

    /// <summary>
    /// The page cut out of the photo along <paramref name="corners"/> (named again with <see cref="Quad.FromCorners"/>), its perspective
    /// corrected, at <see cref="PhotoImport.PageDpi"/>: a color page from a photo (<see cref="PageSource.Photo"/>) whose other version is the
    /// photo as it was (<see cref="ScannedPage.WithGeometry"/>, <see cref="GeometryBasis.Perspective"/>, the corners kept as
    /// <see cref="PageGeometry.Quad"/>). Null when the corners outline no page.
    /// </summary>
    public ScannedPage? CorrectedPage(Quad corners, DateTime? createdAt = null)
    {
        var named = Quad.FromCorners(corners.Corners);
        CutPage? cut;
        try
        {
            cut = _native?.Page(ScanEngine.Corners(named), AppRegion());
        }
        catch (Exception)
        {
            return null;
        }
        if (cut is null) return null;
        var page = new ScannedPage(_photo, (int)cut.Dpi, ColorMode.Color, createdAt: createdAt) { Source = PageSource.Photo };
        return page.WithGeometry(ScanEngine.Image(cut.Image), new PageGeometry(true, 0, GeometryBasis.Perspective) { Quad = named });
    }

    public void Dispose() => _native?.Dispose();

    private static string? AppRegion() => CaptureScale.UserRegion;

    private static PhotoReviewReason Reason(ImportReason reason) => reason switch
    {
        ImportReason.None => PhotoReviewReason.None,
        ImportReason.Unsure => PhotoReviewReason.Unsure,
        ImportReason.CutOff => PhotoReviewReason.CutOff,
        ImportReason.TwoPages => PhotoReviewReason.TwoPages,
        _ => PhotoReviewReason.NothingFound,
    };
}
