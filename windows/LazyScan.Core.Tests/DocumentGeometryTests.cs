using LazyScan.Core;
using Xunit;

namespace LazyScan.Core.Tests;

// Twin of Tests/LazyScanTests/DocumentGeometryTests.swift: crop to the page and straighten
// it, on the same synthetic pages (TestPages, byte-identical, checked by checksum).

public class DocumentGeometryTests
{
    private static RgbaImage Rgba(GrayImage page) => page.ToRgba();

    private static (RgbaImage Image, PageGeometry Geometry)? Correct(RgbaImage page, bool crop, bool straighten)
    {
        using var scan = FlatbedScanner.Open(page, 100);
        return scan.Correct(crop, straighten);
    }

    // MARK: - The pages are the same on both platforms

    [Fact]
    public void GeometryPages_AreTheSameBytesOnBothPlatforms()
    {
        Assert.Equal(0xF559B7D5u, TestPages.Checksum(TestPages.TextPage()));
        Assert.Equal(0x944A54E5u, TestPages.Checksum(TestPages.Turned(TestPages.TextPage(), TestPages.Plus3, 245)));
        Assert.Equal(0x04B32746u, TestPages.Checksum(TestPages.Turned(TestPages.TextPage(), TestPages.Minus1Point5, 245)));
        Assert.Equal(0x25E92C27u, TestPages.Checksum(TestPages.SheetOnBackdrop(TestPages.Plus2, 245, 250, 2, 0x5EE70001)));
        Assert.Equal(0xA9450876u, TestPages.Checksum(TestPages.SheetOnBackdrop(TestPages.Minus4, 30, 240, 0, 0x5EE70002)));
        // Turning by nothing changes nothing.
        Assert.Equal(0xF559B7D5u, TestPages.Checksum(TestPages.Turned(TestPages.TextPage(), TestPages.Straight, 245)));
    }

    // MARK: - Text lines

    private static TextLayout Layout(GrayImage page)
    {
        using var scan = FlatbedScanner.Open(page.ToRgba(), 100);
        return scan.EstimateTextLayout();
    }

    [Theory]
    [InlineData(3.0)]
    [InlineData(-1.5)]
    [InlineData(6.5)]
    public void EstimateTextLayout_RecoversTheSkew(double degrees)
    {
        var turn = degrees switch { 3.0 => TestPages.Plus3, -1.5 => TestPages.Minus1Point5, _ => TestPages.Plus6Point5 };
        var layout = Layout(TestPages.Turned(TestPages.TextPage(), turn, 245));
        Assert.Equal(TextAxis.Horizontal, layout.Axis);
        Assert.True(layout.IsConfident, $"confidence {layout.Confidence}, points {layout.InkPoints}");
        Assert.InRange(layout.SkewDegrees, turn.Degrees - 0.15, turn.Degrees + 0.15);
    }

    [Fact]
    public void EstimateTextLayout_StraightText_IsStraight()
    {
        var layout = Layout(TestPages.TextPage());
        Assert.Equal(TextAxis.Horizontal, layout.Axis);
        Assert.True(layout.IsConfident);
        Assert.InRange(layout.SkewDegrees, -0.1, 0.1);
    }

    [Fact]
    public void EstimateTextLayout_PageOnItsSide_HasVerticalLines()
    {
        var sideways = GrayImage.Luma(TestPages.Turned(TestPages.TextPage(), TestPages.Plus2, 245).ToRgba().RotatedQuarterTurns(1));
        var layout = Layout(sideways);
        Assert.Equal(TextAxis.Vertical, layout.Axis);
        Assert.True(layout.IsConfident);
        // Turning the page a quarter keeps the skew's sense: the columns lean the same way.
        Assert.InRange(layout.SkewDegrees, TestPages.Plus2.Degrees - 0.15, TestPages.Plus2.Degrees + 0.15);
    }

    [Fact]
    public void EstimateTextLayout_BlankPage_IsNotConfident()
    {
        foreach (var page in new[] { TestPages.CleanBlank(), TestPages.NoisyBlank(), TestPages.PageNumber() })
        {
            var layout = Layout(page);
            Assert.False(layout.IsConfident);
        }
    }

    // MARK: - Page edges

    // MARK: - Correct (full resolution)

    [Fact]
    public void Correct_SheetOnADarkBackdrop_GivesTheSheetUpright()
    {
        var page = TestPages.SheetOnBackdrop(TestPages.Minus4, 30, 240, 0, 0x5EE70002);
        var result = Correct(Rgba(page), crop: true, straighten: true)!.Value;
        Assert.True(result.Geometry.Cropped);
        Assert.InRange(result.Geometry.AngleDegrees, TestPages.Minus4.Degrees - 0.3, TestPages.Minus4.Degrees + 0.3);
        Assert.InRange(result.Image.Width, TestPages.SheetWidth - 4, TestPages.SheetWidth + 2);
        Assert.InRange(result.Image.Height, TestPages.SheetHeight - 4, TestPages.SheetHeight + 2);
        // No backdrop left along the edges: the outermost rows and columns are paper.
        var gray = GrayImage.Luma(result.Image);
        foreach (int x in new[] { 0, gray.Width - 1 }) Assert.True(ColumnMean(gray, x) > 150, $"column {x}: {ColumnMean(gray, x)}");
        foreach (int y in new[] { 0, gray.Height - 1 }) Assert.True(RowMean(gray, y) > 150, $"row {y}: {RowMean(gray, y)}");
    }

    [Fact]
    public void Correct_WhiteSheetOnALid_TrimsTheShadow()
    {
        var page = TestPages.SheetOnBackdrop(TestPages.Plus2, 245, 250, 2, 0x5EE70001);
        var result = Correct(Rgba(page), crop: true, straighten: true)!.Value;
        Assert.True(result.Geometry.Cropped);
        Assert.InRange(result.Image.Width, TestPages.SheetWidth - 4, TestPages.SheetWidth + 2);
        Assert.InRange(result.Image.Height, TestPages.SheetHeight - 4, TestPages.SheetHeight + 2);
        var gray = GrayImage.Luma(result.Image);
        foreach (int x in new[] { 0, gray.Width - 1 }) Assert.True(ColumnMean(gray, x) > 230, $"column {x}: {ColumnMean(gray, x)}");
        foreach (int y in new[] { 0, gray.Height - 1 }) Assert.True(RowMean(gray, y) > 230, $"row {y}: {RowMean(gray, y)}");
    }

    [Fact]
    public void Correct_NothingAskedOrNothingFound_LeavesThePage()
    {
        var page = Rgba(TestPages.TextPage());
        Assert.Null(Correct(page, crop: false, straighten: false));
        Assert.Null(Correct(page, crop: true, straighten: true));
        Assert.Null(Correct(Rgba(TestPages.NoisyBlank()), crop: true, straighten: true));
    }

    [Fact]
    public void Correct_TurnedText_KeepsTheScanSizeAndStraightensIt()
    {
        var page = Rgba(TestPages.Turned(TestPages.TextPage(), TestPages.Plus3, 245));
        var result = Correct(page, crop: false, straighten: true)!.Value;
        Assert.Equal((850, 1100), (result.Image.Width, result.Image.Height));
        Assert.False(result.Geometry.Cropped);
        var after = Layout(GrayImage.Luma(result.Image));
        Assert.InRange(after.SkewDegrees, -0.15, 0.15);
    }

    // MARK: - Helpers

    [Fact]
    public void AngleText_HasOneDecimal()
    {
        Assert.Equal("2.4°", DocumentGeometry.AngleText(-2.4361));
        Assert.Equal("0.3°", DocumentGeometry.AngleText(0.25));
        var tr = System.Globalization.CultureInfo.GetCultureInfo("tr-TR");
        var before = System.Globalization.CultureInfo.CurrentCulture;
        try
        {
            System.Globalization.CultureInfo.CurrentCulture = tr;
            Assert.Equal("2,4°", DocumentGeometry.AngleText(-2.4361));
        }
        finally { System.Globalization.CultureInfo.CurrentCulture = before; }
    }

    private static double RowMean(GrayImage gray, int y)
    {
        long sum = 0;
        for (int x = 0; x < gray.Width; x++) sum += gray.Pixels[y * gray.Width + x];
        return (double)sum / gray.Width;
    }

    private static double ColumnMean(GrayImage gray, int x)
    {
        long sum = 0;
        for (int y = 0; y < gray.Height; y++) sum += gray.Pixels[y * gray.Width + x];
        return (double)sum / gray.Height;
    }
}
