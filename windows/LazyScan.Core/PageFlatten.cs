namespace LazyScan.Core;

/// <summary>
/// Draws the page of a book taken by a camera flat (<see cref="PageScanner.Flatten"/>), right after
/// <see cref="PerspectiveStep"/>; the photo stays the other version. Once only, as <see cref="EnhanceStep"/>:
/// pages not cut out along their corners, pages already cleaned up or filtered, and pages with edges that
/// are not found or are straight stay as they are.
/// </summary>
public sealed class FlattenStep : IPageStep
{
    public string Name => "flatten";

    public ScannedPage Apply(ScannedPage page)
    {
        if (page.Capture is not { Scale: not null, Enhancement: null, Filter: null } capture
            || page.Geometry?.Basis != GeometryBasis.Perspective) return page;
        using var scan = PageScanner.Open(page.Image, page.Dpi);
        if (scan.Flatten() is not { } flat) return page;
        return page.WithImage(flat).WithCapture(capture with { Flattened = true });
    }
}

/// <summary>
/// Paints the fingers at the margins of a camera's page with paper (<see cref="PageScanner.FillFingers"/>);
/// runs where <see cref="FlattenStep"/> does, with the same conditions.
/// </summary>
public sealed class FingerFillStep : IPageStep
{
    public string Name => "fingers";

    public ScannedPage Apply(ScannedPage page)
    {
        if (page.Capture is not { Scale: not null, Enhancement: null, Filter: null } capture
            || page.Geometry?.Basis != GeometryBasis.Perspective) return page;
        using var scan = PageScanner.Open(page.Image, page.Dpi);
        if (scan.FillFingers() is not { } filled) return page;
        return page.WithImage(filled).WithCapture(capture with { FingersFilled = true });
    }
}
