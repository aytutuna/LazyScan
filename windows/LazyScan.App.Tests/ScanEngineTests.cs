using System.IO;
using LazyScan.Core;
using Xunit;

namespace LazyScan.App.Tests;

/// <summary>
/// A test that runs the corner model, skipped when scripts/fetch_docaligner.sh has not fetched it, unless
/// LAZYSCAN_REQUIRE_CORNER_MODEL=1 (CI fetches it), where it runs anyway and fails.
/// </summary>
public sealed class CornerModelFactAttribute : FactAttribute
{
    public CornerModelFactAttribute()
    {
        if (Environment.GetEnvironmentVariable("LAZYSCAN_REQUIRE_CORNER_MODEL") != "1" && !File.Exists(ScanEngine.DefaultModelPath))
        {
            Skip = "The corner model is not fetched (scripts/fetch_docaligner.sh).";
        }
    }
}

// Twin of Tests/LazyScanModelTests/FastViTCornerModelTests.swift: DocAligner's FastViT-T8 on the
// SmartDoc frames in Tests/Fixtures/Pages, here on ONNX Runtime's CPU through the Rust scanner: every
// corner of the page the import plans, after the refiner moved it onto the photo's edges, within 4 % of the photo's diagonal
// of the ground truth (LazyKit's binding test takes the same), and the page cut from it.
public class ScanEngineTests
{
    /// <summary>The farthest a corner may lie from the ground truth, as a share of the photo's diagonal.</summary>
    private const double Tolerance = 0.04;

    [CornerModelFact]
    public void FastViTFindsEveryPageWithinFourPercentOfTheDiagonal()
    {
        using var engine = ScanEngine.Create();
        Assert.True(engine.HasModel);
        Assert.True(engine.TryLoadModel(), "The model or ONNX Runtime did not load.");
        foreach (var photo in PageFixtures.All())
        {
            var image = PageFixtures.Read(photo);
            using var scanner = engine.Open(image);
            var plan = scanner.Plan();
            Assert.True(plan.ByModel, $"The corner model did not take the page in {photo.File}");
            double diagonal = Math.Sqrt((double)image.Width * image.Width + (double)image.Height * image.Height);
            var quad = Quad.FromCorners(plan.Corners.Corners);
            for (int i = 0; i < 4; i++)
            {
                double error = quad[i].DistanceTo(photo.Truth[i]) / diagonal;
                Assert.True(error < Tolerance, $"{photo.File} corner {i}: {error * 100:F2} % of the diagonal");
            }
            Assert.NotNull(scanner.CorrectedPage(plan.Corners));
        }
    }

    [Fact]
    public void AModelThatIsNotThereLeavesThePageSearchToTheImport()
    {
        using var engine = ScanEngine.Create(Path.Combine(Path.GetTempPath(), "no-such-model.onnx"));
        Assert.False(engine.HasModel);
        Assert.False(engine.TryLoadModel());
        var image = RgbaImage.Filled(64, 48, 120, 120, 120);
        using var scanner = engine.Open(image);
        var plan = scanner.Plan();
        Assert.False(plan.ByModel);
        Assert.Equal(PhotoImportAction.Review, plan.Action);
    }

    [Fact]
    public void AModelFileThatCannotBeLoadedFallsBackToThePageSearch()
    {
        string file = Path.Combine(Path.GetTempPath(), "lazyscan-bad-model-" + Guid.NewGuid().ToString("N") + ".onnx");
        File.WriteAllBytes(file, [1, 2, 3]);
        try
        {
            using var engine = ScanEngine.Create(file);
            Assert.True(engine.HasModel);
            Assert.False(engine.TryLoadModel());
            using var scanner = engine.Open(RgbaImage.Filled(64, 48, 120, 120, 120));
            var plan = scanner.Plan();
            Assert.False(plan.ByModel);
            Assert.Equal(PhotoImportAction.Review, plan.Action);
        }
        finally
        {
            File.Delete(file);
        }
    }

    [CornerModelFact]
    public void OnlyTheLibraryTheAppShipsIsLoaded()
    {
        using var engine = ScanEngine.Create();
        Assert.True(engine.TryLoadModel());
        var loaded = System.Diagnostics.Process.GetCurrentProcess().Modules.Cast<System.Diagnostics.ProcessModule>()
            .Where(m => string.Equals(m.ModuleName, "onnxruntime.dll", StringComparison.OrdinalIgnoreCase))
            .Select(m => m.FileName).ToList();
        Assert.Equal([Path.GetFullPath(ScanEngine.OnnxRuntimePath)], loaded, StringComparer.OrdinalIgnoreCase);
    }
}
