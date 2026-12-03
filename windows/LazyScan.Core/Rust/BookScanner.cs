using uniffi.lazy_scan_ffi;

namespace LazyScan.Core;

/// <summary>
/// One scan of an open book in the Rust scanner: where its gutter is and the pages it is cut into. A call that fails gives
/// what the code gave before the move when nothing was found (no gutter, a cut in the middle, no pages), never an exception.
/// </summary>
public sealed class BookScanner : IDisposable
{
    private readonly BookScan? _native;
    private readonly int _width, _height;

    private BookScanner(BookScan? native, int width, int height)
    {
        _native = native;
        _width = width;
        _height = height;
    }

    /// <summary>The scan <paramref name="image"/> at <paramref name="dpi"/>. The image is not changed.</summary>
    public static BookScanner Open(RgbaImage image, int dpi)
    {
        try
        {
            return new BookScanner(new BookScan(ScanEngine.Image(image), (uint)Math.Max(dpi, 1)), image.Width, image.Height);
        }
        catch (Exception)
        {
            return new BookScanner(null, image.Width, image.Height);
        }
    }

    /// <summary>The cut of <paramref name="image"/> as <see cref="BookSplitOptions.CutAt"/> says, in its pixels.</summary>
    public static GutterResult Cut(RgbaImage image, int dpi, BookSplitOptions options)
    {
        using var scan = Open(image, dpi);
        return scan.Cut(options);
    }

    /// <summary>Where the scan holds the gutter of an open book; null when it is not clear.</summary>
    public GutterResult? FindGutter()
    {
        try
        {
            return _native?.FindGutter() is { } found ? Gutter(found) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>
    /// The gutter found, else the middle (<see cref="BookCutAt.Automatic"/>); the middle; or the last cut made by hand.
    /// The middle when the call fails.
    /// </summary>
    public GutterResult Cut(BookSplitOptions options)
    {
        try
        {
            var cut = options.CutAt switch
            {
                BookCutAt.Middle => BookCut.Middle,
                BookCutAt.SameAsLast => BookCut.SameAsLast,
                _ => BookCut.Automatic,
            };
            var rust = new BookOptions(options.RotationQuarterTurns, options.RightToLeft, cut, options.LastCut);
            if (_native?.Cut(rust) is { } found) return Gutter(found);
        }
        catch (Exception)
        {
        }
        return BookSplitter.Manual(BookSplitter.DefaultAxis(_width, _height), 0.5, _width, _height);
    }

    /// <summary>The pages cut at <paramref name="gutter"/>, each turned, in reading order; none when the scan cannot be split.</summary>
    public IReadOnlyList<RgbaImage> Split(GutterResult gutter, int rotationQuarterTurns, bool rightToLeft)
    {
        try
        {
            return _native?.Split(Gutter(gutter), rotationQuarterTurns, rightToLeft).Select(ScanEngine.Image).ToList() ?? [];
        }
        catch (Exception)
        {
            return [];
        }
    }

    public void Dispose() => _native?.Dispose();

    private static GutterResult Gutter(BookGutter g) => new(
        g.Axis == BookAxis.Vertical ? GutterAxis.Vertical : GutterAxis.Horizontal,
        (int)g.Position,
        g.Confidence,
        g.Kind switch
        {
            BookGutterKind.Shadow => GutterKind.Shadow,
            BookGutterKind.Margin => GutterKind.Margin,
            _ => GutterKind.Manual,
        });

    private static BookGutter Gutter(GutterResult g) => new(
        g.Axis == GutterAxis.Vertical ? BookAxis.Vertical : BookAxis.Horizontal,
        (uint)Math.Max(g.Position, 0),
        g.Confidence,
        g.Kind switch
        {
            GutterKind.Shadow => BookGutterKind.Shadow,
            GutterKind.Margin => BookGutterKind.Margin,
            _ => BookGutterKind.Manual,
        });
}
