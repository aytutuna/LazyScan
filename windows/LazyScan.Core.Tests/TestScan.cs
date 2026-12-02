namespace LazyScan.Core.Tests;

/// <summary>The Rust scanner without the corner model (the tests have no model file), as the page search alone.</summary>
internal static class TestScan
{
    private static readonly ScanEngine Engine = ScanEngine.Create();

    public static PhotoImportPlan Plan(RgbaImage photo)
    {
        using var scanner = Engine.Open(photo);
        return scanner.Plan();
    }

    public static ScannedPage? CorrectedPage(RgbaImage photo, Quad corners)
    {
        using var scanner = Engine.Open(photo);
        return scanner.CorrectedPage(corners);
    }
}
