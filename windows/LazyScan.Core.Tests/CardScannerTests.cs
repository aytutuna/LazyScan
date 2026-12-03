using System.IO;
using System.Text.Json;
using Xunit;

namespace LazyScan.Core.Tests;

// The Rust scanner against what the C# card detector, layout and composer gave on the same beds and sides (idcard-csharp.json,
// scenes in CardScenes.cs), and the fallbacks when it is not there.
public class CardScannerTests
{
    private static JsonElement Vectors()
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "IdCard", "idcard-csharp.json")));
        return json.RootElement.Clone();
    }

    private static DetectedPhotoRegion? Region(JsonElement e) =>
        e.ValueKind == JsonValueKind.Null ? null
            : new DetectedPhotoRegion(new PointD(e.GetProperty("cx").GetDouble(), e.GetProperty("cy").GetDouble()),
                                      new SizeD(e.GetProperty("w").GetDouble(), e.GetProperty("h").GetDouble()), e.GetProperty("angle").GetDouble());

    private static void SameRegion(JsonElement expected, DetectedPhotoRegion? r, string what)
    {
        if (expected.ValueKind == JsonValueKind.Null)
        {
            Assert.True(r is null, what);
            return;
        }
        Assert.True(r is not null, what);
        Assert.True(Math.Abs(expected.GetProperty("cx").GetDouble() - r!.Center.X) < 0.5, $"{what}: center x {r.Center.X}");
        Assert.True(Math.Abs(expected.GetProperty("cy").GetDouble() - r.Center.Y) < 0.5, $"{what}: center y {r.Center.Y}");
        Assert.True(Math.Abs(expected.GetProperty("w").GetDouble() - r.Size.Width) < 0.5, $"{what}: width {r.Size.Width}");
        Assert.True(Math.Abs(expected.GetProperty("h").GetDouble() - r.Size.Height) < 0.5, $"{what}: height {r.Size.Height}");
        Assert.True(Math.Abs(expected.GetProperty("angle").GetDouble() - r.AngleDegrees) < 0.05, $"{what}: angle {r.AngleDegrees}");
    }

    private static void SamePick(JsonElement expected, IdCardPick pick, string what)
    {
        Assert.Equal(expected.GetProperty("kind").GetString(), pick.Kind.ToString());
        Assert.Equal(expected.GetProperty("needsManualCrop").GetBoolean(), pick.NeedsManualCrop);
        SameRegion(expected.GetProperty("region"), pick.Region, what);
    }

    private static void SameImage(JsonElement expected, RgbaImage got, string what)
    {
        Assert.Equal((expected.GetProperty("width").GetInt32(), expected.GetProperty("height").GetInt32()), (got.Width, got.Height));
        Assert.True(expected.GetProperty("checksum").GetUInt32() == PhotoScenes.Checksum(got), $"{what}: pixels");
    }

    private static SizeD? Size(JsonElement e) =>
        e.ValueKind == JsonValueKind.Null ? null : new SizeD(e.GetProperty("width").GetDouble(), e.GetProperty("height").GetDouble());

    private static RectD? Rect(JsonElement e) =>
        e.ValueKind == JsonValueKind.Null ? null
            : new RectD(e.GetProperty("x").GetDouble(), e.GetProperty("y").GetDouble(), e.GetProperty("width").GetDouble(), e.GetProperty("height").GetDouble());

    private static IdCardScanArea Area(JsonElement e) => new(e.GetProperty("dpi").GetInt32(), Size(e.GetProperty("pixelSize"))!.Value, Rect(e.GetProperty("selection")));

    [Fact]
    public void TheScenesAreTheOnesTheVectorsWereMadeFrom()
    {
        foreach (var bed in Vectors().GetProperty("beds").EnumerateArray())
        {
            Assert.Equal(bed.GetProperty("sceneChecksum").GetUInt32(), PhotoScenes.Checksum(CardScenes.Bed(bed.GetProperty("name").GetString()!)));
        }
    }

    [Fact]
    public void TheCardIsFoundAndCutWhereTheCodeFoundIt()
    {
        foreach (var bed in Vectors().GetProperty("beds").EnumerateArray())
        {
            string name = bed.GetProperty("name").GetString()!;
            var image = CardScenes.Bed(name);
            using var scan = CardScanner.Open(image, CardScenes.Dpi(name));
            foreach (var want in bed.GetProperty("picks").EnumerateArray())
            {
                var fallback = Region(want.GetProperty("fallback"));
                string what = $"{name} fallback {fallback is not null}";
                var pick = scan.Detect(fallback);
                SamePick(want.GetProperty("pick"), pick, what);
                SameImage(want.GetProperty("cut"), scan.Extract(pick, image), what);
            }
        }
    }

    [Fact]
    public void TheCardIsPickedAmongRegionsTheSameWay()
    {
        foreach (var want in Vectors().GetProperty("pickCards").EnumerateArray())
        {
            var regions = want.GetProperty("regions").EnumerateArray().Select(r => Region(r)!).ToList();
            var pick = CardScanner.PickCard(regions, want.GetProperty("dpi").GetInt32(), Size(want.GetProperty("imageSize"))!.Value, Region(want.GetProperty("fallback")));
            SamePick(want.GetProperty("pick"), pick, "pick");
        }
    }

    [Fact]
    public void TheScoresMatch()
    {
        foreach (var want in Vectors().GetProperty("scores").EnumerateArray())
        {
            double expected = want.GetProperty("score").GetDouble(), got = CardScanner.Score(Region(want.GetProperty("region"))!, want.GetProperty("dpi").GetInt32());
            Assert.True(Math.Abs(expected - got) <= 1e-9 * Math.Max(1, Math.Abs(expected)) || expected == got, $"score {got} (expected {expected})");
        }
    }

    [Fact]
    public void TheFrontsPlaceOnTheBackMatches()
    {
        foreach (var want in Vectors().GetProperty("frontPlaces").EnumerateArray())
        {
            var place = CardScanner.FrontPlaceOnBack(Region(want.GetProperty("front"))!, Area(want.GetProperty("frontArea")), Area(want.GetProperty("backArea")));
            SameRegion(want.GetProperty("result"), place, "place");
        }
    }

    [Fact]
    public void TheLayoutsMatch()
    {
        var wants = Vectors().GetProperty("places").EnumerateArray().ToList();
        var cases = CardScenes.Places();
        Assert.Equal(cases.Count, wants.Count);
        for (int i = 0; i < cases.Count; i++)
        {
            var layout = CardScanner.Place(cases[i].Front, cases[i].Back, cases[i].Paper);
            var expected = wants[i].GetProperty("result");
            void Same(string name, RectD? got)
            {
                var e = Rect(expected.GetProperty(name));
                Assert.Equal(e is null, got is null);
                if (e is null) return;
                Assert.Equal(e.Value.X, got!.Value.X, 9);
                Assert.Equal(e.Value.Y, got.Value.Y, 9);
                Assert.Equal(e.Value.Width, got.Value.Width, 9);
                Assert.Equal(e.Value.Height, got.Value.Height, 9);
            }
            Same("front", layout.Front);
            Same("back", layout.Back);
            Assert.Equal(expected.GetProperty("scale").GetDouble(), layout.Scale, 9);
            Assert.Equal(expected.GetProperty("backOnOwnPage").GetBoolean(), layout.BackOnOwnPage);
        }
    }

    [Fact]
    public void TheComposedPagesAreTheSamePixels()
    {
        var wants = Vectors().GetProperty("composes").EnumerateArray().ToList();
        var cases = CardScenes.Composes();
        Assert.Equal(cases.Count, wants.Count);
        for (int i = 0; i < cases.Count; i++)
        {
            var (front, back, dpi, paper) = cases[i];
            var pages = CardScanner.Compose(front, back, dpi, paper);
            var expected = wants[i].GetProperty("pages").EnumerateArray().ToList();
            Assert.Equal(expected.Count, pages.Count);
            for (int p = 0; p < pages.Count; p++) SameImage(expected[p], pages[p], $"compose {i} page {p}");
            SameImage(wants[i].GetProperty("preview"), CardScanner.ComposePreview(front, back, dpi, paper), $"preview {i}");
        }
    }

    [Fact]
    public void ABadScanOrSizeGivesWhatTheCodeGaveBeforeNotAnException()
    {
        var image = RgbaImage.Filled(40, 30, 200, 200, 200);
        using var scan = CardScanner.Open(image, 300);
        var nowhere = new DetectedPhotoRegion(new PointD(double.NaN, 0), new SizeD(10, 10), 0);
        Assert.Same(image, scan.Extract(new IdCardPick(nowhere, IdCardPickKind.Card), image));
        var none = CardScanner.PickCard([nowhere], 300, new SizeD(40, 30));
        Assert.Equal(IdCardPickKind.WholeScan, none.Kind);
        Assert.Null(CardScanner.FrontPlaceOnBack(nowhere, new IdCardScanArea(300, new SizeD(40, 30), null), new IdCardScanArea(300, new SizeD(40, 30), null)));
        var layout = CardScanner.Place(new SizeD(0, 0), null, new SizeD(8.5, 11));
        Assert.Equal(1, layout.Scale);
        var side = new IdCardSide(image, 300);
        Assert.Same(image, Assert.Single(CardScanner.Compose(side, null, 300, new SizeD(0, 0))));
    }
}
