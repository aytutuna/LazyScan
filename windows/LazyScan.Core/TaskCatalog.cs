using System.Globalization;

namespace LazyScan.Core;

// Port of Sources/LazyScanKit/Core/TaskCatalog.swift.

/// <summary>How the app handles a task's scans.</summary>
public enum TaskFlowKind
{
    /// <summary>Pages go to the queue and are saved together, or each scan is saved at once.</summary>
    DocumentQueue,
    /// <summary>Photos are found on the bed, cropped and straightened, then reviewed.</summary>
    PhotoSplit,
    /// <summary>The front and back of a card are found on the bed and laid out on one page (<see cref="IdCardComposer"/>).</summary>
    IdCard,
    /// <summary>The scan goes straight to the printer at real size (<see cref="PrintLayout"/>), like a photocopier.</summary>
    Copy,
    /// <summary>
    /// Receipts are found on the bed (<see cref="ReceiptScanner"/>), cut out, straightened and
    /// cleaned up (<see cref="ReceiptScanner.Enhance"/>), then reviewed and saved, named by their date.
    /// </summary>
    ReceiptSplit,
}

/// <summary>A task card: what it is called, how it looks and how its scans are handled.</summary>
/// <param name="IconKey">
/// Names the card's icon; each platform maps it to its own symbol: "document", "feeder",
/// "photos", "restore", "quick", "email", "twoSided", "idCard", "copy", "word", "receipt", "batch", "book",
/// "archive".
/// </param>
/// <param name="Intent">The scan mode the task uses.</param>
/// <param name="RequiredSource">The source the task cannot work without; null when any source does.</param>
/// <param name="FileLabel">What the <c>{task}</c> naming token becomes ("Document", "Photo").</param>
/// <param name="Subtitle">What the task does, in one short line: the tile's tooltip, not shown on the tile.</param>
/// <param name="Group">The start screen's group the tile is in.</param>
public sealed record TaskDefinition(ScanTask Task, string Title, string Subtitle, string IconKey,
                                    TaskFlowKind Flow, ScanIntent Intent, ScanSource? RequiredSource,
                                    string FileLabel, IReadOnlyList<TaskStep> Steps, TaskGroup Group);

/// <summary>The start screen's groups of tasks, in the order it shows them.</summary>
public enum TaskGroup
{
    Documents,
    PhotosAndImages,
    Other,
}

/// <summary>A group of the start screen with its tasks, in the order they are shown.</summary>
public sealed record TaskGroupSection(TaskGroup Group, IReadOnlyList<TaskDefinition> Definitions);

public static class TaskGroups
{
    /// <summary>Every group, in start-screen order.</summary>
    public static IReadOnlyList<TaskGroup> All { get; } = Enum.GetValues<TaskGroup>();

    /// <summary>"Documents", "Photos &amp; images", "Other".</summary>
    public static string Title(this TaskGroup group) => group switch
    {
        TaskGroup.Documents => Loc.T("Documents"),
        TaskGroup.PhotosAndImages => Loc.T("Photos & images"),
        _ => Loc.T("Other"),
    };
}

/// <summary>Whether a task can be started with the connected scanner, and if not, why.</summary>
public sealed record TaskAvailability(bool IsAvailable, string? Reason = null)
{
    public static readonly TaskAvailability Available = new(true);
}

/// <summary>
/// The choices the desktop apps keep across tasks: the file name template, the PDF size, the
/// action after saving and the scan again delay. A task that sets one of them itself
/// (<see cref="TaskCatalog.SetsNamingTemplate"/>, <see cref="TaskCatalog.SetsPdfSize"/>,
/// <see cref="TaskCatalog.SetsAfterSave"/>, Book the delay) leaves the user's
/// here until another task is picked.
/// </summary>
public sealed record KeptChoices(string NamingTemplate, PdfSizePreset PdfSize, AfterSaveAction AfterSave, int ScanAgainSeconds)
{
    public KeptChoices(ScanSettings settings)
        : this(settings.NamingTemplate, settings.Output.PdfSize, settings.Output.AfterSave, settings.ScanAgainSeconds) { }
}

/// <summary>
/// The tasks of the start screen, in code rather than in a settings file. Picking a task lays
/// its settings over the current ones (<see cref="Apply"/>); a preset without a stored task
/// is shown with the task its settings look like (<see cref="Infer"/>).
/// </summary>
public static class TaskCatalog
{
    private static TaskDefinition[] Definitions =>
    [
        new(ScanTask.Document, Loc.T("Document to PDF"),
            Loc.T("Page by page into a searchable PDF."),
            "document", TaskFlowKind.DocumentQueue, ScanIntent.Document, null, "Document",
            [new TaskStep("scan", Loc.T("Scan each page"),
                          Loc.T("Place each page face down and scan, then save."),
                          Loc.T("Scan page"), Repeats: true,
                          Help: Loc.T("Scan the pages one by one. They are collected until you save the PDF."))],
            TaskGroup.Documents),
        new(ScanTask.Feeder, Loc.T("Stack from feeder"),
            Loc.T("A stack through the feeder into one PDF."),
            "feeder", TaskFlowKind.DocumentQueue, ScanIntent.Document, ScanSource.DocumentFeeder, "Document",
            [new TaskStep("scan", Loc.T("Scan the stack"),
                          Loc.T("Load the pages in the feeder and scan."),
                          Loc.T("Scan stack"), Repeats: true,
                          Help: Loc.T("Add more stacks if you need to, then save the PDF."))],
            TaskGroup.Documents),
        new(ScanTask.Photos, Loc.T("Photos"),
            Loc.T("Many photos at once, each straightened."),
            "photos", TaskFlowKind.PhotoSplit, ScanIntent.Photo, null, "Photo",
            [new TaskStep("scan", Loc.T("Scan the photos"),
                          Loc.T("Lay the photos on the glass, apart, and scan."),
                          Loc.T("Scan photos"), Repeats: true,
                          Help: Loc.T("Leave a little space between photos and close the lid. Check each photo before saving."))],
            TaskGroup.PhotosAndImages),
        new(ScanTask.PhotoRestore, Loc.T("Restore old photos"),
            Loc.T("Brings back faded colors; saved as PNG."),
            "restore", TaskFlowKind.PhotoSplit, ScanIntent.Photo, null, "Restored photo",
            [new TaskStep("scan", Loc.T("Scan the old photos"),
                          Loc.T("Lay the photos on the glass, apart, and scan."),
                          Loc.T("Scan photos"), Repeats: true,
                          Help: Loc.T("Colors are restored automatically. Check each photo before saving."))],
            TaskGroup.PhotosAndImages),
        new(ScanTask.QuickScan, Loc.T("Part of the page as an image"),
            Loc.T("Just the area you drag over, at 150 dpi."),
            "quick", TaskFlowKind.DocumentQueue, ScanIntent.Document, ScanSource.Flatbed, "Scan",
            [new TaskStep("scan", Loc.T("Scan an area"),
                          Loc.T("Preview, drag over the part you need, then scan."),
                          Loc.T("Scan|button"), Repeats: true,
                          Help: Loc.T("Each scan is saved right away."))],
            TaskGroup.PhotosAndImages),
        new(ScanTask.Email, Loc.T("Email a document"),
            Loc.T("A small PDF, ready to attach."),
            "email", TaskFlowKind.DocumentQueue, ScanIntent.Document, null, "Document",
            [new TaskStep("scan", Loc.T("Scan each page"),
                          Loc.T("Scan each page, then save to email it."),
                          Loc.T("Scan page"), Repeats: true,
                          Help: Loc.T("Saving opens the share window, so you can email the PDF."))],
            TaskGroup.Documents),
        new(ScanTask.TwoSided, Loc.T("Two-sided document"),
            Loc.T("Both sides of every sheet, in page order."),
            "twoSided", TaskFlowKind.DocumentQueue, ScanIntent.Document, ScanSource.DocumentFeeder, "Document",
            [new TaskStep("scan", Loc.T("Scan the stack"),
                          Loc.T("Load the pages in the feeder and scan."),
                          Loc.T("Scan stack"), Repeats: true,
                          Help: Loc.T("Both sides of every sheet are scanned and put in order. Then save the PDF."))],
            TaskGroup.Documents),
        new(ScanTask.IdCard, Loc.T("ID card"),
            Loc.T("Both sides on one page, at real size."),
            "idCard", TaskFlowKind.IdCard, ScanIntent.Document, ScanSource.Flatbed, "ID card",
            IdCardSteps.Steps,
            TaskGroup.Other),
        new(ScanTask.Copy, Loc.T("Photocopy"),
            Loc.T("Prints at real size, like a photocopier."),
            "copy", TaskFlowKind.Copy, ScanIntent.Document, null, "Copy",
            [new TaskStep("scan", Loc.T("Make a copy"),
                          Loc.T("Place the original face down, then copy."),
                          Loc.T("Copy|photocopy button"), Repeats: true,
                          Help: Loc.T("Or load the feeder. Copies print at real size; choose the printer and number of copies on the right."))],
            TaskGroup.Other),
        new(ScanTask.Word, Loc.T("Scan to Word"),
            Loc.T("Printed pages into an editable Word file."),
            "word", TaskFlowKind.DocumentQueue, ScanIntent.Document, null, "Document",
            [new TaskStep("scan", Loc.T("Scan each page"),
                          Loc.T("Scan each page, then save as Word."),
                          Loc.T("Scan page"), Repeats: true,
                          Help: Loc.T("The text is read from the pages into a Word document you can edit."))],
            TaskGroup.Documents),
        new(ScanTask.Receipt, Loc.T("Receipts"),
            Loc.T("Several at once, small files named by date."),
            "receipt", TaskFlowKind.ReceiptSplit, ScanIntent.Document, null, "Receipt",
            [new TaskStep("scan", Loc.T("Scan the receipts"),
                          Loc.T("Lay up to twelve receipts apart and scan."),
                          Loc.T("Scan receipts"), Repeats: true,
                          Help: Loc.T("Each one is found, straightened and made easy to read. Check them before saving."))],
            TaskGroup.Other),
        new(ScanTask.Batch, Loc.T("Separate documents"),
            Loc.T("One stack, a PDF for each document."),
            "batch", TaskFlowKind.DocumentQueue, ScanIntent.Document, ScanSource.DocumentFeeder, "Document",
            [new TaskStep("scan", Loc.T("Scan the stack"),
                          Loc.T("Put a separator sheet before each document, then scan."),
                          Loc.T("Scan stack"), Repeats: true,
                          Help: Loc.T("1. Print separator sheets (Split into documents, on the right). 2. Put one in front of each document after the first. 3. Load the stack and scan. 4. Check the splits in the page strip, then save."))],
            TaskGroup.Documents),
        new(ScanTask.Book, Loc.T("Book or magazine"),
            Loc.T("Two pages per scan, split at the spine."),
            "book", TaskFlowKind.DocumentQueue, ScanIntent.Document, ScanSource.Flatbed, "Book",
            [new TaskStep("scan", Loc.T("Scan each spread"),
                          Loc.T("Open the book face down, spine centered, and scan."),
                          Loc.T("Scan spread"), Repeats: true,
                          Help: Loc.T("Press it gently flat. Turn the page and scan the next spread; each one becomes two pages."))],
            TaskGroup.Other),
        new(ScanTask.Archive, Loc.T("Archive document"),
            Loc.T("A searchable PDF/A, made to be kept."),
            "archive", TaskFlowKind.DocumentQueue, ScanIntent.Document, null, "Document",
            [new TaskStep("scan", Loc.T("Scan each page"),
                          Loc.T("Scan each page, then save as PDF/A."),
                          Loc.T("Scan page"), Repeats: true,
                          Help: Loc.T("The PDF keeps its best quality, made to be kept for years."))],
            TaskGroup.Documents),
    ];

    /// <summary>
    /// The tasks in the order the start screen shows them, group by group: Documents (Document to
    /// PDF, Stack from feeder, Two-sided document, Separate documents, Scan to Word, Email a
    /// document, Archive document), Photos &amp; images (Photos, Restore old photos, Part of the page as an image),
    /// Other (ID card, Photocopy, Receipts, Book or magazine).
    /// </summary>
    public static IReadOnlyList<ScanTask> StartOrder { get; } =
    [
        ScanTask.Document, ScanTask.Feeder, ScanTask.TwoSided, ScanTask.Batch, ScanTask.Word, ScanTask.Email,
        ScanTask.Archive, ScanTask.Photos, ScanTask.PhotoRestore, ScanTask.QuickScan, ScanTask.IdCard,
        ScanTask.Copy, ScanTask.Receipt, ScanTask.Book,
    ];

    /// <summary>The start screen's groups in order, each with its tasks in <see cref="StartOrder"/>; every task is in one group.</summary>
    public static IReadOnlyList<TaskGroupSection> Sections
    {
        get
        {
            var catalog = Definitions;
            return [.. TaskGroups.All.Select(group => new TaskGroupSection(
                group, [.. StartOrder.Select(task => catalog.First(d => d.Task == task)).Where(definition => definition.Group == group)]))];
        }
    }

    /// <summary>Every task, in the order of <see cref="ScanTask"/> (the start screen uses <see cref="StartOrder"/>).</summary>
    public static IReadOnlyList<TaskDefinition> All => Definitions;

    public static TaskDefinition Definition(ScanTask task) => Definitions.First(d => d.Task == task);

    /// <summary>
    /// <paramref name="current"/> with the task's settings laid over it: mode, source,
    /// resolution, color, format, JPEG quality, PDF size, the after-save action, the text beside a
    /// PDF (off: only the Scan to Word task saves text), archival PDF (only the Archive document
    /// task, at the Best size, which turns the password off), the photo and
    /// document switches, searchable PDF, adjustments, two-sided scanning, skipping blank pages,
    /// crop and straighten, turning pages upright, splitting facing pages, softening the spine's shadow,
    /// file name and the task itself. The password option, the page pictures of a Word document, the destination folder, the photo detection tuning, the
    /// legacy OCR languages, the paper size, the edge backs are turned on, how much counts as
    /// blank and the choices of each task (<see cref="ScanSettings.TaskOptions"/>) are kept: they
    /// describe the user's paper and how they want a task done, not the task. <paramref name="current"/> is
    /// not changed. The two-sided task asks for <see cref="DuplexMode.Both"/>, skips blank
    /// pages (the empty backs of one-sided sheets), straightens pages the feeder pulled in at a
    /// slant and turns upright the sheets put in the wrong way round; the Book or magazine task splits
    /// each spread into its facing pages, straightens each page, softens the shadow along the spine and
    /// turns upright a book lying sideways (its reading order and turn, in <see cref="ScanSettings.TaskOptions"/>, are kept); the
    /// Document task also crops each page to the sheet and straightens it, and no other task crops; <see cref="SettingsAdapter"/> turns
    /// <see cref="DuplexMode.Both"/> into turning over by hand on a feeder that scans one side.
    /// The ID card task makes no searchable PDF: the numbers on an ID are better not indexed; neither
    /// does the Copy task, whose PDF (when one is saved too) is a record of the paper copy. The
    /// Receipts task scans in grayscale (thermal print has no color) into Compact PDFs, named by
    /// the receipt's date. Only the Batch task splits the stack into documents (at separator
    /// sheets, skipping blank pages); the others save one document; no task splits at barcode or QR
    /// sheets. The sheets per document of <see cref="SplitMode.SheetCount"/>, whether a barcode starts a
    /// document (<see cref="DocumentOptions.BarcodeStartsDocument"/>) and the separator codes' prefix
    /// (<see cref="DocumentOptions.SplitBarcodePrefix"/>) are kept. With <paramref name="keepingChoices"/>
    /// (the desktop apps) the file name template, the PDF size and the after-save action stay the
    /// user's unless the task sets its own: the Receipts and ID card tasks the file name (a template that
    /// is one of the tasks' own is replaced by the task's), the Email, Receipts and Archive document
    /// tasks the PDF size, and Email the action.
    /// </summary>
    public static ScanSettings Apply(ScanTask task, ScanSettings current, bool keepingChoices = false)
    {
        var s = current.Clone();
        s.Source = ScanSource.Flatbed;
        s.ColorMode = ColorMode.Color;
        s.JpegQuality = 0.9;
        s.PhotoAutoSplit = true;
        s.PhotoAutoDeskew = true;
        s.DocumentMultiPage = true;
        s.PdfSearchable = task is not (ScanTask.IdCard or ScanTask.Copy);
        s.Adjustments = new AdjustmentSettings();
        s.Output.PdfSize = PdfSizePreset.Standard;
        s.Output.AfterSave = AfterSaveAction.None;
        s.Output.AlsoSaveText = false;
        s.Output.Archival = task == ScanTask.Archive;
        // The password is the user's choice for every task; a PDF/A file can't have one.
        if (task == ScanTask.Archive) s.Output.Protect = false;
        s.Duplex = DuplexMode.Off;
        s.Document.RemoveBlankPages = task is ScanTask.TwoSided or ScanTask.Batch;
        s.Document.AutoCrop = task == ScanTask.Document;
        s.Document.AutoStraighten = task is ScanTask.Document or ScanTask.TwoSided or ScanTask.Book;
        s.Document.AutoRotate = task is ScanTask.TwoSided or ScanTask.Book;
        s.Document.SplitMode = task == ScanTask.Batch ? SplitMode.SeparatorSheet : SplitMode.None;
        s.Document.SplitFacingPages = task == ScanTask.Book;
        s.Document.SoftenSpineShadow = task == ScanTask.Book;
        switch (task)
        {
            case ScanTask.Document:
                s.Intent = ScanIntent.Document;
                s.Resolution = 300;
                s.Format = OutputFormat.Pdf;
                s.NamingTemplate = "Scan {date} {counter}";
                break;
            case ScanTask.Feeder:
                s.Intent = ScanIntent.Document;
                s.Source = ScanSource.DocumentFeeder;
                s.Resolution = 300;
                s.Format = OutputFormat.Pdf;
                s.NamingTemplate = "Scan {date} {counter}";
                break;
            case ScanTask.Photos:
                s.Intent = ScanIntent.Photo;
                s.Resolution = 600;
                s.Format = OutputFormat.Jpeg;
                s.NamingTemplate = "Photo {date} {counter}";
                break;
            case ScanTask.PhotoRestore:
                s.Intent = ScanIntent.Photo;
                s.Resolution = 600;
                s.Format = OutputFormat.Png;
                s.Adjustments.RestoreFadedColors = true;
                s.Adjustments.AutoEnhance = true;
                s.NamingTemplate = "Photo {date} {counter}";
                break;
            case ScanTask.QuickScan:
                s.Intent = ScanIntent.Document;
                s.Resolution = 150;
                s.Format = OutputFormat.Jpeg;
                s.DocumentMultiPage = false;
                s.NamingTemplate = "Scan {date} {counter}";
                break;
            case ScanTask.Email:
                s.Intent = ScanIntent.Document;
                s.Resolution = 300;
                s.Format = OutputFormat.Pdf;
                s.Output.PdfSize = PdfSizePreset.Compact;
                s.Output.AfterSave = AfterSaveAction.Share;
                s.NamingTemplate = "Scan {date} {counter}";
                break;
            case ScanTask.TwoSided:
                s.Intent = ScanIntent.Document;
                s.Source = ScanSource.DocumentFeeder;
                s.Resolution = 300;
                s.Format = OutputFormat.Pdf;
                s.Duplex = DuplexMode.Both;
                s.NamingTemplate = "Scan {date} {counter}";
                break;
            case ScanTask.IdCard:
                s.Intent = ScanIntent.Document;
                s.Resolution = 300;
                s.Format = OutputFormat.Pdf;
                s.NamingTemplate = "ID card {date}";
                break;
            case ScanTask.Copy:
                s.Intent = ScanIntent.Document;
                s.Resolution = 300;
                s.Format = OutputFormat.Pdf;
                s.NamingTemplate = "Copy {date} {counter}";
                break;
            case ScanTask.Word:
                s.Intent = ScanIntent.Document;
                s.Resolution = 300;
                s.Format = OutputFormat.Word;
                s.NamingTemplate = "Scan {date} {counter}";
                break;
            case ScanTask.Receipt:
                s.Intent = ScanIntent.Document;
                s.Resolution = 300;
                s.ColorMode = ColorMode.Grayscale;
                s.Format = OutputFormat.Pdf;
                s.Output.PdfSize = PdfSizePreset.Compact;
                s.NamingTemplate = "Receipt {docdate} {counter}";
                break;
            case ScanTask.Batch:
                s.Intent = ScanIntent.Document;
                s.Source = ScanSource.DocumentFeeder;
                s.Resolution = 300;
                s.Format = OutputFormat.Pdf;
                s.NamingTemplate = "Document {label} {date} {counter}";
                break;
            case ScanTask.Book:
                s.Intent = ScanIntent.Document;
                s.Resolution = 300;
                s.Format = OutputFormat.Pdf;
                s.NamingTemplate = "{task} {date} {counter}";
                if (keepingChoices) s.ScanAgainSeconds = BookScanAgainSeconds;
                break;
            case ScanTask.Archive:
                s.Intent = ScanIntent.Document;
                s.Resolution = 300;
                s.Format = OutputFormat.Pdf;
                s.Output.PdfSize = PdfSizePreset.Best;
                s.NamingTemplate = "Scan {date} {counter}";
                break;
        }
        if (keepingChoices)
        {
            if (!SetsPdfSize(task)) s.Output.PdfSize = current.Output.PdfSize;
            if (!SetsAfterSave(task)) s.Output.AfterSave = current.Output.AfterSave;
            if (!SetsNamingTemplate(task) && !IsTaskTemplate(current.NamingTemplate))
                s.NamingTemplate = current.NamingTemplate;
        }
        s.TaskId = task.RawValue();
        return s;
    }

    /// <summary>The delay Book suggests on the desktop apps, where the Stop button is.</summary>
    private const int BookScanAgainSeconds = 5;

    /// <summary>The task names its files itself (Receipts by the receipt's date, the ID card).</summary>
    public static bool SetsNamingTemplate(ScanTask task) => task is ScanTask.Receipt or ScanTask.IdCard;

    /// <summary>The task needs its own PDF size: Compact for Email and Receipts, Best for the PDF/A file.</summary>
    public static bool SetsPdfSize(ScanTask task) => task is ScanTask.Email or ScanTask.Receipt or ScanTask.Archive;

    /// <summary>The task needs its own action after saving (Email opens the share window).</summary>
    public static bool SetsAfterSave(ScanTask task) => task == ScanTask.Email;

    /// <summary>The template is one a task sets (the default of a fresh install among them), not one the user wrote.</summary>
    private static bool IsTaskTemplate(string template) =>
        ScanTasks.All.Any(task => Apply(task, new ScanSettings()).NamingTemplate == template);

    /// <summary>
    /// <paramref name="settings"/> after leaving <paramref name="task"/>: what the task set itself and
    /// the user did not change since goes back to <paramref name="kept"/>, the choices the user had
    /// before it. <paramref name="settings"/> is not changed.
    /// </summary>
    public static ScanSettings Restoring(KeptChoices kept, ScanTask task, ScanSettings settings)
    {
        var s = settings.Clone();
        var own = Apply(task, new ScanSettings());
        if (SetsNamingTemplate(task) && s.NamingTemplate == own.NamingTemplate) s.NamingTemplate = kept.NamingTemplate;
        if (SetsPdfSize(task) && s.Output.PdfSize == own.Output.PdfSize) s.Output.PdfSize = kept.PdfSize;
        if (SetsAfterSave(task) && s.Output.AfterSave == own.Output.AfterSave) s.Output.AfterSave = kept.AfterSave;
        if (task == ScanTask.Book && s.ScanAgainSeconds == BookScanAgainSeconds) s.ScanAgainSeconds = kept.ScanAgainSeconds;
        return s;
    }

    /// <summary>
    /// The sentences saying what <paramref name="task"/> set of the choices that stay across tasks, when
    /// it changed them from what <paramref name="before"/> had; empty when it left them.
    /// </summary>
    public static string SetChoicesNote(ScanTask task, ScanSettings before, ScanSettings after)
    {
        var sentences = new List<string>();
        if (after.NamingTemplate != before.NamingTemplate && SetsNamingTemplate(task))
            sentences.Add(Loc.T("This task sets the file name."));
        if (after.Output.PdfSize != before.Output.PdfSize && SetsPdfSize(task))
            sentences.Add(Loc.T("This task sets the PDF size."));
        if (after.Output.AfterSave != before.Output.AfterSave && SetsAfterSave(task))
            sentences.Add(Loc.T("This task sets the action after saving."));
        return string.Join(" ", sentences);
    }

    /// <summary>
    /// The task the settings belong to: the stored one when it is known, otherwise the one they
    /// look like. Used for display and file names only; never written back.
    /// </summary>
    public static ScanTask Infer(ScanSettings settings)
    {
        if (settings.Task is { } stored) return stored;
        if (settings.Intent == ScanIntent.Photo)
        {
            return settings.Adjustments.RestoreFadedColors ? ScanTask.PhotoRestore : ScanTask.Photos;
        }
        if (settings.Document.SplitMode != SplitMode.None && settings.DocumentMultiPage) return ScanTask.Batch;
        if (settings.Document.SplitFacingPages && settings.DocumentMultiPage) return ScanTask.Book;
        if (settings.Source == ScanSource.DocumentFeeder)
        {
            return settings.Duplex == DuplexMode.Off ? ScanTask.Feeder : ScanTask.TwoSided;
        }
        if (settings.Format == OutputFormat.Word) return ScanTask.Word;
        if (!settings.DocumentMultiPage && settings.Format.IsImageFormat()) return ScanTask.QuickScan;
        return ScanTask.Document;
    }

    /// <summary>Why a task that needs the document feeder cannot be started: the tile's one visible line.</summary>
    public static string NeedsFeederReason => Loc.T("Needs a document feeder");

    /// <summary>Why a task that needs the flatbed cannot be started.</summary>
    public static string NeedsFlatbedReason => Loc.T("Needs a flatbed");

    /// <summary>
    /// The error when a task that cannot be started is picked anyway: its title and the reason, as a
    /// sentence ("Stack from feeder needs a document feeder."). Any reason but the two above is the
    /// Copy task's missing printer.
    /// </summary>
    public static string UnavailableMessage(ScanTask task, string reason)
    {
        string text = reason.Trim().TrimEnd('.');
        string title = Definition(task).Title;
        if (text == NeedsFeederReason) return Loc.T("{0} needs a document feeder.", title);
        if (text == NeedsFlatbedReason) return Loc.T("{0} needs a flatbed.", title);
        return Loc.T("{0} needs a printer.", title);
    }

    /// <summary>
    /// Whether the task can be started with a scanner offering <paramref name="capabilities"/>
    /// (null: none connected yet, so nothing is ruled out).
    /// </summary>
    public static TaskAvailability Availability(ScanTask task, ScannerCapabilities? capabilities) =>
        Availability(task, capabilities, hasPrinter: true);

    /// <summary>
    /// Whether the task can be started with a scanner offering <paramref name="capabilities"/>
    /// (null: none connected yet, so nothing is ruled out) and, for the Copy task, a printer
    /// (<paramref name="hasPrinter"/>: false only when it is known that none is installed).
    /// </summary>
    public static TaskAvailability Availability(ScanTask task, ScannerCapabilities? capabilities, bool hasPrinter)
    {
        if (task == ScanTask.Copy && !hasPrinter) return new TaskAvailability(false, PrintText.NoPrinterReason);
        var definition = Definition(task);
        if (capabilities is null || definition.RequiredSource is not { } source
            || capabilities.Sources.Contains(source))
        {
            return TaskAvailability.Available;
        }
        return new TaskAvailability(false, source == ScanSource.DocumentFeeder
            ? NeedsFeederReason
            : NeedsFlatbedReason);
    }

    /// <summary>
    /// The settings still do what the task is for: the same scan mode, and the task's
    /// required source; for the two-sided task, both sides; for Scan to Word, a Word document; for
    /// the Batch task, a split; for the Book or magazine task, collected pages with their facing pages
    /// split; for Quick scan, each scan saved at once; for the Archive document task, an archival PDF;
    /// for Email a document, the share window after saving. Changing the mode by hand (or choosing one
    /// side, another format, no split, a plain PDF or another action after saving, or turning Collect
    /// pages before saving off for a book or on for a quick scan), or a scanner without that source,
    /// ends the task.
    /// </summary>
    public static bool Fits(ScanTask task, ScanSettings settings)
    {
        var definition = Definition(task);
        return settings.Intent == definition.Intent
               && (definition.RequiredSource is not { } source || settings.Source == source)
               && (task != ScanTask.TwoSided || settings.Duplex != DuplexMode.Off)
               && (task != ScanTask.Word || settings.Format == OutputFormat.Word)
               && (task != ScanTask.Batch || settings.Document.SplitMode != SplitMode.None)
               && (task != ScanTask.Book || (settings.Document.SplitFacingPages && settings.DocumentMultiPage))
               && (task != ScanTask.QuickScan || !settings.DocumentMultiPage)
               && (task != ScanTask.Archive || (settings.Output.Archival && settings.Format == OutputFormat.Pdf))
               && (task != ScanTask.Email || settings.Output.AfterSave == AfterSaveAction.Share);
    }

    /// <summary>
    /// The steps the scan screen guides: turning the stack over by hand
    /// (<see cref="DocumentSides.ManualSteps"/>) whenever these settings scan both sides that
    /// way, otherwise the stored task's steps while it fits (Photos, Restore and Receipts load the
    /// feeder instead of laying pages on the glass when it is the source); null when there is nothing to guide.
    /// </summary>
    public static IReadOnlyList<TaskStep>? GuidedSteps(ScanSettings settings, ScannerCapabilities? capabilities)
    {
        if (DocumentSides.UsesManualSteps(settings, capabilities)) return DocumentSides.ManualSteps;
        if (settings.Task is not { } task || !Fits(task, settings)) return null;
        if (settings.Source == ScanSource.DocumentFeeder && FeederStep(task) is { } feederStep) return [feederStep];
        return Definition(task).Steps;
    }

    private static readonly ScanTask[] FeederTasks = [ScanTask.Photos, ScanTask.PhotoRestore, ScanTask.Receipt];

    /// <summary>The single step of a task that lays pages on the glass, worded for the feeder; null for other tasks.</summary>
    private static TaskStep? FeederStep(ScanTask task) => task switch
    {
        ScanTask.Photos => Definition(task).Steps[0] with
        {
            Prompt = Loc.T("Load the photos in the feeder and scan."),
            Help = Loc.T("Each photo is cropped and straightened. Check each one before saving."),
        },
        ScanTask.PhotoRestore => Definition(task).Steps[0] with { Prompt = Loc.T("Load the photos in the feeder and scan.") },
        ScanTask.Receipt => Definition(task).Steps[0] with
        {
            Prompt = Loc.T("Load the receipts in the feeder, one per sheet, and scan."),
            Help = Loc.T("Each one is straightened and made easy to read. Check them before saving."),
        },
        _ => null,
    };

    /// <summary>
    /// A guided step as the banner and the Scan button word it for these settings. The flow keeps the
    /// task's own steps, and a change of source or of Collect pages before saving does not start it
    /// again, so the words follow the settings here: Document to PDF's step is Stack from feeder's while the
    /// feeder is the source, and says each scan is saved right away while Collect pages before saving
    /// is off; Quick scan's says its scans are collected while it is on. The photo and receipt steps load
    /// the feeder while it is the source. Other steps are their task's own.
    /// </summary>
    public static TaskStep ShownStep(TaskStep step, ScanSettings settings)
    {
        var catalog = Definitions;
        TaskStep OwnStep(ScanTask task) => catalog.First(d => d.Task == task).Steps[0];
        if (settings.Source == ScanSource.DocumentFeeder)
        {
            foreach (var task in FeederTasks)
                if (step == OwnStep(task)) return FeederStep(task)!;
        }
        if (step == OwnStep(ScanTask.Document))
        {
            bool feeder = settings.Source == ScanSource.DocumentFeeder;
            var shown = feeder ? OwnStep(ScanTask.Feeder) : step;
            if (settings.DocumentMultiPage) return shown;
            return shown with
            {
                Prompt = feeder ? shown.Prompt : Loc.T("Place each page face down and scan."),
                Help = Loc.T("Each scan is saved right away."),
            };
        }
        if (step != OwnStep(ScanTask.QuickScan) || !settings.DocumentMultiPage) return step;
        return step with { Help = Loc.T("They are collected until you save.") };
    }

    /// <summary>How a scan with these settings is handled: the stored task's flow while it fits, otherwise by mode.</summary>
    public static TaskFlowKind FlowOf(ScanSettings settings) =>
        settings.Task is { } task && Fits(task, settings)
            ? Definition(task).Flow
            : settings.Intent == ScanIntent.Photo ? TaskFlowKind.PhotoSplit : TaskFlowKind.DocumentQueue;

    /// <summary>
    /// Whether the flatbed scans the whole glass for these settings, whatever the paper size: the tasks that
    /// find items anywhere on it (ID card, photos, restored photos, receipts) and a book, whose spread is wider than a page.
    /// A preview selection still replaces it.
    /// </summary>
    public static bool ScansWholeGlass(ScanSettings settings) =>
        settings.Task is { } task && Fits(task, settings)
        && task is ScanTask.IdCard or ScanTask.Photos or ScanTask.PhotoRestore or ScanTask.Receipt or ScanTask.Book;

    /// <summary>
    /// Whether pages queued under another task can still be saved once <paramref name="task"/> is
    /// started: its pages go to the queue and are saved together. Photos and receipts are saved from
    /// their review, the ID card as a card, a copy is printed and Quick scan saves each scan at once,
    /// so none of them has a Save for the queue.
    /// </summary>
    public static bool CarriesPages(ScanTask task) =>
        Definition(task).Flow == TaskFlowKind.DocumentQueue && task != ScanTask.QuickScan;

    /// <summary>
    /// One line describing the settings, e.g. "300 dpi · Color · PDF". A PDF size other than
    /// the default Standard is named ("300 dpi · Color · Compact PDF"), and so is two-sided
    /// feeder scanning ("… · Both sides", "… · Both sides, turned by hand"), splitting into
    /// documents ("… · Split at separator sheets") and facing pages ("… · Facing pages split",
    /// "… · Facing pages split, right to left"), so the line stays
    /// short enough for cards and the preset list. A copy says how it prints instead of a format:
    /// "300 dpi · Color · Actual size", "300 dpi · Grayscale · Fit to page · 3 copies", "300 dpi · Color · 150%".
    /// </summary>
    public static string Summary(ScanSettings settings)
    {
        string dpi = Loc.T("{0} dpi", Loc.Plain(settings.Resolution));
        if (FlowOf(settings) == TaskFlowKind.Copy)
        {
            // A copy is paper, not a file: its size and count matter, not the format.
            int copies = PrintCopies.Clamp(settings.TaskOptions.CopyCount);
            string count = Loc.Plural(copies, "{0} copy", "{0} copies");
            return $"{dpi} · {settings.ColorMode.Label()} · {PrintScale.Label(settings.TaskOptions.CopyScale, settings.TaskOptions.CopyScalePercent)}"
                   + (copies > 1 ? $" · {count}" : "");
        }
        string format = settings.Format == OutputFormat.Pdf && settings.Output.PdfSize != PdfSizePreset.Standard
            ? Loc.T("{0} {1}|PDF size and format", settings.Output.PdfSize.Label(), settings.Format.Label())
            : settings.Format.Label();
        var sides = DocumentSides.Effective(settings, null);
        string twoSided = sides == DuplexMode.Off ? "" : $" · {sides.Label()}";
        string split = SplitSummary(settings) is { } text ? $" · {text}" : "";
        string book = BookSummary(settings) is { } pages ? $" · {pages}" : "";
        return $"{dpi} · {settings.ColorMode.Label()} · {format}{twoSided}{split}{book}";
    }

    /// <summary>
    /// "Facing pages split" (", right to left") for collected document pages whose spreads are split
    /// (one side of each sheet, <see cref="BookPages.ScansOneSide"/>); null otherwise.
    /// </summary>
    private static string? BookSummary(ScanSettings settings)
    {
        if (settings.Intent != ScanIntent.Document || !settings.DocumentMultiPage || !settings.Document.SplitFacingPages
            || !BookPages.ScansOneSide(settings)) return null;
        return settings.TaskOptions.BookRightToLeft ? Loc.T("Facing pages split, right to left") : Loc.T("Facing pages split");
    }

    /// <summary>
    /// "Split at separator sheets", "Split at blank sheets", "Split every 3 sheets", "Split at barcode
    /// sheets" ("Split and named at barcodes" when a barcode starts its document) for collected
    /// document pages split into documents; null otherwise.
    /// </summary>
    private static string? SplitSummary(ScanSettings settings)
    {
        if (settings.Intent != ScanIntent.Document || !settings.DocumentMultiPage) return null;
        int sheets = DocumentSplitter.ClampSheetCount(settings.Document.SplitSheetCount);
        return settings.Document.SplitMode switch
        {
            SplitMode.SeparatorSheet => Loc.T("Split at separator sheets"),
            SplitMode.BlankSheet => Loc.T("Split at blank sheets"),
            SplitMode.SheetCount => Loc.Plural(sheets, "Split every sheet", "Split every {0} sheets"),
            SplitMode.Barcode => settings.Document.BarcodeStartsDocument ? Loc.T("Split and named at barcodes") : Loc.T("Split at barcode sheets"),
            _ => null,
        };
    }
}
