using uniffi.lazy_scan_ffi;

namespace LazyScan.Core;

/// <summary>
/// One scan of the glass with receipts on it, in the Rust scanner: the receipts on it and each one cut out, upright and made
/// easy to read. A call that fails gives what the code gave before the move when nothing was found (no receipts, nothing cut
/// out, the image as it was), never an exception.
/// </summary>
public sealed class ReceiptScanner : IDisposable
{
    private readonly ReceiptScan? _native;

    private ReceiptScanner(ReceiptScan? native) => _native = native;

    /// <summary>The scan <paramref name="image"/> at <paramref name="dpi"/>. The image is not changed.</summary>
    public static ReceiptScanner Open(RgbaImage image, int dpi)
    {
        try
        {
            return new ReceiptScanner(new ReceiptScan(ScanEngine.Image(image), (uint)Math.Max(dpi, 1)));
        }
        catch (Exception)
        {
            return new ReceiptScanner(null);
        }
    }

    /// <summary><see cref="FindCounting()"/> for a scan not held open.</summary>
    public static (List<ReceiptRegion> Receipts, int LeftOut) FindCounting(RgbaImage image, int dpi, ReceiptDetectorOptions? options = null)
    {
        using var scan = Open(image, dpi);
        return scan.FindCounting(options);
    }

    /// <summary>The receipt of <paramref name="region"/> cut out, upright and made easy to read; null when it cannot be.</summary>
    public static RgbaImage? ExtractEnhanced(RgbaImage image, DetectedPhotoRegion region, int dpi)
    {
        using var scan = Open(image, dpi);
        return scan.ExtractEnhanced(region);
    }

    /// <summary>
    /// The receipts on the glass, in the scan's pixels, top to bottom and left to right, and how many more than
    /// <see cref="ReceiptDetectorOptions.MaxReceipts"/> were found (the smallest go first). None when the search fails.
    /// </summary>
    public (List<ReceiptRegion> Receipts, int LeftOut) FindCounting(ReceiptDetectorOptions? options = null)
    {
        options ??= new ReceiptDetectorOptions();
        try
        {
            var search = new ReceiptSearch((uint)Math.Max(options.MaxReceipts, 0), options.SingleReceipt);
            if (_native?.Find(search) is { } found)
            {
                var receipts = found.Receipts
                    .Select(f => new ReceiptRegion(Region(f.Region), f.Edges == ReceiptEdges.Paper ? ReceiptBasis.Paper : ReceiptBasis.Text))
                    .ToList();
                return (receipts, (int)found.LeftOut);
            }
        }
        catch (Exception)
        {
        }
        return ([], 0);
    }

    /// <summary>The receipt of <paramref name="region"/> cut out and turned upright; outside the scan is white. Null when nothing is left.</summary>
    public RgbaImage? Extract(DetectedPhotoRegion region)
    {
        try
        {
            return _native?.Extract(Region(region)) is { } cut ? ScanEngine.Image(cut) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The receipt of <paramref name="region"/> cut out, turned upright and made easy to read: what is saved of it. Null when nothing is left.</summary>
    public RgbaImage? ExtractEnhanced(DetectedPhotoRegion region)
    {
        try
        {
            return _native?.ExtractEnhanced(Region(region)) is { } cut ? ScanEngine.Image(cut) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary><paramref name="receipt"/> (scanned at <paramref name="dpi"/>) made easy to read: gray, the same size. As it was when that fails.</summary>
    public static RgbaImage Enhance(RgbaImage receipt, int dpi)
    {
        try
        {
            return ScanEngine.Image(LazyScanFfiMethods.EnhanceReceipt(ScanEngine.Image(receipt), (uint)Math.Max(dpi, 1)));
        }
        catch (Exception)
        {
            return receipt;
        }
    }

    /// <summary>The pieces of a receipt one under the other at the widest piece's width; the first piece alone when that fails.</summary>
    public static RgbaImage Stack(IReadOnlyList<RgbaImage> pieces)
    {
        if (pieces.Count == 1) return pieces[0];
        try
        {
            return ScanEngine.Image(LazyScanFfiMethods.StackReceiptPieces(pieces.Select(ScanEngine.Image).ToArray()));
        }
        catch (Exception)
        {
            return pieces[0];
        }
    }

    /// <summary>The date printed in <paramref name="lines"/> (a receipt's text in reading order); null when none is found or the reading fails.</summary>
    public static DocumentDate? FindDate(IReadOnlyList<string> lines, DocumentDate today, bool preferDayFirst, bool yearFirst)
    {
        try
        {
            var found = LazyScanFfiMethods.FindReceiptDate(lines.ToArray(), new uniffi.lazy_scan_ffi.ReceiptDate(today.Year, today.Month, today.Day), preferDayFirst, yearFirst);
            return found is { } d ? DocumentDate.TryCreate(d.Year, d.Month, d.Day) : null;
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
