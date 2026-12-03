using System.IO;
using System.Text.Json;
using Xunit;

namespace LazyScan.Core.Tests;

// The Rust scanner against what the C# gutter search, cut and split gave on the same spreads (book-csharp.json, scenes in
// BookScenes.cs), and the fallbacks when it is not there.
public class BookScannerTests
{
    private static JsonElement Vectors()
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Book", "book-csharp.json")));
        return json.RootElement.Clone();
    }

    private static void SameGutter(JsonElement expected, GutterResult? found, string what)
    {
        if (expected.ValueKind == JsonValueKind.Null)
        {
            Assert.True(found is null, what);
            return;
        }
        Assert.True(found is not null, what);
        Assert.Equal(expected.GetProperty("axis").GetString(), found!.Axis.ToString());
        Assert.Equal(expected.GetProperty("kind").GetString(), found.Kind.ToString());
        Assert.True(Math.Abs(expected.GetProperty("position").GetInt32() - found.Position) <= 1, $"{what}: position {found.Position}");
        Assert.True(Math.Abs(expected.GetProperty("confidence").GetDouble() - found.Confidence) < 0.005, $"{what}: confidence {found.Confidence}");
    }

    private static GutterResult Gutter(JsonElement g) => new(Enum.Parse<GutterAxis>(g.GetProperty("axis").GetString()!), g.GetProperty("position").GetInt32(),
                                                             g.GetProperty("confidence").GetDouble(), Enum.Parse<GutterKind>(g.GetProperty("kind").GetString()!));

    [Fact]
    public void TheScenesAreTheOnesTheVectorsWereMadeFrom()
    {
        foreach (var scene in Vectors().GetProperty("scenes").EnumerateArray())
        {
            var image = BookScenes.Scene(scene.GetProperty("name").GetString()!);
            Assert.Equal(scene.GetProperty("sceneChecksum").GetUInt32(), PhotoScenes.Checksum(image));
        }
    }

    [Fact]
    public void TheGutterIsFoundWhereTheCodeFoundIt()
    {
        foreach (var scene in Vectors().GetProperty("scenes").EnumerateArray())
        {
            string name = scene.GetProperty("name").GetString()!;
            using var scan = BookScanner.Open(BookScenes.Scene(name), BookScenes.Dpi(name));
            SameGutter(scene.GetProperty("gutter"), scan.FindGutter(), name);
        }
    }

    [Fact]
    public void TheCutFollowsCutAtTheSameWay()
    {
        foreach (var scene in Vectors().GetProperty("scenes").EnumerateArray())
        {
            string name = scene.GetProperty("name").GetString()!;
            using var scan = BookScanner.Open(BookScenes.Scene(name), BookScenes.Dpi(name));
            foreach (var want in scene.GetProperty("cuts").EnumerateArray())
            {
                var at = Enum.Parse<BookCutAt>(want.GetProperty("cutAt").GetString()!);
                double? last = want.GetProperty("lastCut").ValueKind == JsonValueKind.Null ? null : want.GetProperty("lastCut").GetDouble();
                SameGutter(want.GetProperty("result"), scan.Cut(new BookSplitOptions(0, false, false, at, last)), $"{name} {at} {last}");
            }
        }
    }

    [Fact]
    public void ThePagesAreTheSamePixels()
    {
        foreach (var scene in Vectors().GetProperty("scenes").EnumerateArray())
        {
            string name = scene.GetProperty("name").GetString()!;
            using var scan = BookScanner.Open(BookScenes.Scene(name), BookScenes.Dpi(name));
            foreach (var want in scene.GetProperty("splits").EnumerateArray())
            {
                int turns = want.GetProperty("turns").GetInt32();
                bool rtl = want.GetProperty("rightToLeft").GetBoolean();
                var pages = scan.Split(Gutter(want.GetProperty("gutter")), turns, rtl);
                var expected = want.GetProperty("pages").EnumerateArray().ToList();
                string what = $"{name} turns {turns} rtl {rtl}";
                Assert.Equal(expected.Count, pages.Count);
                for (int i = 0; i < pages.Count; i++)
                {
                    Assert.Equal((expected[i].GetProperty("width").GetInt32(), expected[i].GetProperty("height").GetInt32()), (pages[i].Width, pages[i].Height));
                    Assert.True(expected[i].GetProperty("checksum").GetUInt32() == PhotoScenes.Checksum(pages[i]), $"{what}: page {i}");
                }
            }
        }
    }

    [Fact]
    public void ABadScanGivesWhatTheCodeGaveBeforeNotAnException()
    {
        using var scan = BookScanner.Open(RgbaImage.Filled(40, 30, 200, 200, 200), 300);
        Assert.Null(scan.FindGutter());
        var cut = scan.Cut(new BookSplitOptions());
        Assert.Equal((GutterAxis.Vertical, 20, GutterKind.Manual), (cut.Axis, cut.Position, cut.Kind));
        var tiny = BookScanner.Open(RgbaImage.Filled(1, 1, 0, 0, 0), 300);
        Assert.Empty(tiny.Split(new GutterResult(GutterAxis.Vertical, 1, 1, GutterKind.Manual), 0, false));
    }
}
