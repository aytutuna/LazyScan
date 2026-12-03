using System.IO;
using System.Text.Json;
using Xunit;

namespace LazyScan.Core.Tests;

// The Rust scanner against what the C# receipt search, cut, enhancer, stack and date reader gave on the same beds
// (receipt-csharp.json, scenes in ReceiptScenes.cs), and the fallbacks when it is not there.
public class ReceiptScannerTests
{
    private static JsonElement Vectors()
    {
        using var json = JsonDocument.Parse(File.ReadAllText(Path.Combine(AppContext.BaseDirectory, "Fixtures", "Receipt", "receipt-csharp.json")));
        return json.RootElement.Clone();
    }

    private static void SameRegion(JsonElement expected, DetectedPhotoRegion r, string what)
    {
        Assert.True(Math.Abs(expected.GetProperty("cx").GetDouble() - r.Center.X) < 0.5, $"{what}: center x {r.Center.X}");
        Assert.True(Math.Abs(expected.GetProperty("cy").GetDouble() - r.Center.Y) < 0.5, $"{what}: center y {r.Center.Y}");
        Assert.True(Math.Abs(expected.GetProperty("w").GetDouble() - r.Size.Width) < 0.5, $"{what}: width {r.Size.Width}");
        Assert.True(Math.Abs(expected.GetProperty("h").GetDouble() - r.Size.Height) < 0.5, $"{what}: height {r.Size.Height}");
        Assert.True(Math.Abs(expected.GetProperty("angle").GetDouble() - r.AngleDegrees) < 0.05, $"{what}: angle {r.AngleDegrees}");
    }

    private static DetectedPhotoRegion Region(JsonElement e) =>
        new(new PointD(e.GetProperty("cx").GetDouble(), e.GetProperty("cy").GetDouble()),
            new SizeD(e.GetProperty("w").GetDouble(), e.GetProperty("h").GetDouble()), e.GetProperty("angle").GetDouble());

    private static void SameImage(JsonElement expected, RgbaImage? got, string what)
    {
        if (expected.ValueKind == JsonValueKind.Null || (expected.TryGetProperty("checksum", out var c) && c.ValueKind == JsonValueKind.Null))
        {
            Assert.True(got is null, what);
            return;
        }
        Assert.True(got is not null, what);
        Assert.Equal((expected.GetProperty("width").GetInt32(), expected.GetProperty("height").GetInt32()), (got!.Width, got.Height));
        Assert.True(expected.GetProperty("checksum").GetUInt32() == PhotoScenes.Checksum(got), $"{what}: pixels");
    }

    [Fact]
    public void TheScenesAreTheOnesTheVectorsWereMadeFrom()
    {
        foreach (var bed in Vectors().GetProperty("beds").EnumerateArray())
        {
            Assert.Equal(bed.GetProperty("sceneChecksum").GetUInt32(), PhotoScenes.Checksum(ReceiptScenes.Bed(bed.GetProperty("name").GetString()!)));
        }
        foreach (var e in Vectors().GetProperty("enhance").EnumerateArray())
        {
            Assert.Equal(e.GetProperty("sceneChecksum").GetUInt32(), PhotoScenes.Checksum(ReceiptScenes.ToClean(e.GetProperty("name").GetString()!)));
        }
    }

    [Fact]
    public void TheReceiptsAreFoundWhereTheCodeFoundThem()
    {
        foreach (var bed in Vectors().GetProperty("beds").EnumerateArray())
        {
            string name = bed.GetProperty("name").GetString()!;
            using var scan = ReceiptScanner.Open(ReceiptScenes.Bed(name), ReceiptScenes.Dpi(name));
            foreach (var search in bed.GetProperty("searches").EnumerateArray())
            {
                string label = search.GetProperty("search").GetString()!;
                var options = label switch
                {
                    "single" => new ReceiptDetectorOptions { SingleReceipt = true },
                    "max1" => new ReceiptDetectorOptions { MaxReceipts = 1 },
                    _ => new ReceiptDetectorOptions(),
                };
                var (found, leftOut) = scan.FindCounting(options);
                var expected = search.GetProperty("receipts").EnumerateArray().ToList();
                Assert.True(expected.Count == found.Count, $"{name} {label}: {found.Count} receipts");
                Assert.Equal(search.GetProperty("leftOut").GetInt32(), leftOut);
                for (int i = 0; i < found.Count; i++)
                {
                    SameRegion(expected[i], found[i].Region, $"{name} {label} {i}");
                    Assert.Equal(expected[i].GetProperty("basis").GetString(), found[i].Basis.ToString());
                }
            }
        }
    }

    [Fact]
    public void TheCutReceiptsAreTheSamePixels()
    {
        foreach (var bed in Vectors().GetProperty("beds").EnumerateArray())
        {
            string name = bed.GetProperty("name").GetString()!;
            int dpi = ReceiptScenes.Dpi(name);
            using var scan = ReceiptScanner.Open(ReceiptScenes.Bed(name), dpi);
            int i = 0;
            foreach (var cut in bed.GetProperty("cuts").EnumerateArray())
            {
                var region = Region(cut);
                SameImage(cut.GetProperty("image"), scan.Extract(region), $"{name} cut {i}");
                SameImage(cut.GetProperty("enhanced"), scan.ExtractEnhanced(region), $"{name} enhanced {i}");
                i++;
            }
        }
    }

    [Fact]
    public void TheEnhancedReceiptsAreTheSamePixels()
    {
        foreach (var e in Vectors().GetProperty("enhance").EnumerateArray())
        {
            var done = ReceiptScanner.Enhance(ReceiptScenes.ToClean(e.GetProperty("name").GetString()!), e.GetProperty("dpi").GetInt32());
            SameImage(e, done, e.GetProperty("name").GetString()!);
        }
    }

    [Fact]
    public void TheStackedPiecesAreTheSamePixels() =>
        SameImage(Vectors().GetProperty("stack"), ReceiptScanner.Stack(ReceiptScenes.Pieces()), "stack");

    [Fact]
    public void TheDatesAreTheOnesTheCodeRead()
    {
        var dates = Vectors().GetProperty("dates");
        var today = DocumentDate.TryCreate(int.Parse(dates.GetProperty("today").GetString()![..4]), int.Parse(dates.GetProperty("today").GetString()!.Substring(5, 2)),
                                            int.Parse(dates.GetProperty("today").GetString()![8..]))!.Value;
        foreach (var c in dates.GetProperty("cases").EnumerateArray())
        {
            var lines = c.GetProperty("lines").EnumerateArray().Select(l => l.GetString()!).ToList();
            var date = ReceiptScanner.FindDate(lines, today, c.GetProperty("dayFirst").GetBoolean(), c.GetProperty("yearFirst").GetBoolean());
            string? expected = c.GetProperty("date").GetString();
            Assert.True(expected == date?.ToString(), $"{string.Join(" | ", lines)}: {date?.ToString() ?? "none"} (expected {expected ?? "none"})");
        }
    }

    [Fact]
    public void ABadScanOrRegionGivesWhatTheCodeGaveBeforeNotAnException()
    {
        using var scan = ReceiptScanner.Open(RgbaImage.Filled(40, 30, 200, 200, 200), 300);
        var (found, leftOut) = scan.FindCounting();
        Assert.Empty(found);
        Assert.Equal(0, leftOut);
        var nowhere = new DetectedPhotoRegion(new PointD(double.NaN, 0), new SizeD(10, 10), 0);
        Assert.Null(scan.Extract(nowhere));
        Assert.Null(scan.ExtractEnhanced(nowhere));
        Assert.Null(ReceiptScanner.FindDate([], new DocumentDate(2026, 2, 30), true, false));
        var piece = RgbaImage.Filled(4, 4, 1, 2, 3);
        Assert.Same(piece, ReceiptScanner.Stack([piece]));
    }
}
