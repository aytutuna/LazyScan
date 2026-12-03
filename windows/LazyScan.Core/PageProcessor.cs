namespace LazyScan.Core;

// Twin of Sources/LazyScanKit/Pipeline/PageProcessor.swift.

/// <summary>
/// One step of the work done on every scanned page before it is queued or saved. A step gets
/// the page as the earlier steps left it and returns it changed (other pixels through
/// <see cref="ScannedPage.WithImage"/>) or with new facts (<see cref="ScannedPage.WithBlank"/>).
/// Steps run off the UI thread, one page at a time.
/// </summary>
public interface IPageStep
{
    /// <summary>A stable name ("blank", "adjust"), for tests and diagnostics.</summary>
    string Name { get; }

    ScannedPage Apply(ScannedPage page);
}

/// <summary>
/// A step that can take long enough to be stopped part way: <see cref="PageProcessor.Process"/>
/// hands it the token it was given.
/// </summary>
public interface ICancellablePageStep : IPageStep
{
    ScannedPage Apply(ScannedPage page, CancellationToken token);
}

/// <summary>
/// Checks whether the page is blank (<see cref="BlankPageDetector"/>) and records the result on
/// it; the pixels are not changed. Runs before any adjustment, on the page as scanned.
/// </summary>
public sealed class BlankDetectionStep(BlankPageOptions options) : IPageStep
{
    public BlankPageOptions Options { get; } = options;
    public string Name => "blank";

    public ScannedPage Apply(ScannedPage page)
    {
        using var scan = PageScanner.Open(page.Image, page.Dpi);
        return page.WithBlank(scan.AnalyzeBlank(Options));
    }
}

/// <summary>
/// Cuts a page taken by a camera out of its photo (<see cref="ScannedPage.Capture"/> not yet measured,
/// no geometry yet): its real size from <see cref="CaptureScale.Measure(Quad, int, int, CaptureKind, double?, string?)"/>
/// (the capture's facts scaled to the pixels at hand, <see cref="CaptureFacts.ScaledTo"/>, when the
/// photo in memory is the one taken at another size), the page made upright at that size by
/// <see cref="PerspectiveWarp"/>, the resolution set to the size's and recorded on the capture
/// (<see cref="CaptureFacts.Scale"/>), and the photo kept as the other version
/// (<see cref="ScannedPage.WithGeometry"/>, <see cref="GeometryBasis.Perspective"/> with the corners),
/// the facts in that photo's pixels. Other pages, corners that outline no page, and a photo whose shape
/// is not the facts' (turned without them, <see cref="CaptureFacts.DescribesPhoto"/>) stay as they are.
/// Runs first, before the blank check. A book's whole spread (<paramref name="spread"/>) is matched against
/// no size and keeps its pixels at <see cref="CaptureScale.NominalDpi"/>: two facing pages have the shape of
/// no single sheet, and a spread snapped to one would be shrunk to it.
/// </summary>
public sealed class PerspectiveStep(bool spread = false) : IPageStep
{
    public bool Spread { get; } = spread;
    public string Name => "perspective";

    public ScannedPage Apply(ScannedPage page)
    {
        if (page.Capture is not { Scale: null } capture || page.Geometry is not null) return page;
        var photo = page.Image;
        var facts = capture;
        if (capture.SourceWidth > 0 && capture.SourceHeight > 0
            && (capture.SourceWidth != photo.Width || capture.SourceHeight != photo.Height))
        {
            // A photo turned since its facts were taken (without them) cannot be cut out along them.
            if (!capture.DescribesPhoto(photo.Width, photo.Height)) return page;
            facts = capture.ScaledTo(photo.Width, photo.Height);
        }
        var quad = facts.Quad;
        if (!quad.IsConvex) return page;
        var scale = CaptureScale.Measure(quad, photo.Width, photo.Height,
                                         Spread ? Array.Empty<CaptureSize>() : CaptureScale.Candidates(facts.Kind), facts.FocalLength);
        using var scan = PageScanner.Open(photo, page.Dpi);
        if (scan.Warp(quad, scale.PixelWidth, scale.PixelHeight) is not { } warped) return page;
        // The facts follow the photo kept as the other version, so its corners and its pixels agree.
        var measured = new ScannedPage(photo, scale.Dpi, page.ColorMode, page.Id, page.CreatedAt, page.FilePath, page.FullPixelSize)
        {
            RotationQuarterTurns = page.RotationQuarterTurns,
            Alternate = page.Alternate,
        }.CopyMeta(page).WithCapture(facts with { Scale = scale });
        return measured.WithGeometry(warped, new PageGeometry(true, 0, GeometryBasis.Perspective) { Quad = quad });
    }
}

/// <summary>
/// Cleans up a page <see cref="PerspectiveStep"/> cut out of a camera's photo (<see cref="DocumentEnhancer"/>:
/// the lighting evened out, the paper white, the print black) in <see cref="Mode"/>, or as a photo when the
/// shot was of a photo print or an ID card (<see cref="DocumentEnhancer.ModeFor(DocumentEnhanceMode, CaptureKind)"/>),
/// and records the mode applied on its capture (<see cref="CaptureFacts.Enhancement"/>) with the filter it
/// stands for (<see cref="CaptureFacts.Filter"/>); a gray or black and white result sets the page's color
/// mode. No mode (the Original filter) keeps the cut's pixels and records only the filter. Once only: pages
/// cleaned up or filtered already, pages not cut out along their corners (Apple's document scanner hands its
/// pages over cleaned up and whole) and pages from scanners stay as they are; the photo kept as the other
/// version is not changed. Runs right after <see cref="PerspectiveStep"/>.
/// </summary>
public sealed class EnhanceStep(DocumentEnhanceMode? mode, double threshold = DocumentEnhancer.DefaultThreshold) : IPageStep
{
    public DocumentEnhanceMode? Mode { get; } = mode;
    public double Threshold { get; } = threshold;
    public string Name => "enhance";

    public ScannedPage Apply(ScannedPage page)
    {
        if (page.Capture is not { Scale: not null, Enhancement: null, Filter: null } capture
            || page.Geometry?.Basis != GeometryBasis.Perspective) return page;
        // A photo print or a card is cleaned up as a photo even under Original: it has no filter.
        DocumentEnhanceMode? asPhoto = DocumentEnhancer.ModeFor(DocumentEnhanceMode.Auto, capture.Kind) == DocumentEnhanceMode.Photo
            ? DocumentEnhanceMode.Photo
            : null;
        if ((Mode ?? asPhoto) is not { } mode) return page.WithCapture(capture with { Filter = CaptureFilter.Original });
        var applied = DocumentEnhancer.ModeFor(mode, capture.Kind);
        using var scan = PageScanner.Open(page.Image, page.Dpi);
        if (scan.Enhance(applied, Threshold) is not { } result) return page;
        var colorMode = result.Mode switch
        {
            DocumentEnhanceMode.Gray => ColorMode.Grayscale,
            DocumentEnhanceMode.BlackAndWhite => ColorMode.BlackWhite,
            _ => page.ColorMode,
        };
        return page.WithImage(result.Image, colorMode)
            .WithCapture(capture with { Enhancement = result.Mode, Filter = CaptureFilters.Of(applied) });
    }
}

/// <summary>
/// Crops the page to the sheet and straightens it (<see cref="FlatbedScanner.Correct"/>), keeping
/// the page as it was as the other version (<see cref="ScannedPage.WithGeometry"/>); a page the
/// analysis is not sure about stays as it is, and so does a page from a camera or a photo
/// (<see cref="ScannedPage.Capture"/>, <see cref="GeometryBasis.Perspective"/>), which was cut out
/// along its corners already and lies on no scanner background. Runs after the blank check, before
/// the adjustments.
/// </summary>
public sealed class GeometryStep(bool crop, bool straighten) : IPageStep
{
    public bool Crop { get; } = crop;
    public bool Straighten { get; } = straighten;
    public string Name => "geometry";

    public ScannedPage Apply(ScannedPage page)
    {
        if (page.Capture is not null || page.Geometry?.Basis == GeometryBasis.Perspective) return page;
        if (!Crop && !Straighten) return page;
        using var scan = FlatbedScanner.Open(page.Image, page.Dpi);
        return scan.Correct(Crop, Straighten) is { } corrected
            ? page.WithGeometry(corrected.Image, corrected.Geometry)
            : page;
    }
}

/// <summary>
/// Softens the shadow along the spine on a page cut from a spread (<see cref="SpineShadow.Soften"/>), keeping
/// the page as scanned as the other version (<see cref="ScannedPage.WithSpineShadow"/>): the edge along the
/// spine is the edge of the cut, turned by the book's rotation (<paramref name="rotationQuarterTurns"/>,
/// the turn every page of the spread was given before the steps). Pages not cut from a spread, and pages
/// with no shadow to soften, stay as they are. Runs after crop and straighten, before the separator check.
/// </summary>
public sealed class SpineShadowStep(int rotationQuarterTurns) : IPageStep
{
    public int RotationQuarterTurns { get; } = BookSplitter.NormalizedTurns(rotationQuarterTurns);
    public string Name => "spineShadow";

    public ScannedPage Apply(ScannedPage page)
    {
        if (PageScanner.GutterEdge(page.Spread, RotationQuarterTurns) is not { } edge) return page;
        using var scan = PageScanner.Open(page.Image, page.Dpi);
        return scan.SoftenSpineShadow(edge) is { } softened
            ? page.WithSpineShadow(softened.Image, softened.Result)
            : page;
    }
}

/// <summary>
/// Looks for a patch code on the page (<see cref="PatchCodeDetector"/>) and records it: the page is
/// then a separator sheet, used when the stack is split at separator sheets
/// (<see cref="DocumentSplitter"/>). The pixels are not changed. Runs after crop and straighten,
/// before the adjustments.
/// </summary>
public sealed class SeparatorStep : IPageStep
{
    public string Name => "separator";

    public ScannedPage Apply(ScannedPage page)
    {
        using var scan = PageScanner.Open(page.Image, page.Dpi);
        return page.WithPatch(scan.DetectPatchCode()?.Code);
    }
}

/// <summary>
/// Reads the barcodes and QR codes on the page with <paramref name="reader"/>
/// (<see cref="BarcodeSeparators.ReadPage"/>) and records them, so the stack can be split at barcode or QR
/// sheets and the documents named by them (<see cref="DocumentSplitter"/>). The pixels are not
/// changed. A page the reader fails on stays unread (<see cref="ScannedPage.Barcodes"/> null). Runs
/// after the separator check, before turning pages upright and the adjustments.
/// </summary>
public sealed class BarcodeStep(IBarcodeReader reader) : ICancellablePageStep
{
    public IBarcodeReader Reader { get; } = reader;
    public string Name => "barcode";

    public ScannedPage Apply(ScannedPage page) => Apply(page, CancellationToken.None);

    public ScannedPage Apply(ScannedPage page, CancellationToken token)
    {
        try
        {
            return page.WithBarcodes(BarcodeSeparators.ReadPage(page, Reader, token));
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception)
        {
            // A reading that failed leaves the page as it was: no code is made up, none is lost.
            return page;
        }
    }
}

/// <summary>
/// Turns the page upright when its text reads clearly better another way up
/// (<see cref="OrientationDecision.Check"/>, reading with <paramref name="scorer"/>), recording the
/// turn so one click undoes it (<see cref="ScannedPage.TurnedUpright"/>). Blank pages and separator
/// sheets are not read: patch-code sheets, and under <paramref name="split"/> (the scan's document
/// options) barcode or QR separator sheets (<see cref="BarcodeSeparators.IsSeparatorPage"/>); a page
/// the reading is not sure about, or that takes longer than <paramref name="maxSeconds"/>, stays as it
/// is. Runs after the separator and barcode checks, before the adjustments, on the page as cropped and
/// straightened. <paramref name="clock"/> (seconds) is for tests.
/// </summary>
public sealed class OrientationStep(IOrientationScorer scorer, double maxSeconds = OrientationDecision.MaxSecondsPerPage,
                                    Func<double>? clock = null, DocumentOptions? split = null) : ICancellablePageStep
{
    public IOrientationScorer Scorer { get; } = scorer;
    public double MaxSeconds { get; } = maxSeconds;
    /// <summary>The document options whose barcode or QR separator sheets are not read; null: none are known.</summary>
    public DocumentOptions? Split { get; } = split?.Clone();
    public string Name => "orientation";

    public ScannedPage Apply(ScannedPage page) => Apply(page, CancellationToken.None);

    public ScannedPage Apply(ScannedPage page, CancellationToken token)
    {
        if (page.Blank?.IsBlank == true || page.Patch is not null) return page;
        if (Split is { } options && BarcodeSeparators.IsSeparatorPage(page, options)) return page;
        var check = OrientationDecision.Check(page.Image, page.Dpi, Scorer, token, MaxSeconds, clock);
        return check.Verdict == OrientationVerdict.Turned ? page.TurnedUpright(check.QuarterTurns) : page;
    }
}

/// <summary>
/// Cleans up a page from a scanner (<see cref="DocumentEnhancer"/>: the paper evened out to white,
/// show-through from the back gone, the print black) in <see cref="Mode"/>, keeping the page as it was as the
/// other version (<see cref="ScannedPage.WithCleanUp"/>); a mode of gray or black and white sets the page's
/// color mode, automatic leaves it. Once only: pages cleaned up already, blank pages, separator sheets, pages
/// a camera took (<see cref="ScannedPage.Capture"/>, which <see cref="EnhanceStep"/> cleans up) and pages not
/// from a scanner stay as they are. Runs after the
/// blank check, crop, straighten and turning pages upright, so those see the page as scanned, before the
/// adjustments.
/// </summary>
public sealed class CleanUpStep(DocumentEnhanceMode mode, double threshold = DocumentEnhancer.DefaultThreshold) : IPageStep
{
    public DocumentEnhanceMode Mode { get; } = mode;
    public double Threshold { get; } = threshold;
    public string Name => "cleanUp";

    public ScannedPage Apply(ScannedPage page)
    {
        if (page.CleanedUp is not null || page.Source != PageSource.Scanner || page.Capture is not null || page.Patch is not null
            || page.Blank is { IsBlank: true }) return page;
        using var scan = PageScanner.Open(page.Image, page.Dpi);
        if (scan.Enhance(Mode, Threshold) is not { } result) return page;
        var colorMode = Mode switch
        {
            DocumentEnhanceMode.Gray => ColorMode.Grayscale,
            DocumentEnhanceMode.BlackAndWhite => ColorMode.BlackWhite,
            _ => page.ColorMode,
        };
        return page.WithCleanUp(result.Image, result.Mode, colorMode);
    }
}

/// <summary>
/// The image adjustments and the color mode (<see cref="ImagePipeline.Apply"/>), on the page and on
/// its other version (the page as scanned, kept by crop and straighten or by softening the spine's
/// shadow), so either can be shown. A camera page <see cref="EnhanceStep"/> made gray or black and white
/// in a color task (a page without color) keeps that mode (<see cref="ModeFor"/>); its other version, the
/// photo, takes the task's. With <see cref="AdjustsAlternate"/> false the other version stays as it is.
/// </summary>
public sealed class AdjustmentStep(AdjustmentSettings adjustments, ColorMode colorMode, bool adjustsAlternate = true) : IPageStep
{
    public AdjustmentSettings Adjustments { get; } = adjustments;
    public ColorMode ColorMode { get; } = colorMode;

    /// <summary>
    /// The other version is adjusted too. False for the objects of a camera's shot, whose other version is
    /// the whole shot they share, kept as taken for Fix crop and the glare check.
    /// </summary>
    public bool AdjustsAlternate { get; } = adjustsAlternate;

    public string Name => "adjust";

    /// <summary>
    /// The color mode <paramref name="page"/> is adjusted in: the page's own when the task is color and the
    /// camera's clean-up made it gray or black and white (<see cref="CaptureFacts.Enhancement"/>), else <see cref="ColorMode"/>.
    /// </summary>
    public ColorMode ModeFor(ScannedPage page) =>
        ColorMode == ColorMode.Color
        && page.Capture?.Enhancement is DocumentEnhanceMode.Gray or DocumentEnhanceMode.BlackAndWhite
            ? page.ColorMode
            : ColorMode;

    public ScannedPage Apply(ScannedPage page)
    {
        var pageMode = ModeFor(page);
        if (PageScanner.Adjust(Adjustments, page.Image, pageMode, page.Dpi) is not { } image) return page;
        var adjusted = page.WithImage(image, pageMode);
        if (!AdjustsAlternate || page.Alternate is not { Image: { } other } version) return adjusted;
        // Either both versions are adjusted or the page is left as it was.
        return PageScanner.Adjust(Adjustments, other, ColorMode, page.Dpi) is { } adjustedOther
            ? adjusted.WithAlternate(version with { Image = adjustedOther })
            : page;
    }
}

/// <summary>
/// Turns the page of a film negative into a positive (<see cref="ImagePipeline.InvertNegative"/>). Runs
/// first, on the page as scanned, and only for pages from a scanner.
/// </summary>
public sealed class NegativeStep : IPageStep
{
    public string Name => "negative";

    public ScannedPage Apply(ScannedPage page) =>
        page.Source != PageSource.Scanner ? page : page.WithImage(ImagePipeline.InvertNegative(page.Image));
}

/// <summary>How the pages of one scan come out of the scanner.</summary>
public enum ScanArrangement
{
    /// <summary>One page per sheet, in the order scanned.</summary>
    AsScanned,
    /// <summary>A two-sided feeder scan: front, back, front, back… (<see cref="DocumentSides.ArrangeTwoSided"/>).</summary>
    TwoSided,
    /// <summary>The fronts of a stack turned over by hand (<see cref="DocumentSides.MarkManual"/>).</summary>
    TurnedOverFronts,
    /// <summary>The backs of a stack turned over by hand, last sheet first.</summary>
    TurnedOverBacks,
    /// <summary>
    /// Fronts a camera took (<see cref="DocumentSides.MarkCamera"/>): the iPhone's two-sided task. The
    /// Windows app never takes camera shots.
    /// </summary>
    CameraFront,
    /// <summary>
    /// Backs a camera took, the user having turned each sheet over: never turned for the binding
    /// (<see cref="DocumentSides.MarkCamera"/>).
    /// </summary>
    CameraBack,
}

/// <summary>The pages of one scan after processing.</summary>
/// <param name="Arranged">The pages in reading order with their sides marked and the backs turned upright, otherwise as scanned, or for a camera's page as cut out of its photo and cleaned up (<see cref="PageProcessor.Prepare"/>): for the preview and the history.</param>
/// <param name="Pages">
/// The same pages after every step, with the facts the steps found; with facing pages split, the pages
/// cut from each spread (<see cref="ScannedPage.Spread"/>, whose id is the spread's in <see cref="Arranged"/>).
/// </param>
public sealed record ProcessedScan(IReadOnlyList<ScannedPage> Arranged, IReadOnlyList<ScannedPage> Pages)
{
    /// <summary>Pages the blank-page check found blank at the sensitivity it ran with.</summary>
    public int BlankCount => Pages.Count(p => p.Blank?.IsBlank == true);

    /// <summary>The spreads in <see cref="Arranged"/> that pages were cut from (or kept whole as), in scan order.</summary>
    public IReadOnlyList<ScannedPage> Spreads
    {
        get
        {
            var ids = Pages.Select(p => p.SpreadId).OfType<Guid>().ToHashSet();
            return Arranged.Where(p => ids.Contains(p.Id)).ToList();
        }
    }
}

/// <summary>
/// The clean-up stage between the scanner and the page queue, the same for every scanner: the
/// pages are put in reading order with their sides (two-sided scans), each spread of an open book
/// is cut into its two pages when facing pages are split (<paramref name="book"/>), then every step
/// runs on every page in order. The order of the steps is fixed: <see cref="ForScan"/> builds them
/// from the settings: inverting a negative, blank check (document pages), crop and straighten, softening the spine's shadow,
/// separator sheets, barcodes, turning pages upright, then adjustments. <paramref name="prepare"/> runs
/// on each arranged page before the steps and before it is cut: a camera's page or spread is cut out of
/// its photo first (<see cref="ForCapture"/>).
/// </summary>
public sealed class PageProcessor(IReadOnlyList<IPageStep> steps,
                                  ScanArrangement arrangement = ScanArrangement.AsScanned,
                                  DuplexBinding binding = DuplexBinding.LongEdge,
                                  BookSplitOptions? book = null,
                                  IReadOnlyList<IPageStep>? prepare = null)
{
    public IReadOnlyList<IPageStep> Steps { get; } = steps;
    public ScanArrangement Arrangement { get; } = arrangement;
    public DuplexBinding Binding { get; } = binding;
    /// <summary>How the pages of each spread are turned and ordered; null when spreads are not split.</summary>
    public BookSplitOptions? Book { get; } = book;
    /// <summary>
    /// The steps each arranged page goes through before the others, and before a spread is cut: a camera's
    /// page or spread is cut out of its photo here, so the preview and the history show it, not the
    /// photo; none for a scan.
    /// </summary>
    public IReadOnlyList<IPageStep> Prepare { get; } = prepare ?? [];

    /// <summary>
    /// The steps for a scan made with <paramref name="settings"/>: turning a negative into a positive when the
    /// source is <see cref="ScanSource.Negatives"/>, the blank-page check for pages
    /// collected in the document queue (whether or not blank pages are left out, so the page
    /// strip can flag them), crop and straighten when asked for those pages, softening the spine's
    /// shadow when asked for on split spreads (<see cref="SoftensSpineShadow"/>), the separator-sheet
    /// check for those pages (whether or not the stack is split, so a split chosen later finds
    /// them), reading their barcodes when the stack is split at barcode or QR sheets
    /// (<see cref="ReadsBarcodes"/>) and <paramref name="barcodes"/> can read them, turning those pages
    /// upright when asked for and <paramref name="scorer"/> can read text, cleaning the pages up when asked
    /// for (<see cref="CleanUpMode"/>), then the adjustments unless they change nothing. Facing pages are
    /// split before the steps when
    /// asked for those pages (<see cref="SplitsFacingPages"/>), so each page is checked, straightened
    /// and turned on its own.
    /// </summary>
    public static PageProcessor ForScan(ScanSettings settings, ScanArrangement arrangement = ScanArrangement.AsScanned,
                                        IOrientationScorer? scorer = null, IBarcodeReader? barcodes = null)
    {
        var steps = new List<IPageStep>();
        if (settings.Source == ScanSource.Negatives) steps.Add(new NegativeStep());
        if (ChecksBlankPages(settings))
        {
            steps.Add(new BlankDetectionStep(new BlankPageOptions { Sensitivity = settings.Document.BlankSensitivity }));
        }
        if (CorrectsGeometry(settings))
        {
            steps.Add(new GeometryStep(settings.Document.AutoCrop, settings.Document.AutoStraighten));
        }
        if (SoftensSpineShadow(settings))
        {
            steps.Add(new SpineShadowStep(BookSplitOptions.Of(settings).RotationQuarterTurns));
        }
        if (ChecksBlankPages(settings))
        {
            steps.Add(new SeparatorStep());
        }
        if (ReadsBarcodes(settings) && barcodes is { IsAvailable: true })
        {
            steps.Add(new BarcodeStep(barcodes));
        }
        if (TurnsPagesUpright(settings) && scorer is { IsAvailable: true })
        {
            steps.Add(new OrientationStep(scorer, split: settings.Document));
        }
        if (CleanUpMode(settings) is { } cleanUp)
        {
            steps.Add(new CleanUpStep(cleanUp, settings.Adjustments.BlackWhiteThreshold));
        }
        if (!(settings.Adjustments.IsIdentity && settings.ColorMode == ColorMode.Color))
        {
            steps.Add(new AdjustmentStep(settings.Adjustments, settings.ColorMode));
        }
        return new PageProcessor(steps, arrangement, settings.BackBinding,
                                 SplitsFacingPages(settings) ? BookSplitOptions.Of(settings) : null);
    }

    /// <summary>
    /// The steps for pages made from imported photos of documents (<see cref="PhotoImport"/>) collected
    /// in the queue: the blank-page check, the separator-sheet check, reading barcodes when
    /// the stack is split at barcode or QR sheets and <paramref name="barcodes"/> can read them, turning
    /// pages upright when asked for and <paramref name="scorer"/> can read text, then the adjustments
    /// unless they change nothing. Crop and straighten, the spine's shadow and splitting facing pages
    /// are left out: the page was cut out of the photo along its corners already, and the photo as it
    /// was is the page's other version.
    /// </summary>
    public static PageProcessor ForPhotoImport(ScanSettings settings, IOrientationScorer? scorer = null,
                                               IBarcodeReader? barcodes = null)
    {
        var steps = new List<IPageStep>
        {
            new BlankDetectionStep(new BlankPageOptions { Sensitivity = settings.Document.BlankSensitivity }),
            new SeparatorStep(),
        };
        if (settings.Document.SplitMode == SplitMode.Barcode && barcodes is { IsAvailable: true })
        {
            steps.Add(new BarcodeStep(barcodes));
        }
        if (settings.Document.AutoRotate && scorer is { IsAvailable: true })
        {
            steps.Add(new OrientationStep(scorer, split: settings.Document));
        }
        if (!(settings.Adjustments.IsIdentity && settings.ColorMode == ColorMode.Color))
        {
            steps.Add(new AdjustmentStep(settings.Adjustments, settings.ColorMode));
        }
        return new PageProcessor(steps);
    }

    /// <summary>
    /// The mode scanner pages are cleaned up in (<see cref="CleanUpStep"/>) with these settings: asked for
    /// (<see cref="AdjustmentSettings.CleanUp"/>) and not a photo task, which keeps its pictures as scanned;
    /// the color mode's: Enhanced (<see cref="DocumentEnhanceMode.Auto"/>) for color, gray, black and white.
    /// Null: no clean-up.
    /// </summary>
    public static DocumentEnhanceMode? CleanUpMode(ScanSettings settings)
    {
        if (!settings.Adjustments.CleanUp || settings.Intent == ScanIntent.Photo) return null;
        return settings.ColorMode switch
        {
            ColorMode.Grayscale => DocumentEnhanceMode.Gray,
            ColorMode.BlackWhite => DocumentEnhanceMode.BlackAndWhite,
            _ => DocumentEnhanceMode.Auto,
        };
    }

    /// <summary>
    /// The steps for pages taken by a camera (<see cref="ScannedPage.Capture"/>), which go to the queue
    /// like imported photos: <see cref="PerspectiveStep"/> cuts each page out of its photo at its real
    /// size, <see cref="FlattenStep"/> and <see cref="FingerFillStep"/> draw a book's curved page flat and paint over
    /// fingers at its margins when asked for (<see cref="FlattensCurvedPages"/>, <see cref="FillsFingers"/>),
    /// <see cref="EnhanceStep"/> cleans it up in the task's mode (<see cref="DocumentEnhancer.ModeFor(ScanSettings)"/>),
    /// all in <see cref="Prepare"/>, then the steps of <see cref="ForPhotoImport"/> for pages that go to the queue. The objects of the
    /// other tasks (photos, receipts, an ID card: <see cref="CaptureObjects"/>) get only the adjustments
    /// after that, unless they change nothing, and not on the shot kept as their other version: no
    /// blank-page or separator check, no barcodes, and no text recognition to turn them upright, so an ID
    /// card is never read. A book's spread taken whole (<see cref="SplitsCameraSpreads"/>) is cut out of
    /// its photo at its own pixels (<see cref="PerspectiveStep.Spread"/>) and cleaned up before it is cut at
    /// its spine; its pages then get
    /// the spine's softening when asked for, between the blank-page and separator checks as on a scan.
    /// <paramref name="arrangement"/> marks the sides of the iPhone's two-sided pages
    /// (<see cref="ScanArrangement.CameraFront"/>, <see cref="ScanArrangement.CameraBack"/>).
    /// </summary>
    public static PageProcessor ForCapture(ScanSettings settings, IOrientationScorer? scorer = null,
                                           IBarcodeReader? barcodes = null,
                                           ScanArrangement arrangement = ScanArrangement.AsScanned)
    {
        var spreads = SplitsCameraSpreads(settings);
        var cut = new List<IPageStep> { new PerspectiveStep(spread: spreads) };
        if (FlattensCurvedPages(settings)) cut.Add(new FlattenStep());
        if (FillsFingers(settings)) cut.Add(new FingerFillStep());
        cut.Add(new EnhanceStep(DocumentEnhancer.ModeFor(settings), settings.Adjustments.BlackWhiteThreshold));
        var steps = new List<IPageStep>();
        if (TaskCatalog.FlowOf(settings) == TaskFlowKind.DocumentQueue)
        {
            steps = ForPhotoImport(settings, scorer, barcodes).Steps.ToList();
            if (spreads)
            {
                if (SoftensSpineShadow(settings))
                {
                    steps.Insert(1, new SpineShadowStep(BookSplitOptions.Of(settings).RotationQuarterTurns));
                }
                return new PageProcessor(steps, arrangement, book: BookSplitOptions.Of(settings), prepare: cut);
            }
        }
        else if (!(settings.Adjustments.IsIdentity && settings.ColorMode == ColorMode.Color))
        {
            steps.Add(new AdjustmentStep(settings.Adjustments, settings.ColorMode, adjustsAlternate: false));
        }
        return new PageProcessor(steps, arrangement, prepare: cut);
    }

    /// <summary>
    /// Whether a camera's book pages are drawn flat after they are cut out of their photos
    /// (<see cref="FlattenStep"/>): asked for (<see cref="TaskOptions.BookFlattenCurves"/>) while facing
    /// pages are split (<see cref="SplitsFacingPages"/>), which is the book task's.
    /// </summary>
    public static bool FlattensCurvedPages(ScanSettings settings) =>
        SplitsFacingPages(settings) && settings.TaskOptions.BookFlattenCurves;

    /// <summary>
    /// Whether the fingers at the margins of a camera's book pages are painted over
    /// (<see cref="FingerFillStep"/>): asked for (<see cref="TaskOptions.BookFillFingers"/>) for the book
    /// task, as <see cref="FlattensCurvedPages"/>.
    /// </summary>
    public static bool FillsFingers(ScanSettings settings) =>
        SplitsFacingPages(settings) && settings.TaskOptions.BookFillFingers;

    /// <summary>
    /// Whether a camera's shot of a book is a whole spread, cut at its spine (the iPhone's "Whole
    /// spread"): facing pages are split (<see cref="SplitsFacingPages"/>) and the task's camera takes
    /// spreads (<see cref="TaskOptions.CameraSpreads"/>). Otherwise each shot is one page.
    /// </summary>
    public static bool SplitsCameraSpreads(ScanSettings settings) =>
        SplitsFacingPages(settings) && settings.TaskOptions.CameraSpreads;

    /// <summary>
    /// Whether scans with these settings get the blank-page check: document pages collected in
    /// the queue, where a flagged page can be seen and kept before saving. Pages saved as soon as
    /// they are scanned are never checked, so none is ever left out unseen.
    /// </summary>
    public static bool ChecksBlankPages(ScanSettings settings) =>
        TaskCatalog.FlowOf(settings) == TaskFlowKind.DocumentQueue && settings.DocumentMultiPage;

    /// <summary>
    /// Whether scans with these settings are cropped or straightened: asked for, on document pages
    /// collected in the queue, where the page strip shows a changed page and one click shows it as
    /// scanned. Pages saved as soon as they are scanned are never changed unseen.
    /// </summary>
    public static bool CorrectsGeometry(ScanSettings settings) =>
        ChecksBlankPages(settings) && (settings.Document.AutoCrop || settings.Document.AutoStraighten);

    /// <summary>
    /// Whether scans with these settings have their barcodes read: document pages collected in the
    /// queue, split at barcode or QR sheets. Reading takes time, so other splits don't read them;
    /// choosing this split reads the pages already queued (the app does that).
    /// </summary>
    public static bool ReadsBarcodes(ScanSettings settings) =>
        ChecksBlankPages(settings) && settings.Document.SplitMode == SplitMode.Barcode;

    /// <summary>
    /// Whether scans with these settings are turned upright: asked for, on document pages collected
    /// in the queue, where the page strip shows a turned page and one click undoes the turn. Pages
    /// saved as soon as they are scanned are never turned unseen.
    /// </summary>
    public static bool TurnsPagesUpright(ScanSettings settings) =>
        ChecksBlankPages(settings) && settings.Document.AutoRotate;

    /// <summary>
    /// Whether scans with these settings have their facing pages split: asked for, on document pages
    /// collected in the queue, where the page strip shows the pages and one click joins them again,
    /// scanned one side of each sheet (<see cref="BookPages.ScansOneSide"/>). Pages saved as soon as
    /// they are scanned are never cut unseen, and pages scanned on both sides keep their sheet and side.
    /// </summary>
    public static bool SplitsFacingPages(ScanSettings settings) =>
        ChecksBlankPages(settings) && settings.Document.SplitFacingPages && BookPages.ScansOneSide(settings);

    /// <summary>
    /// Whether the pages cut from spreads have their spine's shadow softened: asked for, while facing pages
    /// are split (<see cref="SplitsFacingPages"/>), where the page strip shows a softened page and one
    /// click shows it as scanned.
    /// </summary>
    public static bool SoftensSpineShadow(ScanSettings settings) =>
        SplitsFacingPages(settings) && settings.Document.SoftenSpineShadow;

    /// <summary>
    /// Arranges the pages, splits each spread when facing pages are split (cut as the book's Cut at says,
    /// <see cref="BookScanner.Cut(RgbaImage, int, BookSplitOptions)"/>), then runs every step on
    /// every page. <paramref name="token"/> is checked before each page and each step, and handed to the
    /// steps that can stop part way (<see cref="ICancellablePageStep"/>). <paramref name="firstTransfer"/>: how
    /// many pages of a two-sided scan came before <paramref name="scanned"/>, which is a later part of it (a scan
    /// processed as its pages arrive), so each page keeps its sheet and side. <paramref name="onPage"/> hears
    /// the number of each page (from 1, among <paramref name="scanned"/>) before it is worked on.
    /// <paramref name="queue"/>: the pages already queued, whose split spreads count with this scan's when a
    /// spread the text could not turn is given the turn of the rest.
    /// </summary>
    public ProcessedScan Process(IReadOnlyList<ScannedPage> scanned, CancellationToken token = default, int firstTransfer = 0,
                                 Action<int>? onPage = null, IReadOnlyList<ScannedPage>? queue = null)
    {
        token.ThrowIfCancellationRequested();
        IReadOnlyList<ScannedPage> arranged = Arrangement switch
        {
            ScanArrangement.TwoSided => DocumentSides.ArrangeTwoSided(scanned, Binding, firstTransfer: firstTransfer),
            ScanArrangement.TurnedOverFronts => DocumentSides.MarkManual(scanned, PageSide.Front, Binding),
            ScanArrangement.TurnedOverBacks => DocumentSides.MarkManual(scanned, PageSide.Back, Binding),
            ScanArrangement.CameraFront => DocumentSides.MarkCamera(scanned, PageSide.Front),
            ScanArrangement.CameraBack => DocumentSides.MarkCamera(scanned, PageSide.Back),
            _ => scanned,
        };
        if (Prepare.Count > 0)
        {
            var prepared = new List<ScannedPage>(arranged.Count);
            foreach (var page in arranged)
            {
                token.ThrowIfCancellationRequested();
                prepared.Add(Run(Prepare, page, token));
            }
            arranged = prepared;
        }
        // The gutter is searched on the turned spread, and the spread kept for splitting it again is that one,
        // so a cut placed by hand lies on the image it is shown on.
        var spreads = new List<ScannedPage>(arranged.Count);
        var pages = new List<ScannedPage>(arranged.Count);
        var bookPages = new List<IReadOnlyList<ScannedPage>>();
        var cuts = new List<GutterResult?>();
        for (int number = 1; number <= arranged.Count; number++)
        {
            token.ThrowIfCancellationRequested();
            onPage?.Invoke(number);
            var scannedSpread = arranged[number - 1];
            var page = Book is { Straightens: true } ? StraightenedSpread(scannedSpread) : scannedSpread;
            spreads.Add(page);
            if (Book is { } book)
            {
                var cut = BookScanner.Cut(page.Image, page.Dpi, book);
                bookPages.Add(ProcessSpread(page, cut, book, token));
                cuts.Add(cut);
                continue;
            }
            pages.Add(RunSteps(page, token));
        }
        if (Book is { } turnedBook)
        {
            TurnUnsureSpreads(bookPages, spreads, cuts, queue ?? [], turnedBook, token);
            pages.AddRange(bookPages.SelectMany(p => p));
        }
        return new ProcessedScan(spreads, pages);
    }

    /// <summary>
    /// The pages of one spread after every step: <paramref name="spread"/> (as scanned) cut at
    /// <paramref name="cut"/>, or kept whole when it is null, each page turned as
    /// <paramref name="options"/> say, then put in reading order: by where they lie once turned by the
    /// book's rotation and the turn reading their text gave them (<see cref="BookSplitter.TotalTurns"/>).
    /// Each page records the spread (<see cref="SpreadPart"/>, with the spread's id, and whether it is the
    /// left or the right page, <see cref="SpreadPart.Left"/>), keeps the side and
    /// sheet the spread was given (<see cref="ScannedPage.Side"/>, <see cref="ScannedPage.SheetIndex"/>),
    /// where it came from and what a camera recorded (<see cref="ScannedPage.Source"/>,
    /// <see cref="ScannedPage.Capture"/>, so a page the clean-up made gray stays gray), and gets an id of its own. Used for every scan when facing pages are split, and to join or split
    /// a spread again.
    /// </summary>
    public IReadOnlyList<ScannedPage> ProcessSpread(ScannedPage spread, GutterResult? cut, BookSplitOptions options,
                                                    CancellationToken token = default)
    {
        token.ThrowIfCancellationRequested();
        int turns = BookSplitter.NormalizedTurns(options.RotationQuarterTurns);
        ScannedPage Part(RgbaImage image, int? part) =>
            new ScannedPage(image.RotatedQuarterTurns(turns), spread.Dpi, spread.ColorMode, createdAt: spread.CreatedAt)
            {
                Side = spread.Side,
                SheetIndex = spread.SheetIndex,
                Spread = new SpreadPart(spread.Id, part, part is null ? null : cut),
                Source = spread.Source,
                Capture = spread.Capture,
            };
        if (cut is null) return [RunSteps(Part(spread.Image, null), token)];
        var (first, second) = BookSplitter.Halves(spread.Image, cut);
        var a = RunSteps(Part(first, 0), token);
        var b = RunSteps(Part(second, 1), token);
        int total = BookSplitter.TotalTurns(turns, a.Upright, b.Upright);
        bool firstLeads = BookSplitter.FirstPartLeads(cut.Axis, total, options.RightToLeft);
        // The page that leads is the left one, or the right one in a book read from right to left.
        bool firstIsLeft = firstLeads != options.RightToLeft;
        a = a.WithSpread(a.Spread! with { Left = firstIsLeft });
        b = b.WithSpread(b.Spread! with { Left = !firstIsLeft });
        return firstLeads ? [a, b] : [b, a];
    }

    /// <summary>
    /// Spreads whose text gave neither page a turn (pictures, a title page) are cut and ordered again with
    /// the turn most of the book's spreads in the queue and this scan were given, so they come out like the
    /// rest (a book lying upside down). A spread that reads upright keeps its first reading.
    /// </summary>
    private void TurnUnsureSpreads(List<IReadOnlyList<ScannedPage>> results, List<ScannedPage> spreads,
                                   List<GutterResult?> cuts, IReadOnlyList<ScannedPage> queue, BookSplitOptions options,
                                   CancellationToken token)
    {
        int own = BookSplitter.NormalizedTurns(options.RotationQuarterTurns);
        if (BookSplitter.MajorityTurn(own, BookSplitter.SplitSpreads(queue).Concat(results)) is not { } turn || turn == own) return;
        var turned = options with { RotationQuarterTurns = turn };
        for (int i = 0; i < results.Count; i++)
        {
            if (results[i].Count != 2 || results[i].Any(p => p.Upright is { Undone: false }) || cuts[i] is not { } cut) continue;
            var again = ProcessSpread(spreads[i], cut, turned, token);
            if (again.Count == 2 && BookSplitter.TotalTurns(turn, again[0].Upright, again[1].Upright) == own) continue;
            results[i] = again;
        }
    }

    /// <summary>
    /// A scanner's spread turned level by the slant of its sheet or its text; a camera's, which was straightened
    /// when it was cut out, and a spread the analysis is not sure about stay as they are.
    /// </summary>
    private static ScannedPage StraightenedSpread(ScannedPage page)
    {
        if (page.Capture is not null) return page;
        using var scan = FlatbedScanner.Open(page.Image, page.Dpi);
        return scan.Correct(crop: false, straighten: true) is { } turned ? page.WithImage(turned.Image) : page;
    }

    /// <summary>Every step on <paramref name="page"/>, in order.</summary>
    private ScannedPage RunSteps(ScannedPage page, CancellationToken token) => Run(Steps, page, token);

    /// <summary>
    /// <paramref name="steps"/> on <paramref name="page"/>, in order. A page with <see cref="ScannedPage.DeepPixels"/> is left as scanned:
    /// the steps work on its 8-bit view, and the 16-bit data would no longer match it.
    /// </summary>
    private static ScannedPage Run(IReadOnlyList<IPageStep> steps, ScannedPage page, CancellationToken token)
    {
        if (page.DeepPixels is not null) return page;
        var current = page;
        foreach (var step in steps)
        {
            token.ThrowIfCancellationRequested();
            current = step is ICancellablePageStep cancellable ? cancellable.Apply(current, token) : step.Apply(current);
        }
        return current;
    }
}

/// <summary>
/// Which queued pages are saved. A page is left out when the user skipped it, or when it looks
/// blank and blank pages are left out, unless the user kept it. Nothing is ever removed from
/// the queue by this: a left-out page stays visible, flagged, until the queue is saved.
/// </summary>
public static class PageFilter
{
    /// <summary>The page looks blank at <paramref name="sensitivity"/> (false when it was not checked).</summary>
    public static bool LooksBlank(ScannedPage page, BlankSensitivity sensitivity) =>
        page.Blank?.IsBlankAt(sensitivity) == true;

    /// <summary>Whether saving the queue with <paramref name="options"/> leaves the page out.</summary>
    public static bool IsExcluded(ScannedPage page, DocumentOptions options) => page.Inclusion switch
    {
        PageInclusion.Keep => false,
        PageInclusion.Skip => true,
        _ => options.RemoveBlankPages && LooksBlank(page, options.BlankSensitivity),
    };

    /// <summary>
    /// The inclusion after one click on the page: the opposite of what saving would do now. A
    /// click that agrees with the setting goes back to <see cref="PageInclusion.Automatic"/>, so
    /// two clicks undo one.
    /// </summary>
    public static PageInclusion Toggled(ScannedPage page, DocumentOptions options)
    {
        bool excludeNow = !IsExcluded(page, options);
        bool automatic = options.RemoveBlankPages && LooksBlank(page, options.BlankSensitivity);
        if (excludeNow == automatic) return PageInclusion.Automatic;
        return excludeNow ? PageInclusion.Skip : PageInclusion.Keep;
    }

    /// <summary>The pages saving the queue writes, in queue order.</summary>
    public static List<ScannedPage> PagesToSave(IEnumerable<ScannedPage> pages, DocumentOptions options) =>
        pages.Where(p => !IsExcluded(p, options)).ToList();

    /// <summary>
    /// The page strip's note on a page: "Blank, skipped" for a blank page left out, "Skipped" for
    /// another page the user left out, "Looks blank" for a blank page that will be saved; null
    /// for other pages.
    /// </summary>
    public static string? Badge(ScannedPage page, DocumentOptions options)
    {
        bool blank = LooksBlank(page, options.BlankSensitivity);
        if (IsExcluded(page, options)) return blank ? Loc.T("Blank, skipped") : Loc.T("Skipped");
        return blank ? Loc.T("Looks blank") : null;
    }

    /// <summary>
    /// What one click on the page does, for its button and screen readers: "Keep this page"
    /// for a left-out page, "Skip this page" for a blank-looking page that will be saved; null
    /// when the page has no such button (it is saved and does not look blank).
    /// </summary>
    public static string? ToggleLabel(ScannedPage page, DocumentOptions options)
    {
        if (IsExcluded(page, options)) return Loc.T("Keep this page");
        return LooksBlank(page, options.BlankSensitivity) || page.Inclusion != PageInclusion.Automatic
            ? Loc.T("Skip this page")
            : null;
    }

    /// <summary>The page strip's label: "3 pages", "24 pages · 5 blank skipped", "4 pages · 1 skipped".</summary>
    public static string QueueSummary(IReadOnlyCollection<ScannedPage> pages, DocumentOptions options)
    {
        int total = pages.Count;
        var excluded = pages.Where(p => IsExcluded(p, options)).ToList();
        string text = Loc.Plural(total, "{0} page", "{0} pages");
        if (excluded.Count == 0) return text;
        bool allBlank = excluded.All(p => LooksBlank(p, options.BlankSensitivity));
        return $"{text} · " + (allBlank ? Loc.T("{0} blank skipped", excluded.Count) : Loc.T("{0} skipped", excluded.Count));
    }

    /// <summary>How many of <paramref name="added"/> look blank.</summary>
    public static int BlankCount(IEnumerable<ScannedPage> added, DocumentOptions options) =>
        added.Count(p => LooksBlank(p, options.BlankSensitivity));

    /// <summary>
    /// The status after a scan's pages were queued, when some look blank: " 2 look blank and will
    /// be skipped." or " 1 looks blank." (leading space; empty when none does).
    /// </summary>
    public static string ScanNote(IEnumerable<ScannedPage> added, DocumentOptions options)
    {
        int blank = BlankCount(added, options);
        if (blank == 0) return "";
        return " " + (options.RemoveBlankPages
            ? Loc.Plural(blank, "{0} looks blank and will be skipped.", "{0} look blank and will be skipped.")
            : Loc.Plural(blank, "{0} looks blank.", "{0} look blank."));
    }

    /// <summary>The message when every queued page is left out, so there is nothing to save.</summary>
    public static string NothingToSaveMessage =>
        Loc.T("Every page in the queue is skipped. Keep a page, or turn off Skip blank pages, to save.");
    /// <summary>The title <see cref="NothingToSaveMessage"/> is shown under: nothing failed.</summary>
    public static string NothingSavedTitle => Loc.T("Nothing saved");
}

/// <summary>
/// What the page strip and the status say about crop and straighten and the softened spine shadow: a
/// caption on a changed page, its one-click swap with the page as scanned, and the note after a scan.
/// </summary>
public static class PageCorrections
{
    /// <summary>
    /// "Cropped and straightened 2.4°", "Straightened 1.5°" or "Cropped" for a changed page shown
    /// changed, followed by ", spine shadow softened" ("Spine shadow softened" alone) when the shadow was
    /// softened; "Cleaned up" for a page cleaned up and nothing else; "As scanned" when the user went back to
    /// the page as scanned; "Corrected from photo" and "As photographed" for a page taken from a photo; null
    /// for other pages.
    /// </summary>
    public static string? Caption(ScannedPage page)
    {
        if (page.Geometry is null && page.SpineShadow is null && page.CleanedUp is null) return null;
        if (page.ShowsOriginal) return FromPhoto(page) ? PhotoImport.OriginalCaption : Loc.T("As scanned");
        if (page.Geometry is not { } geometry) return page.SpineShadow is null ? Loc.T("Cleaned up") : Loc.T("Spine shadow softened");
        return page.SpineShadow is null ? geometry.Caption : Loc.T("{0}, spine shadow softened", geometry.Caption);
    }

    /// <summary>
    /// What one click on the page's swap button does: "Show as scanned", or back: "Show cropped
    /// and straightened", "Show straightened", "Show cropped", "Show with the spine shadow softened",
    /// "Show straightened, with the spine shadow softened"; "Show as photographed" and "Show corrected"
    /// for a page taken from a photo; null when the page cannot swap.
    /// </summary>
    public static string? ToggleLabel(ScannedPage page)
    {
        if (!page.CanSwapVersions) return null;
        if (!page.ShowsOriginal) return FromPhoto(page) ? Loc.T("Show as photographed") : Loc.T("Show as scanned");
        if (page.Geometry is not { } geometry)
        {
            return page.SpineShadow is null ? Loc.T("Show cleaned up") : Loc.T("Show with the spine shadow softened");
        }
        bool softened = page.SpineShadow is not null;
        return ChangeOf(geometry) switch
        {
            Change.Corrected => softened ? Loc.T("Show corrected, with the spine shadow softened") : Loc.T("Show corrected"),
            Change.CroppedAndStraightened => softened
                ? Loc.T("Show cropped and straightened, with the spine shadow softened")
                : Loc.T("Show cropped and straightened"),
            Change.Straightened => softened ? Loc.T("Show straightened, with the spine shadow softened") : Loc.T("Show straightened"),
            _ => softened ? Loc.T("Show cropped, with the spine shadow softened") : Loc.T("Show cropped"),
        };
    }

    /// <summary>
    /// The status after a page's versions were swapped: "Page 3 is shown as scanned. It is saved that
    /// way.", "Page 3 is cropped and straightened again.", "Page 3 is shown with the spine shadow
    /// softened again." or "Page 3 is straightened again, with the spine shadow softened."; for a page
    /// taken from a photo "Page 3 is shown as photographed. It is saved that way." or "Page 3 is
    /// corrected again."
    /// </summary>
    public static string SwapNote(ScannedPage page, int number)
    {
        if (page.ShowsOriginal || (page.Geometry is null && page.SpineShadow is null && page.CleanedUp is null))
        {
            return FromPhoto(page)
                ? Loc.T("Page {0} is shown as photographed. It is saved that way.", number)
                : Loc.T("Page {0} is shown as scanned. It is saved that way.", number);
        }
        if (page.Geometry is not { } geometry)
        {
            return page.SpineShadow is null
                ? Loc.T("Page {0} is shown cleaned up again.", number)
                : Loc.T("Page {0} is shown with the spine shadow softened again.", number);
        }
        bool softened = page.SpineShadow is not null;
        return ChangeOf(geometry) switch
        {
            Change.Corrected => softened
                ? Loc.T("Page {0} is corrected again, with the spine shadow softened.", number)
                : Loc.T("Page {0} is corrected again.", number),
            Change.CroppedAndStraightened => softened
                ? Loc.T("Page {0} is cropped and straightened again, with the spine shadow softened.", number)
                : Loc.T("Page {0} is cropped and straightened again.", number),
            Change.Straightened => softened
                ? Loc.T("Page {0} is straightened again, with the spine shadow softened.", number)
                : Loc.T("Page {0} is straightened again.", number),
            _ => softened
                ? Loc.T("Page {0} is cropped again, with the spine shadow softened.", number)
                : Loc.T("Page {0} is cropped again.", number),
        };
    }

    /// <summary>
    /// The status after a scan's pages were queued, when crop and straighten changed some: " 2
    /// straightened." or " 3 cropped or straightened."; then, when the spine's shadow was softened on
    /// some, " Spine shadow softened on 2 pages." (leading space; empty when nothing was changed).
    /// Pages taken from photos are left out: the import's own status tells about them
    /// (<see cref="PhotoImport.AddedMessage"/>).
    /// </summary>
    public static string ScanNote(IEnumerable<ScannedPage> added)
    {
        var pages = added.ToList();
        var changed = pages.Where(p => p.Geometry is { Basis: not GeometryBasis.Perspective } && !p.ShowsOriginal)
            .Select(p => ChangeOf(p.Geometry!)).ToList();
        string note = "";
        if (changed.Count > 0)
        {
            note = " " + (changed.Distinct().Count() > 1 ? Loc.Plural(changed.Count, "{0} cropped or straightened.", "{0} cropped or straightened.")
                : changed[0] switch
                {
                    Change.CroppedAndStraightened => Loc.Plural(changed.Count, "{0} cropped and straightened.", "{0} cropped and straightened."),
                    Change.Straightened => Loc.Plural(changed.Count, "{0} straightened.", "{0} straightened."),
                    _ => Loc.Plural(changed.Count, "{0} cropped.", "{0} cropped."),
                });
        }
        int softened = pages.Count(p => p.SpineShadow is not null && !p.ShowsOriginal);
        if (softened > 0) note += " " + Loc.Plural(softened, "Spine shadow softened on {0} page.", "Spine shadow softened on {0} pages.");
        return note;
    }

    /// <summary>The page was taken from a photo along its corners: its other version is the photo.</summary>
    private static bool FromPhoto(ScannedPage page) => page.Geometry?.Basis == GeometryBasis.Perspective;

    private enum Change { Corrected, CroppedAndStraightened, Straightened, Cropped }

    /// <summary>What was done to the page: corrected for a page taken from a photo.</summary>
    private static Change ChangeOf(PageGeometry geometry) =>
        geometry.Basis == GeometryBasis.Perspective ? Change.Corrected
        : geometry.Cropped && geometry.Straightened ? Change.CroppedAndStraightened
        : geometry.Straightened ? Change.Straightened
        : Change.Cropped;
}
