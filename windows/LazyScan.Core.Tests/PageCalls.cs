namespace LazyScan.Core.Tests;

/// <summary>The Rust page steps called the way the C# code was, so that the tests written for it keep asking the same questions.</summary>
internal static class PageCalls
{
    public static DocumentEnhancement Enhance(RgbaImage image, DocumentEnhanceMode mode, double threshold = DocumentEnhancer.DefaultThreshold)
    {
        using var scan = PageScanner.Open(image, 100);
        return scan.Enhance(mode, threshold) ?? throw new InvalidOperationException("the page was not cleaned up");
    }

    public static BlankPageResult Analyze(RgbaImage image, int dpi, BlankPageOptions? options = null)
    {
        using var scan = PageScanner.Open(image, dpi);
        return scan.AnalyzeBlank(options ?? new BlankPageOptions());
    }

    public static BlankPageResult Analyze(GrayImage page, BlankPageOptions? options = null) =>
        Analyze(page.ToRgba(), (int)page.Dpi, options);

    public static PatchCodeHit? Detect(RgbaImage image, int dpi)
    {
        using var scan = PageScanner.Open(image, dpi);
        return scan.DetectPatchCode();
    }

    public static PatchCodeHit? Detect(GrayImage page) => Detect(page.ToRgba(), (int)page.Dpi);

    public static SpineShadowCorrection? Soften(RgbaImage image, int dpi, PageEdge edge)
    {
        using var scan = PageScanner.Open(image, dpi);
        return scan.SoftenSpineShadow(edge);
    }

    public static GlareReading Measure(RgbaImage image, Quad? region = null)
    {
        using var scan = PageScanner.Open(image, 100);
        return scan.MeasureGlare(region);
    }

    public static bool HasGlare(RgbaImage image, Quad? region = null) => Measure(image, region).HasGlare;

    public static RgbaImage? Flatten(RgbaImage image)
    {
        using var scan = PageScanner.Open(image, 100);
        return scan.Flatten();
    }

    public static RgbaImage? FillFingers(RgbaImage image, double dpi)
    {
        using var scan = PageScanner.Open(image, (int)dpi);
        return scan.FillFingers();
    }

    public static RgbaImage Apply(AdjustmentSettings settings, RgbaImage image, ColorMode colorMode, int dpi = ImagePipeline.DefaultDpi) =>
        PageScanner.Adjust(settings, image, colorMode, dpi) ?? throw new InvalidOperationException("the page was not adjusted");

    /// <summary>The C# code's banded run, for the tests that compare bands with one pass.</summary>
    public static RgbaImage Apply(AdjustmentSettings settings, RgbaImage image, ColorMode colorMode, int dpi, int bandRows) =>
        ImagePipeline.Apply(settings, image, colorMode, dpi, bandRows);
}
