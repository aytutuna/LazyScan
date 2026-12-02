using System.IO;
using System.Text.Json;
using Xunit;

namespace LazyScan.Core.Tests;

// The Rust scanner against what the C# page, sheet and photo code gave on the same scans (flatbed-csharp.json, scenes in
// FlatbedScenes.cs), and the fallbacks when it is not there.
public class FlatbedScannerTests
{
    private static JsonElement Vectors()
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Flatbed", "flatbed-csharp.json")));
        return json.RootElement.Clone();
    }

    private static void SameRegion(JsonElement expected, double cx, double cy, double w, double h, double angle, string what)
    {
        Assert.True(Math.Abs(expected.GetProperty("cx").GetDouble() - cx) < 0.5, $"{what}: center x {cx}");
        Assert.True(Math.Abs(expected.GetProperty("cy").GetDouble() - cy) < 0.5, $"{what}: center y {cy}");
        Assert.True(Math.Abs(expected.GetProperty("w").GetDouble() - w) < 0.5, $"{what}: width {w}");
        Assert.True(Math.Abs(expected.GetProperty("h").GetDouble() - h) < 0.5, $"{what}: height {h}");
        Assert.True(Math.Abs(expected.GetProperty("angle").GetDouble() - angle) < 0.05, $"{what}: angle {angle}");
    }

    [Fact]
    public void TheScenesAreTheOnesTheVectorsWereMadeFrom()
    {
        foreach (var scene in Vectors().GetProperty("scenes").EnumerateArray())
        {
            var image = FlatbedScenes.Scene(scene.GetProperty("name").GetString()!);
            Assert.Equal(scene.GetProperty("sceneChecksum").GetUInt32(), PhotoScenes.Checksum(image));
        }
    }

    [Fact]
    public void TheTextLayoutMatches()
    {
        foreach (var scene in Vectors().GetProperty("scenes").EnumerateArray())
        {
            string name = scene.GetProperty("name").GetString()!;
            using var scan = FlatbedScanner.Open(FlatbedScenes.Scene(name), FlatbedScenes.Dpi);
            var layout = scan.EstimateTextLayout();
            var expected = scene.GetProperty("textLayout");
            Assert.Equal(expected.GetProperty("axis").GetString(), layout.Axis.ToString());
            Assert.True(Math.Abs(expected.GetProperty("skew").GetDouble() - layout.SkewDegrees) < 0.01, $"{name}: skew {layout.SkewDegrees}");
            Assert.True(Math.Abs(expected.GetProperty("confidence").GetDouble() - layout.Confidence) < 0.01, $"{name}: confidence {layout.Confidence}");
            Assert.Equal(expected.GetProperty("inkPoints").GetInt32(), layout.InkPoints);
        }
    }

    [Fact]
    public void TheSheetMatches()
    {
        foreach (var scene in Vectors().GetProperty("scenes").EnumerateArray())
        {
            string name = scene.GetProperty("name").GetString()!;
            using var scan = FlatbedScanner.Open(FlatbedScenes.Scene(name), FlatbedScenes.Dpi);
            var found = scan.Native!.FindSheet();
            var expected = scene.GetProperty("sheet");
            Assert.Equal(expected.GetProperty("rejection").GetString(), found.Rejection.ToString());
            if (expected.GetProperty("page").ValueKind == JsonValueKind.Null)
            {
                Assert.Null(found.Sheet);
                continue;
            }
            var s = found.Sheet!;
            SameRegion(expected.GetProperty("page"), s.CenterX, s.CenterY, s.Width, s.Height, s.AngleDegrees, name + " sheet");
        }
    }

    [Fact]
    public void TheCorrectedPagesAreTheSamePixels()
    {
        foreach (var scene in Vectors().GetProperty("scenes").EnumerateArray())
        {
            string name = scene.GetProperty("name").GetString()!;
            using var scan = FlatbedScanner.Open(FlatbedScenes.Scene(name), FlatbedScenes.Dpi);
            foreach (var want in scene.GetProperty("corrections").EnumerateArray())
            {
                bool crop = want.GetProperty("crop").GetBoolean(), straighten = want.GetProperty("straighten").GetBoolean();
                var done = scan.Correct(crop, straighten);
                var expected = want.GetProperty("result");
                string what = $"{name} crop {crop} straighten {straighten}";
                if (expected.ValueKind == JsonValueKind.Null)
                {
                    Assert.True(done is null, what);
                    continue;
                }
                Assert.True(done is not null, what);
                Assert.Equal(expected.GetProperty("cropped").GetBoolean(), done!.Value.Geometry.Cropped);
                Assert.Equal(expected.GetProperty("basis").GetString(), done.Value.Geometry.Basis.ToString());
                Assert.True(Math.Abs(expected.GetProperty("angle").GetDouble() - done.Value.Geometry.AngleDegrees) < 0.01, what);
                Assert.Equal((expected.GetProperty("width").GetInt32(), expected.GetProperty("height").GetInt32()), (done.Value.Image.Width, done.Value.Image.Height));
                Assert.Equal(expected.GetProperty("checksum").GetUInt32(), PhotoScenes.Checksum(done.Value.Image));
            }
        }
    }

    [Fact]
    public void ThePhotosOnTheBedAreFoundAndCutTheSameWay()
    {
        foreach (var scene in Vectors().GetProperty("scenes").EnumerateArray())
        {
            string name = scene.GetProperty("name").GetString()!;
            using var scan = FlatbedScanner.Open(FlatbedScenes.Scene(name), FlatbedScenes.Dpi);
            var regions = scan.DetectPhotoRegions(new PhotoDetectorOptions());
            var expected = scene.GetProperty("photos").EnumerateArray().ToList();
            Assert.Equal(expected.Count, regions.Count);
            for (int i = 0; i < regions.Count; i++)
            {
                var r = regions[i];
                SameRegion(expected[i].GetProperty("region"), r.Center.X, r.Center.Y, r.Size.Width, r.Size.Height, r.AngleDegrees, $"{name} photo {i}");
                var cut = scan.ExtractPhoto(r, deskew: true);
                Assert.NotNull(cut);
                Assert.Equal((expected[i].GetProperty("width").GetInt32(), expected[i].GetProperty("height").GetInt32()), (cut!.Width, cut.Height));
                Assert.Equal(expected[i].GetProperty("checksum").GetUInt32(), PhotoScenes.Checksum(cut));
            }
        }
    }

    [Fact]
    public void ABadScanOrOptionsGiveWhatTheCodeGaveBeforeNotAnException()
    {
        using var scan = FlatbedScanner.Open(RgbaImage.Filled(40, 30, 200, 200, 200), 300);
        Assert.Empty(scan.DetectPhotoRegions(new PhotoDetectorOptions()));
        Assert.Null(scan.Correct(crop: false, straighten: false));
        Assert.Equal(TextAxis.Unknown, scan.EstimateTextLayout().Axis);
        var nowhere = new DetectedPhotoRegion(new PointD(double.NaN, 0), new SizeD(10, 10), 0);
        Assert.Null(scan.ExtractPhoto(nowhere, deskew: true));
    }
}
