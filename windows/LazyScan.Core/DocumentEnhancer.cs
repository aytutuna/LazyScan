namespace LazyScan.Core;

/// <summary>How a page taken by a camera is cleaned up (<see cref="DocumentEnhancer"/>).</summary>
public enum DocumentEnhanceMode
{
    /// <summary>As <see cref="Color"/>, then gray when the page has no color left (<see cref="ColorAnalysis.IsEffectivelyGray(RgbaImage)"/>).</summary>
    Auto,
    /// <summary>The lighting evened out, the paper made white, a slight tint taken out, the print stretched to black, in color.</summary>
    Color,
    /// <summary>As <see cref="Color"/>, in gray.</summary>
    Gray,
    /// <summary>The gray page thresholded: black print on white paper, every pixel 0 or 255.</summary>
    BlackAndWhite,
    /// <summary>A photo: its levels stretched as a whole, nothing evened out.</summary>
    Photo,
    /// <summary>As <see cref="Color"/>, with the print left as dark as it is and its colors made stronger: a board of marker.</summary>
    Whiteboard,
}

/// <summary>
/// The look of a document page taken by a camera, chosen page by page: cleaned up (<see cref="DocumentEnhancer"/>
/// in <see cref="DocumentEnhanceMode.Auto"/>), as the camera saw it (cut out, nothing else), cleaned up in
/// gray or in black and white, or cleaned up as a whiteboard. Stored by its camelCase name; the first is the default and the fallback.
/// </summary>
public enum CaptureFilter
{
    Enhanced,
    Original,
    Grayscale,
    BlackAndWhite,
    Whiteboard,
}

public static class CaptureFilters
{
    /// <summary>The order the filters are offered in.</summary>
    public static IReadOnlyList<CaptureFilter> DisplayOrder { get; } =
        [CaptureFilter.Original, CaptureFilter.Enhanced, CaptureFilter.Whiteboard, CaptureFilter.Grayscale, CaptureFilter.BlackAndWhite];

    public static string Label(this CaptureFilter filter) => filter switch
    {
        CaptureFilter.Original => Loc.T("Original"),
        CaptureFilter.Grayscale => Loc.T("Grayscale"),
        CaptureFilter.BlackAndWhite => Loc.T("B&W"),
        CaptureFilter.Whiteboard => Loc.T("Whiteboard"),
        _ => Loc.T("Enhanced"),
    };

    /// <summary>The clean-up this filter runs; null for <see cref="CaptureFilter.Original"/>.</summary>
    public static DocumentEnhanceMode? Mode(this CaptureFilter filter) => filter switch
    {
        CaptureFilter.Original => null,
        CaptureFilter.Grayscale => DocumentEnhanceMode.Gray,
        CaptureFilter.BlackAndWhite => DocumentEnhanceMode.BlackAndWhite,
        CaptureFilter.Whiteboard => DocumentEnhanceMode.Whiteboard,
        _ => DocumentEnhanceMode.Auto,
    };

    /// <summary>The filter of a page cleaned up in <paramref name="mode"/> as asked for (before <see cref="DocumentEnhanceMode.Auto"/> is resolved); null for a photo, which has no filter.</summary>
    public static CaptureFilter? Of(DocumentEnhanceMode mode) => mode switch
    {
        DocumentEnhanceMode.Auto or DocumentEnhanceMode.Color => CaptureFilter.Enhanced,
        DocumentEnhanceMode.Gray => CaptureFilter.Grayscale,
        DocumentEnhanceMode.BlackAndWhite => CaptureFilter.BlackAndWhite,
        DocumentEnhanceMode.Whiteboard => CaptureFilter.Whiteboard,
        _ => null,
    };
}

/// <summary>A page cleaned up: its pixels and the mode applied (<see cref="DocumentEnhanceMode.Auto"/> resolved to color or gray).</summary>
public sealed record DocumentEnhancement(RgbaImage Image, DocumentEnhanceMode Mode);

/// <summary>
/// The look of a page taken by a camera is made by the Rust scanner (<see cref="PageScanner.Enhance"/>): the lighting evened out, so a
/// shadow across the sheet or a lamp's falloff leaves the paper one white, a slight tint of the paper taken out, and the print
/// stretched to black. What stays here are the modes a task asks for and what the text split of a mixed-raster PDF needs: how
/// bright the paper is across a page (<see cref="PaperMap"/>, in large tiles of about a sixteenth of the page's long side, each the
/// <see cref="BackgroundPercentile"/> of its luma, tiles much darker than their neighbours filled in from them) and a pixel's
/// <see cref="Level"/> against it.
/// </summary>
public static class DocumentEnhancer
{
    /// <summary>The paper is estimated in tiles of about the long side over this.</summary>
    public const int TilesAlongLongSide = 16;
    /// <summary>The smallest tile, in pixels.</summary>
    public const int MinTileSize = 8;
    /// <summary>A tile's paper is this percentile of its luma (the paper between the print).</summary>
    public const double BackgroundPercentile = 0.9;
    /// <summary>A tile darker than this share of its brightest neighbor is no paper and is filled from it.</summary>
    public const double DarkTileShare = 0.7;
    /// <summary>Every tile is at least this share of the median tile…</summary>
    public const double MinBackgroundShare = 0.4;
    /// <summary>…and at least this luma, so a dark area is not blown up.</summary>
    public const int MinBackground = 32;
    /// <summary>Black and white makes a pixel black when it is darker than this share of the paper there.</summary>
    public const double BilevelShare = 0.78;
    /// <summary>The black and white threshold setting that gives exactly <see cref="BilevelShare"/> and <see cref="Bilevel.Threshold"/>.</summary>
    public const double DefaultThreshold = 0.5;
    /// <summary>The steps a level is counted in.</summary>
    public const int Levels = 1024;

    /// <summary>
    /// The mode for the pages of a task with <paramref name="settings"/>: <see cref="DocumentEnhanceMode.Photo"/>
    /// for photo tasks; else by the color mode: gray, black and white, or <see cref="DocumentEnhanceMode.Auto"/>
    /// for color (color where the page has color). A color task that collects pages in the queue takes the
    /// camera's filter instead (<see cref="TaskOptions.CameraFilter"/>): null for Original, no clean-up;
    /// receipts, cards and copies are always cleaned up.
    /// </summary>
    public static DocumentEnhanceMode? ModeFor(ScanSettings settings)
    {
        if (settings.Intent == ScanIntent.Photo) return DocumentEnhanceMode.Photo;
        return settings.ColorMode switch
        {
            ColorMode.Grayscale => DocumentEnhanceMode.Gray,
            ColorMode.BlackWhite => DocumentEnhanceMode.BlackAndWhite,
            _ => TaskCatalog.FlowOf(settings) == TaskFlowKind.DocumentQueue
                ? (settings.TaskOptions.CameraFilter ?? CaptureFilter.Enhanced).Mode()
                : DocumentEnhanceMode.Auto,
        };
    }

    /// <summary><paramref name="mode"/> for a shot of <paramref name="kind"/>: a photo print or an ID card is a photo, never evened out.</summary>
    public static DocumentEnhanceMode ModeFor(DocumentEnhanceMode mode, CaptureKind kind) =>
        kind is CaptureKind.Photo or CaptureKind.IdCard ? DocumentEnhanceMode.Photo : mode;

    /// <summary>The tile the paper is estimated in, for a page of <paramref name="width"/> × <paramref name="height"/>.</summary>
    public static int TileSize(int width, int height) => Math.Max(MinTileSize, Math.Max(width, height) / TilesAlongLongSide);

    /// <summary>How bright the paper is across <paramref name="gray"/> (see the type).</summary>
    public static BackgroundMap PaperMap(GrayImage gray)
    {
        var raw = BackgroundMap.Estimate(gray, 0, 0, gray.Width, gray.Height, TileSize(gray.Width, gray.Height), BackgroundPercentile)!;
        var filled = raw.RaisedDarkTiles(DarkTileShare);
        int floor = Math.Max(MinBackground, (int)Math.Floor(filled.MedianTile() * MinBackgroundShare));
        return filled.ClampedBelow((byte)Math.Min(255, floor));
    }

    /// <summary>
    /// The share of the paper black and white makes black at the setting <paramref name="threshold"/> (0 to 1):
    /// <see cref="BilevelShare"/> at <see cref="DefaultThreshold"/>, none at 0 and all of it at 1, linear between.
    /// </summary>
    public static double BlackShare(double threshold)
    {
        double t = Math.Min(Math.Max(threshold, 0), 1);
        if (t <= DefaultThreshold) return BilevelShare * t / DefaultThreshold;
        return BilevelShare + (1 - BilevelShare) * (t - DefaultThreshold) / (1 - DefaultThreshold);
    }

    /// <summary><paramref name="value"/> against the paper's <paramref name="background"/>, as a level 0...<see cref="Levels"/> (at most the paper's own).</summary>
    public static int Level(double value, double background) =>
        (int)Math.Floor(Math.Min(1.0, value / background) * Levels + 0.5);
}
