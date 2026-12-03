namespace LazyScan.Core;

// Twin of Sources/LazyScanKit/Pipeline/IdCard.swift: the ID card task. The front and the
// back of a card are scanned on the flatbed, the card is found on each scan (PhotoDetector), and
// both sides are laid out on one page at their real size (ID-1 is 85.60 × 53.98 mm).

/// <summary>
/// The page an ID card copy is laid out on (<see cref="TaskOptions.IdCardPaper"/>).
/// <see cref="Auto"/> comes first: it is the default and the fallback for a value a newer version
/// adds, and it is the default printer's paper when that is A4 or Letter, else the paper usual where
/// the user lives (<see cref="PaperSizes.DefaultForRegion"/>).
/// Stored as "auto", "a4", "letter".
/// </summary>
public enum IdCardPaper
{
    Auto,
    A4,
    Letter,
}

public static class IdCardPapers
{
    /// <summary>Every choice, Automatic first.</summary>
    public static IReadOnlyList<IdCardPaper> All { get; } = Enum.GetValues<IdCardPaper>();

    /// <summary>The stored name: "auto", "a4", "letter" (the Swift raw values).</summary>
    public static string RawValue(this IdCardPaper paper) => paper switch
    {
        IdCardPaper.Auto => "auto",
        IdCardPaper.A4 => "a4",
        IdCardPaper.Letter => "letter",
        _ => throw new ArgumentOutOfRangeException(nameof(paper), paper, null),
    };

    /// <summary>"Automatic", "A4", "Letter".</summary>
    public static string Label(this IdCardPaper paper) => paper switch
    {
        IdCardPaper.A4 => "A4",
        IdCardPaper.Letter => Loc.T("Letter"),
        _ => Loc.T("Automatic"),
    };

    /// <summary>The paper the copy is made on: A4 or Letter as chosen; for Automatic the usual paper in <paramref name="regionCode"/>.</summary>
    public static PaperSize Resolve(IdCardPaper paper, string? regionCode) => Resolve(paper, regionCode, null);

    /// <summary>
    /// The paper the copy is made on: A4 or Letter as chosen. Automatic is the default printer's
    /// paper (<paramref name="printerPaper"/>) when it is A4 or Letter, else the usual paper in
    /// <paramref name="regionCode"/>.
    /// </summary>
    public static PaperSize Resolve(IdCardPaper paper, string? regionCode, PaperSize? printerPaper) => paper switch
    {
        IdCardPaper.A4 => PaperSize.A4,
        IdCardPaper.Letter => PaperSize.Letter,
        _ => printerPaper is PaperSize.A4 or PaperSize.Letter ? printerPaper.Value : PaperSizes.DefaultForRegion(regionCode),
    };

    /// <summary>How a picker names a choice: "Automatic (A4)", "A4", "Letter".</summary>
    public static string ChoiceLabel(IdCardPaper paper, string? regionCode) => ChoiceLabel(paper, regionCode, null);

    /// <summary>How a picker names a choice, Automatic with the paper it is now: "Automatic (A4)", "A4", "Letter".</summary>
    public static string ChoiceLabel(IdCardPaper paper, string? regionCode, PaperSize? printerPaper) =>
        paper == IdCardPaper.Auto ? Loc.T("Automatic ({0})", Resolve(paper, regionCode, printerPaper).Label()) : paper.Label();
}

/// <summary>The guided steps of the ID card task: the front, the back (skippable), then checking and saving.</summary>
public static class IdCardSteps
{
    public const string FrontStepId = "front";
    public const string BackStepId = "back";
    public const string ReviewStepId = "review";

    /// <summary>
    /// Front, back, review. Only the front must be captured: the back is skipped for a card with
    /// nothing on its back, and the review captures nothing.
    /// </summary>
    public static IReadOnlyList<TaskStep> Steps =>
    [
        new TaskStep(FrontStepId, Loc.T("Front side"),
                     Loc.T("Place the card face down near a corner and scan."),
                     Loc.T("Scan front"),
                     Help: Loc.T("Close the lid before scanning."), ShortWord: Loc.T("Front|step")),
        new TaskStep(BackStepId, Loc.T("Back side"),
                     Loc.T("Turn the card over where it lies and scan."),
                     Loc.T("Scan back"), Skippable: true, RequiresCapture: false,
                     Help: Loc.T("Nothing printed on the back? Select No back side."), ShortWord: Loc.T("Back|step")),
        new TaskStep(ReviewStepId, Loc.T("Check and save"),
                     Loc.T("Check both sides, then save."),
                     Loc.T("Review"), RequiresCapture: false,
                     Help: Loc.T("Both sides go on one page at real size."), ShortWord: Loc.T("Check|step")),
    ];

    /// <summary>The button that leaves out the back of a card with nothing printed on it.</summary>
    public static string SkipBackLabel => Loc.T("No back side");

    /// <summary>The ID card review's line on privacy: the scans stay out of the Scans history.</summary>
    public static string PrivacyNote => Loc.T("Not kept in Scans history");

    /// <summary>The privacy line's full sentence, for its tooltip and screen readers.</summary>
    public static string PrivacyHelp => Loc.T("The scans stay on this computer and are cleared once you save or discard them.");

    /// <summary>The side a step scans; null for the review and any other step.</summary>
    public static PageSide? SideOf(string? stepId) => stepId switch
    {
        FrontStepId => PageSide.Front,
        BackStepId => PageSide.Back,
        _ => null,
    };

    /// <summary>The step that scans <paramref name="side"/>.</summary>
    public static string StepId(PageSide side) => side == PageSide.Front ? FrontStepId : BackStepId;

    /// <summary>
    /// Whether the scan screen offers to skip <paramref name="step"/>: only the back of an ID card,
    /// which may have nothing printed on it. The backs of a stack turned over by hand are left out
    /// with Keep fronts only instead, which also takes the backs scanned so far out of the queue.
    /// </summary>
    public static bool OffersSkip(TaskStep? step) => step is { Skippable: true, Id: BackStepId };
}

/// <summary>
/// A scan a side of an ID card was found on: its resolution, its size in pixels and the part of the
/// glass it covers (the selection, 0–1 of the glass; null for the whole glass).
/// </summary>
public sealed record IdCardScanArea(int Dpi, SizeD PixelSize, RectD? Selection);

/// <summary>How the card was found on a scan (<see cref="CardScanner.PickCard"/>).</summary>
public enum IdCardPickKind
{
    /// <summary>A region the size and shape of a card.</summary>
    Card,
    /// <summary>Nothing card-sized: the largest region found.</summary>
    LargestRegion,
    /// <summary>Nothing card-sized on the back: the place of the front, the card turned over where it lay.</summary>
    FrontPlace,
    /// <summary>Nothing found: the whole scan, to be cropped by hand.</summary>
    WholeScan,
}

/// <summary>Where the card is on a scan, and how sure that is.</summary>
public sealed record IdCardPick(DetectedPhotoRegion Region, IdCardPickKind Kind)
{
    /// <summary>Nothing was found: the crop has to be fixed by hand.</summary>
    public bool NeedsManualCrop => Kind == IdCardPickKind.WholeScan;

    /// <summary>What to check, shown under the side; null when the card was found.</summary>
    public string? Note => IdCardDetector.Note(Kind);
}

/// <summary>
/// What an ID-1 card measures. Finding it on a flatbed scan is the Rust scanner's (<see cref="CardScanner"/>), which picks the
/// region closest to a card in shape and size; passports (ID-3, up to 4.92 × 3.46 in) qualify too.
/// </summary>
public static class IdCardDetector
{
    /// <summary>Long side of an ID-1 card: 85.60 mm.</summary>
    public const double CardLongSideInches = 3.370;
    /// <summary>Short side of an ID-1 card: 53.98 mm.</summary>
    public const double CardShortSideInches = 2.125;
    /// <summary>Long side over short side of an ID-1 card (1.586).</summary>
    public const double CardAspect = CardLongSideInches / CardShortSideInches;

    /// <summary>The whole scan as a region.</summary>
    public static DetectedPhotoRegion WholeScan(SizeD imageSize) =>
        new(new PointD(imageSize.Width / 2, imageSize.Height / 2), imageSize, 0);

    /// <summary>What to check about a side, by how its card was found; null for a card.</summary>
    public static string? Note(IdCardPickKind kind) => kind switch
    {
        IdCardPickKind.LargestRegion => Loc.T("This does not look like the size of an ID card. Check the crop."),
        IdCardPickKind.FrontPlace => Loc.T("The card did not stand out on this scan, so the place of the front was used. Check the crop."),
        IdCardPickKind.WholeScan => Loc.T("No card was found, so the whole glass was kept. Fix the crop, or scan again with the lid closed."),
        _ => null,
    };
}

/// <summary>Where the sides go on the page, in inches from the top-left corner.</summary>
/// <param name="Scale">1 at real size; below 1 when the sides were made smaller to fit the page.</param>
/// <param name="BackOnOwnPage">The back lies on a second page.</param>
public sealed record IdCardLayoutResult(RectD Front, RectD? Back, double Scale, bool BackOnOwnPage = false)
{
    /// <summary>The sides were made smaller to fit: the copy is not at real size.</summary>
    public bool ScaledToFit => Scale < 1;
}

/// <summary>The texts about the sides on the page. Laying them out (<see cref="CardScanner.Place"/>): centred, one under the other, at real size when they fit, else one to a page.</summary>
public static class IdCardLayout
{
    /// <summary>Nothing comes closer to the paper's edges than this.</summary>
    public const double EdgeMarginInches = 0.25;

    /// <summary>The warning shown when the sides were made smaller to fit the page.</summary>
    public static string NotRealSizeMessage => Loc.T("Too large for the page at real size, so it was made smaller to fit. It is not at real size.");

    /// <summary>The note shown when the back was turned to match the front.</summary>
    public static string BackTurnedMessage => Loc.T("The back was turned to match the front. Use Rotate to change it.");

    /// <summary>One side is landscape and the other portrait (as they lie now): the back is a quarter turn off. A square side matches either.</summary>
    public static bool BackNeedsTurn(SizeD front, SizeD back) =>
        (front.Width > front.Height && back.Height > back.Width)
        || (front.Height > front.Width && back.Width > back.Height);

    /// <summary>"One A4 page, real size", "Front only, one Letter page, made smaller to fit", "Two A4 pages, one side each, real size".</summary>
    public static string Caption(PaperSize paper, bool hasBack, bool scaledToFit, bool backOnOwnPage = false) => (hasBack, scaledToFit) switch
    {
        (true, false) => backOnOwnPage
            ? Loc.T("Two {0} pages, one side each, real size", paper.Label())
            : Loc.T("One {0} page, real size", paper.Label()),
        (true, true) => backOnOwnPage
            ? Loc.T("Two {0} pages, one side each, made smaller to fit", paper.Label())
            : Loc.T("One {0} page, made smaller to fit", paper.Label()),
        (false, false) => Loc.T("Front only, one {0} page, real size", paper.Label()),
        (false, true) => Loc.T("Front only, one {0} page, made smaller to fit", paper.Label()),
    };
}

/// <summary>One side of a card as cut out of its scan, at the resolution it was scanned at.</summary>
public sealed record IdCardSide(RgbaImage Image, int Dpi)
{
    /// <summary>Its size on paper, in inches.</summary>
    public SizeD Inches => new(Image.Width / (double)Math.Max(1, Dpi), Image.Height / (double)Math.Max(1, Dpi));
}

/// <summary>The page the sides of a card are put on (<see cref="CardScanner.Compose"/>), ready to save or print: its resolution, size and color mode, and the names of its files.</summary>
public static class IdCardComposer
{
    /// <summary>
    /// The highest resolution the page is composed and saved at. The sides print at real size at
    /// any resolution, and a Letter page at 600 dpi is already 5100 × 6600 pixels; at the 2400 dpi
    /// many flatbeds offer, the page would not even fit in one image.
    /// </summary>
    public const int MaxPageDpi = 600;

    /// <summary>The resolution of the page for sides scanned at <paramref name="sideDpi"/>: theirs, at most <see cref="MaxPageDpi"/>.</summary>
    public static int PageDpi(int sideDpi) => Math.Clamp(sideDpi, 1, MaxPageDpi);

    /// <summary>
    /// The color mode of the page for sides scanned in <paramref name="front"/> and
    /// <paramref name="back"/> (null: no back), which is what the page's pixels are: the sides'
    /// mode when they agree, color when either is color, else grayscale (black &amp; white beside
    /// gray). The color mode set when the card is saved does not count.
    /// </summary>
    public static ColorMode PageColorMode(ColorMode front, ColorMode? back) =>
        back is not { } b || b == front ? front
        : front == ColorMode.Color || b == ColorMode.Color ? ColorMode.Color
        : ColorMode.Grayscale;

    /// <summary>The page in pixels: round(paper × dpi), for example 2550 × 3300 for Letter at 300 dpi.</summary>
    public static (int Width, int Height) CanvasSize(SizeD paperInches, int dpi) =>
        (Math.Max(1, Pixels(paperInches.Width, dpi)), Math.Max(1, Pixels(paperInches.Height, dpi)));

    /// <summary>The name of a side's own file next to the page's: "ID card 2026-10-19 front".</summary>
    public static string SideFileBase(string baseName, PageSide side) =>
        $"{baseName} {(side == PageSide.Front ? "front" : "back")}";

    /// <summary>The name of the second page's file: "ID card 2026-10-19 page 2". Not " 2", which is what a taken name gets.</summary>
    public static string PageFileBase(string baseName) => $"{baseName} page 2";

    private static int Pixels(double inches, int dpi) => (int)Math.Round(inches * dpi, MidpointRounding.AwayFromZero);
}
