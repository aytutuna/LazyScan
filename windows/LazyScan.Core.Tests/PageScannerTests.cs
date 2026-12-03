using System.IO;
using System.Text.Json;
using Xunit;

namespace LazyScan.Core.Tests;

// The Rust page steps against what the C# clean-up, cut-out, blank, separator, spine, glare, flatten and adjustment code gave on
// the same pages (page-csharp.json, pages in PageScenes.cs), and the fallbacks when the page cannot be held.
public class PageScannerTests
{
    private static readonly JsonElement Vectors = Load();

    private static JsonElement Load()
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "PageSteps", "page-csharp.json")));
        return json.RootElement.Clone();
    }

    public static IEnumerable<object[]> Cases(string family) =>
        Vectors.GetProperty(family).EnumerateArray().Select((_, i) => new object[] { i });

    public static IEnumerable<object[]> Enhance() => Cases("enhance");
    public static IEnumerable<object[]> Warp() => Cases("warp");
    public static IEnumerable<object[]> Blank() => Cases("blank");
    public static IEnumerable<object[]> Patch() => Cases("patch");
    public static IEnumerable<object[]> Spine() => Cases("spine");
    public static IEnumerable<object[]> Gutter() => Cases("gutter");
    public static IEnumerable<object[]> Glare() => Cases("glare");
    public static IEnumerable<object[]> Flatten() => Cases("flatten");
    public static IEnumerable<object[]> Fingers() => Cases("fingers");
    public static IEnumerable<object[]> Adjust() => Cases("adjust");

    private static JsonElement Case(string family, int i) => Vectors.GetProperty(family)[i];

    private static (RgbaImage Image, int Dpi) SceneOf(JsonElement c)
    {
        var scene = PageScenes.Scene(c.GetProperty("scene").GetString()!);
        Assert.Equal(c.GetProperty("sceneChecksum").GetUInt32(), PageScenes.Checksum(scene.Image));
        return scene;
    }

    private static void Near(double expected, double actual, string what) =>
        Assert.True(Math.Abs(expected - actual) <= 1e-9, $"{what}: {actual}, the C# code gave {expected}");

    [Theory, MemberData(nameof(Enhance))]
    public void TheCleanUpIsTheSamePixels(int i)
    {
        var c = Case("enhance", i);
        var (image, dpi) = SceneOf(c);
        using var scan = PageScanner.Open(image, dpi);
        var done = scan.Enhance(Enum.Parse<DocumentEnhanceMode>(c.GetProperty("mode").GetString()!), c.GetProperty("threshold").GetDouble());
        Assert.NotNull(done);
        Assert.Equal(c.GetProperty("applied").GetString(), done.Mode.ToString());
        Assert.Equal((c.GetProperty("width").GetInt32(), c.GetProperty("height").GetInt32()), (done.Image.Width, done.Image.Height));
        Assert.Equal(c.GetProperty("checksum").GetUInt32(), PageScenes.Checksum(done.Image));
    }

    [Theory, MemberData(nameof(Warp))]
    public void TheCutOutIsTheSamePixels(int i)
    {
        var c = Case("warp", i);
        var photo = PageScenes.Scene("fixture").Image;
        Assert.Equal(c.GetProperty("sceneChecksum").GetUInt32(), PageScenes.Checksum(photo));
        var n = c.GetProperty("corners").EnumerateArray().Select(v => v.GetDouble()).ToArray();
        var quad = new Quad(new PointD(n[0], n[1]), new PointD(n[2], n[3]), new PointD(n[4], n[5]), new PointD(n[6], n[7]));
        using var scan = PageScanner.Open(photo, 300);
        var cut = scan.Warp(quad, c.GetProperty("width").GetInt32(), c.GetProperty("height").GetInt32());
        var expected = c.GetProperty("checksum");
        if (expected.ValueKind == JsonValueKind.Null)
        {
            Assert.Null(cut);
            return;
        }
        Assert.NotNull(cut);
        Assert.Equal((c.GetProperty("width").GetInt32(), c.GetProperty("height").GetInt32()), (cut.Width, cut.Height));
        Assert.Equal(expected.GetUInt32(), PageScenes.Checksum(cut));
    }

    [Theory, MemberData(nameof(Blank))]
    public void TheBlankReadingIsTheSame(int i)
    {
        var c = Case("blank", i);
        var (image, dpi) = SceneOf(c);
        Assert.Equal(c.GetProperty("dpi").GetInt32(), dpi);
        using var scan = PageScanner.Open(image, dpi);
        var r = scan.AnalyzeBlank(new BlankPageOptions
        {
            Sensitivity = Enum.Parse<BlankSensitivity>(c.GetProperty("sensitivity").GetString()!),
            MarginInches = c.GetProperty("margin").GetDouble(),
        });
        Near(c.GetProperty("inkCoverage").GetDouble(), r.InkCoverage, "coverage");
        Assert.Equal(c.GetProperty("inkComponents").GetInt32(), r.InkComponents);
        Assert.Equal(c.GetProperty("largeDarkArea").GetBoolean(), r.HasLargeDarkArea);
        Assert.Equal(c.GetProperty("isBlank").GetBoolean(), r.IsBlank);
    }

    [Theory, MemberData(nameof(Patch))]
    public void TheSeparatorCodeIsTheSame(int i)
    {
        var c = Case("patch", i);
        var (image, dpi) = SceneOf(c);
        using var scan = PageScanner.Open(image, dpi);
        var hit = scan.DetectPatchCode();
        if (c.GetProperty("code").ValueKind == JsonValueKind.Null)
        {
            Assert.Null(hit);
            return;
        }
        Assert.NotNull(hit);
        Assert.Equal(c.GetProperty("code").GetString(), hit.Code.ToString());
        Assert.Equal(c.GetProperty("verticalBars").GetBoolean(), hit.VerticalBars);
        Assert.Equal(c.GetProperty("x").GetDouble(), hit.Bounds.X);
        Assert.Equal(c.GetProperty("y").GetDouble(), hit.Bounds.Y);
        Assert.Equal(c.GetProperty("width").GetDouble(), hit.Bounds.Width);
        Assert.Equal(c.GetProperty("height").GetDouble(), hit.Bounds.Height);
        Assert.Equal(c.GetProperty("length").GetInt32(), hit.Length);
    }

    [Theory, MemberData(nameof(Spine))]
    public void TheSoftenedSpineIsTheSamePixels(int i)
    {
        var c = Case("spine", i);
        var (image, dpi) = SceneOf(c);
        using var scan = PageScanner.Open(image, dpi);
        var done = scan.SoftenSpineShadow(Enum.Parse<PageEdge>(c.GetProperty("edge").GetString()!));
        if (c.GetProperty("checksum").ValueKind == JsonValueKind.Null)
        {
            Assert.Null(done);
            return;
        }
        Assert.NotNull(done);
        Assert.Equal(c.GetProperty("checksum").GetUInt32(), PageScenes.Checksum(done.Image));
        Assert.Equal(c.GetProperty("resultEdge").GetString(), done.Result.Edge.ToString());
        Near(c.GetProperty("depth").GetDouble(), done.Result.Depth, "depth");
        Near(c.GetProperty("widthInches").GetDouble(), done.Result.WidthInches, "width");
        Near(c.GetProperty("maxGain").GetDouble(), done.Result.MaxGain, "gain");
        Near(c.GetProperty("protectedFraction").GetDouble(), done.Result.ProtectedFraction, "protected");
    }

    [Theory, MemberData(nameof(Gutter))]
    public void TheEdgeAlongTheSpineIsTheSame(int i)
    {
        var c = Case("gutter", i);
        int? part = c.GetProperty("part").ValueKind == JsonValueKind.Null ? null : c.GetProperty("part").GetInt32();
        GutterResult? gutter = c.GetProperty("axis").ValueKind == JsonValueKind.Null
            ? null
            : new GutterResult(Enum.Parse<GutterAxis>(c.GetProperty("axis").GetString()!), 100, 1, default);
        var edge = PageScanner.GutterEdge(new SpreadPart(Guid.Empty, part, gutter), c.GetProperty("turns").GetInt32());
        Assert.Equal(c.GetProperty("edge").ValueKind == JsonValueKind.Null ? null : c.GetProperty("edge").GetString(), edge?.ToString());
    }

    [Theory, MemberData(nameof(Glare))]
    public void TheGlareIsTheSame(int i)
    {
        var c = Case("glare", i);
        var (image, dpi) = SceneOf(c);
        Quad? region = null;
        if (c.TryGetProperty("corners", out var corners))
        {
            var n = corners.EnumerateArray().Select(v => v.GetDouble()).ToArray();
            region = new Quad(new PointD(n[0], n[1]), new PointD(n[2], n[3]), new PointD(n[4], n[5]), new PointD(n[6], n[7]));
        }
        using var scan = PageScanner.Open(image, dpi);
        var r = scan.MeasureGlare(region);
        Near(c.GetProperty("clippedShare").GetDouble(), r.ClippedShare, "clipped");
        Near(c.GetProperty("largestBlobShare").GetDouble(), r.LargestBlobShare, "blob");
        Assert.Equal(c.GetProperty("hasGlare").GetBoolean(), r.HasGlare);
    }

    [Theory, MemberData(nameof(Flatten))]
    public void ACurvedPageIsDrawnFlatAsBefore(int i)
    {
        var c = Case("flatten", i);
        var (image, dpi) = SceneOf(c);
        using var scan = PageScanner.Open(image, dpi);
        var flat = scan.Flatten();
        if (c.GetProperty("checksum").ValueKind == JsonValueKind.Null) Assert.Null(flat);
        else Assert.Equal(c.GetProperty("checksum").GetUInt32(), PageScenes.Checksum(flat!));
    }

    [Theory, MemberData(nameof(Fingers))]
    public void FingersArePaintedOutAsBefore(int i)
    {
        var c = Case("fingers", i);
        var (image, _) = SceneOf(c);
        using var scan = PageScanner.Open(image, c.GetProperty("dpi").GetInt32());
        var filled = scan.FillFingers();
        if (c.GetProperty("checksum").ValueKind == JsonValueKind.Null) Assert.Null(filled);
        else Assert.Equal(c.GetProperty("checksum").GetUInt32(), PageScenes.Checksum(filled!));
    }

    [Theory, MemberData(nameof(Adjust))]
    public void TheAdjustmentsAreTheSamePixels(int i)
    {
        var c = Case("adjust", i);
        var (image, dpi) = SceneOf(c);
        Assert.Equal(c.GetProperty("dpi").GetInt32(), dpi);
        var settings = new AdjustmentSettings
        {
            AutoEnhance = c.GetProperty("autoEnhance").GetBoolean(),
            Brightness = c.GetProperty("brightness").GetDouble(),
            Contrast = c.GetProperty("contrast").GetDouble(),
            Saturation = c.GetProperty("saturation").GetDouble(),
            Sharpness = c.GetProperty("sharpness").GetDouble(),
            Descreen = c.GetProperty("descreen").GetBoolean(),
            RestoreFadedColors = c.GetProperty("restoreFadedColors").GetBoolean(),
            BlackWhiteThreshold = c.GetProperty("blackWhiteThreshold").GetDouble(),
            RemoveSpecks = c.GetProperty("removeSpecks").GetBoolean(),
        };
        var done = PageScanner.Adjust(settings, image, Enum.Parse<ColorMode>(c.GetProperty("color").GetString()!), dpi);
        Assert.NotNull(done);
        Assert.Equal(c.GetProperty("checksum").GetUInt32(), PageScenes.Checksum(done));
    }

    [Fact]
    public void AnAdjustmentThatChangesNothingGivesTheSamePage()
    {
        var image = PageScenes.Scene("gradient").Image;
        Assert.Same(image, PageScanner.Adjust(new AdjustmentSettings(), image, ColorMode.Color, 300));
    }

    [Fact]
    public void AStepThatCannotRunGivesNoPage()
    {
        var image = PageScenes.Scene("gradient").Image;
        using var scan = PageScanner.Open(image, 300);
        Assert.Null(scan.Enhance(DocumentEnhanceMode.Gray, double.NaN));
        Assert.Null(scan.Adjust(new AdjustmentSettings { Brightness = double.NaN }, ColorMode.Color));
        Assert.Null(scan.Warp(PageScenes.Rect(0, 0, double.NaN, 10), 10, 10));
        // A checker that cannot read the page finds nothing on it.
        Assert.False(scan.AnalyzeBlank(new BlankPageOptions { MarginInches = double.NaN }).IsBlank);
        Assert.Equal(GlareReading.None, scan.MeasureGlare(PageScenes.Rect(0, 0, double.NaN, 10)));
    }

    [Fact]
    public void AStepThatCannotRunLeavesThePageAsItWas()
    {
        var page = new ScannedPage(PageScenes.Scene("gradient").Image, 300, ColorMode.Color) { Source = PageSource.Scanner };
        Assert.Same(page, new AdjustmentStep(new AdjustmentSettings { Brightness = double.NaN }, ColorMode.Color).Apply(page));
        Assert.Same(page, new CleanUpStep(DocumentEnhanceMode.Gray, double.NaN).Apply(page));
    }

    [Fact]
    public void ThePageAndItsOtherVersionAreAdjustedTogether()
    {
        var asScanned = PageScenes.Scene("marker").Image;
        var page = new ScannedPage(asScanned, 300, ColorMode.Color)
            .WithGeometry(PageScenes.Scene("gradient").Image, new PageGeometry(true, 0, GeometryBasis.PageEdges));
        var step = new AdjustmentStep(new AdjustmentSettings { Contrast = 1.5 }, ColorMode.Grayscale);
        var done = step.Apply(page);
        Assert.NotSame(page, done);
        Assert.Equal(PageScanner.Adjust(step.Adjustments, asScanned, ColorMode.Grayscale, 300)!.Pixels, done.Alternate!.Image!.Pixels);
        Assert.Equal(PageScanner.Adjust(step.Adjustments, page.Image, ColorMode.Grayscale, 300)!.Pixels, done.Image.Pixels);
    }
}
