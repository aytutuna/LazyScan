using LazyScan.Core;
using Xunit;

namespace LazyScan.Core.Tests;

// Twin of Tests/LazyScanTests/GrayImageTests.swift: GrayImage, same
// cases, same bytes.

public class GrayImageTests
{
    [Fact]
    public void From_UsesRoundedRec601Luma()
    {
        var rgba = new byte[] { 255, 0, 0, 255, 0, 255, 0, 255, 0, 0, 255, 255, 255, 255, 255, 255 };
        var gray = GrayImage.Luma(new RgbaImage(4, 1, rgba));
        Assert.Equal(new byte[] { 76, 150, 29, 255 }, gray.Pixels);
        Assert.Equal((100.0, 1.0), (gray.Dpi, gray.Scale));
    }

    [Fact]
    public void Downsampled_AveragesTheCoveredPixels_RoundingDown()
    {
        var gray = new GrayImage(4, 2, [0, 10, 20, 31, 40, 50, 60, 70], dpi: 200);
        var half = gray.Downsampled(2, 1);
        Assert.Equal(new byte[] { 25, 45 }, half.Pixels);
        Assert.Equal((100.0, 0.5), (half.Dpi, half.Scale));
        Assert.Equal(new byte[] { 15, 30 }, new GrayImage(3, 1, [10, 20, 40]).Downsampled(2, 1).Pixels);
        Assert.Same(gray, gray.Downsampled(4, 2));
        Assert.Same(gray, gray.Downsampled(9, 9));
    }

    [Fact]
    public void Downsampled_MatchesRgbaImageResized()
    {
        var rng = new TestPages.Rng(77);
        var pixels = new byte[37 * 23];
        for (int i = 0; i < pixels.Length; i++) pixels[i] = (byte)rng.Below(256);
        var gray = new GrayImage(37, 23, pixels);
        var rgba = gray.ToRgba();
        foreach (var (w, h) in new[] { (10, 7), (36, 22), (1, 1), (19, 23) })
        {
            Assert.Equal(GrayImage.Luma(rgba.Resized(w, h)).Pixels, gray.Downsampled(w, h).Pixels);
        }
    }

    [Fact]
    public void FromAScan_IsAtTheAnalysisResolution()
    {
        var scan = TestPages.Enlarged(new GrayImage(3, 2, [0, 50, 100, 150, 200, 250]), 3);
        var gray = GrayImage.From(scan, 300);
        Assert.Equal((3, 2, 100.0), (gray.Width, gray.Height, gray.Dpi));
        Assert.Equal(1.0 / 3, gray.Scale, 12);
        Assert.Equal(new byte[] { 0, 50, 100, 150, 200, 250 }, gray.Pixels);
        // No finer than the analysis resolution: kept as it is.
        var coarse = GrayImage.From(scan, 75);
        Assert.Equal((9, 6, 75.0, 1.0), (coarse.Width, coarse.Height, coarse.Dpi, coarse.Scale));
        Assert.Same(coarse, coarse.AtResolution(100));
    }

    [Fact]
    public void Indexer_FilledAndToRgba()
    {
        var gray = GrayImage.Filled(2, 2, 9);
        Assert.Equal(new byte[] { 9, 9, 9, 9 }, gray.Pixels);
        var image = new GrayImage(2, 1, [3, 4]);
        Assert.Equal(4, image[1, 0]);
        Assert.Equal(new byte[] { 3, 3, 3, 255, 4, 4, 4, 255 }, image.ToRgba().Pixels);
        Assert.Throws<ArgumentException>(() => new GrayImage(2, 2, new byte[3]));
    }
}
