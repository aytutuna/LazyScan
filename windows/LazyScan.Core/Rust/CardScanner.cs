using uniffi.lazy_scan_ffi;

namespace LazyScan.Core;

/// <summary>
/// The ID card task in the Rust scanner: finding the card on a scan of the glass, cutting it out, placing the sides on a page
/// and laying them on it at real size. One scan is copied across once for the two questions asked of it, the card and its
/// cut-out. A call that fails gives what the code gave before the move when nothing was found (the whole scan, the scan as
/// it was, no place for the front, the sides as they are), never an exception.
/// </summary>
public sealed class CardScanner : IDisposable
{
    private readonly CardScan? _native;
    private readonly int _width, _height;

    private CardScanner(CardScan? native, int width, int height)
    {
        _native = native;
        _width = width;
        _height = height;
    }

    /// <summary>The scan <paramref name="image"/> at <paramref name="dpi"/>. The image is not changed.</summary>
    public static CardScanner Open(RgbaImage image, int dpi)
    {
        try
        {
            return new CardScanner(new CardScan(ScanEngine.Image(image), (uint)Math.Max(dpi, 1)), image.Width, image.Height);
        }
        catch (Exception)
        {
            return new CardScanner(null, image.Width, image.Height);
        }
    }

    /// <summary>
    /// The card on the scan; <paramref name="fallback"/> is where the card lay on the front's scan, for the back of a card that
    /// does not stand out. The whole scan when the call fails.
    /// </summary>
    public IdCardPick Detect(DetectedPhotoRegion? fallback = null)
    {
        try
        {
            if (_native?.Detect(fallback is { } f ? Region(f) : null) is { } pick) return Pick(pick);
        }
        catch (Exception)
        {
        }
        return new IdCardPick(IdCardDetector.WholeScan(new SizeD(_width, _height)), IdCardPickKind.WholeScan);
    }

    /// <summary>The card cut out of the scan and turned straight; the scan itself when that fails.</summary>
    public RgbaImage Extract(IdCardPick pick, RgbaImage scan)
    {
        try
        {
            if (_native?.Extract(Region(pick.Region)) is { } cut) return ScanEngine.Image(cut);
        }
        catch (Exception)
        {
        }
        return scan;
    }

    /// <summary>
    /// The card among <paramref name="regions"/> (pixels of a scan <paramref name="imageSize"/> large at <paramref name="dpi"/>):
    /// the one closest to a card in shape and size; failing that <paramref name="fallback"/>, the largest region, or the whole scan.
    /// </summary>
    public static IdCardPick PickCard(IReadOnlyList<DetectedPhotoRegion> regions, int dpi, SizeD imageSize, DetectedPhotoRegion? fallback = null)
    {
        try
        {
            return Pick(LazyScanFfiMethods.PickIdCard(regions.Select(Region).ToArray(), (uint)Math.Max(dpi, 0), imageSize.Width, imageSize.Height,
                                                      fallback is { } f ? Region(f) : null));
        }
        catch (Exception)
        {
            return new IdCardPick(IdCardDetector.WholeScan(imageSize), IdCardPickKind.WholeScan);
        }
    }

    /// <summary>How far a region is from a card (0 for an exact card; lower is closer); the largest number when it cannot be told.</summary>
    public static double Score(DetectedPhotoRegion region, int dpi)
    {
        try
        {
            return LazyScanFfiMethods.IdCardScore(Region(region), (uint)Math.Max(dpi, 0));
        }
        catch (Exception)
        {
            return double.MaxValue;
        }
    }

    /// <summary>Where a card lies after being turned over where it lay; the region as it is when that fails.</summary>
    public static DetectedPhotoRegion FlippedInPlace(DetectedPhotoRegion region)
    {
        try
        {
            return Region(LazyScanFfiMethods.IdCardFlippedInPlace(Region(region)));
        }
        catch (Exception)
        {
            return region;
        }
    }

    /// <summary>
    /// The front's place on the back's scan, for a back that does not stand out; null when the two scans do not cover the same
    /// part of the glass.
    /// </summary>
    public static DetectedPhotoRegion? FrontPlaceOnBack(DetectedPhotoRegion frontRegion, IdCardScanArea front, IdCardScanArea back)
    {
        try
        {
            return LazyScanFfiMethods.IdCardFrontPlaceOnBack(Region(frontRegion), Area(front), Area(back)) is { } place ? Region(place) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// The places of a front and back (inches) on <paramref name="paper"/>: centred, at real size, the back on a page of its own
    /// when they do not share one, made smaller only when a side does not fit a page alone. Both sides at real size, top left,
    /// when that fails.
    /// </summary>
    public static IdCardLayoutResult Place(SizeD front, SizeD? back, SizeD paper)
    {
        try
        {
            var l = LazyScanFfiMethods.IdCardPlace(Size(front), back is { } b ? Size(b) : null, Size(paper));
            return new IdCardLayoutResult(Rect(l.Front), l.Back is { } lb ? Rect(lb) : null, l.Scale, l.BackOnOwnPage);
        }
        catch (Exception)
        {
            return new IdCardLayoutResult(new RectD(0, 0, front.Width, front.Height), back is { } b ? new RectD(0, 0, b.Width, b.Height) : null, 1);
        }
    }

    /// <summary>
    /// The pages at <paramref name="dpi"/>: white, <paramref name="paperInches"/> large, with each side in its place; two pages when
    /// the back goes on its own. The front alone when that fails.
    /// </summary>
    public static List<RgbaImage> Compose(IdCardSide front, IdCardSide? back, int dpi, SizeD paperInches)
    {
        try
        {
            return LazyScanFfiMethods.ComposeIdCard(Side(front), back is { } b ? Side(b) : null, (uint)Math.Max(dpi, 1), Size(paperInches))
                .Select(ScanEngine.Image).ToList();
        }
        catch (Exception)
        {
            return [front.Image];
        }
    }

    /// <summary>The pages of <see cref="Compose"/> for the review: side by side on one gray sheet when there are two. The front alone when that fails.</summary>
    public static RgbaImage ComposePreview(IdCardSide front, IdCardSide? back, int dpi, SizeD paperInches)
    {
        try
        {
            return ScanEngine.Image(LazyScanFfiMethods.ComposeIdCardPreview(Side(front), back is { } b ? Side(b) : null, (uint)Math.Max(dpi, 1), Size(paperInches)));
        }
        catch (Exception)
        {
            return front.Image;
        }
    }

    public void Dispose() => _native?.Dispose();

    private static IdCardPick Pick(CardPick p) => new(Region(p.Region), p.Found switch
    {
        CardFound.Card => IdCardPickKind.Card,
        CardFound.LargestRegion => IdCardPickKind.LargestRegion,
        CardFound.FrontPlace => IdCardPickKind.FrontPlace,
        _ => IdCardPickKind.WholeScan,
    });

    private static DetectedPhotoRegion Region(ScanRegion r) =>
        new(new PointD(r.CenterX, r.CenterY), new SizeD(r.Width, r.Height), r.AngleDegrees);

    private static ScanRegion Region(DetectedPhotoRegion r) =>
        new(r.Center.X, r.Center.Y, r.Size.Width, r.Size.Height, r.AngleDegrees);

    private static CardSize Size(SizeD s) => new(s.Width, s.Height);

    private static RectD Rect(CardRect r) => new(r.X, r.Y, r.Width, r.Height);

    private static CardScanArea Area(IdCardScanArea a) =>
        new((uint)Math.Max(a.Dpi, 0), Size(a.PixelSize), a.Selection is { } s ? new CardRect(s.X, s.Y, s.Width, s.Height) : null);

    private static CardSide Side(IdCardSide s) => new(ScanEngine.Image(s.Image), (uint)Math.Max(s.Dpi, 1));
}
