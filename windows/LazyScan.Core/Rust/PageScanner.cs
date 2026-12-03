using uniffi.lazy_scan_ffi;

namespace LazyScan.Core;

/// <summary>
/// One page held in the Rust scanner, copied across once for every question asked of it: the clean-up, the cut-out along corners,
/// the blank and separator checks, the spine's shadow, glare, flattening and the adjustments. The checks give "nothing found" when
/// a call fails; the steps that make a page give null, which the caller takes as the step not applied and keeps the page it had.
/// </summary>
public sealed class PageScanner : IDisposable
{
    private readonly PageScan? _native;
    private readonly RgbaImage _page;

    private PageScanner(RgbaImage page, PageScan? native)
    {
        _page = page;
        _native = native;
    }

    /// <summary>The page <paramref name="image"/> scanned at <paramref name="dpi"/>. The image is not changed.</summary>
    public static PageScanner Open(RgbaImage image, int dpi)
    {
        try
        {
            return new PageScanner(image, new PageScan(ScanEngine.Image(image), (uint)Math.Max(dpi, 1)));
        }
        catch (Exception)
        {
            return new PageScanner(image, null);
        }
    }

    /// <summary>The page cleaned up as <paramref name="mode"/> says, with the mode that ran; null when it cannot be.</summary>
    public DocumentEnhancement? Enhance(DocumentEnhanceMode mode, double threshold = DocumentEnhancer.DefaultThreshold)
    {
        try
        {
            if (_native?.Enhance(Kind(mode), new EnhanceOptions(threshold)) is not { } done) return null;
            return new DocumentEnhancement(ScanEngine.Image(done.Image), Mode(done.Applied));
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The page cut out along <paramref name="corners"/> and made upright at exactly <paramref name="width"/> x <paramref name="height"/>; null when the outline is no page or the call fails.</summary>
    public RgbaImage? Warp(Quad corners, int width, int height)
    {
        try
        {
            if (width < 1 || height < 1 || width > PerspectiveCorrector.MaxOutputSide || height > PerspectiveCorrector.MaxOutputSide) return null;
            return _native?.Warp(ScanEngine.Corners(corners), (uint)width, (uint)height) is { } cut ? ScanEngine.Image(cut) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>Whether the page is blank and how much is on it; a page that cannot be read is not blank.</summary>
    public BlankPageResult AnalyzeBlank(BlankPageOptions options)
    {
        try
        {
            if (_native is null) return Unreadable;
            var sensitivity = options.Sensitivity switch
            {
                BlankSensitivity.Low => uniffi.lazy_scan_ffi.BlankSensitivity.Low,
                BlankSensitivity.High => uniffi.lazy_scan_ffi.BlankSensitivity.High,
                _ => uniffi.lazy_scan_ffi.BlankSensitivity.Medium,
            };
            var reading = _native.AnalyzeBlank(new BlankOptions(sensitivity, options.MarginInches));
            return new BlankPageResult(reading.InkCoverage, (int)reading.InkComponents, reading.HasLargeDarkArea, reading.IsBlank);
        }
        catch (Exception)
        {
            return Unreadable;
        }
    }

    private static BlankPageResult Unreadable => new(0, 0, false, false);

    /// <summary>The separator code printed on the page; null when there is none or the call fails.</summary>
    public PatchCodeHit? DetectPatchCode()
    {
        try
        {
            if (_native?.DetectPatchCode() is not { } found) return null;
            var code = found.Code switch
            {
                SeparatorCode.Patch1 => PatchCode.Patch1,
                SeparatorCode.Patch2 => PatchCode.Patch2,
                SeparatorCode.Patch3 => PatchCode.Patch3,
                SeparatorCode.Patch4 => PatchCode.Patch4,
                SeparatorCode.Patch6 => PatchCode.Patch6,
                _ => PatchCode.PatchT,
            };
            return new PatchCodeHit(code, found.VerticalBars, new RectD(found.X, found.Y, found.Width, found.Height), (int)found.Length);
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The page with the shadow along <paramref name="edge"/> softened; null when there is none to soften or the call fails.</summary>
    public SpineShadowCorrection? SoftenSpineShadow(PageEdge edge)
    {
        try
        {
            if (_native?.SoftenSpineShadow(Edge(edge)) is not { } done) return null;
            return new SpineShadowCorrection(ScanEngine.Image(done.Image),
                new SpineShadowResult(Edge(done.Edge), done.Depth, done.WidthInches, done.MaxGain, done.ProtectedFraction));
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The edge of a page cut from a spread that runs along the spine, turned by the book's rotation; null for a page not cut from a spread.</summary>
    public static PageEdge? GutterEdge(SpreadPart? spread, int rotationQuarterTurns)
    {
        try
        {
            if (spread is not { Part: { } part, Gutter: { } gutter }) return null;
            var axis = gutter.Axis == GutterAxis.Vertical ? BookAxis.Vertical : BookAxis.Horizontal;
            return LazyScanFfiMethods.SpineGutterEdge((byte)part, axis, rotationQuarterTurns) is { } edge ? Edge(edge) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The glare inside <paramref name="region"/> (the page's pixels; null: the whole page); no glare when the call fails.</summary>
    public GlareReading MeasureGlare(Quad? region = null)
    {
        try
        {
            if (_native?.MeasureGlare(region is { } r ? ScanEngine.Corners(r) : null) is not { } found) return GlareReading.None;
            return new GlareReading(found.ClippedShare, found.LargestBlobShare, found.HasGlare);
        }
        catch (Exception)
        {
            return GlareReading.None;
        }
    }

    /// <summary>A book page photographed open, drawn flat; null when its edges are not found or are straight, or the call fails.</summary>
    public RgbaImage? Flatten()
    {
        try
        {
            return _native?.Flatten() is { } flat ? ScanEngine.Image(flat) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The fingers at the page's margins painted with paper; null when there are none or the call fails.</summary>
    public RgbaImage? FillFingers()
    {
        try
        {
            return _native?.FillFingers() is { } filled ? ScanEngine.Image(filled) : null;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary>The page cut into its ink and the paper behind it; null when the call fails.</summary>
    public TextSplit? SplitText()
    {
        try
        {
            if (_native?.SplitText() is not { } split) return null;
            return new TextSplit(split.Mask, (int)split.Width, (int)split.Height, ScanEngine.Image(split.Background));
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary><paramref name="image"/> scanned at <paramref name="dpi"/> cut into its ink and the paper behind it; null when the call fails.</summary>
    public static TextSplit? SplitText(RgbaImage image, int dpi)
    {
        using var scan = Open(image, dpi);
        return scan.SplitText();
    }

    /// <summary>
    /// The page with <paramref name="settings"/> applied and then <paramref name="colorMode"/>: the page itself when they change
    /// nothing; null when the call fails.
    /// </summary>
    public RgbaImage? Adjust(AdjustmentSettings settings, ColorMode colorMode)
    {
        if (settings.IsIdentity && colorMode == ColorMode.Color) return _page;
        try
        {
            var asked = new PageAdjustments(settings.AutoEnhance, settings.Brightness, settings.Contrast, settings.Saturation,
                                            settings.Sharpness, settings.Descreen, settings.RestoreFadedColors,
                                            settings.BlackWhiteThreshold, settings.RemoveSpecks);
            var color = colorMode switch
            {
                ColorMode.Grayscale => AdjustColor.Grayscale,
                ColorMode.BlackWhite => AdjustColor.BlackWhite,
                _ => AdjustColor.Color,
            };
            if (_native is null) return null;
            return _native.Adjust(asked, color) is { } adjusted ? ScanEngine.Image(adjusted) : _page;
        }
        catch (Exception)
        {
            return null;
        }
    }

    /// <summary><paramref name="image"/> scanned at <paramref name="dpi"/> with <paramref name="settings"/> applied; null when the call fails.</summary>
    public static RgbaImage? Adjust(AdjustmentSettings settings, RgbaImage image, ColorMode colorMode, int dpi)
    {
        if (settings.IsIdentity && colorMode == ColorMode.Color) return image;
        using var scan = Open(image, dpi);
        return scan.Adjust(settings, colorMode);
    }

    public void Dispose() => _native?.Dispose();

    private static EnhanceKind Kind(DocumentEnhanceMode mode) => mode switch
    {
        DocumentEnhanceMode.Color => EnhanceKind.Color,
        DocumentEnhanceMode.Gray => EnhanceKind.Gray,
        DocumentEnhanceMode.BlackAndWhite => EnhanceKind.BlackAndWhite,
        DocumentEnhanceMode.Photo => EnhanceKind.Photo,
        DocumentEnhanceMode.Whiteboard => EnhanceKind.Whiteboard,
        _ => EnhanceKind.Auto,
    };

    private static DocumentEnhanceMode Mode(EnhanceKind kind) => kind switch
    {
        EnhanceKind.Color => DocumentEnhanceMode.Color,
        EnhanceKind.Gray => DocumentEnhanceMode.Gray,
        EnhanceKind.BlackAndWhite => DocumentEnhanceMode.BlackAndWhite,
        EnhanceKind.Photo => DocumentEnhanceMode.Photo,
        EnhanceKind.Whiteboard => DocumentEnhanceMode.Whiteboard,
        _ => DocumentEnhanceMode.Auto,
    };

    private static SpineEdge Edge(PageEdge edge) => edge switch
    {
        PageEdge.Left => SpineEdge.Left,
        PageEdge.Top => SpineEdge.Top,
        PageEdge.Right => SpineEdge.Right,
        _ => SpineEdge.Bottom,
    };

    private static PageEdge Edge(SpineEdge edge) => edge switch
    {
        SpineEdge.Left => PageEdge.Left,
        SpineEdge.Top => PageEdge.Top,
        SpineEdge.Right => PageEdge.Right,
        _ => PageEdge.Bottom,
    };
}
