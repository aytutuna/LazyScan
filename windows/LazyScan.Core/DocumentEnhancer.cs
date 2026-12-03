namespace LazyScan.Core;

/// <summary>How a page taken by a camera is cleaned up (<see cref="DocumentEnhancer"/>).</summary>
public enum DocumentEnhanceMode
{
    /// <summary>As <see cref="Color"/>, then gray when the page has no color left (<see cref="ColorAnalysis.IsEffectivelyGray(RgbaImage)"/>).</summary>
    Auto,
    /// <summary>The lighting evened out, the paper made white, a slight tint taken out, the print stretched to black, in color.</summary>
    Color,
    /// <summary>As <see cref="Color"/>, in gray.</summary>
    Gray,
    /// <summary>The gray page thresholded: black print on white paper, every pixel 0 or 255.</summary>
    BlackAndWhite,
    /// <summary>A photo: its levels stretched as a whole, nothing evened out.</summary>
    Photo,
    /// <summary>As <see cref="Color"/>, with the print left as dark as it is and its colors made stronger: a board of marker.</summary>
    Whiteboard,
}

/// <summary>
/// The look of a document page taken by a camera, chosen page by page: cleaned up (<see cref="DocumentEnhancer"/>
/// in <see cref="DocumentEnhanceMode.Auto"/>), as the camera saw it (cut out, nothing else), cleaned up in
/// gray or in black and white, or cleaned up as a whiteboard. Stored by its camelCase name; the first is the default and the fallback.
/// </summary>
public enum CaptureFilter
{
    Enhanced,
    Original,
    Grayscale,
    BlackAndWhite,
    Whiteboard,
}

public static class CaptureFilters
{
    /// <summary>The order the filters are offered in.</summary>
    public static IReadOnlyList<CaptureFilter> DisplayOrder { get; } =
        [CaptureFilter.Original, CaptureFilter.Enhanced, CaptureFilter.Whiteboard, CaptureFilter.Grayscale, CaptureFilter.BlackAndWhite];

    public static string Label(this CaptureFilter filter) => filter switch
    {
        CaptureFilter.Original => Loc.T("Original"),
        CaptureFilter.Grayscale => Loc.T("Grayscale"),
        CaptureFilter.BlackAndWhite => Loc.T("B&W"),
        CaptureFilter.Whiteboard => Loc.T("Whiteboard"),
        _ => Loc.T("Enhanced"),
    };

    /// <summary>The clean-up this filter runs; null for <see cref="CaptureFilter.Original"/>.</summary>
    public static DocumentEnhanceMode? Mode(this CaptureFilter filter) => filter switch
    {
        CaptureFilter.Original => null,
        CaptureFilter.Grayscale => DocumentEnhanceMode.Gray,
        CaptureFilter.BlackAndWhite => DocumentEnhanceMode.BlackAndWhite,
        CaptureFilter.Whiteboard => DocumentEnhanceMode.Whiteboard,
        _ => DocumentEnhanceMode.Auto,
    };

    /// <summary>The filter of a page cleaned up in <paramref name="mode"/> as asked for (before <see cref="DocumentEnhanceMode.Auto"/> is resolved); null for a photo, which has no filter.</summary>
    public static CaptureFilter? Of(DocumentEnhanceMode mode) => mode switch
    {
        DocumentEnhanceMode.Auto or DocumentEnhanceMode.Color => CaptureFilter.Enhanced,
        DocumentEnhanceMode.Gray => CaptureFilter.Grayscale,
        DocumentEnhanceMode.BlackAndWhite => CaptureFilter.BlackAndWhite,
        DocumentEnhanceMode.Whiteboard => CaptureFilter.Whiteboard,
        _ => null,
    };
}

/// <summary>A page cleaned up: its pixels and the mode applied (<see cref="DocumentEnhanceMode.Auto"/> resolved to color or gray).</summary>
public sealed record DocumentEnhancement(RgbaImage Image, DocumentEnhanceMode Mode);

/// <summary>
/// The look of a page taken by a camera is made by the Rust scanner (<see cref="PageScanner.Enhance"/>): the lighting evened out, so a
/// shadow across the sheet or a lamp's falloff leaves the paper one white, a slight tint of the paper taken out, and the print
/// stretched to black. What stays here are the modes a task asks for.
/// </summary>
public static class DocumentEnhancer
{
    /// <summary>The black and white threshold setting that gives exactly <see cref="Bilevel.Threshold"/>.</summary>
    public const double DefaultThreshold = 0.5;

    /// <summary>
    /// The mode for the pages of a task with <paramref name="settings"/>: <see cref="DocumentEnhanceMode.Photo"/>
    /// for photo tasks; else by the color mode: gray, black and white, or <see cref="DocumentEnhanceMode.Auto"/>
    /// for color (color where the page has color). A color task that collects pages in the queue takes the
    /// camera's filter instead (<see cref="TaskOptions.CameraFilter"/>): null for Original, no clean-up;
    /// receipts, cards and copies are always cleaned up.
    /// </summary>
    public static DocumentEnhanceMode? ModeFor(ScanSettings settings)
    {
        if (settings.Intent == ScanIntent.Photo) return DocumentEnhanceMode.Photo;
        return settings.ColorMode switch
        {
            ColorMode.Grayscale => DocumentEnhanceMode.Gray,
            ColorMode.BlackWhite => DocumentEnhanceMode.BlackAndWhite,
            _ => TaskCatalog.FlowOf(settings) == TaskFlowKind.DocumentQueue
                ? (settings.TaskOptions.CameraFilter ?? CaptureFilter.Enhanced).Mode()
                : DocumentEnhanceMode.Auto,
        };
    }

    /// <summary><paramref name="mode"/> for a shot of <paramref name="kind"/>: a photo print or an ID card is a photo, never evened out.</summary>
    public static DocumentEnhanceMode ModeFor(DocumentEnhanceMode mode, CaptureKind kind) =>
        kind is CaptureKind.Photo or CaptureKind.IdCard ? DocumentEnhanceMode.Photo : mode;
}
