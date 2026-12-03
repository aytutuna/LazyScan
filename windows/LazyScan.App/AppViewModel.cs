using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using LazyScan.App.Services;
using LazyScan.Core;

namespace LazyScan.App;

/// <summary>
/// A page in the queue strip, wrapped with its display thumbnail and what the strip says about
/// it under the current blank-page settings (<see cref="Options"/>) and after crop and straighten.
/// </summary>
public sealed class PageItem : INotifyPropertyChanged
{
    /// <summary>Long side of a strip thumbnail, in pixels.</summary>
    public const int ThumbnailMaxSide = 240;

    public event PropertyChangedEventHandler? PropertyChanged;

    private DocumentOptions _options;
    private ScannedPage _page;

    /// <summary>Builds the thumbnail from the (already rotated) in-memory image; construct off the UI thread.</summary>
    public PageItem(ScannedPage page) : this(page, WpfImageCodec.ToThumbnail(page.Image, ThumbnailMaxSide)) { }

    /// <summary>
    /// The page with a thumbnail already made: the same pixels with other page facts (its side
    /// and sheet, kept or skipped).
    /// </summary>
    public PageItem(ScannedPage page, BitmapSource thumbnail, DocumentOptions? options = null)
    {
        _page = page;
        Thumbnail = thumbnail;
        _options = options?.Clone() ?? new DocumentOptions();
    }

    /// <summary>
    /// The page. Its facts (kept or skipped) change in place, so the strip keeps the item's
    /// container, and with it the keyboard focus on the item's Keep or Skip button.
    /// </summary>
    public ScannedPage Page
    {
        get => _page;
        set
        {
            if (ReferenceEquals(_page, value)) return;
            _page = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }
    }

    public BitmapSource Thumbnail { get; }

    /// <summary>The blank-page settings the strip shows the page with; the view model keeps it current.</summary>
    public DocumentOptions Options
    {
        get => _options;
        set
        {
            if (_options.Equals(value)) return;
            _options = value.Clone();
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }
    }

    private PageSplitView? _split;

    /// <summary>
    /// What the split plan says about the page (its document, the gap before it, separator pages);
    /// the view model keeps it current. Null until then: the page is shown as the blank-page
    /// settings say.
    /// </summary>
    public PageSplitView? Split
    {
        get => _split;
        set
        {
            if (Equals(_split, value)) return;
            _split = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }
    }

    private PageBookView? _book;

    /// <summary>
    /// What the strip says about a page cut from a spread of a book (its spread, and its split and join
    /// actions); the view model keeps it current. Null for other pages.
    /// </summary>
    public PageBookView? Book
    {
        get => _book;
        set
        {
            if (Equals(_book, value)) return;
            _book = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }
    }

    private bool _isRescanTarget;

    private bool _canScanAgain;

    public bool CanScanAgain
    {
        get => _canScanAgain;
        set
        {
            if (_canScanAgain == value) return;
            _canScanAgain = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }
    }

    public string? RescanHelp => _isRescanTarget ? Loc.T("The next scan replaces this page") : null;

    /// <summary>The next scan replaces this page; the view model keeps it current.</summary>
    public bool IsRescanTarget
    {
        get => _isRescanTarget;
        set
        {
            if (_isRescanTarget == value) return;
            _isRescanTarget = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }
    }

    /// <summary>
    /// "2 · back" for a page of a two-sided stack, "2 · left" for a page of a book, "Photo" for a page
    /// imported from a photo, "From phone" for one a paired phone sent; null for other pages.
    /// </summary>
    public string? SideLabel => DocumentSides.SideLabel(Page.Side, Page.SheetIndex) ?? _book?.Label ?? PhotoImport.SourceLabel(Page);

    /// <summary>
    /// The side badge spelled out ("Sheet 2, back", "Spread 2, left page"), or where a photo's or phone's
    /// page came from.
    /// </summary>
    public string? SideToolTip => DocumentSides.SideName(Page.Side, Page.SheetIndex) ?? _book?.Help
                                  ?? PhotoImport.SourceHelp(Page);

    /// <summary>
    /// The side badge on the thumbnail: "1 · front" for a page of a two-sided stack, "2 · left" for a
    /// page of a book, "Photo" or "From phone"; null for other pages and for a spread kept whole, which
    /// shows its "Not split" badge instead.
    /// </summary>
    public string? BadgeText => IsNotSplit ? null : SideLabel;

    /// <summary>Labels of the physical left and right move buttons; the bar stays left to right, so under right to left the left one moves the page later.</summary>
    public string MoveLeftLabel => Loc.T(CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft ? "Move page later" : "Move page earlier");

    public string MoveRightLabel => Loc.T(CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft ? "Move page earlier" : "Move page later");

    /// <summary>The thumbnail's tooltip: where a photo's or phone's page came from; null for other pages.</summary>
    public string? SourceToolTip => Page.Side is null && _book is null ? PhotoImport.SourceHelp(Page) : null;

    /// <summary>A spread of a book kept as one page: its spine was not found, or its pages were joined.</summary>
    public bool IsNotSplit => _book is not null && Page.Spread is { IsWhole: true };

    /// <summary>The gap's tooltip: what a click does, in two words.</summary>
    public string? BreakToolTip => BreakLabel is null ? null : StartsDocument ? Loc.T("Join|page gap") : Loc.T("Split here");

    /// <summary>The page menu's "Split this spread…" or "Change the split…"; null when the page has none.</summary>
    public string? SplitSpreadLabel => _book?.SplitLabel;

    /// <summary>The page menu's "Join the two pages"; null when the page has none.</summary>
    public string? JoinSpreadLabel => _book?.JoinLabel;

    public bool HasSplitSpread => SplitSpreadLabel is not null;

    public bool HasJoinSpread => JoinSpreadLabel is not null;

    /// <summary>
    /// "Separator", "Blank, skipped", "Skipped", "Looks blank", or null
    /// (<see cref="DocumentSplitter.Badge"/>, <see cref="PageFilter.Badge"/>).
    /// </summary>
    public string? BlankBadge => _split is { } split ? split.Badge : PageFilter.Badge(Page, _options);

    /// <summary>Saving the queue leaves this page out.</summary>
    public bool IsExcluded => _split?.IsExcluded ?? PageFilter.IsExcluded(Page, _options);

    /// <summary>What the page's one-click button does ("Keep this page", "Skip this page"); null when it has none.</summary>
    public string? ToggleLabel => _split is { } split ? split.ToggleLabel : PageFilter.ToggleLabel(Page, _options);

    /// <summary>The badge's tooltip: what a separator page is; none for other badges, which say it all.</summary>
    public string? BadgeToolTip => _split?.SeparatorNote;

    /// <summary>"Document 2 · Lease" on the first page of each document when the queue is split; null otherwise.</summary>
    public string? DividerTitle => _split?.DividerTitle;

    /// <summary>What a click on the gap before the page does ("Start a new document here", "Join with document 1"); null: no gap button.</summary>
    public string? BreakLabel => _split?.BreakLabel;

    /// <summary>The page menu's split or join item; null when the page cannot start a document.</summary>
    public string? MenuBreakLabel => _split?.MenuBreakLabel;

    /// <summary>The page starts a document after the first: the gap before it is drawn as a divider.</summary>
    public bool StartsDocument => _split?.StartsDocument == true;

    /// <summary>The strip shows where documents start, so the page has room for the gap before it.</summary>
    public bool ShowsBreaks => _split?.ShowsBreaks == true;

    /// <summary>The page is saved in a document, so the document can be named from its menu.</summary>
    public bool CanNameDocument => _split?.Document is not null;

    /// <summary>The strip shows a gap button before the page.</summary>
    public bool HasBreakButton => BreakLabel is not null;

    /// <summary>The page's menu offers to split or join here.</summary>
    public bool HasMenuBreak => MenuBreakLabel is not null;

    /// <summary>The page's menu has a split or name item.</summary>
    public bool HasSplitMenu => HasMenuBreak || CanNameDocument;

    private bool _isNaming;

    /// <summary>The name box of the page's document is open (the strip's popup).</summary>
    public bool IsNaming
    {
        get => _isNaming;
        set
        {
            if (_isNaming == value) return;
            _isNaming = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(IsNaming)));
        }
    }

    /// <summary>The name being typed in the name box.</summary>
    public string NameDraft { get; set; } = "";

    /// <summary>The button's short text: "Keep" for a left-out page, "Skip" otherwise.</summary>
    public string? ToggleText => ToggleLabel is null ? null : IsExcluded ? Loc.T("Keep|page button") : Loc.T("Skip|page button");

    /// <summary>
    /// "Cropped and straightened 2.4°", "As scanned", or null for a page crop and straighten left
    /// alone (<see cref="PageCorrections.Caption"/>).
    /// </summary>
    public string? GeometryCaption => PageCorrections.Caption(Page);

    /// <summary>What the page's swap button does ("Show as scanned", "Show straightened"); null when it has none.</summary>
    public string? GeometryToggleLabel => PageCorrections.ToggleLabel(Page);

    /// <summary>The swap button's tooltip: what was done to the page, then what a click does.</summary>
    public string? GeometryToolTip => GeometryToggleLabel is { } label ? Loc.T("{0}. {1}.", GeometryCaption, label) : null;

    /// <summary>The swap button's glyph: undo while the changed page shows, redo while the page as scanned shows.</summary>
    public string GeometryGlyph => Page.ShowsOriginal ? "\uE7A6" : "\uE7A7";

    /// <summary>
    /// "Turned upright 180°", "Turned back as scanned", or null for a page not turned upright
    /// (<see cref="PageTurns.Caption"/>).
    /// </summary>
    public string? UprightCaption => PageTurns.Caption(Page);

    /// <summary>What the page's turn button does ("Undo turn", "Turn upright again"); null when it has none.</summary>
    public string? UprightToggleLabel => PageTurns.ToggleLabel(Page);

    /// <summary>The turn button's tooltip: what was done to the page, then what a click does.</summary>
    public string? UprightToolTip => UprightToggleLabel is { } label ? Loc.T("{0}. {1}.", UprightCaption, label) : null;

    /// <summary>
    /// The page's name for screen readers: "Page 3, Sheet 2, back, Blank, skipped, Straightened
    /// 1.5°, Turned upright 180°", or "Page 3"; the first page of a document after the first starts
    /// with its title ("Document 2, Page 3").
    /// </summary>
    /// <param name="number">The page's position in the queue, from 1.</param>
    public string AccessibleName(int number)
    {
        string? side = DocumentSides.SideName(Page.Side, Page.SheetIndex) ?? _book?.Help ?? PhotoImport.SourceLabel(Page);
        string name = side is { } label ? Loc.T("Page {0}, {1}", number, label) : Loc.T("Page {0}", number);
        if (DividerTitle is { } title) name = Loc.T("{0}, {1}", title, name);
        if (_split?.SeparatorNote is { } note) name = Loc.T("{0}, {1}", name, note);
        else if (BlankBadge is { } badge) name = Loc.T("{0}, {1}", name, badge);
        if (GeometryCaption is { } caption) name = Loc.T("{0}, {1}", name, caption);
        return UprightCaption is { } turn ? Loc.T("{0}, {1}", name, turn) : name;
    }
}

/// <summary>A detected photo in the review grid, wrapped with its display thumbnail.</summary>
public sealed class PhotoItem : INotifyPropertyChanged
{
    /// <summary>Long side of a review thumbnail, in pixels.</summary>
    public const int ThumbnailMaxSide = 400;

    public event PropertyChangedEventHandler? PropertyChanged;

    public PhotoItem(DetectedPhoto photo, BitmapSource? thumbnail = null)
    {
        Photo = photo;
        Thumbnail = thumbnail ?? WpfImageCodec.ToThumbnail(photo.Image, ThumbnailMaxSide);
    }

    public DetectedPhoto Photo { get; }
    public BitmapSource Thumbnail { get; }

    // Where the card sits in the review, so its controls can say which photo they belong to.
    public int Number { get; set; }
    public int Count { get; set; }

    /// <summary>Numbers the cards and works out which of them can join the one before.</summary>
    public static void Renumber(IReadOnlyList<PhotoItem> items)
    {
        for (int i = 0; i < items.Count; i++)
        {
            var item = items[i];
            item.Number = i + 1;
            item.Count = items.Count;
            item.CanJoin = i > 0 && item.Included && items[i - 1].Included;
            item.NotifyPosition();
        }
    }

    /// <summary>The card is a receipt of the receipts review: it can be joined to the one before.</summary>
    public bool IsReceipt { get; set; }

    /// <summary>The card and the one before it are both kept, so they can be joined.</summary>
    public bool CanJoin { get; private set; }

    /// <summary>Set when this receipt was joined to the one before it: the second piece, for the stacked picture.</summary>
    public BitmapSource? SecondThumbnail { get; set; }

    public double SecondRotationDegrees => Photo.Joined.Count > 0 ? Photo.Joined[0].RotationQuarterTurns * 90 : 0;

    public bool IsJoined => Photo.Joined.Count > 0;
    public bool JoinShown => IsReceipt && !IsJoined && Number > 1;
    public bool SplitShown => IsReceipt && IsJoined;
    public bool CropEnabled => !IsJoined;
    public string PiecesCaption => Receipts.PiecesCaption(Photo.Pieces.Count);
    public string JoinTip => CanJoin
        ? Loc.T("Make this and the receipt before it one receipt, as consecutive pages")
        : Loc.T("Both receipts must be included to join them");
    public string CropTip => IsJoined ? Loc.T("Split apart to fix the crop") : Loc.T("Fix crop");

    private void NotifyPosition()
    {
        foreach (var name in (string[])[nameof(CardName), nameof(KeepName), nameof(CropName), nameof(RotateName), nameof(DuplicateName), nameof(DuplicateShown), nameof(CanJoin),
                                        nameof(JoinShown), nameof(SplitShown), nameof(IsJoined), nameof(CropEnabled), nameof(CropTip),
                                        nameof(JoinTip), nameof(PiecesCaption), nameof(SecondThumbnail), nameof(SecondRotationDegrees)])
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    public string CardName
    {
        get
        {
            string name = Loc.T("Photo {0} of {1}, {2} × {3} px", Number, Count, Photo.Image.Width, Photo.Image.Height);
            return IsJoined ? Loc.T("{0}, {1}", name, PiecesCaption) : name;
        }
    }
    public string KeepName => Loc.T("Keep photo {0}", Number);
    public string CropName => Loc.T("Fix crop of photo {0}", Number);
    public string RotateName => Loc.T("Rotate photo {0} clockwise", Number);
    public string DuplicateName => Loc.T("Duplicate photo {0}", Number);
    public bool DuplicateShown => !IsReceipt;

    public bool Included
    {
        get => Photo.Included;
        set
        {
            Photo.Included = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(Included)));
        }
    }

    public void RotateClockwise()
    {
        foreach (var piece in Photo.Pieces) piece.RotationQuarterTurns = (piece.RotationQuarterTurns + 1) % 4;
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(RotationDegrees)));
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(nameof(SecondRotationDegrees)));
    }

    /// <summary>The review shows a date field on the card (receipts named by their date).</summary>
    public bool DatesShown { get; set; }

    private string? _typedBefore;

    /// <summary>Counts the starts of reading, so a read begun before a turn does not store its result.</summary>
    public int ReadGeneration { get; private set; }

    public bool IsReading { get; private set; }

    /// <summary>The date as typed: year-month-day. It is applied as it is typed, and text that is not a real day leaves the receipt undated.</summary>
    public string DateText
    {
        get => Photo.DateText;
        set
        {
            if (Photo.DateText == value) return;
            Photo.TypedDate = value;
            NotifyDateChanged();
        }
    }

    public bool DateInvalid => Photo.TypedDate is { Length: > 0 } typed && Receipts.ParseDate(typed) is null;
    public bool HasNoDate => !IsReading && Photo.ReceiptDate is null;
    public bool DateHintShown => DateText.Length == 0;
    public bool NotReading => !IsReading;
    public string NoDateHelp => HasNoDate ? Loc.T("No date was found on this receipt") : "";

    /// <summary>The date box got focus: Esc puts back what the receipt held then.</summary>
    public void BeginDateEdit() => _typedBefore = Photo.TypedDate;

    public void RevertDateText()
    {
        Photo.TypedDate = _typedBefore;
        NotifyDateChanged();
    }

    /// <summary>The text is being read again, as the receipt is turned now.</summary>
    public void BeginReading()
    {
        ReadGeneration++;
        IsReading = true;
        NotifyDateChanged();
    }

    public void EndReading(ReceiptReading reading)
    {
        IsReading = false;
        Photo.Reading = reading;
        NotifyDateChanged();
    }

    private void NotifyDateChanged()
    {
        foreach (var name in (string[])[nameof(DateText), nameof(DateInvalid), nameof(HasNoDate), nameof(NoDateHelp), nameof(DateHintShown), nameof(IsReading), nameof(NotReading)])
        {
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
        }
    }

    public double RotationDegrees => Photo.RotationQuarterTurns * 90;
}

public enum DeviceConnectionState { None, Connecting, Failed }

/// <summary>
/// A scanner in the sidebar: one row per physical scanner, however many connections reach it
/// (WIA, TWAIN, network). <see cref="Info"/> is the entry the row stands for: the connection
/// in use while the scanner is selected, otherwise the one it would connect through.
/// </summary>
public sealed class DeviceRow(ScannerInfo info, DeviceGroup group, string? chosenConnection) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    public ScannerInfo Info { get; } = info;
    public DeviceGroup Group { get; } = group;
    /// <summary>The connection the user chose for this scanner (<see cref="DeviceMerge.ConnectionId"/>); null = Automatic.</summary>
    public string? ChosenConnection { get; } = chosenConnection;

    public string Id => Info.Id;
    public string Name => Info.Name;
    public string Transport => Info.Transport;
    public bool IsDemo => Info.IsDemo;
    /// <summary>More than one connection reaches the scanner, so the row offers a choice.</summary>
    public bool HasConnectionChoice => Group.Members.Count > 1;
    public string ConnectionLabel => DeviceMerge.ConnectionLabel(Info);
    /// <summary>The row's second line: how the scanner is reached.</summary>
    public string Caption =>
        IsDemo ? Loc.T("Demo (no hardware)")
        : HasConnectionChoice ? Loc.T("via {0}", ConnectionLabel)
        // TWAIN lists installed drivers, so a scanner reached only that way is named for its driver
        // (a 32-bit one says so here too: a long name cuts off its "(32-bit driver)").
        : Info.Backend == TwainHelperSources.Backend ? Loc.T("TWAIN (32-bit driver)")
        : AppViewModel.IsTwain(Info) ? Loc.T("TWAIN driver")
        : ConnectionLabel;
    public string ConnectionChooserName => Loc.T("Connection for {0}: {1}", Name, ConnectionLabel);

    /// <summary>Set for the selected scanner's row only; every other row has nothing to report.</summary>
    public DeviceConnectionState ConnectionState
    {
        get => _connectionState;
        set
        {
            if (_connectionState == value) return;
            _connectionState = value;
            PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        }
    }
    private DeviceConnectionState _connectionState;

    /// <summary>The row's state line; empty while connected or not selected.</summary>
    public string StateLine => ConnectionState switch
    {
        DeviceConnectionState.Connecting => Loc.T("Connecting…"),
        DeviceConnectionState.Failed => Loc.T("Not connected - Click to retry"),
        _ => "",
    };
    /// <summary>The row's tooltip in the icon rail and its name for screen readers.</summary>
    public string StateName => ConnectionState == DeviceConnectionState.None ? Name : Loc.T("{0}, {1}", Name, StateLine);
    public string RetryName => Loc.T("Retry connecting to {0}", Name);

    /// <summary>Equal for rows that look and behave the same, so an unchanged list is not rebuilt.</summary>
    internal string Signature =>
        string.Join('\u001f', [Info.Id, Info.Name, Info.Transport, Group.Key, ChosenConnection ?? "",
                               .. Group.Members.Select(m => m.Id)]);
}

/// <summary>One card in the History tab: a history entry plus its display bitmap.</summary>
public sealed class HistoryItem(ScanHistoryEntry entry, BitmapSource thumbnail) : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>
    /// Stand-in thumbnail for the metadata-only entries the app keeps: the preview pixels
    /// live once, in <see cref="Thumbnail"/>.
    /// </summary>
    public static readonly RgbaImage NoPixels = new(1, 1, new byte[4]);

    /// <summary>Metadata of the scan; its <see cref="ScanHistoryEntry.Thumbnail"/> is <see cref="NoPixels"/>.</summary>
    public ScanHistoryEntry Entry { get; } = entry;
    public BitmapSource Thumbnail { get; } = thumbnail;

    private bool _pageGone = entry.PageFile is null;
    private bool _saving;

    /// <summary>The page file is missing once it is known to be (never written, or gone at a click).</summary>
    public bool CanAdd => !_pageGone;
    public bool CanSave => !_pageGone && !_saving;

    /// <summary>Why the buttons are off, for the tooltip and the screen reader; empty while the page is there.</summary>
    public string UnavailableText => _pageGone ? Loc.T("The full scan is no longer available") : "";
    public string AddToolTip => _pageGone ? UnavailableText : Loc.T("Add to queue");
    public string SaveToolTip => _pageGone ? UnavailableText : Loc.T("Save");

    internal void MarkPageGone()
    {
        _pageGone = true;
        Changed();
    }

    internal void SetSaving(bool saving)
    {
        _saving = saving;
        Changed();
    }

    private void Changed() => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));

    public string Summary => Loc.T("{0} · {1} dpi", Entry.Intent.Label(), Entry.Dpi.ToString());
    public string PixelSizeText => Loc.T("{0} × {1} px", ((int)Entry.PixelSize.Width).ToString(), ((int)Entry.PixelSize.Height).ToString());
    public string TimeText => Entry.Date.ToString("T");
    public string DetailText =>
        Loc.T("{0} · {1} · {2} {3}", Summary, PixelSizeText, Entry.Date.ToString("d"), Entry.Date.ToString("T"));

    /// <summary>The card's name for screen readers: "Document scan, 300 dpi, 2550 by 3510 pixels, 4:23 PM".</summary>
    public string AccessibleName =>
        Loc.T("{0}, {1} dpi, {2} by {3} pixels, {4}",
              Entry.Intent == ScanIntent.Photo ? Loc.T("Photo scan") : Loc.T("Document scan"),
              Entry.Dpi.ToString(), ((int)Entry.PixelSize.Width).ToString(), ((int)Entry.PixelSize.Height).ToString(),
              Entry.Date.ToString("t"));

    /// <summary>The card's tooltip: what the card does not show ("300 dpi · 2550 × 3510 px · Just now").</summary>
    public string ToolTipText(DateTime now) =>
        Loc.T("{0} dpi · {1} · {2}", Entry.Dpi.ToString(), PixelSizeText, ScanTimeConverter.Relative(Entry.Date, now));
}

/// <summary>
/// Central controller: owns backends, the open scanner session, settings, scan results, and
/// every user-triggered operation. All UI binds to this object. Port of
/// Sources/LazyScanKit/App/AppState.swift — the orchestration logic (device merging,
/// generation-guarded switching, scan flows, page spooling, atomic saves, cooperative
/// cancellation, scan history, live preview) carries over; only the change-notification
/// plumbing is WPF-flavored. Must be created and used on a Dispatcher thread.
/// </summary>
public sealed partial class AppViewModel : INotifyPropertyChanged
{
    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>Long side of the retained raw scan the live preview renders from.</summary>
    public const int CanvasPreviewMaxSide = 2600;

    /// <summary>Slider edits are coalesced: a render starts once they pause this long.</summary>
    private static readonly TimeSpan CanvasRenderDebounce = TimeSpan.FromMilliseconds(80);

    // MARK: Published state

    /// <summary>The sidebar's scanners: one row per physical scanner (see <see cref="DeviceMerge"/>).</summary>
    public ObservableCollection<DeviceRow> Devices { get; } = [];
    /// <summary>Every backend entry grouped by physical scanner, in sidebar order.</summary>
    public IReadOnlyList<DeviceGroup> DeviceGroups { get; private set; } = [];

    public string? SelectedDeviceId { get; private set; }
    /// <summary>The selected scanner is open and no switch is under way, so Scan and Preview can run.</summary>
    public bool IsConnected => _session is not null && _switchTask.IsCompleted;
    /// <summary>A switch of scanner is under way: the one selected is still connecting.</summary>
    public bool IsConnecting => !_switchTask.IsCompleted;
    public ScannerCapabilities? Capabilities { get; private set; }
    public ScanSettings Settings { get; private set; }
    private KeptChoices? _keptChoices;
    /// <summary>What the active task set of the kept choices, for the task banner; empty when none.</summary>
    public string TaskChoicesNote { get; private set; } = "";

    /// <summary>Low-res preview of the full bed; the selection marquee is only valid over this image.</summary>
    public RgbaImage? OverviewImage { get; private set; }
    /// <summary>
    /// Downsampled RAW copy (≤ <see cref="CanvasPreviewMaxSide"/>) of the most recent scan;
    /// the canvas renders it through the CURRENT adjustments, so slider edits show without
    /// rescanning. Pages already queued keep the settings they were scanned with.
    /// </summary>
    public RgbaImage? LastScanImage { get; private set; }
    /// <summary>Normalized (0...1) crop rect within the flatbed, origin top-left. null = full bed.</summary>
    public RectD? SelectionRect { get; set; }

    public ObservableCollection<PageItem> ScannedPages { get; } = [];
    /// <summary>The open photo batch; replaced wholesale per scan, items replaced on re-crop.</summary>
    public ObservableCollection<PhotoItem> DetectedPhotos { get; private set; } = [];
    public bool ShowPhotoReview { get; private set; }

    /// <summary>The front of the ID card, cut out of its scan; null until it is scanned.</summary>
    public PhotoItem? IdCardFront { get; private set; }
    /// <summary>The back of the ID card; null until it is scanned, and when it was skipped.</summary>
    public PhotoItem? IdCardBack { get; private set; }
    /// <summary>What to check about the front's crop (<see cref="IdCardPick.Note"/>); null when the card was found.</summary>
    public string? IdCardFrontNote { get; private set; }
    /// <summary>What to check about the back's crop; null when the card was found.</summary>
    public string? IdCardBackNote { get; private set; }
    /// <summary>The sides are in (or the back was skipped): the review to check and save them is open.</summary>
    public bool ShowIdCardReview { get; private set; }
    /// <summary>A small picture of the page the sides are saved on; null while there is no front.</summary>
    public BitmapSource? IdCardPreview { get; private set; }
    /// <summary>What the page holds: "Front and back on one A4 page, at real size."</summary>
    public string IdCardLayoutCaption { get; private set; } = "";
    /// <summary>Set when the sides had to be made smaller to fit the page (<see cref="IdCardLayout.NotRealSizeMessage"/>).</summary>
    public string? IdCardSizeWarning { get; private set; }
    /// <summary>Set when the back was turned a quarter turn to match the front (<see cref="IdCardLayout.BackTurnedMessage"/>).</summary>
    public string? IdCardTurnedNote { get; private set; }

    /// <summary>This session's scans, newest first (small previews only) — the History tab.</summary>
    public ObservableCollection<HistoryItem> History { get; } = [];

    public bool IsBusy { get; private set; }
    public ScanProgress? Progress { get; private set; }
    private string _statusMessage = Loc.T("Looking for scanners…");
    public string StatusMessage
    {
        get => _statusMessage;
        private set
        {
            _statusMessage = value;
            StatusDetail = new StatusDetail();
        }
    }
    /// <summary>What goes with <see cref="StatusMessage"/> for the short status line; a new message starts with none, so a producer that has any sets it after the message (<see cref="SetStatus(string, StatusDetail)"/>).</summary>
    public StatusDetail StatusDetail { get; private set; } = new();
    public string? ErrorMessage { get; set; }
    public List<string> LastSavedPaths { get; private set; } = [];
    /// <summary>Size of the PDF saved last in this session, in bytes; null before the first one.</summary>
    public long? LastPdfBytes { get; private set; }
    /// <summary>The PDF saved last was password-protected.</summary>
    public bool LastPdfProtected { get; private set; }

    /// <summary>
    /// Asks for the password of a protected PDF (<see cref="OutputOptions.Protect"/>) when a save
    /// needs one: the window shows its dialog; null (cancelled, or nobody to ask) saves nothing.
    /// Asked once per save; the answer is used for every PDF of that save and wiped when it ends.
    /// </summary>
    public Func<PdfProtection?>? AskPdfPassword { get; set; }

    /// <summary>The password of the save running now (<see cref="ProtectionFor"/>); null between saves.</summary>
    private PdfProtection? _savePassword;
    /// <summary>"Last PDF: 412 KB", shown under the PDF size choice; empty before the first PDF.</summary>
    public string LastPdfSizeText => LastPdfBytes is { } bytes ? Loc.T("Last PDF: {0}", RoundedSizeText(bytes)) : "";

    /// <summary>A file size as the inspector shows it: whole kilobytes ("498 KB"), else as <see cref="SavedFiles.SizeText"/> ("1.2 MB").</summary>
    internal static string RoundedSizeText(long bytes) =>
        bytes >= 1000 && Math.Round(bytes / 1000.0) < 1000 ? Loc.T("{0} KB", Math.Round(bytes / 1000.0)) : SavedFiles.SizeText(bytes);

    /// <summary>
    /// The name the next file gets with <paramref name="template"/> and the current settings, for the
    /// inspector's preview ("Scan 2026-10-20 4.pdf"); null when it can't be worked out. Only reads
    /// the counter: nothing is written.
    /// </summary>
    public string? FileNamePreview(string template)
    {
        var s = Settings;
        try
        {
            return NamingTokens.Example(template, s, NamingTokens.SavedFormat(s), PeekCounter() + 1, DateTime.Now);
        }
        catch
        {
            return null;
        }
    }
    /// <summary>The name typed beside Save for the next save only; empty leaves the file name template in charge.</summary>
    public string SaveName { get; set; } = "";

    /// <summary>The name the next file would get, without its extension: what the name field hints at.</summary>
    public string? SuggestedName(string template)
    {
        string? example = FileNamePreview(template);
        int dot = example?.LastIndexOf('.') ?? -1;
        string? name = dot > 0 ? example![..dot] : example;
        return name is null ? null : Path.GetFileName(name);
    }

    /// <summary>
    /// The typed name for a file of <paramref name="extension"/>, cut as a document name is and without
    /// that extension; null when none is typed or it is the name the template would give anyway.
    /// </summary>
    private string? TypedName(string extension)
    {
        string? typed = DocumentSplitter.Cleaned(SaveName);
        string suffix = "." + extension;
        if (typed is not null && typed.EndsWith(suffix, StringComparison.OrdinalIgnoreCase))
            typed = DocumentSplitter.Cleaned(typed[..^suffix.Length]);
        return typed is null || typed == SuggestedName(Settings.NamingTemplate) ? null : typed;
    }

    /// <summary>Bumped whenever files are written to the destination folder (drives the Saved tab).</summary>
    public int SavedRevision { get; private set; }

    /// <summary>
    /// The files of the last save, offered with their actions (open, share, copy, …) in the bar
    /// above the window content; null once the bar is dismissed or the next scan starts.
    /// </summary>
    public IReadOnlyList<string>? SavedBarPaths { get; private set; }

    /// <summary>What the last save's several files are, for the Saved bar: photos, receipts, else (null) files.</summary>
    public FileKind? SavedBarKind { get; private set; }

    // The last save added its pages to an existing PDF, which then has no new file to add to again.
    private bool _savedByAppending;
    /// <summary>What the bar says was saved: "Scan 2026-10-19 3.pdf (412 KB)", or "3 files in Scans".</summary>
    public string SavedBarText { get; private set; } = "";

    public ObservableCollection<Preset> Presets { get; } = [];

    /// <summary>No settings were saved before this start: the app opens on the start screen.</summary>
    public bool IsFirstRun { get; }

    /// <summary>The task the settings are set up for (picked on the start screen); null for settings chosen by hand.</summary>
    public ScanTask? ActiveTask => Settings.Task;

    public TaskDefinition? ActiveTaskDefinition => ActiveTask is { } task ? TaskCatalog.Definition(task) : null;

    /// <summary>
    /// Where the user is in the guided steps: the active task's, or turning a stack over by
    /// hand (<see cref="DocumentSides.ManualSteps"/>); null when nothing is guided.
    /// </summary>
    public TaskFlow? Flow { get; private set; }
    /// <summary>What <see cref="Flow"/> was made for: a task, or (Manual) turning the stack over by hand.</summary>
    private (ScanTask? Task, bool Manual) _flowKey;

    /// <summary>
    /// Caption of the Scan button: the current step's action as the settings word it ("Scan page", "Scan
    /// stack" while the feeder scans for Document to PDF: <see cref="TaskCatalog.ShownStep"/>), or "Scan".
    /// </summary>
    public string PrimaryActionLabel =>
        Flow?.Current is { } step ? TaskCatalog.ShownStep(step, Settings).PrimaryActionLabel : Loc.T("Scan|button");

    /// <summary>The steps guide turning a stack over by hand: fronts, then backs.</summary>
    public bool IsTurningOverByHand => Flow is not null && _flowKey.Manual;

    /// <summary>
    /// Turning over by hand, the fronts or backs of a stack are in the queue: pages from a phone or a
    /// photo wait until the stack is finished rather than land in the middle of it.
    /// </summary>
    public bool IsStackUnderWay =>
        IsTurningOverByHand && (QueuedCaptures(DocumentSides.FrontsStepId) > 0 || QueuedCaptures(DocumentSides.BacksStepId) > 0);

    /// <summary>Turning over by hand, the backs are next (or were scanned and did not pair up).</summary>
    public bool AwaitingBacks => IsTurningOverByHand && Flow?.Current?.Id == DocumentSides.BacksStepId;

    /// <summary>
    /// Turning over by hand, fronts are in the queue but the stack was not turned over yet (the
    /// feeder stopped early, or more fronts were asked for): <see cref="FinishFronts"/> moves on
    /// to the backs.
    /// </summary>
    public bool CanFinishFronts =>
        IsTurningOverByHand && Flow?.Current?.Id == DocumentSides.FrontsStepId && QueuedCaptures(DocumentSides.FrontsStepId) > 0;

    /// <summary>
    /// The backs are due but none was scanned yet: <see cref="ScanMoreFronts"/> goes back to the
    /// fronts, for a stack larger than the feeder holds.
    /// </summary>
    public bool CanScanMoreFronts => AwaitingBacks && QueuedCaptures(DocumentSides.BacksStepId) == 0;

    /// <summary>
    /// The fronts and backs of a stack turned over by hand did not pair up, e.g. "3 fronts but 2
    /// backs"; null otherwise. The user scans the backs again, combines the pages as they are,
    /// or keeps the fronts only.
    /// </summary>
    public string? SidesMismatch { get; private set; }

    /// <summary>
    /// The queue is fronts then backs, not yet in reading order: the backs of a stack turned over by
    /// hand did not pair up with the fronts. Saving it as it is would write the backs after the
    /// fronts, so Save asks first (<see cref="AskSidesOrder"/>).
    /// </summary>
    public bool SidesNeedOrder => AwaitingBacks && SidesMismatch is not null;

    /// <summary>
    /// Asks what to do when Save is pressed while <see cref="SidesNeedOrder"/>: combine and save,
    /// or save the fronts only; null is Cancel. Without anyone to ask, nothing is saved.
    /// </summary>
    public Func<SidesSaveChoice?>? AskSidesOrder { get; set; }

    /// <summary>
    /// Asks what to do with files over <see cref="SaveActions.LargeAttachmentBytes"/> that are about to go to the share
    /// window: how many files, their size in bytes, and whether they can be saved smaller. Without anyone to ask, they go.
    /// </summary>
    public Func<int, long, bool, LargeSendChoice>? AskLargeSend { get; set; }

    /// <summary>How the next scan captures the sheets (one side, both, or turned over by hand).</summary>
    public DuplexMode EffectiveDuplex => DocumentSides.Effective(Settings, Capabilities);

    /// <summary>The steps guide the ID card task: front, back, then the review.</summary>
    public bool IsIdCardFlow => Flow is not null && _flowKey.Task == ScanTask.IdCard && !_flowKey.Manual;

    /// <summary>A side of an ID card is held in memory and not saved yet.</summary>
    public bool HasIdCardCaptures => IdCardFront is not null || IdCardBack is not null;

    /// <summary>
    /// The skip button of the banner is offered: the back of an ID card (<see cref="IdCardSteps.OffersSkip"/>).
    /// </summary>
    public bool CanSkipStep => IsIdCardFlow && IdCardSteps.OffersSkip(Flow?.Current);

    /// <summary>
    /// A switch of scanner made by the app (the scanner went away, another connection or a real
    /// scanner appeared) waits: it would discard a running operation or the open photo review, or
    /// the ID card's sides, whose other side and new scans need this scanner's glass. The switch is
    /// made once these end (<see cref="EndOfWork"/>).
    /// </summary>
    private bool AutoSwitchMustWait => IsBusy || ShowPhotoReview || ShowIdCardReview || HasIdCardCaptures;

    /// <summary>
    /// The page the ID card is saved on: the choice in the review; Automatic is the default printer's
    /// paper when it is A4 or Letter, else the paper usual where the user lives.
    /// </summary>
    public PaperSize IdCardPaperSize => IdCardPapers.Resolve(Settings.TaskOptions.IdCardPaper, RegionCode, _defaultPrinterPaper);

    /// <summary>How the review's paper picker names a choice, Automatic with the paper it is now.</summary>
    public string IdCardPaperChoiceLabel(IdCardPaper paper) => IdCardPapers.ChoiceLabel(paper, RegionCode, _defaultPrinterPaper);

    /// <summary>The user's country or region (two letters), for the paper usual there; null when unknown.</summary>
    public static string? RegionCode => CaptureScale.UserRegion;

    /// <summary>The start screen's task cards, with what the connected scanner (and, for Copy, the printers) can do.</summary>
    public IReadOnlyList<TaskCardItem> TaskCards =>
        TaskCatalog.All.Select(definition => new TaskCardItem(
            definition,
            TaskCatalog.Availability(definition.Task, Capabilities, HasPrinter),
            ActiveTask == definition.Task,
            TaskCatalog.Summary(SettingsAdapter.Adapt(TaskCatalog.Apply(definition.Task, new ScanSettings()),
                                                      Capabilities).Settings))).ToList();

    /// <summary>Image shown in the preview canvas (before live adjustments): the overview until a page lands, then the last scan.</summary>
    public RgbaImage? CanvasImage => OverviewImage ?? LastScanImage;
    /// <summary>The canvas shows a scanned page as queued, so the sliders only change the next scan.</summary>
    public bool CanvasShowsScannedPage => OverviewImage is null && LastScanImage is not null;
    /// <summary><see cref="CanvasImage"/> as shown: the overview through the current adjustments, a scanned page as saved.</summary>
    public BitmapSource? CanvasBitmap { get; private set; }
    /// <summary>True while a live-preview render is scheduled or running.</summary>
    public bool IsCanvasRenderPending => _renderTimer.IsEnabled || _renderInFlight;

    /// <summary>The save folder: the picked one with environment variables expanded, else Documents\Lazy Scan.</summary>
    public string DestinationFolder => Settings.ResolveDestination();

    public static readonly int[] FallbackResolutions = [75, 150, 200, 300, 600, 1200];

    // MARK: Private

    private readonly IReadOnlyList<IScannerBackend> _backends;
    private readonly PresetStore _presetStore;
    private readonly IOcrService _ocrService;
    /// <summary>The lines OCR read on the queue's pages, so an interrupted save does not read them again.</summary>
    private readonly OcrLineCache _ocrLines = new();
    /// <summary>Reads pages for "Rotate pages upright" (<see cref="OrientationStep"/>).</summary>
    private readonly IOrientationScorer _orientation;
    /// <summary>Reads barcodes and QR codes on pages, when the stack is split at barcode or QR sheets.</summary>
    private readonly IBarcodeReader _barcodes;
    /// <summary>Makes the QR code of a QR separator sheet.</summary>
    private readonly IQrEncoder _qrEncoder;
    /// <summary>
    /// The Rust scanner: finds the page in an imported photo (<see cref="PhotoScanner.Plan"/>) with the corner model, or the page
    /// search alone when the model's file is not there; null when the scanner did not load. Twin of the Mac's <c>AppState.cornerModel</c>.
    /// </summary>
    private readonly ScanEngine? _engine;
    /// <summary>Opens, shows, shares and copies saved files through Windows (a stand-in in tests).</summary>
    private readonly IFileActions _fileActions;
    private readonly Dispatcher _dispatcher;
    /// <summary>Where queued document pages are spilled to disk (this process's own folder).</summary>
    private readonly PageSpool _spool;
    private IScannerSession? _session;
    private bool _userPickedDevice;
    /// <summary>The scanner in use went away; it stays selected, not connected, until it is listed again or the user picks another.</summary>
    private bool _connectionLost;
    /// <summary>The user picked another connection while the switch had to wait; it overrides the keep-what-works rule.</summary>
    private bool _switchConnection;
    /// <summary>The scanner picked last (<see cref="AppPreferences.LastScanner"/>).</summary>
    private string? _lastScanner;
    /// <summary>The user's connection choice per scanner (<see cref="AppPreferences.PreferredConnection"/>).</summary>
    private readonly Dictionary<string, string> _preferredConnection;
    /// <summary>Devices that scan through their driver's own window (<see cref="AppPreferences.TwainDriverWindow"/>).</summary>
    private readonly HashSet<string> _driverWindowDevices;
    /// <summary>The backend entry of the selected device, kept so its scanner is found again when that entry goes away.</summary>
    private ScannerInfo? _selectedEntry;
    /// <summary>
    /// Devices whose certificate changed and was not trusted this session (refused when the app
    /// opened them on its own, or declined by the user): never selected automatically again,
    /// so only the user choosing one asks about its certificate.
    /// </summary>
    private readonly HashSet<string> _certificateRefused = [];
    /// <summary>WIA Automation, which may list a scanner late (null when the app runs without it).</summary>
    private readonly Scanning.IPolledScannerBackend? _polled;
    private readonly Scanning.WiaScannerBackend? _wia;
    /// <summary>
    /// Each Windows Scan entry listed now, with how many WIA enumerations had started when it was
    /// first listed: until WIA finishes a later one, its scanner may simply not be in WIA's list
    /// yet (see <see cref="AwaitingWia"/>).
    /// </summary>
    private readonly Dictionary<string, long> _windowsScanListedAt = [];
    /// <summary>The last merge found a Windows Scan entry <see cref="AwaitingWia"/>: the end of a WIA enumeration merges again.</summary>
    private bool _windowsScanAwaitingWia;
    /// <summary>The device diagnostics last written (see <see cref="WriteDeviceDiagnostics"/>).</summary>
    private string _lastDeviceReport = "";
    /// <summary>Reads the WIA service and the network for the troubleshooter; opens Settings and copies (a stand-in in tests).</summary>
    private readonly ISystemDiagnostics _system;
    /// <summary>The WIA service and network as last read (<see cref="ReadSystemStateAsync"/>); Unknown until then.</summary>
    private (ServiceStatus Wia, NetworkStatus Network) _systemState;
    /// <summary>The last failed connection or scan, for the troubleshooter; cleared by the next one that works.</summary>
    private ScannerFailure? _lastFailure;
    /// <summary>
    /// A real scanner appeared, the selected one went away, or another connection to it became
    /// the preferred one, during an operation/review; re-evaluate the selection afterwards.
    /// </summary>
    private bool _autoSwitchDeferred;
    /// <summary>
    /// Device switches are serialized through this chain; concurrent clicks must never
    /// interleave open/close on hardware sessions.
    /// </summary>
    private Task _switchTask = Task.CompletedTask;
    private int _switchGeneration;
    /// <summary>What the connected scanner lowered the settings from, and to (<see cref="AdaptToScanner"/>).</summary>
    private (ScanSettings Wanted, ScanSettings Lowered)? _lowered;
    /// <summary>Ends the connect of the switch in progress when another device is chosen.</summary>
    private CancellationTokenSource _switchCancel = new();
    private DispatcherTimer? _settingsSaveTimer;
    private int _counterFallback;
    /// <summary>The current exclusive operation's cancellation (null when idle).</summary>
    private CancellationTokenSource? _operationCts;
    private Task _currentOperation = Task.CompletedTask;
    /// <summary>Core-side history list (authoritative order/cap); <see cref="History"/> mirrors it.</summary>
    private readonly List<ScanHistoryEntry> _history = [];
    private readonly Dictionary<Guid, HistoryItem> _historyItems = [];
    /// <summary>
    /// Full-resolution sources of the current photo batch, keyed by scanned-page id and
    /// retained only while the photo review is open, so manual crop corrections can
    /// re-extract each photo from the correct sheet at full quality.
    /// </summary>
    private Dictionary<Guid, RgbaImage> _photoSourceImages = [];
    /// <summary>
    /// The scans the ID card's sides were cut from, by scanned-page id, so a crop can be fixed. In
    /// memory only (ID card scans are never spooled), and dropped with the sides.
    /// </summary>
    private readonly Dictionary<Guid, RgbaImage> _idCardSources = [];
    /// <summary>
    /// What each of those scans covers (resolution, size, selection), so a back that does not stand
    /// out takes the front's place only on a scan of the same part of the glass.
    /// </summary>
    private readonly Dictionary<Guid, IdCardScanArea> _idCardScanAreas = [];
    /// <summary>Bumped for every new picture of the ID card's page; a late one is dropped.</summary>
    private int _idCardPreviewRevision;
    /// <summary>Page rotations run in order (rapid clicks accumulate instead of racing).</summary>
    private Task _pageRotateChain = Task.CompletedTask;
    /// <summary>In-flight re-crops; saving the batch waits for them first.</summary>
    private Task _recropChain = Task.CompletedTask;

    // Live preview.
    private readonly DispatcherTimer _renderTimer;
    private int _canvasRevision;
    private CanvasRenderKey? _renderedKey;
    private bool _renderInFlight;
    private bool _renderQueued;

    private readonly record struct CanvasRenderKey(int Revision, AdjustmentSettings Adjustments, ColorMode ColorMode);

    public AppViewModel(IReadOnlyList<IScannerBackend>? backends = null,
                        IOcrService? ocrService = null,
                        IFileActions? fileActions = null,
                        ISystemDiagnostics? systemDiagnostics = null,
                        IPrintService? printService = null,
                        IOrientationScorer? orientationScorer = null,
                        IBarcodeReader? barcodeReader = null,
                        IQrEncoder? qrEncoder = null,
                        Func<ScanEngine>? engineFactory = null)
    {
        _dispatcher = Dispatcher.CurrentDispatcher;
        var saved = SettingsStore.Load(out var settingsNotice);
        IsFirstRun = saved is null;
        // A task saved last time is still active: its banner comes back with the settings.
        Settings = saved ?? new ScanSettings();
        _labelsCarriedUnder = Settings.Document.Clone();
        _readsBarcodes = PageProcessor.ReadsBarcodes(Settings);
        SyncTaskFlow();
        // Windows Scan writes each scan's files to the page spool, created below; it is read only once a scan runs.
        _backends = backends ?? DefaultBackends(SpoolDirectory);
        _polled = _backends.OfType<Scanning.IPolledScannerBackend>().FirstOrDefault();
        _wia = _backends.OfType<Scanning.WiaScannerBackend>().FirstOrDefault();
        _presetStore = new PresetStore();
        var preferences = AppPreferencesStore.Load();
        // A null value can only come from a hand-edited file; it means no choice.
        _preferredConnection = preferences.PreferredConnection
            .Where(pair => pair.Value is not null)
            .ToDictionary(pair => pair.Key, pair => pair.Value);
        _driverWindowDevices = [.. preferences.TwainDriverWindow.Where(id => id is not null)];
        _lastScanner = preferences.LastScanner;
        _ocrService = ocrService ?? new WindowsOcrService();
        _fileActions = fileActions ?? new WindowsFileActions(MainWindowHandle);
        _system = systemDiagnostics ?? new WindowsSystemDiagnostics();
        _print = printService ?? new WindowsPrintService();
        _orientation = orientationScorer ?? new WindowsOrientationScorer(() => Settings.OcrLanguage);
        _barcodes = barcodeReader ?? new ZXingBarcodeReader();
        _qrEncoder = qrEncoder ?? new ZXingQrEncoder();
        try
        {
            _engine = engineFactory is null ? ScanEngine.Create() : engineFactory();
        }
        catch (Exception)
        {
            // The Rust scanner did not load (its library missing, the wrong one, or not what the bindings expect): photos
            // go to the corner editor and then the whole photo, and the rest of the app runs.
        }
        foreach (var preset in _presetStore.Load()) Presets.Add(preset);
        // Said once at launch, in the error bar, since the status line is overwritten by the scanner search.
        var notices = new[] { settingsNotice, _presetStore.LoadNotice }.OfType<StoreLoadNotice>().Select(n => n.Message).ToList();
        if (notices.Count > 0) ErrorMessage = string.Join("\n\n", notices);
        _renderTimer = new DispatcherTimer(DispatcherPriority.Normal, _dispatcher) { Interval = CanvasRenderDebounce };
        _renderTimer.Tick += (_, _) =>
        {
            _renderTimer.Stop();
            StartCanvasRender();
        };
        // Clears the spill files of earlier runs that left no queue, never those of another running instance.
        _spool = new PageSpool();
        KeepQueueRecord();
    }

    /// <summary>
    /// Completes when the current exclusive operation (scan, export, PDF build) has finished,
    /// including its cleanup; already completed when idle. Never faults.
    /// </summary>
    public Task CurrentOperation => _currentOperation;

    /// <summary>This process's page spool folder.</summary>
    private string SpoolDirectory() => _spool.Directory;

    /// <param name="spoolFolder">This process's page spool folder, where Windows Scan writes the files of a scan.</param>
    private static IReadOnlyList<IScannerBackend> DefaultBackends(Func<string> spoolFolder)
    {
        var twain = new Scanning.Twain.TwainScannerBackend();
        return [new Scanning.WiaScannerBackend(),
                // The backup connection to WIA scanners: ranked after every other connection, and
                // listed before the 32-bit TWAIN helper, which also ranks last.
                new Scanning.WinRtScannerBackend(spoolFolder),
                new Scanning.EsclScannerBackend(),
                twain,
                // Drivers installed only for 32-bit programs, through the 32-bit helper.
                new Scanning.Twain.Twain32ScannerBackend(twain),
                // The demo's second sheet has a blank back, to show blank pages being flagged, and
                // its feeder is empty after a scan, to show the empty-feeder message.
                new MockScannerBackend { FeederBlankBackSheets = [1], FeederEmptiesAfterScan = true }];
    }

    private static readonly TimeSpan SessionCloseLimit = TimeSpan.FromSeconds(4);

    /// <summary>
    /// Closes the open scanner before the app exits, so a network scanner is told to drop its job.
    /// A stuck driver or scanner holds quitting up for a few seconds at most.
    /// </summary>
    public async Task CloseSessionAsync()
    {
        if (_session is not { } session) return;
        session.ProgressHandler = null;
        try
        {
            await Task.WhenAny(CloseAndRelease(session), Task.Delay(SessionCloseLimit));
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceWarning($"Closing the scanner failed: {e.Message}");
        }
    }

    private static async Task CloseAndRelease(IScannerSession session)
    {
        await session.CloseAsync();
        if (session is EsclScannerSession escl) await escl.Released;
    }

    /// <summary>On app exit: flush settings, remove this process's page spill files and end the 32-bit TWAIN helper.</summary>
    public void Shutdown()
    {
        _scanAgainCts?.Cancel();
        ShutdownCompanion();
        _folderWatcher?.Dispose();
        FlushSettings();
        StopQueueRecord();
        _spool.Dispose();
        _engine?.Dispose();
        foreach (var backend in _backends.OfType<IDisposable>())
        {
            try
            {
                backend.Dispose();
            }
            catch (Exception e)
            {
                System.Diagnostics.Trace.TraceWarning($"Closing a scanner connection failed: {e.Message}");
            }
        }
    }

    private void NotifyAll()
    {
        // A page that joined the queue since the last refresh is a new scan or import.
        if (ScannedPages.Count > _queueLength)
        {
            DiscardRemoved();
            DiscardSaved();
        }
        _queueLength = ScannedPages.Count;
        bool offered = RescanOffered;
        if (!IsBusy && (!offered || (_rescanTarget is { } target && QueueIndexOf(target) < 0))) _rescanTarget = null;
        foreach (var item in ScannedPages)
        {
            item.IsRescanTarget = item.Page.Id == _rescanTarget;
            item.CanScanAgain = offered && !item.IsRescanTarget;
        }
        if (PageOptionsStale()) SyncPageOptions();
        _dispatcher.BeginInvoke(SyncRowStates);
        SyncFolderWatch();
        PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(string.Empty));
        if (_folderWatcher is { Pending: > 0 }) _dispatcher.BeginInvoke(TakeFolderFiles);
    }

    /// <summary>
    /// The page strip shows every page under the current blank-page and split settings, and the spread of
    /// each book page; spreads no page is cut from any more are dropped.
    /// </summary>
    private void SyncPageOptions()
    {
        _syncedPages = [.. ScannedPages.Select(item => item.Page)];
        _syncedDocument = Settings.Document;
        _syncedOptions = Settings.Document.Clone();
        _syncedSpreads = _spreads.Count;
        foreach (var item in ScannedPages) item.Options = Settings.Document;
        SyncPagePlan();
        PruneSpreads();
        SyncBookLabels();
    }

    private List<ScannedPage> _syncedPages = [];
    private DocumentOptions? _syncedDocument;
    private DocumentOptions? _syncedOptions;
    private int _syncedSpreads;

    /// <summary>The strip's options, plan and labels only change with the queue or the document options, not on every status tick.</summary>
    private bool PageOptionsStale() =>
        !ReferenceEquals(Settings.Document, _syncedDocument) || !Settings.Document.Equals(_syncedOptions)
        || _spreads.Count != _syncedSpreads || !ScannedPages.Select(item => item.Page).SequenceEqual(_syncedPages, ReferenceEqualityComparer.Instance);

    /// <summary>False for a command-line scan, which runs on a preset's settings without making them the user's.</summary>
    public bool SavesSettings { get; set; } = true;

    /// <summary>Call after mutating Settings from the UI: debounced persist + live preview refresh.</summary>
    public void SettingsEdited()
    {
        // A feeder that scans one side turns two-sided scanning into turning over by hand.
        if (Settings.Duplex == DuplexMode.Both && EffectiveDuplex == DuplexMode.Manual) Settings.Duplex = DuplexMode.Manual;
        SyncTaskFlow();
        if (ScanAgainRemaining is not null && (!OffersScanAgain || Settings.ScanAgainSeconds == 0)) StopScanAgain();
        // A named document whose first page the settings now leave out keeps its name.
        CarryDocumentLabelsAcrossSettings();
        // Split at barcode or QR sheets just chosen: the pages queued before are read too.
        BarcodeSettingsEdited();
        // The page strip's badges follow the blank-page settings.
        SyncPageOptions();
        // The Copies section shows the paper the printer is asked for.
        if (IsCopyFlow && RequestedPaper(Settings) != _copySetupPaper) _ = RefreshCopySetupAsync();
        _settingsSaveTimer?.Stop();
        _settingsSaveTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(400) };
        var snapshot = Settings.Clone();
        _settingsSaveTimer.Tick += (_, _) =>
        {
            _settingsSaveTimer?.Stop();
            if (SavesSettings) SettingsStore.Save(snapshot);
        };
        _settingsSaveTimer.Start();
        RequestCanvasRender(debounce: true);
    }

    /// <summary>Flush the debounced settings write on app exit.</summary>
    public void FlushSettings()
    {
        _settingsSaveTimer?.Stop();
        if (SavesSettings) SettingsStore.Save(Settings);
    }

    // MARK: Devices

    public void Start()
    {
        // A Windows Scan entry WIA had not confirmed waits for the end of a WIA enumeration (see AwaitingWia).
        if (_polled is not null) _polled.EnumerationFinished += () => _dispatcher.BeginInvoke(AfterWiaEnumeration);
        if (_wia is not null)
        {
            _wia.DeviceEvent += (eventId, deviceId) =>
            {
                if (Scanning.WiaScannerBackend.IsButtonEvent(eventId)) ScanFromDeviceButton(Scanning.WiaScannerBackend.ScannerIdOf(deviceId));
            };
        }
        foreach (var backend in _backends)
        {
            backend.DevicesChanged += () => _dispatcher.BeginInvoke(MergeDevices);
            backend.StartBrowsing();
        }
        MergeDevices();
        BeginDiscoveryWindow();
        // The troubleshooter's part of devices.txt needs the WIA service and the network.
        _ = ReadSystemStateAsync();
        // The Copy card needs a printer; Automatic paper for the ID card is the default printer's.
        _ = RefreshPrintersAsync();
        // Remove partial files an export cut off by a crash left in the destination folder.
        string folder = DestinationFolder;
        _ = Task.Run(() => SavedFiles.SweepStaleTempFiles(folder, SavedFiles.StaleTempFileAge));
        _ = Task.Run(SweepHandoffs);
    }

    /// <summary>
    /// Rebuilds the scanner list from every backend: entries for the same physical scanner are
    /// grouped (<see cref="DeviceMerge.Group"/>) and the selection follows its scanner. When
    /// the user chose another connection to the selected scanner, or the one in use went away,
    /// the session moves to the preferred one.
    /// </summary>
    private void MergeDevices()
    {
        var entries = _backends.SelectMany(b => b.Devices).ToList();
        TrackWindowsScanEntries(entries);
        DeviceGroups = DeviceMerge.Group(entries, DeviceMerge.WindowsRanking, _preferredConnection);
        WriteDeviceDiagnostics();

        if (SelectedDeviceId is { } sel)
        {
            if (entries.FirstOrDefault(d => d.Id == sel) is { } current) _selectedEntry = current;
            var group = GroupOfSelection(sel);
            // When the connection in use went away and only TWAIN still lists the scanner, it
            // was most likely unplugged or turned off (TWAIN lists installed drivers): treat
            // it as gone rather than opening its driver.
            if (group is not null && TwainOnly(group) && group.Members.All(m => m.Id != sel)) group = null;
            if (group is null)
            {
                // The device went away (unplugged, powered off). It stays selected with its
                // settings, not connected, and no other scanner takes over. Closing the session
                // would discard a running operation or an open photo review, whose pixels no
                // longer need the scanner, so wait for those to end (EndOfWork re-runs this merge).
                if (AutoSwitchMustWait) _autoSwitchDeferred = true;
                else if (_session is not null || !_switchTask.IsCompleted) SelectDevice(sel, lost: true);
                else _connectionLost = true;
            }
            else if (_connectionLost || _switchConnection || (group.Primary.Id != sel && ConnectionNotWorking(group, sel)))
            {
                // The scanner is back, or the connection in use went away and another one to
                // the same scanner is left: the same deferral rules apply. The user's pick of
                // this scanner stands. A connection that works is kept even when a better
                // ranked one appears, since the switch would clear the preview and the area.
                if (AutoSwitchMustWait) _autoSwitchDeferred = true;
                else SelectDevice(group.Primary.Id);
            }
            else if (!_userPickedDevice && PreferredDefaultDevice() is { } real
                     && group.Primary.IsDemo
                     && DeviceGroups.First(g => g.Primary.Id == real).Primary is { IsDemo: false })
            {
                // A real scanner appeared while we were auto-parked on the demo device. Switching
                // would discard a running operation or an open photo review, so wait for those
                // to end (EndOfWork re-runs this merge).
                if (AutoSwitchMustWait) _autoSwitchDeferred = true;
                else SelectDevice(real);
            }
            else if (!_userPickedDevice && LastScannerGroup() is { } last && last.Key != group.Key
                     && OverviewImage is null && SelectionRect is null)
            {
                // The scanner picked last is listed now, after the app settled on another one.
                if (AutoSwitchMustWait) _autoSwitchDeferred = true;
                else SelectDevice(last.Primary.Id);
            }
        }
        else if (PreferredDefaultDevice() is { } def)
        {
            SelectDevice(def);
        }
        RefreshDeviceRows();
        NotifyAll();
    }

    /// <summary>
    /// Notes when each Windows Scan entry was first listed, and has WIA Automation look again when
    /// one appears or goes: Windows Scan reports a scanner as soon as it is plugged in or out, WIA
    /// may only on its next poll (up to a minute later), so the WIA entry of the same scanner is
    /// usually on its way or still listed.
    /// </summary>
    private void TrackWindowsScanEntries(List<ScannerInfo> entries)
    {
        var listed = entries.Where(e => e.Backend == WindowsScanConnection.Backend).Select(e => e.Id).ToHashSet();
        bool removed = false;
        foreach (string gone in _windowsScanListedAt.Keys.Where(id => !listed.Contains(id)).ToList())
        {
            _windowsScanListedAt.Remove(gone);
            removed = true;
        }
        if (_polled is null) return;
        bool added = false;
        foreach (string id in listed)
        {
            added |= _windowsScanListedAt.TryAdd(id, _polled.EnumerationsStarted);
        }
        if (added || removed) _polled.RefreshDevices();
        _windowsScanAwaitingWia = _windowsScanListedAt.Values.Any(listedAt => _polled.EnumerationsFinished <= listedAt);
    }

    /// <summary>
    /// A Windows Scan entry listed before WIA Automation finished an enumeration that started after
    /// it appeared: WIA may list the same scanner any moment, so it is not chosen on its own yet.
    /// </summary>
    private bool AwaitingWia(ScannerInfo device) =>
        device.Backend == WindowsScanConnection.Backend && _polled is { } wia
        && _windowsScanListedAt.TryGetValue(device.Id, out long listedAt) && wia.EnumerationsFinished <= listedAt;

    /// <summary>WIA Automation finished looking: a scanner waiting for it is either in its list now or reached only through Windows Scan.</summary>
    private void AfterWiaEnumeration()
    {
        if (_windowsScanAwaitingWia) MergeDevices();
    }

    /// <summary>Re-evaluate a deferred automatic device switch once nothing is in progress.</summary>
    private void EndOfWork()
    {
        if (_autoSwitchDeferred && !AutoSwitchMustWait)
        {
            _autoSwitchDeferred = false;
            MergeDevices();
        }
        // Queued pages a scan or a busy moment left unread (AppViewModel.Split.cs).
        ReadQueuedBarcodesAfterWork();
        RunHistoryActionAfterWork();
    }

    /// <summary>
    /// The scanner picked last when it is listed (<see cref="LastScannerGroup"/>), else the first real scanner (else the demo device), through its preferred connection. A
    /// scanner only TWAIN reaches is never chosen on its own: TWAIN lists installed drivers,
    /// not connected scanners, and opening the driver of one that is off or gone can show the
    /// driver's own error messages and fails anyway. It is opened only when the user picks it.
    /// Nor is a scanner whose changed certificate was not trusted (<see cref="_certificateRefused"/>),
    /// nor, for now, one only Windows Scan (and TWAIN) lists before WIA Automation has looked
    /// again (<see cref="AwaitingWia"/>): Windows Scan is a backup, and the WIA entry of the same
    /// scanner is usually on its way. Once WIA has looked and does not list it, Windows Scan is
    /// the connection left, and it is chosen.
    /// </summary>
    private string? PreferredDefaultDevice() =>
        LastScannerGroup()?.Primary.Id ??
        (DeviceGroups.FirstOrDefault(g => !g.Primary.IsDemo && !NotChosenOnItsOwn(g) && !_certificateRefused.Contains(g.Primary.Id))
         ?? DeviceGroups.FirstOrDefault(g => g.Primary.IsDemo))?.Primary.Id;

    /// <summary>
    /// The scanner picked last, when it is listed. Unlike the first scanner found it may be
    /// one only TWAIN reaches, since the user chose it.
    /// </summary>
    private DeviceGroup? LastScannerGroup() =>
        _lastScanner is { } key
        && DeviceGroups.FirstOrDefault(g => g.Key == key) is { } group
        && !_certificateRefused.Contains(group.Primary.Id) && !group.Members.All(AwaitingWia)
            ? group : null;

    /// <summary>The connection in use is no longer listed for its scanner, or never opened.</summary>
    private bool ConnectionNotWorking(DeviceGroup group, string sel) =>
        group.Members.All(m => m.Id != sel) || (_session is null && _switchTask.IsCompleted);

    private static bool TwainOnly(DeviceGroup group) => group.Members.All(m => IsTwain(m));

    /// <summary>Every connection to the scanner is TWAIN or a Windows Scan entry <see cref="AwaitingWia"/> (see <see cref="PreferredDefaultDevice"/>).</summary>
    private bool NotChosenOnItsOwn(DeviceGroup group) => group.Members.All(m => IsTwain(m) || AwaitingWia(m));

    /// <summary>A TWAIN connection, in this process (64-bit drivers) or through the 32-bit helper.</summary>
    internal static bool IsTwain(ScannerInfo device) => device.Backend is "twain" or TwainHelperSources.Backend;

    /// <summary>
    /// The scanner the selected device belongs to: the group listing it, or, when that entry
    /// went away, the group holding another connection to the same scanner.
    /// </summary>
    private DeviceGroup? GroupOfSelection(string id) =>
        DeviceGroups.FirstOrDefault(g => g.Members.Any(m => m.Id == id))
        ?? (_selectedEntry is { } entry && entry.Id == id
            ? DeviceGroups.FirstOrDefault(g => g.Members.Any(m => DeviceMerge.SameDevice(m, entry)))
            : null);

    /// <summary>
    /// One row per scanner; the selected scanner's row shows the connection in use (until a
    /// deferred switch moves it), the others the connection they would use.
    /// </summary>
    private void RefreshDeviceRows()
    {
        string? sel = SelectedDeviceId;
        var rows = DeviceGroups.Select(group =>
        {
            var shown = group.Members.FirstOrDefault(m => m.Id == sel) ?? group.Primary;
            string? chosen = _preferredConnection.TryGetValue(group.Key, out var connection)
                             && group.Members.Any(m => string.Equals(DeviceMerge.ConnectionId(m), connection,
                                                                     StringComparison.OrdinalIgnoreCase))
                ? connection : null;
            return new DeviceRow(shown, group, chosen);
        }).ToList();
        if (rows.Select(r => r.Signature).SequenceEqual(Devices.Select(r => r.Signature))) return;
        Devices.Clear();
        foreach (var row in rows) Devices.Add(row);
        SyncRowStates();
    }

    private void SyncRowStates()
    {
        var state = IsConnecting ? DeviceConnectionState.Connecting
            : IsConnected ? DeviceConnectionState.None : DeviceConnectionState.Failed;
        foreach (var row in Devices)
        {
            row.ConnectionState = row.Id == SelectedDeviceId ? state : DeviceConnectionState.None;
        }
    }

    /// <summary>
    /// The user chose how to reach a scanner (<see cref="DeviceMerge.ConnectionId"/>, or null
    /// for Automatic). The choice is saved, and the scanner is selected through it. For the
    /// selected scanner, a running operation or open photo review is not discarded: the switch
    /// waits for it to end, like any other connection change (see <see cref="MergeDevices"/>).
    /// </summary>
    public void ChooseConnection(string groupKey, string? connectionId)
    {
        if (connectionId is null) _preferredConnection.Remove(groupKey);
        else _preferredConnection[groupKey] = connectionId;
        AppPreferencesStore.Update(preferences =>
        {
            if (connectionId is null) preferences.PreferredConnection.Remove(groupKey);
            else preferences.PreferredConnection[groupKey] = connectionId;
        });
        MergeDevices();
        if (DeviceGroups.FirstOrDefault(g => g.Key == groupKey) is not { } group) return;
        bool selectedScanner = SelectedDeviceId is { } sel && GroupOfSelection(sel)?.Key == groupKey;
        if (selectedScanner && AutoSwitchMustWait)
        {
            // EndOfWork makes the switch.
            _userPickedDevice = true;
            _switchConnection = true;
            _autoSwitchDeferred = true;
            return;
        }
        UserSelectDevice(group.Primary.Id);
    }

    /// <summary>
    /// The network (eSCL) connection: adds scanners by address and asks before trusting a
    /// scanner's certificate. null when the app runs without it.
    /// </summary>
    public Scanning.EsclScannerBackend? NetworkScanners => _backends.OfType<Scanning.EsclScannerBackend>().FirstOrDefault();

    /// <summary>
    /// A scanner was just added by address (<paramref name="deviceId"/>): list it, and select
    /// it unless an operation or the photo review is in progress, which a switch would end.
    /// </summary>
    public void SelectAddedDevice(string deviceId)
    {
        MergeDevices();
        if (DeviceGroups.FirstOrDefault(g => g.Members.Any(m => m.Id == deviceId)) is not { } group) return;
        if (AutoSwitchMustWait) return;
        UserSelectDevice(group.Primary.Id);
    }

    /// <summary>The connected scanner can scan through its driver's own settings window (TWAIN).</summary>
    public bool HasDriverWindowOption => _session is Scanning.IDriverWindowOption;

    /// <summary>The connected scanner cannot scan without its driver's window, so it is always used.</summary>
    public bool DriverWindowRequired => _session is Scanning.IDriverWindowOption { DriverWindowOptional: false };

    /// <summary>Scans go through the driver's own settings window.</summary>
    public bool UseDriverWindow =>
        _session is Scanning.IDriverWindowOption option && (option.UseDriverWindow || !option.DriverWindowOptional);

    /// <summary>
    /// The user's choice for the connected scanner: scan through its driver's own window, or
    /// with the app's settings. Remembered per connection (<see cref="AppPreferences.TwainDriverWindow"/>).
    /// </summary>
    public void SetUseDriverWindow(bool use)
    {
        if (_session is not Scanning.IDriverWindowOption option) return;
        option.UseDriverWindow = use;
        string id = _session.Info.Id;
        bool changed = use ? _driverWindowDevices.Add(id) : _driverWindowDevices.Remove(id);
        if (changed)
        {
            AppPreferencesStore.Update(preferences =>
            {
                preferences.TwainDriverWindow.RemoveAll(entry => entry == id);
                if (use) preferences.TwainDriverWindow.Add(id);
            });
        }
        NotifyAll();
    }

    /// <summary>
    /// Writes the raw device names, how they were grouped, what each connection reports and the
    /// troubleshooter's checks to %LOCALAPPDATA%\Lazy Scan\Logs\devices.txt whenever they
    /// change, so the names real drivers report can be collected to tune <see cref="DeviceMerge"/>
    /// and a user's setup can be read from one file. Best effort.
    /// </summary>
    private void WriteDeviceDiagnostics()
    {
        string report = DiagnosticsText(TroubleshootSnapshot());
        if (report == _lastDeviceReport) return;
        _lastDeviceReport = report;
        try
        {
            string folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
                                         "Lazy Scan", "Logs");
            Directory.CreateDirectory(folder);
            File.WriteAllText(Path.Combine(folder, "devices.txt"), report);
        }
        catch (Exception e)
        {
            System.Diagnostics.Trace.TraceWarning($"Could not write the device diagnostics: {e.Message}");
        }
    }

    // MARK: Troubleshooter ("Why isn't my scanner listed?")

    /// <summary>A scanner other than the demo scanner is listed; without one the sidebar offers the troubleshooter.</summary>
    public bool HasRealDevices => DeviceGroups.Any(group => !group.Primary.IsDemo);

    /// <summary>How long after the start and after each Refresh the list is taken as still filling in; the Kit's discoveryTime.</summary>
    private static readonly TimeSpan DiscoveryTime = TimeSpan.FromSeconds(5);

    private int _discoveryGeneration;

    /// <summary>False from the start and from each Refresh until <see cref="DiscoveryTime"/> has passed.</summary>
    public bool DiscoverySettled { get; private set; }

    /// <summary>No scanner but the demo scanner is listed and the search has not had its time: the sidebar says "Looking for scanners…" instead of "No scanner found".</summary>
    public bool ShowsSearching => !HasRealDevices && !DiscoverySettled;

    private async void BeginDiscoveryWindow()
    {
        DiscoverySettled = false;
        int generation = ++_discoveryGeneration;
        NotifyAll();
        await Task.Delay(DiscoveryTime);
        if (generation != _discoveryGeneration) return;
        DiscoverySettled = true;
        NotifyAll();
    }

    /// <summary>The Demo Scanner is the selected device.</summary>
    public bool DemoSelected => SelectedDeviceId is { } id && DeviceGroups.Any(g => g.Primary.IsDemo && g.Members.Any(m => m.Id == id));

    /// <summary>The first scanner listed other than the demo scanner, for the stage's hint to select it.</summary>
    public string? ListedRealScannerName => DeviceGroups.FirstOrDefault(g => !g.Primary.IsDemo)?.Primary.Name;

    /// <summary>The last failed connection or scan (null after one that worked).</summary>
    public ScannerFailure? LastFailure => _lastFailure;

    /// <summary>
    /// <see cref="ErrorMessage"/> is about a scanner that would not connect or scan, so the
    /// error bar offers the troubleshooter. The window clears it when it shows the error.
    /// </summary>
    public bool ErrorSuggestsTroubleshooter { get; set; }

    /// <summary>
    /// <see cref="ErrorMessage"/> says why nothing was done rather than what failed, so the error bar
    /// is titled with this ("Not imported") instead of <see cref="ScannerProblems.Notice"/>'s title.
    /// The window clears it when it shows the error.
    /// </summary>
    public string? ErrorTitle { get; set; }

    /// <summary>
    /// <see cref="ErrorMessage"/> is about a copy that did not print, so the error bar offers Print again
    /// and Choose another printer. The window clears it when it shows the error.
    /// </summary>
    public bool ErrorAboutCopy { get; set; }

    /// <summary>
    /// What the troubleshooter looks at now: the scanners listed, the last failure, the WIA
    /// service and network as last read, and what each connection adds
    /// (<see cref="IScannerBackendDiagnostics"/>). Read <see cref="ReadSystemStateAsync"/> first
    /// for a fresh service and network state.
    /// </summary>
    public DiscoverySnapshot TroubleshootSnapshot()
    {
        var snapshot = new DiscoverySnapshot
        {
            Platform = TroubleshootPlatform.Windows,
            Devices = [.. DeviceGroups.Select(group => group.Primary)],
            Network = _systemState.Network,
            WiaService = _systemState.Wia,
            LastFailure = _lastFailure,
        };
        return _backends.OfType<IScannerBackendDiagnostics>().Aggregate(snapshot, (s, backend) => backend.AddStatus(s));
    }

    /// <summary>
    /// Reads the WIA service and the network off the UI thread (the network list can be slow to
    /// answer), then rewrites devices.txt when that changes it. Only reads; never changes either.
    /// </summary>
    public async Task ReadSystemStateAsync()
    {
        var system = _system;
        try
        {
            _systemState = await Task.Run(() => (system.WiaService(), system.Network()));
        }
        catch (Exception e)
        {
            // A stand-in that throws: keep what was read before.
            System.Diagnostics.Trace.TraceWarning($"Could not read the system's state: {e.Message}");
        }
        WriteDeviceDiagnostics();
    }

    /// <summary>
    /// The troubleshooter's Refresh: every connection that can looks for scanners again
    /// (<see cref="IScannerBackendDiagnostics.Rescan"/>); the list updates as they answer. A selected
    /// scanner that could not be connected to is opened again, unless that would end a scan, a review
    /// or an ID card's sides (<see cref="AutoSwitchMustWait"/>).
    /// </summary>
    public void RefreshScanners()
    {
        foreach (var backend in _backends.OfType<IScannerBackendDiagnostics>()) backend.Rescan();
        BeginDiscoveryWindow();
        _ = ReadSystemStateAsync();
        if (SelectedDeviceId is { } id && _session is null && _switchTask.IsCompleted && !AutoSwitchMustWait)
        {
            SelectDevice(id, interactive: true);
        }
    }

    /// <summary>
    /// The text of devices.txt and of Copy diagnostics: how the device list was grouped, what
    /// each connection reports, then the troubleshooter's checks for <paramref name="snapshot"/>.
    /// </summary>
    public string DiagnosticsText(DiscoverySnapshot snapshot) =>
        AppInfo.DiagnosticsLine + "\n"
        + DeviceMerge.DiagnosticsReport(DeviceGroups)
        + string.Concat(_backends.OfType<Scanning.IBackendDiagnostics>()
                                 .Select(b => b.DiagnosticsReport)
                                 .Where(text => !string.IsNullOrEmpty(text)))
        + "\n" + Troubleshooter.Report(snapshot);

    /// <summary>Copies <see cref="DiagnosticsText"/> to the clipboard; a refusal is reported in <see cref="ErrorMessage"/>.</summary>
    public bool CopyDiagnostics(DiscoverySnapshot snapshot)
    {
        try
        {
            _system.CopyText(DiagnosticsText(snapshot));
            return true;
        }
        catch (Exception e)
        {
            ErrorMessage = Loc.T("Copy diagnostics did not work: {0}", FileActionErrors.Describe(e));
            NotifyAll();
            return false;
        }
    }

    /// <summary>
    /// Opens the Windows Settings page an action names (Printers &amp; scanners, or Network &amp;
    /// internet); a refusal is reported in <see cref="ErrorMessage"/>. Nothing is changed there.
    /// </summary>
    public bool OpenSystemSettings(TroubleshootAction action)
    {
        try
        {
            _system.OpenSettings(action);
            return true;
        }
        catch (Exception e)
        {
            ErrorMessage = Loc.T("{0} did not work: {1}", Troubleshooter.Label(action, TroubleshootPlatform.Windows), FileActionErrors.Describe(e));
            NotifyAll();
            return false;
        }
    }

    /// <summary>Keeps a failed connection or scan for the troubleshooter (errors that say nothing about the scanner are skipped).</summary>
    private void RecordFailure(string deviceName, Exception error)
    {
        if (Troubleshooter.FailureFrom(deviceName, error) is not { } failure) return;
        _lastFailure = failure;
        // Set right after the error it explains, so the error bar offers the troubleshooter.
        ErrorSuggestsTroubleshooter = true;
        WriteDeviceDiagnostics();
    }

    private void ClearFailure()
    {
        if (_lastFailure is null) return;
        _lastFailure = null;
        WriteDeviceDiagnostics();
    }

    /// <summary>Device selection driven by the user (sidebar click).</summary>
    public void UserSelectDevice(string? id)
    {
        _userPickedDevice = true;
        RememberScanner(id);
        SelectDevice(id, interactive: true);
    }

    private void RememberScanner(string? id)
    {
        var group = DeviceGroups.FirstOrDefault(g => g.Members.Any(m => m.Id == id));
        if (group is null || group.Primary.IsDemo || group.Key == _lastScanner) return;
        _lastScanner = group.Key;
        AppPreferencesStore.Update(preferences => preferences.LastScanner = group.Key);
    }

    /// <param name="interactive">
    /// The user chose the device just now, so opening it may ask them something (a network
    /// scanner's changed certificate). Automatic selections never ask.
    /// </param>
    /// <param name="lost">
    /// The device went away: its session is closed and it stays selected, not connected.
    /// </param>
    private void SelectDevice(string? id, bool interactive = false, bool lost = false)
    {
        // Ignore re-clicks on a device that is already connected or connecting.
        if (!lost && id == SelectedDeviceId && (_session != null || !_switchTask.IsCompleted)) return;
        StopScanAgain();
        _connectionLost = lost;
        _switchConnection = false;
        SelectedDeviceId = id;
        _selectedEntry = id is null ? null
            : DeviceGroups.SelectMany(g => g.Members).FirstOrDefault(m => m.Id == id) ?? _selectedEntry;
        RefreshDeviceRows();
        // Named at once: this switch waits for the one before, which may still be connecting.
        if (!lost && id is not null && DeviceGroups.SelectMany(g => g.Members).FirstOrDefault(d => d.Id == id) is { } chosen)
        {
            StatusMessage = Loc.T("Connecting to {0}…", chosen.Name);
        }
        _switchGeneration += 1;
        int generation = _switchGeneration;
        var previous = _switchTask;
        _switchCancel.Cancel();
        _switchCancel = new CancellationTokenSource();
        var token = _switchCancel.Token;
        _switchTask = RunSwitch();
        NotifyAll();
        return;

        async Task RunSwitch()
        {
            await previous;
            if (_switchGeneration != generation) return;
            await SwitchSession(lost ? null : id, interactive, token);
            // SwitchSession's own NotifyAll can be handled before this task completes, while
            // IsConnected and IsConnecting still see the switch running.
            NotifyAll();
        }
    }

    /// <summary>
    /// The settings fitted to the connected scanner. What an earlier scanner lowered and the user has
    /// not touched since goes back to what was wanted first, so a scanner with fewer options does not
    /// keep the user's choice from the next one.
    /// </summary>
    private AdaptedSettings AdaptToScanner(ScannerCapabilities caps)
    {
        var wanted = _lowered is { } earlier ? SettingsAdapter.Restoring(Settings, earlier.Wanted, earlier.Lowered) : Settings;
        var adapted = SettingsAdapter.Adapt(wanted, caps);
        _lowered = adapted.Notes.Count == 0 ? null : (wanted.Clone(), adapted.Settings.Clone());
        return adapted;
    }

    private async Task SwitchSession(string? id, bool interactive, CancellationToken token)
    {
        if (_session is { } old)
        {
            old.ProgressHandler = null;
            // Abort any in-flight scan so its results can't land after the switch.
            old.CancelScan();
            await old.CloseAsync();
        }
        _session = null;
        Capabilities = null;
        // The preview, marquee and detections belong to the previous device's bed.
        OverviewImage = null;
        LastScanImage = null;
        SelectionRect = null;
        DetectedPhotos = [];
        ShowPhotoReview = false;
        IsReceiptReview = false;
        _photoSourceImages = [];
        CanvasImageChanged();

        if (id is null)
        {
            // A selected device with no id to open: it went away.
            StatusMessage = SelectedDeviceId is null
                ? Loc.T("No scanner selected.")
                : Loc.T("Not connected to {0}. It connects again when it is found.", _selectedEntry?.Name ?? Loc.T("the scanner"));
            NotifyAll();
            return;
        }
        var backend = _backends.FirstOrDefault(b => b.Devices.Any(d => d.Id == id));
        if (backend is null)
        {
            _connectionLost = true;
            StatusMessage = Loc.T("Scanner is no longer available.");
            NotifyAll();
            return;
        }
        string? deviceName = DeviceGroups.SelectMany(g => g.Members).FirstOrDefault(d => d.Id == id)?.Name;
        string name = deviceName ?? Loc.T("scanner|lowercase label");
        StatusMessage = Loc.T("Connecting to {0}…", name);
        NotifyAll();
        try
        {
            var session = backend is Scanning.EsclScannerBackend network
                ? await network.OpenSessionAsync(id, interactive, token)
                : await backend.OpenSessionAsync(id);
            _certificateRefused.Remove(id);
            if (SelectedDeviceId != id) { await session.CloseAsync(); return; }
            session.ProgressHandler = p => _dispatcher.BeginInvoke(() =>
            {
                // Progress is posted, so a report can arrive after its operation finished (a
                // backend that reports and completes synchronously always does). It would put
                // a stale "Scanning…" over the outcome in the status bar: drop it.
                if (!IsBusy) return;
                Progress = p;
                if (!string.IsNullOrEmpty(p.Message)) StatusMessage = p.Message;
                NotifyAll();
            });
            _session = session;
            // Before reading the capabilities: when that fails (the scanner is off), the session
            // stays and a later scan reads them itself, still with the user's choice.
            if (session is Scanning.IDriverWindowOption option)
            {
                option.UseDriverWindow = _driverWindowDevices.Contains(session.Info.Id);
            }
            var caps = await session.GetCapabilitiesAsync().WaitAsync(token);
            Capabilities = caps;
            ClearFailure();
            var adapted = AdaptToScanner(caps);
            Settings = adapted.Settings;
            // A task the scanner cannot do (the feeder task on a flatbed) ends here.
            SyncTaskFlow();
            SetStatus(Loc.T("Ready — {0}", session.Info.Name), adapted.Notes);
        }
        catch (EsclCertificateException e) when (e.CanTrust)
        {
            // The certificate changed and was not trusted. Not chosen on its own again this
            // session; when the app had chosen it, it moves on to another scanner, and choosing
            // this one in the list shows the certificate.
            _certificateRefused.Add(id);
            StatusMessage = Loc.T("Could not connect to {0}.", name);
            RecordFailure(deviceName ?? "scanner", e);
            if (interactive)
            {
                if (!e.Declined)
                {
                    ErrorMessage = e.Message;
                }
            }
            else
            {
                ErrorMessage = Loc.T("{0} To review the new certificate, choose the scanner in the list.", e.Message);
                if (!_userPickedDevice)
                {
                    _ = _dispatcher.BeginInvoke(() =>
                    {
                        if (!_userPickedDevice && SelectedDeviceId == id && !AutoSwitchMustWait)
                        {
                            SelectDevice(PreferredDefaultDevice());
                        }
                    });
                }
            }
        }
        catch (OperationCanceledException) when (token.IsCancellationRequested)
        {
            // Another scanner was picked meanwhile: its switch reports.
        }
        catch (Exception e)
        {
            // Another scanner was picked meanwhile: no error or troubleshooter entry for one the user left.
            if (SelectedDeviceId == id)
            {
                ErrorMessage = e.Message;
                StatusMessage = Loc.T("Could not connect to {0}.", name);
                RecordFailure(deviceName ?? "scanner", e);
            }
        }
        NotifyAll();
    }

    // MARK: Scanning

    /// <summary>
    /// Why Preview cannot be used with the settings and the scanner at hand; null when it can. A greyed-out
    /// Preview shows it as its tooltip. Twin of the Mac's <c>AppState.previewUnavailableReason</c>.
    /// </summary>
    public string? PreviewUnavailableReason
    {
        get
        {
            if (!IsConnected)
            {
                if (SelectedDeviceId is not { } id) return Loc.T("No scanner selected.");
                string name = Devices.FirstOrDefault(d => d.Id == id)?.Name ?? Loc.T("the scanner");
                if (IsConnecting) return Loc.T("Connecting to {0}…", name);
                return _connectionLost ? Loc.T("Not connected to {0}. It connects again when it is found.", name)
                    : Loc.T("Not connected to {0}. Choose it in the list again to retry.", name);
            }
            if (Capabilities?.SupportsOverview == false) return Loc.T("This scanner has no preview.");
            // The preview shows the flatbed; a feeder scan would ignore a selection drawn on it.
            return Settings.Source == ScanSource.DocumentFeeder
                ? Loc.T("Preview needs the flatbed. Choose Flatbed as the source to preview.")
                : null;
        }
    }

    public Task PerformOverview()
    {
        if (_session is not { } session) { NoDevice(); return Task.CompletedTask; }
        if (PreviewUnavailableReason is { } reason)
        {
            StatusMessage = reason;
            NotifyAll();
            return Task.CompletedTask;
        }
        int generation = _switchGeneration;
        // The backend reads the settings on its own thread: hand it a snapshot, never the
        // live object the inspector edits.
        var s = Settings.Clone();
        return RunExclusive(async token =>
        {
            StatusMessage = Loc.T("Scanning overview…");
            NotifyAll();
            var image = await session.PerformOverviewScanAsync(s);
            // Discard results that arrive after the user switched devices.
            if (_switchGeneration != generation) return;
            ClearFailure();
            token.ThrowIfCancellationRequested();
            OverviewImage = image;
            StatusMessage = Loc.T("Overview ready — drag on the preview to select an area, then Scan.");
            CanvasImageChanged();
        });
    }

    /// <summary>
    /// A press on a scanner's own button starts the scan the Scan button would, when that scanner is
    /// the one open and nothing is running; a press is ignored while a review or a dialog is open,
    /// since those keep the Scan button out of reach.
    /// </summary>
    private void ScanFromDeviceButton(string scannerId)
    {
        if (SelectedDeviceId is not { } sel || GroupOfSelection(sel)?.Members.Any(m => string.Equals(m.Id, scannerId, StringComparison.OrdinalIgnoreCase)) != true) return;
        if (!IsConnected || IsBusy || ScanAgainRemaining is not null) return;
        if (ShowPhotoReview || ShowIdCardReview || System.Windows.Interop.ComponentDispatcher.IsThreadModal) return;
        _ = PerformScan();
    }

    public Task PerformScan()
    {
        if (_session is not { } session) { NoDevice(); return Task.CompletedTask; }
        int generation = _switchGeneration;
        // One snapshot for the whole operation: the backend reads it on its own thread (and
        // again to tag each page), and processing, history and saving must all agree with
        // what was actually scanned.
        var s = Settings.Clone();
        // The ID card task scans the side its steps are at; once the sides are in, Scan opens
        // the review again.
        bool idCard = TaskCatalog.FlowOf(s) == TaskFlowKind.IdCard;
        PageSide? cardSide = idCard ? IdCardSteps.SideOf(Flow?.Current?.Id) : null;
        if (idCard && cardSide is null)
        {
            OpenIdCardReview();
            return Task.CompletedTask;
        }
        // The backend is asked for a two-sided scan only when its feeder can do one; turning
        // the stack over by hand scans one side at a time, and the steps say which.
        var sides = DocumentSides.Effective(s, Capabilities);
        s.Duplex = sides;
        PageSide? manualSide = sides == DuplexMode.Manual && IsTurningOverByHand && Flow?.Current is { } step
            ? step.Id == DocumentSides.BacksStepId ? PageSide.Back : PageSide.Front
            : null;
        // The flatbed scans the selection, else the paper size's part of the glass; ID cards,
        // photos, receipts and books may lie anywhere on it, so their scans take the whole glass.
        // A copy with Automatic paper scans the part the printer's paper covers (PrepareCopyAsync).
        var selection = s.Source == ScanSource.Flatbed
            ? SelectionRect ?? (!TaskCatalog.ScansWholeGlass(s) && Capabilities is { } caps ? PaperSizes.FlatbedSelection(s.PaperSize, s.CustomPaper, caps.FlatbedSizeInches) : null)
            : null;
        bool copy = TaskCatalog.FlowOf(s) == TaskFlowKind.Copy;
        // A copy of an area selected on the preview is centred on the paper; of a page, it lies in the corner.
        bool areaSelected = s.Source == ScanSource.Flatbed && SelectionRect is not null;
        return RunExclusive(async token =>
        {
            _heldCopy = null;
            PrinterSetup? copySetup = null;
            if (copy)
            {
                // The printer goes first: the copy needs one, and its paper says what part of the glass to scan.
                (copySetup, selection) = await PrepareCopyAsync(s, selection);
                if (_switchGeneration != generation) return;
                token.ThrowIfCancellationRequested();
            }
            StatusMessage = Loc.T("Scanning…");
            // The bar of the previous save makes way for the new scan.
            SavedBarPaths = null;
            NotifyAll();
            // Pages that go to the queue are processed and stored one by one as the scanner delivers
            // them, so a long stack is never held whole in memory.
            if (TaskCatalog.FlowOf(s) == TaskFlowKind.DocumentQueue && s.DocumentMultiPage)
            {
                bool finished = await ScanIntoQueue(session, s, selection, sides, manualSide, generation, token);
                if (_switchGeneration == generation && Capabilities is null) await ReadCapabilitiesAfterScan(session, generation);
                NotifyAll();
                if (finished && _switchGeneration == generation) StartScanAgain(s, generation);
                return;
            }
            var scanned = await session.PerformScanAsync(copySetup is null ? s : CopyScanSettings(s, copySetup), selection);
            // Discard results that arrive after the user switched devices.
            if (_switchGeneration != generation) return;
            if (scanned.Count == 0) throw ScanException.ScanFailed(() => Loc.T("The scanner returned no pages."));
            ClearFailure();
            // A feeder batch cut short (a jam, a dropped connection) still returns its pages;
            // once they are handled the user is told the stack was not finished.
            var stop = session.LastScanStop;
            // A scanner that fell back to one side (its feeder or driver could not scan both, or
            // its capabilities were never read) delivered one side of each sheet.
            bool twoSided = sides == DuplexMode.Both && session.LastScanDuplex != false;
            token.ThrowIfCancellationRequested();
            Progress = null;
            StatusMessage = Loc.T("Processing…");
            NotifyAll();
            // The clean-up stage: two-sided pages in reading order with their sides marked and the
            // backs turned upright, then the blank-page check and the adjustments. Pixel-heavy
            // work runs off the UI thread so the window stays live; the token is checked between
            // pages and steps.
            var processor = PageProcessor.ForScan(s, ArrangementOf(twoSided, manualSide), _orientation, _barcodes);
            var queued = ScannedPages.Select(item => item.Page).ToList();
            var cleaned = await Task.Run(() => processor.Process(scanned, token, queue: queued, onPage: number =>
                _dispatcher.BeginInvoke(() =>
                {
                    if (!IsBusy) return;
                    ShowPageProgress(ProcessingStatus(number, scanned.Count), number - 1, scanned.Count);
                })), token);
            if (_switchGeneration != generation) return;
            token.ThrowIfCancellationRequested();
            var raw = cleaned.Arranged;
            var processed = cleaned.Pages.ToList();
            // " 2 look blank and will be skipped. 3 straightened." after the pages added to the queue.

            // The canvas shows the last page as it will be saved (only a downsampled
            // copy is retained), and every scanned page is recorded in the session history.
            string historyFolder = HistoryFolder;
            var (pagePreview, historyItems) = await Task.Run(() =>
            {
                var preview = ScanHistory.MakePreview((processed.Count > 0 ? processed[^1] : raw[^1]).Image, CanvasPreviewMaxSide);
                // ID cards are kept out of the history: nothing of them is left once saved or discarded.
                if (idCard) return (preview, new List<HistoryItem>());
                return (preview, MakeHistoryItems(raw, s.Intent, historyFolder));
            }, token);
            if (_switchGeneration != generation || token.IsCancellationRequested)
            {
                foreach (var item in historyItems) DeleteHistoryFile(item);
                if (_switchGeneration != generation) return;
                token.ThrowIfCancellationRequested();
            }
            if (!idCard) RecordHistory(historyItems);

            switch (TaskCatalog.FlowOf(s))
            {
                case TaskFlowKind.DocumentQueue:
                    SetLastScan(pagePreview);
                    await SaveImmediately(processed, s, token);
                    RecordCaptures(processed.Select(page => page.Id));
                    break;
                case TaskFlowKind.PhotoSplit:
                    SetLastScan(pagePreview);
                    StatusMessage = Loc.T("Detecting photos…");
                    NotifyAll();
                    var found = await Task.Run(() =>
                    {
                        var all = new List<PhotoItem>();
                        foreach (var page in processed)
                        {
                            token.ThrowIfCancellationRequested();
                            all.AddRange(SplitPhotos(page, s, token).Select(p => new PhotoItem(p)));
                        }
                        return all;
                    }, token);
                    if (_switchGeneration != generation) return;
                    token.ThrowIfCancellationRequested();
                    // Keep every sheet's full-resolution source while the review is open so
                    // manual crop corrections can re-extract from the correct page.
                    _photoSourceImages = processed.ToDictionary(p => p.Id, p => p.Image);
                    PhotoItem.Renumber(found);
                    DetectedPhotos = new ObservableCollection<PhotoItem>(found);
                    IsReceiptReview = false;
                    RecordCaptures(found.Select(item => item.Photo.Id));
                    ShowPhotoReview = found.Count > 0;
                    if (!ShowPhotoReview) _photoSourceImages = [];
                    string foundMessage = Loc.Plural(found.Count, "Found {0} photo.", "Found {0} photos.");
                    bool askedDeep = s.WantsHighBitDepth && Capabilities?.SupportsHighBitDepth == true;
                    if (askedDeep && processed.All(page => page.DeepPixels is null))
                    {
                        foundMessage += " " + Loc.T("This scanner gave 8-bit pages instead.");
                    }
                    else if (askedDeep && found.Any(item => item.Photo.DeepPixels is null))
                    {
                        foundMessage += " " + Loc.T("Photos that were straightened save as 8-bit files.");
                    }
                    SetStatus(foundMessage, new(new StatusHead.Found(found.Count, FileKind.Photo)));
                    break;
                case TaskFlowKind.IdCard:
                    if (!IsIdCardFlow)
                    {
                        DropIdCardScanOutsideTask();
                        break;
                    }
                    SetLastScan(pagePreview);
                    await CaptureIdCardSide(cardSide!.Value, processed[^1], selection, generation, token);
                    break;
                case TaskFlowKind.Copy:
                    SetLastScan(pagePreview);
                    await PrintCopy(processed, s, copySetup!, areaSelected, token);
                    RecordCaptures(processed.Select(page => page.Id));
                    break;
                case TaskFlowKind.ReceiptSplit:
                    SetLastScan(pagePreview);
                    await ShowReceipts(processed, s, generation, token);
                    break;
            }
            if (stop is not null) ErrorMessage = stop.Message(raw.Count);
            if (Capabilities is null) await ReadCapabilitiesAfterScan(session, generation);
            NotifyAll();
        });
    }

    /// <summary>Seconds left before the next flatbed scan starts by itself; null when no countdown runs. Stop is <see cref="StopScanAgain"/>.</summary>
    public int? ScanAgainRemaining { get; private set; }

    /// <summary>How long one second of the countdown lasts; shortened by tests.</summary>
    internal TimeSpan ScanAgainTick { get; set; } = TimeSpan.FromSeconds(1);

    private CancellationTokenSource? _scanAgainCts;

    /// <summary>Scan again after goes with the flatbed and the tasks that collect pages in the queue, scanned without the driver's window.</summary>
    public bool OffersScanAgain =>
        Settings.Source == ScanSource.Flatbed && TaskCatalog.FlowOf(Settings) == TaskFlowKind.DocumentQueue
        && Settings.DocumentMultiPage && !UseDriverWindow;

    /// <summary>
    /// After a flatbed scan into the queue, counts <see cref="ScanSettings.ScanAgainSeconds"/> down and scans again,
    /// until Stop, an error or a scan that stopped early, or the scanner is closed or another chosen.
    /// </summary>
    private void StartScanAgain(ScanSettings scanned, int generation)
    {
        if (scanned.ScanAgainSeconds <= 0 || scanned.Source != ScanSource.Flatbed || UseDriverWindow) return;
        var cts = new CancellationTokenSource();
        _scanAgainCts = cts;
        _ = ScanAfterCountdown(scanned.ScanAgainSeconds, generation, cts);
    }

    private async Task ScanAfterCountdown(int seconds, int generation, CancellationTokenSource cts)
    {
        for (int left = seconds; left > 0; left--)
        {
            if (_switchGeneration != generation || !IsConnected)
            {
                StopScanAgain();
                return;
            }
            ScanAgainRemaining = left;
            NotifyAll();
            try
            {
                await Task.Delay(ScanAgainTick, cts.Token);
            }
            catch (OperationCanceledException)
            {
                return;
            }
            if (cts.IsCancellationRequested) return;
        }
        ScanAgainRemaining = null;
        _scanAgainCts = null;
        if (_switchGeneration == generation && IsConnected && !IsBusy && OffersScanAgain && Settings.ScanAgainSeconds > 0)
        {
            _ = PerformScan();
        }
        else
        {
            NotifyAll();
        }
    }

    public void StopScanAgain()
    {
        _scanAgainCts?.Cancel();
        _scanAgainCts = null;
        if (ScanAgainRemaining is null) return;
        ScanAgainRemaining = null;
        NotifyAll();
    }

    /// <summary>A software phase at page <paramref name="index"/> (from 0) of <paramref name="total"/>: the bar fills and the status names the page.</summary>
    private void ShowPageProgress(string message, int index, int total)
    {
        Progress = new ScanProgress((double)index / total, message);
        StatusMessage = message;
        NotifyAll();
    }

    private static string ProcessingStatus(int number, int total) =>
        total > 1 ? Loc.T("Processing page {0} of {1}…", number, total) : Loc.T("Processing…");

    private static ScanArrangement ArrangementOf(bool twoSided, PageSide? manualSide) =>
        twoSided ? ScanArrangement.TwoSided
        : manualSide == PageSide.Back ? ScanArrangement.TurnedOverBacks
        : manualSide == PageSide.Front ? ScanArrangement.TurnedOverFronts
        : ScanArrangement.AsScanned;

    /// <summary>
    /// A scan whose pages go to the queue: each page is processed, stored and queued as the scanner
    /// delivers it, so the page strip fills while the feeder goes on and only the page in hand is held in
    /// full. The pages queued before a Cancel or an error stay in the queue. Returns whether the scan ended
    /// on its own and added pages, which is when a scan again may follow.
    /// </summary>
    private async Task<bool> ScanIntoQueue(IScannerSession session, ScanSettings s, RectD? selection, DuplexMode sides,
                                     PageSide? manualSide, int generation, CancellationToken token)
    {
        var before = ScannedPages.Select(item => item.Page.Id).ToHashSet();
        int received = 0;
        bool twoSided = false;
        if (manualSide is not null) _rescanTarget = null;
        _rescanAt = null;
        _rescanned = null;
        PageProcessor? processor = null;
        Exception? failure = null;
        try
        {
            await session.PerformScanAsync(s, selection, async page =>
            {
                if (failure is not null) return;
                try
                {
                    if (processor is null)
                    {
                        // A scanner that fell back to one side (its feeder or driver could not scan both, or
                        // its capabilities were never read) delivered one side of each sheet.
                        twoSided = sides == DuplexMode.Both && session.LastScanDuplex != false;
                        processor = PageProcessor.ForScan(s, ArrangementOf(twoSided, manualSide), _orientation, _barcodes);
                    }
                    received += await QueueScannedPage(page, processor, received, s, generation, token);
                    if (token.IsCancellationRequested)
                    {
                        failure = new OperationCanceledException(token);
                        session.CancelScan();
                    }
                }
                catch (Exception e)
                {
                    failure = e;
                    session.CancelScan();
                }
            });
        }
        catch (Exception e)
        {
            failure ??= e;
        }
        // Discard results that arrive after the user switched devices.
        if (_switchGeneration != generation) return false;
        if (failure is null && token.IsCancellationRequested) failure = new OperationCanceledException(token);
        if (failure is not null && received == 0) throw failure;
        if (received == 0) throw ScanException.ScanFailed(() => Loc.T("The scanner returned no pages."));
        ClearFailure();
        // Pages queued before a Cancel or an error are kept, so the stack is finished like a stopped batch.
        bool cancelled = failure is not null && IsCancellation(failure);
        var stop = failure switch
        {
            null => session.LastScanStop,
            _ when cancelled => new ScanStop(""),
            ScanException e => ScanStop.From(e),
            _ => new ScanStop(failure.Message),
        };
        var added = ScannedPages.Where(item => !before.Contains(item.Page.Id)).Select(item => item.Page).ToList();
        AnnounceQueued(added, s, sides, twoSided, manualSide, stopped: stop is not null);
        if (_rescanned is { } replaced)
        {
            var detail = StatusDetail;
            StatusMessage = Loc.T("Page {0} replaced.", replaced) + " " + StatusMessage;
            StatusDetail = detail;
        }
        _rescanAt = null;
        if (stop is null) return _rescanned is null;
        if (cancelled) StatusMessage = stop.Message(received);
        else ErrorMessage = stop.Message(received);
        return false;
    }

    /// <summary>
    /// One page of a scan, delivered while the scan goes on: cleaned up, recorded in the history, spooled
    /// and added to the queue. <paramref name="firstTransfer"/> pages came before it. Returns how many pages
    /// of the scan it was.
    /// </summary>
    private async Task<int> QueueScannedPage(ScannedPage page, PageProcessor processor, int firstTransfer, ScanSettings s,
                                             int generation, CancellationToken token)
    {
        StatusMessage = Loc.T("Processing page {0}…", firstTransfer + 1);
        NotifyAll();
        string spoolDirectory = _spool.Directory;
        string historyFolder = HistoryFolder;
        var queued = ScannedPages.Select(item => item.Page).ToList();
        var (raw, preview, historyItems, spooled, spreadSources) = await Task.Run(() =>
        {
            // Cancel stops the clean-up of this page, not the page: it is queued as scanned.
            ProcessedScan cleaned;
            try
            {
                cleaned = processor.Process([page], token, firstTransfer, queue: queued);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested && _switchGeneration == generation)
            {
                cleaned = new PageProcessor([], processor.Arrangement, processor.Binding).Process([page], firstTransfer: firstTransfer);
            }
            var preview = ScanHistory.MakePreview((cleaned.Pages.Count > 0 ? cleaned.Pages[^1] : cleaned.Arranged[^1]).Image, CanvasPreviewMaxSide);
            var items = MakeHistoryItems(cleaned.Arranged, s.Intent, historyFolder);
            // Spill full-resolution pages to disk; keep only previews in the queue. The spreads book
            // pages were cut from are kept too, to join or split them again.
            var pages = SpoolPages(cleaned.Pages.ToList(), spoolDirectory).Select(p => new PageItem(p)).ToList();
            return (cleaned.Arranged, preview, items, pages, SpoolSpreads(cleaned.Spreads, spoolDirectory));
        });
        if (_switchGeneration != generation)
        {
            DeleteSpoolFiles(spooled.Select(p => p.Page));
            foreach (var item in historyItems) DeleteHistoryFile(item);
            DeleteSpreadFiles(spreadSources.Values);
            throw new OperationCanceledException();
        }
        RecordHistory(historyItems);
        foreach (var (spreadId, source) in spreadSources) _spreads[spreadId] = source;
        PlaceScanned(spooled);
        // Pages queued earlier and never read (a reading stopped) are read once the scan is done.
        if (PageProcessor.ReadsBarcodes(Settings)) _readBarcodesAfterWork = true;
        RecordCaptures(spooled.Select(item => item.Page.Id));
        SetLastScan(preview);
        NotifyAll();
        return raw.Count;
    }

    /// <summary>The status once a scan's pages are queued: what was added, the notes about the pages, and what to do next.</summary>
    private void AnnounceQueued(List<ScannedPage> added, ScanSettings s, DuplexMode sides, bool twoSided,
                                PageSide? manualSide, bool stopped)
    {
        int n = added.Count;
        if (manualSide is { } scannedSide)
        {
            AfterTurnedOverScan(scannedSide, n, stopped);
        }
        else if (twoSided)
        {
            StatusMessage = Loc.Plural(n, "Added {0} page, both sides of each sheet — {1} in queue. Scan more or {2}.",
                "Added {0} pages, both sides of each sheet — {1} in queue. Scan more or {2}.",
                ScannedPages.Count, OutputFormats.SaveTitle(Settings.Format));
        }
        else if (sides == DuplexMode.Both)
        {
            StatusMessage = Loc.Plural(n, "Added {0} page, one side of each sheet: the scanner did not scan both sides — {1} in queue. Scan more or {2}.",
                "Added {0} pages, one side of each sheet: the scanner did not scan both sides — {1} in queue. Scan more or {2}.",
                ScannedPages.Count, OutputFormats.SaveTitle(Settings.Format));
        }
        else
        {
            StatusMessage = Loc.Plural(n, "Added {0} page — {1} in queue. Scan more or {2}.", "Added {0} pages — {1} in queue. Scan more or {2}.",
                ScannedPages.Count, OutputFormats.SaveTitle(Settings.Format));
        }
        StatusMessage += QueueScanNote(added, s.Document);
        if (PageProcessor.TurnsPagesUpright(s) && !_orientation.IsAvailable) StatusMessage += PageTurns.UnavailableNote;
        if (manualSide is null)
        {
            StatusDetail = new StatusDetail(PagesAdded(added, s.Document),
                                            !twoSided && sides == DuplexMode.Both ? new StatusWarning[] { new StatusWarning.OneSideOnly() } : null);
        }
    }

    /// <summary>
    /// The capabilities could not be read on connect (the scanner was off, say) yet a scan just
    /// worked: read them now, so the inspector shows what the scanner can do and the next scan
    /// knows whether its feeder scans both sides. Still unknown when that fails too.
    /// </summary>
    private async Task ReadCapabilitiesAfterScan(IScannerSession session, int generation)
    {
        ScannerCapabilities caps;
        try
        {
            caps = await session.GetCapabilitiesAsync();
        }
        catch (Exception e) when (e is not OperationCanceledException)
        {
            return;
        }
        if (_switchGeneration != generation || !ReferenceEquals(_session, session) || Capabilities is not null) return;
        Capabilities = caps;
        var adapted = AdaptToScanner(caps);
        Settings = adapted.Settings;
        SyncTaskFlow();
        if (adapted.Notes.Count > 0)
        {
            string before = StatusMessage;
            var detail = StatusDetail;
            SetStatus(WithNotes(before, adapted.Notes),
                      new(detail.Head, (detail.Warnings ?? []).Concat(adapted.Notes.Select(n => n.Warning)).ToList(), detail.Body ?? before));
        }
    }

    private static List<DetectedPhoto> SplitPhotos(ScannedPage page, ScanSettings s, CancellationToken token)
    {
        if (!s.PhotoAutoSplit) return [WholePagePhoto(page)];
        var options = new PhotoDetectorOptions
        {
            MinPhotoSideInches = s.PhotoMinSideInches,
            EdgeInsetPixels = s.PhotoCropInsetPixels,
        };
        using var scan = FlatbedScanner.Open(page.Image, page.Dpi);
        var regions = scan.DetectPhotoRegions(options);
        if (regions.Count == 0) return [WholePagePhoto(page)];
        var photos = new List<DetectedPhoto>();
        foreach (var region in regions)
        {
            token.ThrowIfCancellationRequested();
            if (scan.ExtractPhoto(region, s.PhotoAutoDeskew) is { } image)
            {
                var photo = new DetectedPhoto(region, image, page.Dpi, sourcePageId: page.Id, colorMode: page.ColorMode);
                // Only a region that needs no turning is cut from the 16-bit data as well.
                if (page.DeepPixels is { } deep && (!s.PhotoAutoDeskew || Math.Abs(region.AngleDegrees) < 0.05))
                {
                    photo.DeepPixels = deep.Cropped(region.BoundingBox());
                }
                photos.Add(photo);
            }
        }
        return photos;
    }

    private static DetectedPhoto WholePagePhoto(ScannedPage page)
    {
        double w = page.Image.Width, h = page.Image.Height;
        var region = new DetectedPhotoRegion(new PointD(w / 2, h / 2), new SizeD(w, h), 0);
        return new DetectedPhoto(region, page.Image, page.Dpi, sourcePageId: page.Id, colorMode: page.ColorMode)
        {
            DeepPixels = page.DeepPixels,
        };
    }

    public bool CanShowScannerWindow => IsBusy && _session is Scanning.IDriverWindowControl { WaitingForDriverWindow: true };

    public void ShowScannerWindow() => (_session as Scanning.IDriverWindowControl)?.ShowDriverWindow();

    /// <summary>
    /// Cancel whatever is running: the hardware if it is mid-scan, AND the software phases
    /// (processing, photo detection, OCR, PDF build, exports) — either may be the one running.
    /// </summary>
    public void CancelScan()
    {
        StopScanAgain();
        _session?.CancelScan();
        _operationCts?.Cancel();
    }

    // MARK: Saving

    /// <summary>
    /// Saves the collected pages as one file: a PDF (with its text beside it when
    /// <see cref="OutputOptions.AlsoSaveText"/> is on), or a Word document or text file when that
    /// is the format chosen (<see cref="OutputFormats.QueueFormat"/>). OCR reads each page once.
    /// With an <see cref="AppendTarget"/> the pages are added to that PDF instead (<see cref="AppendToPdf"/>).
    /// </summary>
    public Task SavePdf()
    {
        if (ScannedPages.Count == 0 || !SettleSides()) return Task.CompletedTask;
        if (AppendTarget is { } target) return AppendToPdf(target);
        var s = Settings.Clone();
        if (_savingSmaller)
        {
            s.Output.PdfSize = PdfSizePreset.Smallest;
            s.Output.AfterSave = AfterSaveAction.None;
        }
        return RunExclusive(async token =>
        {
            // Let page rotations that were clicked before the save land first.
            await Settled(_pageRotateChain);
            var queued = ScannedPages.Select(p => p.Page).ToList();
            if (queued.Count == 0) return;
            // Pages flagged in the strip (blank, separator sheets, or skipped by hand) are left out
            // now, and only now; the documents are the ones the strip shows.
            var plan = SavePlan.Make(queued, s.Document);
            if (plan.IsEmpty)
            {
                ErrorTitle = PageFilter.NothingSavedTitle;
                ErrorMessage = PageFilter.NothingToSaveMessage;
                StatusMessage = Loc.T("{0}.", DocumentSplitter.QueueSummary(queued, s.Document));
                return;
            }
            if (plan.IsSplit)
            {
                await SaveDocuments(plan, s, queued, token);
                return;
            }
            var document = plan.Documents[0];
            var pages = document.Pages.ToList();
            string left = plan.LeftOutNote();
            var format = OutputFormats.QueueFormat(s.Format);
            if (format.IsTextFormat())
            {
                StatusMessage = Loc.T("Reading the text of the pages…");
                NotifyAll();
                var (written, hasText) = await WriteTextDocument(pages, format, await OutputPath(s, format.FileExtension(), label: document.Label, name: TypedName(format.FileExtension())), s, token);
                MarkSaved([written]);
                DropSaved(queued, [written]);
                ResetFlow();
                SaveName = "";
                SetStatus(TextExport.SavedMessage(format, pages.Count, Path.GetFileName(written), hasText) + left, new(new StatusHead.Saved()));
                RunAfterSave(s.Output.AfterSave, [written]);
                return;
            }
            if (format == OutputFormat.TiffPages)
            {
                StatusMessage = Loc.T("Building TIFF…");
                NotifyAll();
                string tiff = await WriteTiffPages(pages, await OutputPath(s, format.FileExtension(), label: document.Label, name: TypedName(format.FileExtension())), token);
                MarkSaved([tiff]);
                DropSaved(queued, [tiff]);
                ResetFlow();
                SaveName = "";
                SetStatus(TextExport.SavedTiffMessage(pages.Count, Path.GetFileName(tiff)) + left, new(new StatusHead.Saved()));
                RunAfterSave(s.Output.AfterSave, [tiff]);
                return;
            }
            var text = s.Output.SavesTextBeside ? new PdfText() : null;
            // A protected PDF's password is asked for before the file is named (which takes the running
            // number) and any page is read or written; without it the pages stay collected.
            ProtectionFor(s);
            StatusMessage = s.PdfSearchable || text is not null ? Loc.T("Running OCR and building PDF…") : Loc.T("Building PDF…");
            NotifyAll();
            var failures = new PdfTextFailures();
            string path = await WritePdfAtomically(pages, s, await OutputPath(s, "pdf", label: document.Label, name: TypedName("pdf")), token, text, failures: failures);
            string? textPath = text is null ? null : await WriteTextBeside(path, text);
            if (failures.Note is { } layerNote) ErrorMessage = layerNote;
            MarkSaved([path]);
            DropSaved(queued, textPath is null ? [path] : [path, textPath], undoable: !s.Output.Protect);
            ResetFlow();
            SaveName = "";
            string savedText = TextExport.SavedPdfMessage(pages.Count, Path.GetFileName(path), PdfDetail(),
                                                          textPath is null ? null : Path.GetFileName(textPath));
            SetStatus(savedText + left, new(new StatusHead.Saved()));
            RunAfterSave(s.Output.AfterSave, [path]);
        });
    }

    /// <summary>
    /// Used when DocumentMultiPage is off: write each scan to disk as soon as it lands. The
    /// pages are held nowhere else, so when a file cannot be written (or the text of a Word
    /// document or text file cannot be read), or the save is cancelled, the pages not written are
    /// put in the queue instead; pictures already written are kept and offered.
    /// </summary>
    private async Task SaveImmediately(List<ScannedPage> pages, ScanSettings s, CancellationToken token)
    {
        var saved = new List<string>();
        string? detail = null, textFileName = null;
        if (s.Format.IsTextFormat())
        {
            string written;
            bool hasText;
            try
            {
                (written, hasText) = await WriteTextDocument(pages, s.Format, await OutputPath(s, s.Format.FileExtension()), s, token);
            }
            catch (Exception e)
            {
                // Nothing was written: the pages go to the queue rather than being lost, to be
                // saved once the text can be read or the file written, or in another format.
                await KeepInQueue(pages);
                bool cancelled = IsCancellation(e);
                if (!cancelled) ErrorMessage = e.Message;
                StatusMessage = TextExport.KeptInQueue(s.Format, pages.Count, cancelled,
                                                       textUnreadable: e is TextUnreadableException);
                return;
            }
            MarkSaved([written]);
            DeleteSpoolFiles(pages);
            SetStatus(TextExport.SavedMessage(s.Format, pages.Count, Path.GetFileName(written), hasText), new(new StatusHead.Saved()));
            RunAfterSave(s.Output.AfterSave, [written]);
            return;
        }
        if (s.Format == OutputFormat.Pdf)
        {
            // These pages are held nowhere else: without the password they wait in the queue.
            try { ProtectionFor(s); }
            catch (PasswordNotGivenException)
            {
                await KeepInQueue(pages);
                StatusMessage = PdfProtection.KeptInQueueMessage(pages.Count);
                return;
            }
            var text = s.Output.SavesTextBeside ? new PdfText() : null;
            var failures = new PdfTextFailures();
            try
            {
                saved = [await WritePdfAtomically(pages, s, await OutputPath(s, "pdf"), token, text, failures: failures)];
            }
            catch (Exception e)
            {
                await KeepInQueue(pages);
                bool cancelled = IsCancellation(e);
                if (!cancelled) ErrorMessage = e.Message;
                StatusMessage = TextExport.PagesKeptInQueue(pages.Count, 0, cancelled, OutputFormats.SaveTitle(OutputFormat.Pdf));
                return;
            }
            string? textPath = text is null ? null : await WriteTextBeside(saved[0], text);
            if (failures.Note is { } layerNote) ErrorMessage = layerNote;
            DeleteSpoolFiles(pages);
            detail = PdfDetail();
            textFileName = textPath is null ? null : Path.GetFileName(textPath);
        }
        else if (s.Format == OutputFormat.TiffPages)
        {
            try
            {
                saved = [await WriteTiffPages(pages, await OutputPath(s, s.Format.FileExtension()), token)];
            }
            catch (Exception e)
            {
                await KeepInQueue(pages);
                bool cancelled = IsCancellation(e);
                if (!cancelled) ErrorMessage = e.Message;
                StatusMessage = TextExport.PagesKeptInQueue(pages.Count, 0, cancelled, OutputFormats.SaveTitle(s.Format));
                return;
            }
        }
        else
        {
            var stamp = NextStamp();
            try
            {
                for (int i = 0; i < pages.Count; i++)
                {
                    token.ThrowIfCancellationRequested();
                    var page = pages[i];
                    int number = i + 1;
                    string path = await OutputPath(s, s.Format.FileExtension(), pages.Count > 1 ? number : null, stamp: stamp);
                    saved.Add(await Task.Run(() =>
                    {
                        var image = PdfBuilder.PreparePage(page, SpoolImage(page), number).Image;
                        return WpfImageCodec.SaveAsNew(image, path, s.Format, page.Dpi, s.JpegQuality, page.ColorMode);
                    }));
                }
                Commit(stamp);
            }
            catch (Exception e)
            {
                if (saved.Count > 0)
                {
                    Commit(stamp);
                    MarkSaved(saved);
                }
                DeleteSpoolFiles(pages.Take(saved.Count));
                await KeepInQueue(pages.Skip(saved.Count).ToList());
                bool cancelled = IsCancellation(e);
                if (!cancelled) ErrorMessage = e.Message;
                // The queue saves pictures as one PDF.
                StatusMessage = TextExport.PagesKeptInQueue(pages.Count, saved.Count, cancelled, OutputFormats.SaveTitle(s.Format));
                return;
            }
        }
        MarkSaved(saved);
        DeleteSpoolFiles(pages);
        SetStatus(TextExport.SavedFilesMessage(string.Join(", ", saved.Select(Path.GetFileName)), detail, textFileName),
                  new(new StatusHead.Saved()));
        RunAfterSave(s.Output.AfterSave, saved);
    }

    /// <summary>
    /// Writes <paramref name="pages"/> as one TIFF at <paramref name="path"/> (or the next free name):
    /// each page read at full resolution with its rotation, G4 when every page is black &amp; white,
    /// else LZW. Returns the path written.
    /// </summary>
    private async Task<string> WriteTiffPages(List<ScannedPage> pages, string path, CancellationToken token)
    {
        var tiffPages = new List<BilevelTiffPage>();
        for (int i = 0; i < pages.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var page = pages[i];
            int number = i + 1;
            var image = await Task.Run(() => PdfBuilder.PreparePage(page, SpoolImage(page), number).Image, token);
            tiffPages.Add(new BilevelTiffPage(image, page.Dpi));
        }
        bool bilevel = pages.All(p => p.ColorMode == ColorMode.BlackWhite);
        return await Task.Run(() => WpfImageCodec.SaveTiffPagesAsNew(tiffPages, path, bilevel), token);
    }

    /// <summary>Spool <paramref name="pages"/> and add them to the queue, as a collected scan is.</summary>
    private async Task KeepInQueue(List<ScannedPage> pages)
    {
        string spoolDirectory = _spool.Directory;
        var spooled = await Task.Run(() => SpoolPages(pages, spoolDirectory).Select(p => new PageItem(p)).ToList());
        foreach (var item in spooled) ScannedPages.Add(item);
    }

    /// <summary>The date taken and caption the photo review asks to be written into every saved photo.</summary>
    public PhotoDetails ReviewDetails { get; set; } = new();

    public Task SaveReviewedPhotos()
    {
        if (!DetectedPhotos.Any(p => p.Photo.Included)) { CancelPhotoReview(); return Task.CompletedTask; }
        // Receipts are named by their date and saved as PDFs or images (AppViewModel.Receipts.cs).
        if (IsReceiptReview) return SaveReceipts();
        var s = Settings.Clone();
        var format = OutputFormats.ImageFormatOrJpeg(s.Format);
        var details = ReviewDetails;
        return RunExclusive(async token =>
        {
            // A crop correction applied just before saving must be in the files.
            await Settled(_recropChain);
            var photos = DetectedPhotos.Where(p => p.Photo.Included).Select(p => p.Photo).ToList();
            if (photos.Count == 0) return;
            var saved = new List<string>();
            var stamp = NextStamp();
            await WriteImagesRollingBack(saved, async () =>
            {
                for (int index = 0; index < photos.Count; index++)
                {
                    token.ThrowIfCancellationRequested();
                    var photo = photos[index];
                    string path = await OutputPath(s, format.FileExtension(), index + 1, stamp: stamp);
                    StatusMessage = Loc.T("Saving photo {0} of {1}…", index + 1, photos.Count);
                    NotifyAll();
                    saved.Add(await Task.Run(() =>
                    {
                        var image = photo.RotationQuarterTurns == 0
                            ? photo.Image
                            : ImagePipeline.Rotate(photo.Image, photo.RotationQuarterTurns);
                        var deep = photo.DeepPixels?.Rotated(photo.RotationQuarterTurns);
                        // The mode the photo was scanned in: a black & white TIFF is G4.
                        return WpfImageCodec.SaveAsNew(image, path, format, photo.Dpi, s.JpegQuality, photo.ColorMode, details, deep);
                    }));
                }
            });
            Commit(stamp);
            MarkSaved(saved);
            DetectedPhotos = [];
            ShowPhotoReview = false;
            _photoSourceImages = [];
            ResetFlow();
            SetStatus(Loc.Plural(saved.Count, "Saved {0} photo to {1}", "Saved {0} photos to {1}", s.ResolveDestination()),
                      new(new StatusHead.SavedFiles(saved.Count, FileKind.Photo)));
            RunAfterSave(s.Output.AfterSave, saved);
        });
    }

    /// <summary>
    /// Run a multi-file export of the photo review as all-or-nothing: if it is cancelled or
    /// fails part-way, the files it already wrote are removed again, so the batch leaves
    /// nothing behind and can simply be retried from the review (which stays open) without
    /// duplicates. Once every file is written the export counts as done, even if Cancel
    /// arrives at that moment.
    /// </summary>
    private static async Task WriteImagesRollingBack(List<string> written, Func<Task> export, List<string>? alsoWritten = null)
    {
        try
        {
            await export();
        }
        catch
        {
            foreach (string path in alsoWritten is null ? written : written.Concat(alsoWritten))
            {
                try { File.Delete(path); } catch { /* best effort */ }
            }
            written.Clear();
            alsoWritten?.Clear();
            throw;
        }
    }

    public void CancelPhotoReview()
    {
        bool receipts = IsReceiptReview;
        DetectedPhotos = [];
        ShowPhotoReview = false;
        IsReceiptReview = false;
        _photoSourceImages = [];
        ResetFlow();
        StatusMessage = receipts ? Loc.T("Receipts discarded.") : Loc.T("Photo batch discarded.");
        NotifyAll();
        EndOfWork();
    }

    // MARK: Photo crop correction

    /// <summary>The full-resolution page a detected photo was extracted from (null once the review is closed).</summary>
    public RgbaImage? PhotoSource(DetectedPhoto photo) =>
        photo.SourcePageId is { } id && _photoSourceImages.TryGetValue(id, out var image) ? image : null;

    /// <summary>
    /// Manual crop correction from the review: re-extract one photo from its full-resolution
    /// source page with a user-adjusted region (image pixel coordinates, top-left origin).
    /// The extraction runs off the UI thread; the photo keeps its id, inclusion and rotation.
    /// Returns false when nothing changed (busy, review closed, or extraction failed).
    /// </summary>
    public Task<bool> RecropPhoto(Guid id, DetectedPhotoRegion region)
    {
        if (IsBusy) return Task.FromResult(false);
        var item = DetectedPhotos.FirstOrDefault(p => p.Photo.Id == id);
        if (item is null || item.IsJoined || PhotoSource(item.Photo) is not { } source) return Task.FromResult(false);
        // Defensive cap (the editor already keeps crops on the page): a region far larger
        // than the page would only allocate a huge, mostly blank image.
        double diagonal = Math.Sqrt((double)source.Width * source.Width + (double)source.Height * source.Height);
        if (!(region.Size.Width >= 1 && region.Size.Height >= 1
              && region.Size.Width <= diagonal && region.Size.Height <= diagonal))
        {
            return Task.FromResult(false);
        }
        var batch = DetectedPhotos;
        bool deskew = Settings.PhotoAutoDeskew;
        bool receipt = IsReceiptReview;
        int dpi = item.Photo.Dpi;
        var edited = new DetectedPhotoRegion(region.Center, region.Size, region.AngleDegrees, region.Id);
        // Re-crops apply strictly in the order they were requested.
        var previous = _recropChain;
        var task = Run();
        _recropChain = Settled(task);
        NotifyAll();
        return task;

        async Task<bool> Run()
        {
            await Settled(previous);
            StatusMessage = Loc.T("Updating crop…");
            NotifyAll();
            (RgbaImage, BitmapSource)? result;
            try
            {
                result = await Task.Run(() =>
                {
                    // A receipt is cut out upright and cleaned up again, as it was found.
                    var image = receipt
                        ? ReceiptScanner.ExtractEnhanced(source, edited, dpi)
                        : FlatbedScanner.Extract(source, edited, deskew);
                    return image is null
                        ? ((RgbaImage, BitmapSource)?)null
                        : (image, WpfImageCodec.ToThumbnail(image, PhotoItem.ThumbnailMaxSide));
                });
            }
            catch (Exception e)
            {
                ErrorMessage = Loc.T("The crop could not be applied: {0}", e.Message);
                StatusMessage = Loc.T("Ready.");
                NotifyAll();
                return false;
            }
            // The batch may have been saved, discarded or replaced meanwhile.
            if (!ReferenceEquals(batch, DetectedPhotos)) return false;
            int index = IndexOfPhoto(id);
            if (index < 0) return false;
            if (result is not { } r)
            {
                StatusMessage = Loc.T("That crop could not be extracted.");
                NotifyAll();
                return false;
            }
            // Rebuild from the CURRENT item so Keep/rotate changes made meanwhile survive.
            var current = DetectedPhotos[index];
            var recropped = new PhotoItem(current.Photo.Recropped(edited, r.Item1), r.Item2)
            {
                Number = current.Number,
                Count = current.Count,
                DatesShown = current.DatesShown,
                IsReceipt = current.IsReceipt,
            };
            DetectedPhotos[index] = recropped;
            PhotoItem.Renumber(DetectedPhotos);
            if (receipt && recropped.DatesShown) ReadReceiptDate(recropped);
            StatusMessage = Loc.T("Crop updated.");
            NotifyAll();
            return true;
        }
    }

    /// <summary>The scan the photo review was cut from, for adding a photo the detector missed (null once it is gone).</summary>
    public RgbaImage? ReviewSource => !IsReceiptReview && DetectedPhotos.Count > 0 ? PhotoSource(DetectedPhotos[^1].Photo) : null;

    /// <summary>
    /// Cuts a photo the detector missed from the review's scan and appends it, kept, at the end.
    /// Returns false when nothing was added (busy, review closed, or the region is off the scan).
    /// </summary>
    public Task<bool> AppendReviewPhoto(DetectedPhotoRegion region)
    {
        if (IsBusy || IsRecropPending || ReviewSource is not { } source)
        {
            return Task.FromResult(false);
        }
        var last = DetectedPhotos[^1].Photo;
        var batch = DetectedPhotos;
        bool deskew = Settings.PhotoAutoDeskew;
        var added = new DetectedPhotoRegion(region.Center, region.Size, region.AngleDegrees);
        var task = Run();
        _recropChain = Settled(task);
        NotifyAll();
        return task;

        async Task<bool> Run()
        {
            StatusMessage = Loc.T("Updating crop…");
            NotifyAll();
            (RgbaImage, BitmapSource)? result;
            try
            {
                result = await Task.Run(() =>
                {
                    var image = FlatbedScanner.Extract(source, added, deskew);
                    return image is null
                        ? ((RgbaImage, BitmapSource)?)null
                        : (image, WpfImageCodec.ToThumbnail(image, PhotoItem.ThumbnailMaxSide));
                });
            }
            catch (Exception e)
            {
                ErrorMessage = Loc.T("The crop could not be applied: {0}", e.Message);
                StatusMessage = Loc.T("Ready.");
                NotifyAll();
                return false;
            }
            if (!ReferenceEquals(batch, DetectedPhotos)) return false;
            if (result is not { } r)
            {
                ErrorMessage = Loc.T("Could not add that photo.");
                StatusMessage = Loc.T("Ready.");
                NotifyAll();
                return false;
            }
            var photo = new DetectedPhoto(added, r.Item1, last.Dpi, sourcePageId: last.SourcePageId, colorMode: last.ColorMode);
            AddReviewItem(new PhotoItem(photo, r.Item2));
            return true;
        }
    }

    /// <summary>Appends a copy of a card, with its crop, turn and thumbnail, so the same region can be cropped twice.</summary>
    public void DuplicateReviewPhoto(PhotoItem item)
    {
        if (IsBusy || IsRecropPending || item.IsJoined) return;
        var original = item.Photo;
        var region = new DetectedPhotoRegion(original.Region.Center, original.Region.Size, original.Region.AngleDegrees);
        var image = new RgbaImage(original.Image.Width, original.Image.Height, (byte[])original.Image.Pixels.Clone());
        var copy = new DetectedPhoto(region, image, original.Dpi, sourcePageId: original.SourcePageId, colorMode: original.ColorMode)
        {
            RotationQuarterTurns = original.RotationQuarterTurns,
        };
        AddReviewItem(new PhotoItem(copy, item.Thumbnail), item.Number);
    }

    private void AddReviewItem(PhotoItem item, int? copiedFrom = null)
    {
        DetectedPhotos.Add(item);
        PhotoItem.Renumber(DetectedPhotos);
        StatusMessage = copiedFrom is { } number
            ? Loc.T("Duplicated photo {0} as photo {1}.", number, item.Number)
            : Loc.T("Added photo {0}.", item.Number);
        NewReviewPhoto = item;
        NotifyAll();
    }

    /// <summary>The card just added, so the review can scroll to it and focus it; the view clears it.</summary>
    public PhotoItem? NewReviewPhoto { get; set; }

    /// <summary>True while a crop correction is still being extracted.</summary>
    public bool IsRecropPending => !_recropChain.IsCompleted;

    /// <summary>A task that completes when <paramref name="task"/> does, but never faults.</summary>
    private static async Task Settled(Task task)
    {
        try { await task; } catch { /* reported by the operation itself */ }
    }

    private int IndexOfPhoto(Guid id)
    {
        for (int i = 0; i < DetectedPhotos.Count; i++)
        {
            if (DetectedPhotos[i].Photo.Id == id) return i;
        }
        return -1;
    }

    // MARK: Page queue

    /// <summary>The page the next scan replaces, or null.</summary>
    private Guid? _rescanTarget;

    /// <summary>Where the pages of the scan under way go, once its first page took the target's place.</summary>
    private int? _rescanAt;

    /// <summary>The number of the page the scan under way replaced, for the status.</summary>
    private int? _rescanned;

    public Guid? RescanTarget => _rescanTarget;

    private int QueueIndexOf(Guid id)
    {
        for (int i = 0; i < ScannedPages.Count; i++)
        {
            if (ScannedPages[i].Page.Id == id) return i;
        }
        return -1;
    }

    /// <summary>Scan again is offered while the next scan goes to the queue and no stack is turned over by hand.</summary>
    private bool RescanOffered =>
        !IsBusy && TaskCatalog.FlowOf(Settings) == TaskFlowKind.DocumentQueue && Settings.DocumentMultiPage && !IsStackUnderWay;

    /// <summary>Marks the page the next scan replaces; the scan itself is still the Scan button's.</summary>
    public void ScanAgain(Guid id)
    {
        if (!RescanOffered) return;
        int index = QueueIndexOf(id);
        if (index < 0) return;
        _rescanTarget = id;
        StatusMessage = Loc.T("Ready to rescan page {0}. Press Scan.", index + 1);
        NotifyAll();
    }

    public void CancelScanAgain()
    {
        if (_rescanTarget is null) return;
        _rescanTarget = null;
        NotifyAll();
    }

    /// <summary>
    /// Queues the pages a scan delivered: at the end, or, after Scan again, where the marked page was. The
    /// marked page goes to the removal hold, so Undo brings it back, and the first new page takes its
    /// document break and name; the rest of the scan follows it.
    /// </summary>
    private void PlaceScanned(List<PageItem> items)
    {
        if (_rescanAt is null && _rescanTarget is { } target && QueueIndexOf(target) is >= 0 and var at)
        {
            var old = ScannedPages[at].Page;
            DiscardRemoved();
            HoldRemoved([target]);
            items[0].Page = items[0].Page.WithDocumentBreak(old.DocumentBreak).WithDocumentLabel(old.DocumentLabel);
            _rescanAt = at;
            _rescanned = at + 1;
            _rescanTarget = null;
        }
        if (_rescanAt is not { } position)
        {
            foreach (var item in items) ScannedPages.Add(item);
            return;
        }
        foreach (var item in items) ScannedPages.Insert(position++, item);
        _rescanAt = position;
        _queueLength = ScannedPages.Count;
    }

    public void RemovePage(Guid id)
    {
        // Never mutate the queue (or unlink spool files) while a save is reading from it.
        if (IsBusy) return;
        if (HoldRemoved([id]) == 0) return;
        SetStatus(RemovedTitle(), new(new StatusHead.PagesRemoved(_removed.Count)));
        NotifyAll();
    }

    /// <summary>
    /// The pages taken out of the queue last (a removal, a clear, the backs left out), each with the place it had
    /// when its turn came, for <see cref="UndoRemoval"/>. Their spool files stay until the next scan or import,
    /// save or task change lets them go.
    /// </summary>
    private readonly List<(PageItem Item, int Index)> _removed = [];

    /// <summary>The task's steps before the first removal in the hold, put back with the pages when they still match.</summary>
    private TaskFlow? _flowBefore;

    /// <summary>Pages held, for the Undo button's tooltip.</summary>
    public int RemovedCount => _removed.Count;

    /// <summary>The queue's length at the last refresh, to see pages join it.</summary>
    private int _queueLength;

    /// <summary>Pages were taken out of the queue and can be put back.</summary>
    public bool CanUndoRemove => _removed.Count > 0;

    private string RemovedTitle() => Loc.Plural(_removed.Count, "Page removed", "{0} pages removed");

    /// <summary>
    /// Takes the pages out of the queue into the hold, keeping their spool files. A hold already there grows, so one
    /// Undo puts back everything removed since the last scan, save or task change, newest first.
    /// </summary>
    private int HoldRemoved(ICollection<Guid> ids, TaskFlow? flowBefore = null)
    {
        // Pages removed after a reorder: the reorder can no longer be undone as a whole.
        if (_reorderedTo.Count > 0)
        {
            var cutWith = _bookCutWith;
            DiscardRemoved();
            _bookCutWith = cutWith;
        }
        var taken = new List<(PageItem Item, int Index)>();
        for (int i = 0; i < ScannedPages.Count; i++)
        {
            if (ids.Contains(ScannedPages[i].Page.Id)) taken.Add((ScannedPages[i], i - taken.Count));
        }
        if (taken.Count == 0) return 0;
        if (_removed.Count == 0)
        {
            _flowBefore = flowBefore ?? Flow?.Copy();
        }
        _removed.AddRange(taken);
        foreach (var (item, _) in taken) ScannedPages.Remove(item);
        _queueLength = ScannedPages.Count;
        return taken.Count;
    }

    /// <summary>
    /// Puts the held pages back in the queue, each where it was, with its spool files and edits. A page whose file
    /// has gone is left out and the status says so. Returns the first page back in the queue, null when none came.
    /// </summary>
    public Guid? UndoRemoval()
    {
        if (IsBusy || _removed.Count == 0) return null;
        var held = _removed.ToList();
        _removed.Clear();
        DropReorderedPages();
        if (_flowBefore is { } before && Flow is { } flow && flow.Steps.SequenceEqual(before.Steps)) Flow = before;
        _flowBefore = null;
        var back = new HashSet<Guid>();
        var lost = new List<ScannedPage>();
        for (int i = held.Count - 1; i >= 0; i--)
        {
            var (item, index) = held[i];
            if (new[] { item.Page.FilePath, item.Page.Alternate?.FilePath }.Any(path => path is not null && !File.Exists(path)))
            {
                lost.Add(item.Page);
                continue;
            }
            ScannedPages.Insert(Math.Min(index, ScannedPages.Count), item);
            back.Add(item.Page.Id);
        }
        DeleteSpoolFiles(lost);
        _queueLength = ScannedPages.Count;
        StatusMessage = lost.Count > 0
            ? Loc.Plural(lost.Count, "{0} page could not be restored", "{0} pages could not be restored")
            : Loc.Plural(back.Count, "Page restored", "{0} pages restored");
        NotifyAll();
        return ScannedPages.FirstOrDefault(item => back.Contains(item.Page.Id))?.Page.Id;
    }

    /// <summary>Lets the held pages go: their spool files, and the spreads only they used.</summary>
    private void DiscardRemoved()
    {
        _bookCutWith = null;
        _reorderedTo.Clear();
        if (_removed.Count == 0) return;
        var pages = _removed.Select(r => r.Item.Page).ToList();
        _removed.Clear();
        _flowBefore = null;
        DeleteSpoolFiles(pages);
        PruneSpreads();
    }

    public void MovePage(Guid id, int offset)
    {
        if (IsBusy) return;
        int idx = -1;
        for (int i = 0; i < ScannedPages.Count; i++)
        {
            if (ScannedPages[i].Page.Id == id) { idx = i; break; }
        }
        if (idx < 0) return;
        int newIdx = idx + offset;
        if (newIdx < 0 || newIdx >= ScannedPages.Count) return;
        ScannedPages.Move(idx, newIdx);
        NotifyAll();
    }

    /// <summary>Move a page to a place in the queue (the place it ends up at, counting from 0).</summary>
    public void MovePageTo(Guid id, int index)
    {
        if (IsBusy) return;
        var item = ScannedPages.FirstOrDefault(p => p.Page.Id == id);
        if (item is null) return;
        int from = ScannedPages.IndexOf(item);
        if (index < 0 || index >= ScannedPages.Count || index == from) return;
        ScannedPages.Move(from, index);
        NotifyAll();
    }

    /// <summary>
    /// Rotate a queued page 90° clockwise. The in-memory preview (and its strip thumbnail)
    /// turns right away; the full-resolution spool file stays untouched and the accumulated
    /// rotation is applied when the PDF is written. Rotations are chained so rapid clicks
    /// accumulate in order.
    /// </summary>
    public Task RotatePage(Guid id)
    {
        if (IsBusy) return Task.CompletedTask;
        var previous = _pageRotateChain;
        var task = Run();
        _pageRotateChain = Settled(task);
        return task;

        async Task Run()
        {
            await Settled(previous);
            var item = ScannedPages.FirstOrDefault(p => p.Page.Id == id);
            if (item is null) return;
            PageItem rotated;
            try
            {
                rotated = await Task.Run(() => new PageItem(item.Page.RotatedClockwise()));
            }
            catch (Exception e)
            {
                ErrorMessage = Loc.T("The page could not be rotated: {0}", e.Message);
                NotifyAll();
                return;
            }
            // The page may have been removed (or the queue saved) meanwhile. It may also have been
            // kept or skipped, or put in order with its stack: the turned pixels take the page's
            // facts as they are now.
            int index = IndexOfPage(id);
            if (index < 0) return;
            var current = ScannedPages[index].Page;
            ScannedPages[index] = new PageItem(rotated.Page.CopyMeta(current), rotated.Thumbnail, Settings.Document);
            NotifyAll();
        }
    }

    private int IndexOfPage(Guid id)
    {
        for (int i = 0; i < ScannedPages.Count; i++)
        {
            if (ScannedPages[i].Page.Id == id) return i;
        }
        return -1;
    }

    /// <summary>
    /// One click on a queued page's Keep or Skip button: the page is saved or left out, whatever
    /// the blank-page setting says; a second click goes back to what the setting says.
    /// </summary>
    public void TogglePageInclusion(Guid id)
    {
        if (IsBusy) return;
        int index = IndexOfPage(id);
        if (index < 0) return;
        var item = ScannedPages[index];
        var facts = ScannedPages.Select(p => PageFacts.Of(p.Page, Settings.Document)).ToList();
        // Separator pages count: a separator page kept is saved, and its sheet no longer splits.
        var page = item.Page.WithInclusion(DocumentSplitter.ToggledInclusion(facts, index, Settings.Document));
        // Updated in place, not replaced: a replaced item gets a new container in the strip,
        // and the Keep or Skip button the user pressed (and its keyboard focus) goes with the old one.
        item.Options = Settings.Document;
        item.Page = page;
        // A document whose first page is now left out (or now saved) keeps its name.
        CarryDocumentLabels(facts);
        var queued = ScannedPages.Select(p => p.Page).ToList();
        string summary = DocumentSplitter.QueueSummary(queued, Settings.Document);
        StatusMessage = DocumentSplitter.Plan(queued, Settings.Document).Pages[index].Role != PageRole.Content
            ? Loc.T("Page {0} will be left out when you save. {1}.", index + 1, summary)
            : Loc.T("Page {0} will be saved. {1}.", index + 1, summary);
        NotifyAll();
    }

    /// <summary>
    /// One click on a cropped or straightened page's swap button: the page as scanned is shown,
    /// and saved, instead; a second click brings the cropped and straightened page back. The other
    /// version is read from its spool file off the UI thread; swaps and turns run one after another
    /// (<see cref="RotatePage"/>), and a save waits for them.
    /// </summary>
    public Task TogglePageGeometry(Guid id)
    {
        if (IsBusy) return Task.CompletedTask;
        var previous = _pageRotateChain;
        var task = Run();
        _pageRotateChain = Settled(task);
        return task;

        async Task Run()
        {
            await Settled(previous);
            var item = ScannedPages.FirstOrDefault(p => p.Page.Id == id);
            if (item is null || !item.Page.CanSwapVersions) return;
            var page = item.Page;
            (RgbaImage Shown, System.Windows.Media.Imaging.BitmapSource Thumbnail) other;
            try
            {
                other = await Task.Run(() =>
                {
                    var shown = OtherVersionPreview(page);
                    return (shown, WpfImageCodec.ToThumbnail(shown, PageItem.ThumbnailMaxSide));
                });
            }
            catch (Exception e)
            {
                // Removed while its file was read: the file may be gone (nothing to report), or
                // still there because the read held it open when the page's files were deleted.
                if (IndexOfPage(id) < 0)
                {
                    DeleteSpoolFiles([page]);
                    return;
                }
                ErrorMessage = Loc.T("The page could not be switched: {0}", e.Message);
                NotifyAll();
                return;
            }
            // The page may have been removed, saved or kept meanwhile: the swap applies to the page
            // as it is now, if it still shows the same version. A removed page's files are deleted
            // again, as the read may have held one open when the removal tried.
            int index = IndexOfPage(id);
            if (index < 0)
            {
                DeleteSpoolFiles([page]);
                return;
            }
            var current = ScannedPages[index].Page;
            if (!current.CanSwapVersions || current.ShowsOriginal != page.ShowsOriginal) return;
            var swapped = current.WithVersionsSwapped(other.Shown);
            ScannedPages[index] = new PageItem(swapped, other.Thumbnail, Settings.Document);
            StatusMessage = PageCorrections.SwapNote(swapped, index + 1);
            NotifyAll();
        }
    }

    /// <summary>Whether pages can be turned upright: text recognition can read them (a recognizer language is installed).</summary>
    public bool CanTurnPagesUpright => _orientation.IsAvailable;

    /// <summary>
    /// One click on a turned page's turn button: the turn is undone and the page saved the way it was
    /// scanned; a second click turns it upright again. The preview turns at once, the spool file
    /// through the page's rotation when it is saved (<see cref="ScannedPage.WithUprightToggled"/>);
    /// it runs after the swaps and turns clicked before it (<see cref="RotatePage"/>).
    /// </summary>
    public Task TogglePageUpright(Guid id)
    {
        if (IsBusy) return Task.CompletedTask;
        var previous = _pageRotateChain;
        var task = Run();
        _pageRotateChain = Settled(task);
        return task;

        async Task Run()
        {
            await Settled(previous);
            var item = ScannedPages.FirstOrDefault(p => p.Page.Id == id);
            if (item?.Page.Upright is null) return;
            PageItem toggled;
            try
            {
                toggled = await Task.Run(() => new PageItem(item.Page.WithUprightToggled()));
            }
            catch (Exception e)
            {
                ErrorMessage = Loc.T("The page could not be turned: {0}", e.Message);
                NotifyAll();
                return;
            }
            // The page may have been removed, saved or kept meanwhile: the turned pixels take the
            // page's facts as they are now, with the turn's new state.
            int index = IndexOfPage(id);
            if (index < 0) return;
            var current = ScannedPages[index].Page;
            var page = toggled.Page.CopyMeta(current).WithUpright(toggled.Page.Upright);
            ScannedPages[index] = new PageItem(page, toggled.Thumbnail, Settings.Document);
            StatusMessage = PageTurns.ToggleNote(page, index + 1);
            NotifyAll();
        }
    }

    /// <summary>
    /// The version of <paramref name="page"/> not shown, as the queue shows a page: its pixels in
    /// memory, or a preview of its spool file turned like the page.
    /// </summary>
    private static RgbaImage OtherVersionPreview(ScannedPage page)
    {
        var other = page.Alternate ?? throw new InvalidOperationException(Loc.T("The page has no other version."));
        if (other.Image is { } image) return image;
        if (other.FilePath is not { } path) throw new InvalidOperationException(Loc.T("The other version of the page is no longer available."));
        var preview = ScanHistory.MakePreview(WpfImageCodec.Load(path), SpoolPreviewMaxSide);
        return ImagePipeline.Rotate(preview, page.RotationQuarterTurns);
    }

    public void ClearPages()
    {
        if (IsBusy) return;
        int cleared = HoldRemoved(ScannedPages.Select(p => p.Page.Id).ToHashSet());
        if (_heldCopy is { FromQueue: true }) _heldCopy = null;
        ResetFlow();
        SaveName = "";
        if (cleared > 0) SetStatus(RemovedTitle(), new(new StatusHead.QueueCleared(_removed.Count)));
        else SetStatus(Loc.T("Pages removed."), new(new StatusHead.QueueCleared()));
        NotifyAll();
    }

    // MARK: Presets

    /// <summary>
    /// Replaces the settings with the preset's, fitted to the connected scanner. A preset saved
    /// while a task was active brings that task (and its banner) back; one saved before the camera's filter
    /// existed keeps the filter in use (<see cref="Preset.SettingsOver"/>).
    /// </summary>
    public void ApplyPreset(Preset preset)
    {
        var adapted = SettingsAdapter.Adapt(preset.SettingsOver(Settings), Capabilities);
        string folderBefore = Settings.ResolveDestination();
        _lowered = null;
        Settings = adapted.Settings;
        _heldCopy = null;
        bool wasBusy = IsBusy;
        SettingsEdited();
        string preface = Loc.T("Applied preset “{0}”.", preset.Name);
        string folder = Settings.ResolveDestination();
        if (!string.Equals(folder, folderBefore, StringComparison.OrdinalIgnoreCase))
        {
            string name = Path.GetFileName(folder.TrimEnd('\\', '/'));
            preface += " " + Loc.T("Saving to {0}.", name.Length == 0 ? folder : name);
        }
        string applied = WithNotes(preface, adapted.Notes);
        // A reading of the queued pages the preset started (split at barcode or QR sheets) says so.
        SetStatus(!wasBusy && IsBusy ? $"{applied} {StatusMessage}" : applied,
                  new(null, adapted.Notes.Select(n => n.Warning).ToList(), preface));
        NotifyAll();
    }

    // MARK: Tasks

    /// <summary>
    /// Sets everything up for a task picked on the start screen: its settings are laid over the
    /// current ones (the destination folder is kept) and fitted to the connected scanner, and
    /// its guided steps start. Refused (false) while an operation runs, or when the connected
    /// scanner cannot do the task (the reason is shown). The file name template, the PDF size and the
    /// after-save action stay the user's, except where the task sets its own
    /// (<see cref="TaskCatalog.Apply"/>); the task banner then says so (<see cref="TaskChoicesNote"/>), and leaving that
    /// task puts the user's back.
    /// </summary>
    public bool StartTask(ScanTask task)
    {
        if (IsBusy) return false;
        StopScanAgain();
        var availability = TaskCatalog.Availability(task, Capabilities, HasPrinter);
        if (!availability.IsAvailable)
        {
            ErrorMessage = TaskCatalog.UnavailableMessage(task, availability.Reason ?? "");
            // A printer installed since they were read makes the card available once read again.
            if (task == ScanTask.Copy && !HasPrinter) PrintersMayHaveChanged();
            NotifyAll();
            return false;
        }
        DiscardRemoved();
        _heldCopy = null;
        // A task that keeps no queue would leave the held pages with nowhere to come back to.
        if (!TaskCatalog.CarriesPages(task)) DiscardSaved();
        var current = Settings;
        if (current.Task is { } leaving)
            current = TaskCatalog.Restoring(_keptChoices ?? new KeptChoices(new ScanSettings()), leaving, current);
        _keptChoices = new KeptChoices(current);
        var adapted = SettingsAdapter.Adapt(TaskCatalog.Apply(task, current, keepingChoices: true), Capabilities);
        _lowered = null;
        TaskChoicesNote = TaskCatalog.SetChoicesNote(task, current, adapted.Settings);
        Settings = adapted.Settings;
        // Fresh steps, even for the same task: nothing of an ID card is kept, on the stage either.
        if (IsIdCardFlow || HasIdCardCaptures || ShowIdCardReview) ClearIdCard(clearCanvas: true);
        ShowPreview();
        Flow = null;
        SettingsEdited();
        SetStatus(Loc.T("Ready for “{0}”.", TaskCatalog.Definition(task).Title), adapted.Notes, new StatusHead.ReadyForTask());
        // Printers come and go: the Copy task reads them again.
        if (task == ScanTask.Copy) _ = RefreshPrintersAsync();
        NotifyAll();
        return true;
    }

    /// <summary>
    /// Leaves the active task: the settings stay as they are, without the task's banner, so
    /// the scan screen is back to plain settings. Sides turned over by hand go with the task
    /// while no stack is under way (the Two-sided task's Both sides on a one-sided feeder), else
    /// their steps would keep the banner up; with fronts or backs queued they stay for that
    /// stack. Refused while an operation runs: a scan under way belongs to the task's steps.
    /// </summary>
    public void ExitTask()
    {
        if (IsBusy || Settings.TaskId is null) return;
        DiscardRemoved();
        _heldCopy = null;
        if (IsTurningOverByHand && !IsStackUnderWay) Settings.Duplex = DuplexMode.Off;
        Settings.TaskId = null;
        ShowPreview();
        SettingsEdited();
        NotifyAll();
    }

    /// <summary>
    /// Stops turning stacks over by hand (the close button of its banner without a task):
    /// feeder scans are one-sided again. Pages already in the queue stay.
    /// </summary>
    public void ScanOneSideOnly()
    {
        if (IsBusy || Settings.Duplex == DuplexMode.Off) return;
        Settings.Duplex = DuplexMode.Off;
        SettingsEdited();
        StatusMessage = Loc.T("Scanning one side of each sheet.");
        NotifyAll();
    }

    /// <summary>
    /// Keeps the guided steps in line with the settings: a task the settings no longer fit
    /// (the mode was changed by hand, or the scanner lacks the task's source) ends; turning
    /// stacks over by hand gets its own steps (<see cref="TaskCatalog.GuidedSteps"/>), whatever
    /// the task; an active task gets its steps. A task id this version does not know stays
    /// stored, without steps. Steps already under way are kept while they still apply.
    /// </summary>
    private void SyncTaskFlow()
    {
        bool wasIdCard = IsIdCardFlow;
        if (Settings.Task is { } task && !TaskCatalog.Fits(task, Settings)) Settings.TaskId = null;
        if (Settings.TaskId is null) TaskChoicesNote = "";
        bool manual = DocumentSides.UsesManualSteps(Settings, Capabilities);
        (ScanTask?, bool) key = manual ? (null, true) : (Settings.Task, false);
        if (TaskCatalog.GuidedSteps(Settings, Capabilities) is not { } steps)
        {
            Flow = null;
            _flowKey = default;
            SidesMismatch = null;
        }
        else if (Flow is null || _flowKey != key)
        {
            Flow = new TaskFlow(steps);
            _flowKey = key;
            SidesMismatch = null;
        }
        else
        {
            return;
        }
        // Steps started afresh, or none: the sides of an ID card scanned before go, and the stage
        // no longer shows the card (also a scan whose card was not found, or a preview of the glass).
        if (wasIdCard || HasIdCardCaptures || ShowIdCardReview) ClearIdCard(clearCanvas: true);
    }

    /// <summary>Back to the first step with nothing captured; a stack's count mismatch goes with it.</summary>
    private void ResetFlow()
    {
        Flow?.Reset();
        SidesMismatch = null;
    }

    // MARK: Turning a stack over by hand

    /// <summary>
    /// After a scan of a stack turned over by hand: the fronts move the steps on to the backs,
    /// unless the feeder stopped early (<paramref name="stopped"/>, a jam): then the steps stay
    /// at the fronts so the rest of them can be scanned (<see cref="FinishFronts"/> moves on).
    /// The backs put the stack in reading order when they pair up with the fronts, otherwise
    /// the mismatch is shown (<see cref="SidesMismatch"/>).
    /// </summary>
    private void AfterTurnedOverScan(PageSide side, int count, bool stopped)
    {
        if (Flow is null) return;
        if (side == PageSide.Front)
        {
            if (stopped)
            {
                StatusMessage = Loc.Plural(count, "Scanned {0} front side before the feeder stopped. {1}",
                    "Scanned {0} front sides before the feeder stopped. {1}", MoreFrontsPrompt);
                return;
            }
            Flow.Advance();
            StatusMessage = Loc.Plural(count, "Scanned {0} front side. Turn the stack over and scan the back sides.",
                "Scanned {0} front sides. Turn the stack over and scan the back sides.");
            return;
        }
        CollateTurnedOverStack(combineAnyway: false);
    }

    /// <summary>What to do while the fronts are scanned a part at a time.</summary>
    private static string MoreFrontsPrompt =>
        Loc.T("Load the sheets not scanned yet and scan more fronts. Once every front is scanned, put all the sheets back in one pile in their original order, turn the whole pile over and choose {0}.",
            Loc.T("Done with fronts"));

    /// <summary>Every front is scanned: on to the backs (after a batch cut short, or more fronts).</summary>
    public void FinishFronts()
    {
        if (IsBusy || !CanFinishFronts || Flow is null) return;
        int fronts = QueuedCaptures(DocumentSides.FrontsStepId);
        Flow.Advance();
        StatusMessage = Loc.Plural(fronts, "{0} front side scanned. Turn the stack over and scan the back sides.",
            "{0} front sides scanned. Turn the stack over and scan the back sides.");
        NotifyAll();
    }

    /// <summary>
    /// Back to the fronts before any back was scanned, keeping the fronts scanned so far: for a
    /// stack larger than the feeder holds, scanned a part at a time.
    /// </summary>
    public void ScanMoreFronts()
    {
        if (IsBusy || !CanScanMoreFronts || Flow is null) return;
        // Retake makes the fronts the current step; the fronts already scanned are kept, in order.
        foreach (var id in Flow.Retake(DocumentSides.FrontsStepId)) Flow.Record(DocumentSides.FrontsStepId, id);
        SidesMismatch = null;
        StatusMessage = MoreFrontsPrompt;
        NotifyAll();
    }

    /// <summary>How many captures of a step are still in the queue.</summary>
    private int QueuedCaptures(string stepId)
    {
        if (Flow is null) return 0;
        var queued = ScannedPages.Select(item => item.Page.Id).ToHashSet();
        return Flow.Captures(stepId).Count(queued.Contains);
    }

    /// <summary>
    /// Puts the fronts and backs of the stack in reading order in the queue, unless their counts
    /// differ and <paramref name="combineAnyway"/> is false: then the mismatch is shown and the
    /// steps stay at the backs.
    /// </summary>
    private void CollateTurnedOverStack(bool combineAnyway)
    {
        if (Flow is null) return;
        var collation = DocumentSides.CollateQueue([.. ScannedPages.Select(item => item.Page.Id)],
                                                   Flow.Captures(DocumentSides.FrontsStepId),
                                                   Flow.Captures(DocumentSides.BacksStepId));
        var counts = collation.Interleave;
        if (counts.Mismatch && !combineAnyway)
        {
            SidesMismatch = counts.MismatchMessage;
            StatusMessage = Loc.T("{0}. Scan the rest of the back sides, scan them again, or combine the pages as they are.", SidesMismatch);
            return;
        }
        var items = ScannedPages.ToDictionary(item => item.Page.Id);
        var ordered = collation.Order.Select(id => collation.Positions.TryGetValue(id, out var position)
            ? new PageItem(items[id].Page.WithSide(position.Side, position.SheetIndex), items[id].Thumbnail)
            : items[id]).ToList();
        ScannedPages.Clear();
        foreach (var item in ordered) ScannedPages.Add(item);
        ResetFlow();
        int sheets = Math.Max(counts.Fronts, counts.Backs);
        StatusMessage = Loc.Plural(sheets, "Put {0} sheet in order — {1} in queue. Scan another stack or {2}.",
            "Put {0} sheets in order — {1} in queue. Scan another stack or {2}.",
            ScannedPages.Count, OutputFormats.SaveTitle(Settings.Format));
    }

    /// <summary>The backs did not pair up with the fronts, but the pages are combined as they are (the extra pages at the end).</summary>
    public void CombineSidesAnyway()
    {
        if (IsBusy || !AwaitingBacks) return;
        CollateTurnedOverStack(combineAnyway: true);
        NotifyAll();
    }

    /// <summary>
    /// Before a save: true when it can go on. While <see cref="SidesNeedOrder"/> the user is asked;
    /// Combine puts the pages in order as they are, Fronts only leaves the backs out of the queue,
    /// and Cancel (or nobody to ask) keeps everything as it is.
    /// </summary>
    private bool SettleSides()
    {
        if (!SidesNeedOrder) return true;
        if (IsBusy) return false;
        if (AskSidesOrder?.Invoke() is not { } choice) return false;
        if (choice == SidesSaveChoice.Combine) CombineSidesAnyway();
        else KeepFrontsOnly();
        return true;
    }

    /// <summary>The back sides scanned so far leave the queue, to be scanned again.</summary>
    public void ScanBacksAgain()
    {
        if (IsBusy || !AwaitingBacks || Flow is null) return;
        var before = Flow.Copy();
        RemoveQueuedPages(Flow.Retake(DocumentSides.BacksStepId), before);
        SidesMismatch = null;
        StatusMessage = Loc.T("Load the turned-over stack in the feeder again and scan the back sides.");
        NotifyAll();
    }

    /// <summary>
    /// The stack stays one-sided: the backs scanned so far leave the queue, the fronts stay
    /// (in scan order), and the next scan starts a new stack.
    /// </summary>
    public void KeepFrontsOnly()
    {
        if (IsBusy || !AwaitingBacks || Flow is null) return;
        RemoveQueuedPages(Flow.Captures(DocumentSides.BacksStepId));
        int fronts = Flow.Captures(DocumentSides.FrontsStepId).Count(id => ScannedPages.Any(item => item.Page.Id == id));
        ResetFlow();
        StatusMessage = Loc.Plural(fronts, "Kept {0} front side — {1} in queue. Scan another stack or {2}.",
            "Kept {0} front sides — {1} in queue. Scan another stack or {2}.", ScannedPages.Count, OutputFormats.SaveTitle(Settings.Format));
        NotifyAll();
    }

    private void RemoveQueuedPages(IReadOnlyCollection<Guid> ids, TaskFlow? flowBefore = null)
    {
        HoldRemoved(ids.ToHashSet(), flowBefore: flowBefore);
    }

    /// <summary>Notes the current step of the active task what a scan produced (page or photo ids).</summary>
    private void RecordCaptures(IEnumerable<Guid> ids)
    {
        if (Flow?.Current is not { } step) return;
        foreach (var id in ids) Flow.Record(step.Id, id);
    }

    /// <summary>
    /// Leaves out the back of an ID card with nothing on it (<see cref="CanSkipStep"/>), after which
    /// the card's review opens. The backs of a stack turned over by hand are not skipped here: Keep
    /// fronts only (<see cref="KeepFrontsOnly"/>) leaves them out.
    /// </summary>
    public void SkipStep()
    {
        if (IsBusy || !CanSkipStep || Flow is null) return;
        Flow.Skip();
        SetIdCardSide(PageSide.Back, null, null);
        StatusMessage = Loc.T("No back side. Check the front, then save.");
        OpenIdCardReview();
        NotifyAll();
    }

    // MARK: ID card

    /// <summary>
    /// One side of the ID card was scanned: the card is found on the scan and cut out straight
    /// (<see cref="CardScanner"/>; a back that does not stand out takes the front's place when
    /// both scans cover the same part of the glass), the step records it and moves on (past a back
    /// already scanned or skipped, when the front was scanned again), and once the sides are in, the
    /// review opens. The scan is kept in memory only while the side is, so its crop can be fixed;
    /// nothing is spooled. <paramref name="selection"/> is the part of the glass scanned (null: all of it).
    /// </summary>
    private async Task CaptureIdCardSide(PageSide side, ScannedPage page, RectD? selection, int generation, CancellationToken token)
    {
        StatusMessage = Loc.T("Finding the card…");
        NotifyAll();
        var area = new IdCardScanArea(page.Dpi, new SizeD(page.Image.Width, page.Image.Height), selection);
        var fallback = side == PageSide.Back && IdCardFront is { } front
                       && front.Photo.SourcePageId is { } frontScan && _idCardScanAreas.TryGetValue(frontScan, out var frontArea)
            ? CardScanner.FrontPlaceOnBack(front.Photo.Region, frontArea, area)
            : null;
        var (item, note) = await Task.Run(() =>
        {
            using var scan = CardScanner.Open(page.Image, page.Dpi);
            var pick = scan.Detect(fallback);
            token.ThrowIfCancellationRequested();
            var image = scan.Extract(pick, page.Image);
            var photo = new DetectedPhoto(pick.Region, image, page.Dpi, sourcePageId: page.Id, colorMode: page.ColorMode);
            return (new PhotoItem(photo, WpfImageCodec.ToThumbnail(image, PhotoItem.ThumbnailMaxSide)), pick.Note);
        }, token);
        if (_switchGeneration != generation) return;
        token.ThrowIfCancellationRequested();
        if (!IsIdCardFlow)
        {
            DropIdCardScanOutsideTask();
            return;
        }
        _idCardSources[page.Id] = page.Image;
        _idCardScanAreas[page.Id] = area;
        SetIdCardSide(side, item, note);
        if (Flow is { } flow)
        {
            flow.Record(IdCardSteps.StepId(side), item.Photo.Id);
            flow.Advance();
            if (flow.Current?.Id == IdCardSteps.BackStepId
                && (IdCardBack is not null || flow.IsSkipped(IdCardSteps.BackStepId)))
            {
                flow.Advance();
            }
        }
        string check = note is null ? "" : $" {note}";
        if (Flow?.Current?.Id == IdCardSteps.ReviewStepId)
        {
            StatusMessage = (side == PageSide.Front ? Loc.T("Front scanned. Check the sides, then save.") : Loc.T("Back scanned. Check the sides, then save.")) + check;
            MatchIdCardBackToFront();
            OpenIdCardReview();
        }
        else
        {
            StatusMessage = Loc.T("Front scanned. Turn the card over where it lies and scan the back, or skip it.") + check;
        }
    }

    /// <summary>
    /// A scan of the ID card finished outside its steps (the task ended while it ran): nothing of
    /// it is kept, a side never stays held without the task, and the stage no longer shows the card.
    /// </summary>
    private void DropIdCardScanOutsideTask()
    {
        ClearIdCard(clearCanvas: true);
        StatusMessage = Loc.T("The ID card task ended during the scan. Nothing of the card was kept.");
    }

    /// <summary>Puts a side in place (null: none), dropping the scan the one it replaces came from.</summary>
    private void SetIdCardSide(PageSide side, PhotoItem? item, string? note)
    {
        var old = side == PageSide.Front ? IdCardFront : IdCardBack;
        if (side == PageSide.Front)
        {
            IdCardFront = item;
            IdCardFrontNote = note;
        }
        else
        {
            IdCardBack = item;
            IdCardBackNote = note;
        }
        if (old?.Photo.SourcePageId is { } id
            && IdCardFront?.Photo.SourcePageId != id && IdCardBack?.Photo.SourcePageId != id)
        {
            _idCardSources.Remove(id);
            _idCardScanAreas.Remove(id);
        }
    }

    /// <summary>
    /// Turns the back a quarter turn clockwise when it lies the other way round from the front, and
    /// says so. Runs as the review opens after a scan, never after the user's own turns.
    /// </summary>
    private void MatchIdCardBackToFront()
    {
        IdCardTurnedNote = null;
        if (IdCardFront is not { } front || IdCardBack is not { } back
            || !IdCardLayout.BackNeedsTurn(IdCardTurnedSize(front.Photo), IdCardTurnedSize(back.Photo))) return;
        back.RotateClockwise();
        IdCardTurnedNote = IdCardLayout.BackTurnedMessage;
    }

    /// <summary>A side's pixel size as it lies now, after the user's turns.</summary>
    private static SizeD IdCardTurnedSize(DetectedPhoto photo) =>
        photo.RotationQuarterTurns % 2 == 0
            ? new SizeD(photo.Image.Width, photo.Image.Height)
            : new SizeD(photo.Image.Height, photo.Image.Width);

    /// <summary>Opens the review of the ID card's sides, once there is a front.</summary>
    private void OpenIdCardReview()
    {
        if (IdCardFront is null) return;
        ShowIdCardReview = true;
        _ = RefreshIdCardPreview();
        NotifyAll();
    }

    /// <summary>Hides the review with the sides kept; Scan at the review step opens it again.</summary>
    public void CloseIdCardReview()
    {
        ShowIdCardReview = false;
        NotifyAll();
    }

    /// <summary>Resolution of the page picture in the review.</summary>
    private const int IdCardPreviewDpi = 40;

    /// <summary>
    /// Draws the page the sides go on again (after a turn, a new crop, swapping the sides or another
    /// paper), small and off the UI thread, with what it holds and whether it is at real size. A
    /// picture overtaken by a newer one is dropped.
    /// </summary>
    public async Task RefreshIdCardPreview()
    {
        int revision = ++_idCardPreviewRevision;
        var paper = IdCardPaperSize;
        var paperInches = PaperSizes.Inches(paper)!.Value;
        if (IdCardFront is not { } front)
        {
            IdCardPreview = null;
            IdCardLayoutCaption = "";
            IdCardSizeWarning = null;
            IdCardTurnedNote = null;
            NotifyAll();
            return;
        }
        var frontPhoto = front.Photo;
        var backPhoto = IdCardBack?.Photo;
        int frontTurns = frontPhoto.RotationQuarterTurns, backTurns = backPhoto?.RotationQuarterTurns ?? 0;
        (BitmapSource Bitmap, IdCardLayoutResult Layout) result;
        try
        {
            result = await Task.Run(() =>
            {
                var f = IdCardSideOf(frontPhoto, frontTurns);
                var b = backPhoto is null ? null : IdCardSideOf(backPhoto, backTurns);
                var layout = CardScanner.Place(f.Inches, b?.Inches, paperInches);
                var page = CardScanner.ComposePreview(f, b, IdCardPreviewDpi, paperInches);
                return (WpfImageCodec.ToBitmapSource(page), layout);
            });
        }
        catch (Exception e)
        {
            if (revision != _idCardPreviewRevision) return;
            ErrorMessage = Loc.T("The page could not be drawn: {0}", e.Message);
            NotifyAll();
            return;
        }
        if (revision != _idCardPreviewRevision) return;
        IdCardPreview = result.Bitmap;
        IdCardLayoutCaption = IdCardLayout.Caption(paper, backPhoto is not null, result.Layout.ScaledToFit, result.Layout.BackOnOwnPage);
        IdCardSizeWarning = result.Layout.ScaledToFit ? IdCardLayout.NotRealSizeMessage : null;
        NotifyAll();
    }

    /// <summary>A side as it is saved: turned as the user turned it.</summary>
    private static IdCardSide IdCardSideOf(DetectedPhoto photo, int quarterTurns) =>
        new(quarterTurns == 0 ? photo.Image : ImagePipeline.Rotate(photo.Image, quarterTurns), photo.Dpi);

    /// <summary>The scan a side of the ID card was cut from (null once the sides are saved or discarded).</summary>
    public RgbaImage? IdCardSource(PageSide side) =>
        (side == PageSide.Front ? IdCardFront : IdCardBack)?.Photo.SourcePageId is { } id
        && _idCardSources.TryGetValue(id, out var image) ? image : null;

    /// <summary>Turns a side of the ID card 90° clockwise.</summary>
    public void RotateIdCardSide(PageSide side)
    {
        if (IsBusy || (side == PageSide.Front ? IdCardFront : IdCardBack) is not { } item) return;
        item.RotateClockwise();
        if (side == PageSide.Back) IdCardTurnedNote = null;
        _ = RefreshIdCardPreview();
        NotifyAll();
    }

    /// <summary>The front becomes the back and the back the front (scanned in the wrong order).</summary>
    public void SwapIdCardSides()
    {
        if (IsBusy || IdCardFront is null || IdCardBack is null) return;
        (IdCardFront, IdCardBack) = (IdCardBack, IdCardFront);
        (IdCardFrontNote, IdCardBackNote) = (IdCardBackNote, IdCardFrontNote);
        IdCardTurnedNote = null;
        StatusMessage = Loc.T("Front and back swapped.");
        _ = RefreshIdCardPreview();
        NotifyAll();
    }

    /// <summary>
    /// Scans a side of the ID card again, or the back after all: the review closes, the side goes
    /// and the steps go back to it. The other side stays.
    /// </summary>
    public void RetakeIdCardSide(PageSide side)
    {
        if (IsBusy || !IsIdCardFlow || Flow is null) return;
        Flow.Retake(IdCardSteps.StepId(side));
        SetIdCardSide(side, null, null);
        IdCardTurnedNote = null;
        ShowIdCardReview = false;
        IdCardPreview = null;
        _idCardPreviewRevision++;
        StatusMessage = Flow.Current?.Prompt ?? "";
        NotifyAll();
        // The only side held went: a scanner switch that waited for the card is made now.
        EndOfWork();
    }

    /// <summary>
    /// Manual crop correction of a side of the ID card: cut out again from its scan with a region
    /// the user adjusted (full-resolution pixels, top-left origin), turned straight, off the UI
    /// thread. The side keeps its turn. False when nothing changed (busy, the side scanned again,
    /// swapped or saved meanwhile, or nothing could be cut out). Saving waits for it.
    /// </summary>
    public Task<bool> RecropIdCardSide(PageSide side, DetectedPhotoRegion region)
    {
        if (IsBusy) return Task.FromResult(false);
        var item = side == PageSide.Front ? IdCardFront : IdCardBack;
        if (item is null || IdCardSource(side) is not { } source) return Task.FromResult(false);
        double diagonal = Math.Sqrt((double)source.Width * source.Width + (double)source.Height * source.Height);
        if (!(region.Size.Width >= 1 && region.Size.Height >= 1
              && region.Size.Width <= diagonal && region.Size.Height <= diagonal))
        {
            return Task.FromResult(false);
        }
        var edited = new DetectedPhotoRegion(region.Center, region.Size, region.AngleDegrees, region.Id);
        var previous = _recropChain;
        var task = Run();
        _recropChain = Settled(task);
        NotifyAll();
        return task;

        async Task<bool> Run()
        {
            await Settled(previous);
            StatusMessage = Loc.T("Updating crop…");
            NotifyAll();
            (RgbaImage, BitmapSource)? result;
            try
            {
                result = await Task.Run(() =>
                {
                    var image = FlatbedScanner.Extract(source, edited, deskew: true);
                    return image is null
                        ? ((RgbaImage, BitmapSource)?)null
                        : (image, WpfImageCodec.ToThumbnail(image, PhotoItem.ThumbnailMaxSide));
                });
            }
            catch (Exception e)
            {
                ErrorMessage = Loc.T("The crop could not be applied: {0}", e.Message);
                StatusMessage = Loc.T("Ready.");
                NotifyAll();
                return false;
            }
            if (!ReferenceEquals(side == PageSide.Front ? IdCardFront : IdCardBack, item)) return false;
            if (result is not { } r)
            {
                StatusMessage = Loc.T("That crop could not be cut out.");
                NotifyAll();
                return false;
            }
            SetIdCardSide(side, new PhotoItem(item.Photo.Recropped(edited, r.Item1), r.Item2), null);
            StatusMessage = Loc.T("Crop updated.");
            _ = RefreshIdCardPreview();
            NotifyAll();
            return true;
        }
    }

    /// <summary>The paper the ID card is laid out on (saved with the settings); the page is drawn again.</summary>
    public void SetIdCardPaper(IdCardPaper paper)
    {
        if (Settings.TaskOptions.IdCardPaper == paper) return;
        Settings.TaskOptions.IdCardPaper = paper;
        SettingsEdited();
        _ = RefreshIdCardPreview();
        NotifyAll();
    }

    /// <summary>Whether each side of the ID card is also saved as an image of its own (saved with the settings).</summary>
    public void SetIdCardSaveSidesAsImages(bool save)
    {
        if (Settings.TaskOptions.IdCardSaveSidesAsImages == save) return;
        Settings.TaskOptions.IdCardSaveSidesAsImages = save;
        SettingsEdited();
        NotifyAll();
    }

    /// <summary>
    /// Saves the ID card: both sides on one page at real size (<see cref="IdCardComposer"/>) on the
    /// paper chosen, two pages when they do not fit one, as a PDF or an image in the chosen format (a
    /// second page is a second file), and each side as an image of its own when asked for. All or nothing: a failed or cancelled save removes what it wrote, and the
    /// review stays open. Once saved, the sides and their scans are dropped from memory and the
    /// stage is cleared, and the steps start again.
    /// </summary>
    public Task SaveIdCard()
    {
        if (IdCardFront is null) return Task.CompletedTask;
        var s = Settings.Clone();
        // The card is drawn at its paper's real size; a page size would scale it.
        s.Output.PageSize = PdfPageSize.AsScanned;
        // The card is a picture: a PDF or an image, never a text format.
        var pageFormat = OutputFormats.PageFormat(s.Format);
        var paper = IdCardPaperSize;
        var paperInches = PaperSizes.Inches(paper)!.Value;
        return RunExclusive(async token =>
        {
            // A crop correction applied just before saving must be in the files.
            await Settled(_recropChain);
            if (IdCardFront is not { } frontItem) return;
            var frontPhoto = frontItem.Photo;
            var backPhoto = IdCardBack?.Photo;
            int frontTurns = frontPhoto.RotationQuarterTurns, backTurns = backPhoto?.RotationQuarterTurns ?? 0;
            StatusMessage = Loc.T("Saving the ID card…");
            NotifyAll();
            // The page at the scan's resolution, at most 600 dpi; each side's own image keeps the scan's.
            int dpi = IdCardComposer.PageDpi(frontPhoto.Dpi);
            // The sides are what they were scanned as, whatever the color mode is now.
            var pageMode = IdCardComposer.PageColorMode(frontPhoto.ColorMode, backPhoto?.ColorMode);
            var (front, back, pages) = await Task.Run(() =>
            {
                var f = IdCardSideOf(frontPhoto, frontTurns);
                var b = backPhoto is null ? null : IdCardSideOf(backPhoto, backTurns);
                return (f, b, CardScanner.Compose(f, b, dpi, paperInches));
            }, token);
            var saved = new List<string>();
            var failures = new PdfTextFailures();
            await WriteImagesRollingBack(saved, async () =>
            {
                if (pageFormat == OutputFormat.Pdf)
                {
                    // The password before the file is named, which takes the running number.
                    ProtectionFor(s);
                    saved.Add(await WritePdfAtomically(pages.Select(p => new ScannedPage(p, dpi, pageMode)).ToList(), s, await OutputPath(s, "pdf"), token, failures: failures));
                }
                else
                {
                    string path = await OutputPath(s, pageFormat.FileExtension());
                    saved.Add(await Task.Run(() => WpfImageCodec.SaveAsNew(pages[0], path, pageFormat, dpi, s.JpegQuality, pageMode), token));
                    if (pages.Count > 1)
                    {
                        string secondPath = NamingTemplate.UniquePath(Path.GetDirectoryName(path)!,
                                                                      IdCardComposer.PageFileBase(Path.GetFileNameWithoutExtension(saved[0])), pageFormat.FileExtension());
                        saved.Add(await Task.Run(() => WpfImageCodec.SaveAsNew(pages[1], secondPath, pageFormat, dpi, s.JpegQuality, pageMode), token));
                    }
                }
                if (!s.TaskOptions.IdCardSaveSidesAsImages) return;
                var sideFormat = OutputFormats.ImageFormatOrJpeg(s.Format);
                string folder = Path.GetDirectoryName(saved[0])!;
                string baseName = Path.GetFileNameWithoutExtension(saved[0]);
                foreach (var (side, image, mode) in back is null
                             ? new[] { (PageSide.Front, front, frontPhoto.ColorMode) }
                             : new[] { (PageSide.Front, front, frontPhoto.ColorMode), (PageSide.Back, back, backPhoto!.ColorMode) })
                {
                    token.ThrowIfCancellationRequested();
                    string sidePath = NamingTemplate.UniquePath(folder, IdCardComposer.SideFileBase(baseName, side),
                                                                sideFormat.FileExtension());
                    saved.Add(await Task.Run(() => WpfImageCodec.SaveAsNew(image.Image, sidePath, sideFormat, image.Dpi, s.JpegQuality, mode)));
                }
            });
            MarkSaved(saved);
            ClearIdCard(clearCanvas: true);
            ResetFlow();
            if (failures.Note is { } layerNote) ErrorMessage = layerNote;
            string? detail = pageFormat == OutputFormat.Pdf ? PdfDetail() : null;
            string name = Path.GetFileName(saved[0]);
            bool withSides = s.TaskOptions.IdCardSaveSidesAsImages;
            SetStatus((detail, withSides, pages.Count == 1) switch
                {
                    (not null, false, true) => Loc.T("Saved the ID card on one {0} page: {1} ({2})", paper.Label(), name, detail),
                    (not null, true, true) => Loc.T("Saved the ID card on one {0} page: {1} ({2}), and each side as an image", paper.Label(), name, detail),
                    (null, false, true) => Loc.T("Saved the ID card on one {0} page: {1}", paper.Label(), name),
                    (null, true, true) => Loc.T("Saved the ID card on one {0} page: {1}, and each side as an image", paper.Label(), name),
                    (not null, false, false) => Loc.T("Saved the ID card on two {0} pages: {1} ({2})", paper.Label(), name, detail),
                    (not null, true, false) => Loc.T("Saved the ID card on two {0} pages: {1} ({2}), and each side as an image", paper.Label(), name, detail),
                    (null, false, false) => Loc.T("Saved the ID card on two {0} pages: {1}", paper.Label(), name),
                    (null, true, false) => Loc.T("Saved the ID card on two {0} pages: {1}, and each side as an image", paper.Label(), name),
                },
                new(new StatusHead.Saved()));
            RunAfterSave(s.Output.AfterSave, saved);
        });
    }

    /// <summary>Drops the ID card's sides without saving them, and starts the steps again.</summary>
    public void DiscardIdCard()
    {
        if (IsBusy) return;
        ClearIdCard(clearCanvas: true);
        ResetFlow();
        StatusMessage = Loc.T("ID card discarded. Nothing of it was kept.");
        NotifyAll();
        EndOfWork();
    }

    /// <summary>
    /// Drops everything of the ID card from memory: its sides, the scans they came from, the review
    /// and its page and, with <paramref name="clearCanvas"/>, the preview and the last scan on the
    /// stage, which show the card too.
    /// </summary>
    private void ClearIdCard(bool clearCanvas)
    {
        IdCardFront = null;
        IdCardBack = null;
        IdCardFrontNote = null;
        IdCardBackNote = null;
        _idCardSources.Clear();
        _idCardScanAreas.Clear();
        ShowIdCardReview = false;
        IdCardPreview = null;
        IdCardLayoutCaption = "";
        IdCardSizeWarning = null;
        IdCardTurnedNote = null;
        _idCardPreviewRevision++;
        if (clearCanvas && (OverviewImage is not null || LastScanImage is not null))
        {
            OverviewImage = null;
            LastScanImage = null;
            SelectionRect = null;
            CanvasImageChanged();
        }
        // A scanner switch that waited for the card is made now, after whatever dropped it
        // (it may be in the middle of a switch already).
        if (_autoSwitchDeferred) _ = _dispatcher.BeginInvoke(new Action(EndOfWork));
    }

    private static string WithNotes(string message, IReadOnlyList<SettingsNote> notes) =>
        notes.Count == 0 ? message : $"{message} {string.Join(" ", notes.Select(n => n.Message))}";

    /// <summary>Says <paramref name="message"/> with what the short status line needs to know of it.</summary>
    private void SetStatus(string message, StatusDetail detail)
    {
        StatusMessage = message;
        StatusDetail = detail;
    }

    /// <summary>Says <paramref name="message"/> and the settings notes after it; the line keeps a short warning for each note.</summary>
    private void SetStatus(string message, IReadOnlyList<SettingsNote> notes, StatusHead? head = null) =>
        SetStatus(WithNotes(message, notes), new(head, notes.Select(n => n.Warning).ToList(), message));

    public void SaveCurrentAsPreset(string name)
    {
        string trimmed = name.Trim();
        if (trimmed.Length == 0) return;
        Presets.Add(new Preset(trimmed, Settings.Clone()));
        if (!_presetStore.Save([.. Presets])) ErrorMessage = Loc.T("The preset “{0}” could not be saved.", trimmed);
        NotifyAll();
    }

    public void DeletePreset(Guid id)
    {
        if (Presets.FirstOrDefault(p => p.Id == id) is { } preset) Presets.Remove(preset);
        _presetStore.Save([.. Presets]);
        NotifyAll();
    }

    /// <summary>Gives a preset a new name. False for a blank name or a preset that is gone.</summary>
    public bool RenamePreset(Guid id, string name)
    {
        string trimmed = name.Trim();
        int index = Presets.ToList().FindIndex(p => p.Id == id);
        if (trimmed.Length == 0 || index < 0) return false;
        ReplacePreset(index, new Preset { Id = id, Name = trimmed, Settings = Presets[index].Settings });
        return true;
    }

    /// <summary>Overwrites a preset's settings with the current ones, keeping its name. False for a preset that is gone.</summary>
    public bool UpdatePreset(Guid id)
    {
        int index = Presets.ToList().FindIndex(p => p.Id == id);
        if (index < 0) return false;
        var preset = Presets[index];
        if (ReplacePreset(index, new Preset { Id = id, Name = preset.Name, Settings = Settings.Clone() }))
        {
            SetStatus(Loc.T("Updated “{0}” with the current settings.", preset.Name), new StatusDetail());
        }
        return true;
    }

    // The list shows a name only when its item changes, so the row is swapped for a new one.
    private bool ReplacePreset(int index, Preset replacement)
    {
        Presets[index] = replacement;
        bool saved = _presetStore.Save([.. Presets]);
        if (!saved) ErrorMessage = Loc.T("The preset “{0}” could not be saved.", replacement.Name);
        NotifyAll();
        return saved;
    }

    // MARK: Live preview

    private void SetLastScan(RgbaImage preview)
    {
        // A new page replaces the overview; the area drawn on it still applies until cleared.
        OverviewImage = null;
        LastScanImage = preview;
        CanvasImageChanged();
    }

    /// <summary>The overview or last scan was replaced: re-render right away.</summary>
    private void CanvasImageChanged()
    {
        _canvasRevision++;
        RequestCanvasRender(debounce: false);
    }

    // A scanned page already carries the adjustments it was processed with; only the overview is adjusted live.
    private CanvasRenderKey CurrentRenderKey() => CanvasShowsScannedPage
        ? new(_canvasRevision, new AdjustmentSettings(), ColorMode.Color)
        : new(_canvasRevision, Settings.Adjustments.Clone(), Settings.ColorMode);

    /// <summary>
    /// Schedule a render of <see cref="CanvasImage"/>: the overview through the current adjustments, a scanned page as it is. Slider
    /// edits are debounced; only one render runs at a time and a result that a newer edit
    /// has superseded is dropped.
    /// </summary>
    private void RequestCanvasRender(bool debounce)
    {
        if (CanvasImage is null)
        {
            _renderTimer.Stop();
            _renderedKey = null;
            if (CanvasBitmap is not null)
            {
                CanvasBitmap = null;
                NotifyAll();
            }
            return;
        }
        if (_renderedKey == CurrentRenderKey() && !_renderInFlight)
        {
            _renderTimer.Stop();
            return;
        }
        _renderTimer.Stop();
        if (debounce) _renderTimer.Start();
        else StartCanvasRender();
    }

    private async void StartCanvasRender()
    {
        if (_renderInFlight)
        {
            _renderQueued = true;
            return;
        }
        if (CanvasImage is not { } baseImage) return;
        var key = CurrentRenderKey();
        if (key == _renderedKey) return;
        bool adjusts = !CanvasShowsScannedPage;
        _renderInFlight = true;
        BitmapSource? rendered = null;
        try
        {
            rendered = await Task.Run(() =>
            {
                var down = ScanHistory.MakePreview(baseImage, CanvasPreviewMaxSide);
                return WpfImageCodec.ToBitmapSource(adjusts ? PageScanner.Adjust(key.Adjustments, down, key.ColorMode, ImagePipeline.DefaultDpi) ?? down : down);
            });
        }
        catch
        {
            // A failed preview render just leaves the previous one up.
        }
        finally
        {
            _renderInFlight = false;
        }
        bool current = key == CurrentRenderKey() && ReferenceEquals(baseImage, CanvasImage);
        if (current && rendered is not null)
        {
            CanvasBitmap = rendered;
            _renderedKey = key;
            NotifyAll();
        }
        if (_renderQueued || !current)
        {
            _renderQueued = false;
            if (CanvasImage is null) RequestCanvasRender(debounce: false);
            else if (CurrentRenderKey() != _renderedKey && !_renderTimer.IsEnabled) StartCanvasRender();
        }
    }

    // MARK: Helpers

    private void RecordHistory(List<HistoryItem> items)
    {
        foreach (var item in items) _historyItems[item.Entry.Id] = item;
        ScanHistory.Record(_history, items.Select(i => i.Entry).ToList());
        var keep = _history.Select(e => e.Id).ToHashSet();
        foreach (var stale in _historyItems.Keys.Where(k => !keep.Contains(k)).ToList())
        {
            DeleteHistoryFile(_historyItems[stale]);
            _historyItems.Remove(stale);
        }
        History.Clear();
        foreach (var entry in _history) History.Add(_historyItems[entry.Id]);
    }

    private void MarkSaved(List<string> paths, bool appended = false)
    {
        _folderWatcher?.Skip(paths);
        DiscardRemoved();
        DiscardSaved();
        LastSavedPaths = paths;
        SavedRevision++;
        SavedBarPaths = paths.Count > 0 ? [.. paths] : null;
        SavedBarText = SavedSummary(paths);
        SavedBarKind = Settings.Intent == ScanIntent.Photo ? FileKind.Photo : IsReceiptFlow ? FileKind.Receipt : null;
        _savedByAppending = appended;
    }

    /// <summary>"Scan 3.pdf (412 KB)" for one file (the size for PDFs), "3 files in Scans" for several.</summary>
    private string SavedSummary(IReadOnlyList<string> paths)
    {
        if (paths.Count == 1)
        {
            bool pdf = Path.GetExtension(paths[0]).Equals(".pdf", StringComparison.OrdinalIgnoreCase);
            return pdf && PdfDetail() is { } detail
                ? Loc.T("{0} ({1})", Path.GetFileName(paths[0]), detail)
                : Path.GetFileName(paths[0]);
        }
        string folder = paths.Count > 0 ? Path.GetFileName(Path.GetDirectoryName(paths[0]) ?? "") : "";
        return folder.Length > 0
            ? Loc.Plural(paths.Count, "{0} file in {1}", "{0} files in {1}", folder)
            : Loc.Plural(paths.Count, "{0} file", "{0} files");
    }

    // MARK: Saved files: open, share, copy

    /// <summary>The main window's handle, for the share window and the Open with dialog; zero without one.</summary>
    private static IntPtr MainWindowHandle() =>
        Application.Current?.MainWindow is { } window ? new WindowInteropHelper(window).Handle : IntPtr.Zero;

    /// <summary>Hides the bar of the last save.</summary>
    public void DismissSavedBar()
    {
        if (SavedBarPaths is null) return;
        SavedBarPaths = null;
        NotifyAll();
    }

    /// <summary>The actions the bar offers for the last save's files.</summary>
    public IReadOnlyList<FileAction> SavedBarActions => OfferedFor(SavedBarPaths ?? []);

    /// <summary>
    /// The actions offered for these files: Lazy Print only when it is installed and can read them,
    /// Email only when a mail message can be started (otherwise it is the same window as Share), Send to phone only
    /// while a phone is paired.
    /// </summary>
    public IReadOnlyList<FileAction> OfferedFor(IReadOnlyList<string> paths) =>
        SaveActions.Offered(paths.Count, SaveActions.CanPrintWithLazyPrint(paths) && _fileActions.LazyPrintInstalled(), SendPhone is not null)
            .Where(a => a != FileAction.Email || _fileActions.SendProbe.CanCompose).ToList();

    /// <summary>
    /// Opens, shows, shares, emails or copies saved files (the Saved tab and the bar after a
    /// save). Nothing leaves the PC here: sharing and email open the share window, where the
    /// user picks where the files go. A file that is gone, or an action Windows refuses, is
    /// reported in the InfoBar. Open and Open with use the first file. Returns whether the
    /// action was carried out.
    /// </summary>
    public bool RunFileAction(FileAction action, IReadOnlyList<string> paths)
    {
        if (paths.Count == 0) return false;
        var missing = paths.Where(path => !File.Exists(path)).ToList();
        if (missing.Count > 0)
        {
            ErrorMessage = missing.Count == 1
                ? Loc.T("{0} is no longer in its folder. It may have been moved, renamed or deleted.", Path.GetFileName(missing[0]))
                : Loc.Plural(missing.Count,
                    "{0} of the files is no longer in its folder. It may have been moved, renamed or deleted.",
                    "{0} of the files are no longer in their folder. They may have been moved, renamed or deleted.");
            // The Saved list drops the rows that are gone.
            SavedRevision++;
            NotifyAll();
            return false;
        }
        if (action == FileAction.SendToPhone)
        {
            bool sent = SendToPhone(paths);
            NotifyAll();
            return sent;
        }
        if (action is FileAction.Share or FileAction.Email && HoldsBackLargeSend(action, paths)) return false;
        try
        {
            switch (action)
            {
                case FileAction.Open:
                    _fileActions.Open(paths[0]);
                    break;
                case FileAction.OpenWith:
                    _fileActions.OpenWith(paths[0]);
                    break;
                case FileAction.Reveal:
                    _fileActions.Reveal(paths);
                    break;
                case FileAction.Share:
                    Send(SaveActions.ShareRoute(_fileActions.SendProbe), paths);
                    break;
                case FileAction.Email:
                    Send(SaveActions.EmailRoute(_fileActions.SendProbe), paths);
                    break;
                case FileAction.LazyPrint:
                    _fileActions.OpenInLazyPrint(paths);
                    break;
                case FileAction.Copy:
                    var content = SaveActions.ClipboardContentFor(paths);
                    _fileActions.Copy(content);
                    StatusMessage = paths.Count == 1
                        ? Loc.T(content.ImageFile is null ? "Copied {0} to the clipboard." : "Copied {0} and its picture to the clipboard.",
                            Path.GetFileName(paths[0]))
                        : Loc.Plural(paths.Count, "Copied {0} file to the clipboard.", "Copied {0} files to the clipboard.");
                    break;
            }
        }
        catch (Exception e)
        {
            ErrorMessage = Loc.T("{0} did not work: {1}", action.Label().TrimEnd('…'), FileActionErrors.Describe(e));
            NotifyAll();
            return false;
        }
        NotifyAll();
        return true;
    }

    /// <summary>
    /// Asks about a share or an email of files over the limit. True when it is not to go on now: cancelled, or Save
    /// smaller was chosen and takes over once the save in progress has ended.
    /// </summary>
    private bool HoldsBackLargeSend(FileAction action, IReadOnlyList<string> paths)
    {
        long bytes = paths.Sum(path => new FileInfo(path).Length);
        if (bytes <= SaveActions.LargeAttachmentBytes || AskLargeSend is not { } ask) return false;
        switch (ask(paths.Count, bytes, CanSaveSmaller(paths)))
        {
            case LargeSendChoice.SaveSmaller:
                _ = SaveSmaller(action);
                return true;
            case LargeSendChoice.SendAnyway:
                return false;
            default:
                return true;
        }
    }

    private void Send(SendRoute route, IReadOnlyList<string> paths)
    {
        switch (route)
        {
            case SendRoute.Compose:
                _fileActions.ComposeEmail(paths);
                break;
            case SendRoute.ShareSheet:
                _fileActions.Share(paths, SaveActions.ShareTitle(paths));
                break;
            case SendRoute.ShowInFolder:
                _fileActions.Reveal(paths);
                StatusMessage = SaveActions.ShowInFolderMessage;
                break;
        }
    }

    /// <summary>
    /// The after-save action of the settings the files were saved with, once a save has
    /// finished (never after a cancelled or partial one). A refusal is reported; the save stands.
    /// </summary>
    private void RunAfterSave(AfterSaveAction action, IReadOnlyList<string> saved)
    {
        if (SaveActions.Plan(action, saved) is { } step) RunFileAction(step.FileAction, step.Paths);
    }

    private void NoDevice()
    {
        if (SelectedDeviceId is not { } id)
        {
            ErrorMessage = Loc.T("No scanner selected. Choose one under Scanners (or the Demo Scanner).");
        }
        else
        {
            string name = DeviceGroups.SelectMany(g => g.Members).FirstOrDefault(d => d.Id == id)?.Name ?? Loc.T("the scanner");
            ErrorMessage = Loc.T("Not connected to {0}. Turn it on and choose it in the list again, or pick another scanner.", name);
            ErrorSuggestsTroubleshooter = true;
        }
        NotifyAll();
    }

    /// <summary>Long side of the in-memory preview of a spooled page.</summary>
    private const int SpoolPreviewMaxSide = 1600;

    /// <summary>
    /// Write each full-resolution page to a spool PNG and return queue entries that carry
    /// only a preview in memory. A page whose spill fails is kept fully in memory instead. The
    /// page as scanned, kept by crop and straighten, gets a spool file of its own (and keeps its
    /// pixels in memory when that fails), so one click can show it. A page that has its file already is kept as it is.
    /// </summary>
    private static List<ScannedPage> SpoolPages(List<ScannedPage> pages, string spoolDirectory)
    {
        Directory.CreateDirectory(spoolDirectory);
        return pages.Select(page =>
        {
            if (page.FilePath is not null) return page;
            string path = Path.Combine(spoolDirectory, $"{page.Id}.png");
            try
            {
                WpfImageCodec.Save(page.Image, path, OutputFormat.Png, page.Dpi, 1.0);
            }
            catch
            {
                return page;
            }
            var preview = ScanHistory.MakePreview(page.Image, SpoolPreviewMaxSide);
            var spooled = page.WithImage(preview, filePath: path, fullPixelSize: new SizeD(page.Image.Width, page.Image.Height));
            if (page.Alternate is { Image: { } other })
            {
                string otherPath = Path.Combine(spoolDirectory, $"{page.Id}-other.png");
                try
                {
                    WpfImageCodec.Save(other, otherPath, OutputFormat.Png, page.Dpi, 1.0);
                    spooled = spooled.WithAlternate(new PageVersion(null, otherPath, new SizeD(other.Width, other.Height)));
                }
                catch
                {
                    // Kept in memory: the page can still be shown as scanned.
                }
            }
            return spooled;
        }).ToList();
    }

    /// <summary>
    /// The recognized text of a PDF's pages, collected while the PDF is written for the text file
    /// beside it (<see cref="OutputOptions.AlsoSaveText"/>), so OCR reads each page once.
    /// </summary>
    private sealed class PdfText
    {
        public List<OcrPage> Pages { get; } = [];
        /// <summary>The OCR error of the first page whose text could not be read; no text file is written then.</summary>
        public string? Problem { get; set; }
    }

    /// <summary>The language chosen for OCR as the list the recognizer takes, or null for Automatic.</summary>
    private static IReadOnlyList<string>? OcrLanguages(ScanSettings s) =>
        s.OcrLanguage.Length == 0 ? null : [s.OcrLanguage];

    /// <summary>Says so in the status line when Searchable PDF is switched on and no text recognizer is installed.</summary>
    public void WarnIfNoTextRecognizer()
    {
        if (Windows.Media.Ocr.OcrEngine.AvailableRecognizerLanguages.Count > 0) return;
        StatusMessage = Loc.T("No text recognizer is installed, so a searchable PDF would have no text. Add a language in Settings → Time & Language → Language.");
        NotifyAll();
    }

    /// <summary>
    /// The pages of a searchable PDF whose text could not be read, so they were saved without a text
    /// layer: how many, and the first reason. Filled while the PDF is written, read after it.
    /// </summary>
    private sealed class PdfTextFailures
    {
        private int _count;
        private string? _reason;

        public void Add(Exception error)
        {
            _count++;
            _reason ??= error.Message;
        }

        /// <summary>What the user reads after the save when some pages lost their text; null when every page was read.</summary>
        public string? Note => _count > 0 ? TextExport.LayerLost(_count, _reason ?? "") : null;
    }

    /// <summary>
    /// OCR (when searchable, or when <paramref name="text"/> collects the text; never when the lines
    /// were read beforehand, <paramref name="knownLines"/>, one per page) + JPEG-encode each
    /// page as the PDF size plans it, then write the PDF through
    /// PdfBuilder.WriteNewFile, which builds it under a hidden temp name and moves it into
    /// place — a failed, interrupted or cancelled build never leaves a truncated PDF at the
    /// destination, and an existing file is never replaced. The token is checked before
    /// every page and passed to the writer. Returns the path written.
    /// </summary>
    private async Task<string> WritePdfAtomically(List<ScannedPage> pages, ScanSettings s, string path,
                                                  CancellationToken token, PdfText? text = null,
                                                  IReadOnlyList<IReadOnlyList<OcrLine>?>? knownLines = null,
                                                  PdfTextFailures? failures = null)
    {
        // A protected PDF's password is asked for before any page is read or written.
        var protection = ProtectionFor(s);
        await Task.Run(() => PdfBuilder.CheckWritable(path), token);
        string written;
        PdfWriteOptions options;
        string encoded = NewEncodedFolder();
        try
        {
            var inputs = await PdfPageInputs(pages, s, token, encoded, text, knownLines, failures);

            Progress = null;
            StatusMessage = Loc.T("Writing PDF…");
            NotifyAll();
            // Protected with the password when that option is on, else PDF/A when the archival option
            // is; titled with the file's name (WriteNewFile retitles the file when it has to take
            // another free name).
            options = PdfWriteOptions.For(s.Output, Path.GetFileNameWithoutExtension(path), protection);
            int writing = 0;
            written = await Task.Run(() => PdfBuilder.WriteNewFile(inputs, path, message =>
                _dispatcher.BeginInvoke(() =>
                {
                    if (IsBusy) ShowPageProgress(message, writing++, inputs.Count);
                }), token, options), token);
        }
        finally
        {
            DeleteEncodedFolder(encoded);
        }
        LastPdfProtected = options.IsProtected;
        try { LastPdfBytes = new FileInfo(written).Length; }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { LastPdfBytes = null; }
        return written;
    }

    /// <summary>
    /// The pages as a PDF stores them (<see cref="WritePdfAtomically"/>, and pages added to an
    /// existing PDF): each one read at full resolution with its rotation, read by OCR when the
    /// text layer or <paramref name="text"/> asks for it (unless <paramref name="knownLines"/> were
    /// read beforehand), and encoded as the PDF size plans it (JPEG, or G4 for black &amp; white).
    /// Each encoded page goes to a file in <paramref name="encodedFolder"/> and is read back when the
    /// page is written, so only the recognized lines of the whole document are held in memory.
    /// </summary>
    private async Task<List<PdfPageInput>> PdfPageInputs(List<ScannedPage> pages, ScanSettings s, CancellationToken token,
                                                         string encodedFolder,
                                                         PdfText? text = null,
                                                         IReadOnlyList<IReadOnlyList<OcrLine>?>? knownLines = null,
                                                         PdfTextFailures? failures = null)
    {
        var inputs = new List<PdfPageInput>();
        for (int i = 0; i < pages.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var page = pages[i];
            // Spilled pages hold only a preview in memory — reload the full-resolution
            // pixels one page at a time; PreparePage applies the page's rotation.
            var prepared = await Task.Run(() => PdfBuilder.PreparePage(page, SpoolImage(page), i + 1), token);
            var image = prepared.Image;
            bool reads = knownLines is null && (s.PdfSearchable || text is { Problem: null });
            ShowPageProgress(reads ? Loc.T("OCR page {0} of {1}…", i + 1, pages.Count)
                                   : Loc.T("Preparing page {0} of {1}…", i + 1, pages.Count), i, pages.Count);
            IReadOnlyList<OcrLine>? lines = null;
            if (knownLines is not null)
            {
                // Read beforehand (the receipts' one OCR pass per save): no OCR here.
                lines = i < knownLines.Count ? knownLines[i] : null;
            }
            else if (reads)
            {
                // If OCR fails for a page, the PDF is still produced without a text layer (and
                // without the text file beside it).
                try { lines = await RecognizeKept(page, image, s, token); }
                catch (OperationCanceledException) { throw; }
                catch (Exception e)
                {
                    lines = null;
                    if (text is not null) text.Problem ??= e.Message;
                    if (s.PdfSearchable) failures?.Add(e);
                }
                if (lines is not null && text is { Problem: null })
                {
                    text.Pages.Add(OcrPage.Of(lines, prepared.PixelWidth, prepared.PixelHeight, page.Dpi));
                }
            }
            // The PDF size decides how the page is stored (PdfImageEncoding): OCR above has
            // read the full pixels; the stored image may be downsampled and gray, and a black &
            // white page is CCITT G4, a color page at the smaller sizes a text mask over a low-resolution
            // background. The page keeps its physical size either way.
            PdfImageData stored = await Task.Run(() =>
            {
                int imageDpi = PdfImageEncoding.EffectiveDpi(image.Width, prepared.PixelWidth, page.Dpi);
                string file = Path.Combine(encodedFolder, (i + 1).ToString(CultureInfo.InvariantCulture));
                if (PdfImageEncoding.SplitPage(image, imageDpi, page.ColorMode, s.Output.PdfSize) is { } mixed)
                {
                    File.WriteAllBytes(file, WpfImageCodec.EncodeBackground(mixed.Split.Background, s.Output.PdfSize));
                    File.WriteAllBytes(file + "-mask", mixed.G4);
                    return new PdfMixedImage(file, new PdfCcittImage(file + "-mask", mixed.Split.Width, mixed.Split.Height));
                }
                var plan = PdfImageEncoding.Plan(page.ColorMode, imageDpi, s.Output.PdfSize, image);
                var pixels = PdfImageEncoding.Downsample(image, imageDpi, plan);
                if (plan.IsBilevel)
                {
                    File.WriteAllBytes(file, CcittG4Encoder.Encode(pixels));
                    return (PdfImageData)new PdfCcittImage(file, pixels.Width, pixels.Height);
                }
                File.WriteAllBytes(file, WpfImageCodec.EncodeJpeg(pixels, plan.TargetDpi, plan.Quality, plan.IsGray));
                return new PdfJpegImage(file);
            }, token);
            inputs.Add(new PdfPageInput(stored, prepared.PixelWidth, prepared.PixelHeight, page.Dpi,
                                        s.PdfSearchable ? lines : null));
        }
        return inputs;
    }

    /// <summary>A new folder under the spool for the encoded pages of one save (<see cref="PdfPageInputs"/>).</summary>
    private string NewEncodedFolder()
    {
        string folder = Path.Combine(_spool.Directory, "encoded-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    private static void DeleteEncodedFolder(string folder)
    {
        try { Directory.Delete(folder, recursive: true); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* swept with the spool folder */ }
    }

    /// <summary>
    /// The password the PDFs of this save are protected with: null when the option is off; else
    /// the one given earlier in this save, or asked for now (<see cref="AskPdfPassword"/>). No
    /// answer throws <see cref="PasswordNotGivenException"/>, a cancellation: nothing is saved
    /// unprotected. Kept nowhere but here, and wiped when the save ends (<see cref="ForgetPdfPassword"/>).
    /// </summary>
    private PdfProtection? ProtectionFor(ScanSettings s)
    {
        if (!s.Output.Protect) return null;
        if (_savePassword is { } given) return given;
        _savePassword = AskPdfPassword?.Invoke() ?? throw new PasswordNotGivenException();
        return _savePassword;
    }

    /// <summary>Wipes the password of the save that just ended.</summary>
    private void ForgetPdfPassword()
    {
        _savePassword?.Dispose();
        _savePassword = null;
    }

    /// <summary>A save that needed a password got none: handled as a cancellation, with its own message.</summary>
    private sealed class PasswordNotGivenException() : OperationCanceledException(PdfProtection.NotSavedMessage);

    /// <summary>
    /// The text file beside a PDF just saved, with the PDF's name (the next free one when that is
    /// taken). Returns its path; null when the text could not be read or written, which
    /// <see cref="ErrorMessage"/> then says: the PDF is saved either way.
    /// </summary>
    private async Task<string?> WriteTextBeside(string pdfPath, PdfText text)
    {
        if (text.Problem is { } problem)
        {
            ErrorMessage = TextExport.SidecarFailed(problem);
            return null;
        }
        try
        {
            byte[] bytes = TextExport.Encode(text.Pages);
            return await Task.Run(() => TextExport.WriteNewFile(bytes, Path.ChangeExtension(pdfPath, "txt")));
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or ScanException { Kind: ScanErrorKind.ExportFailed })
        {
            ErrorMessage = TextExport.SidecarFailed(SavePlan.FailureReason(e.Message));
            return null;
        }
    }

    /// <summary>
    /// Reads the text of every page with OCR, on full-resolution pixels with the page's rotation,
    /// and writes it as a Word document or a text file (<paramref name="format"/>) under a hidden
    /// temporary name moved into place without replacing a file. A page whose text cannot be read
    /// fails the save, saying why (a missing OCR language names the setting to add one).
    /// A Word document shows each page's picture before its text when <see cref="OutputOptions.WordPageImages"/>
    /// is on, stored as <see cref="OutputOptions.PdfSize"/> stores a PDF page. A Word document
    /// past <see cref="DocxWriter.MaxPackageBytes"/> fails the save with <see cref="DocxWriter.TooLargeMessage"/>.
    /// Returns the path written and whether any text was found.
    /// </summary>
    private async Task<(string Path, bool HasText)> WriteTextDocument(List<ScannedPage> pages, OutputFormat format,
                                                                     string path, ScanSettings s, CancellationToken token)
    {
        bool withPictures = format == OutputFormat.Word && s.Output.WordPageImages;
        var size = s.Output.PdfSize;
        var ocrPages = new List<OcrPage>();
        var pictures = new List<DocxPicture?>();
        long pictureBytes = 0;
        for (int i = 0; i < pages.Count; i++)
        {
            token.ThrowIfCancellationRequested();
            var page = pages[i];
            var prepared = await Task.Run(() => PdfBuilder.PreparePage(page, SpoolImage(page), i + 1), token);
            SetStatus(Loc.T("Reading the text of page {0} of {1}…", i + 1, pages.Count), new(new StatusHead.ReadingPage(i + 1, pages.Count)));
            NotifyAll();
            ocrPages.Add(OcrPage.Of(await RecognizeForText(page, prepared.Image, s, token),
                                    prepared.PixelWidth, prepared.PixelHeight, page.Dpi));
            if (withPictures)
            {
                // OCR above has read the full pixels; the picture is stored as the PDF size plans it.
                var picture = await Task.Run(() => WpfImageCodec.EncodeDocxPicture(
                    prepared.Image, PdfImageEncoding.EffectiveDpi(prepared.Image.Width, prepared.PixelWidth, page.Dpi),
                    page.ColorMode, size), token);
                pictures.Add(picture);
                // Stop as soon as the pictures alone are past the limit, not after reading every page.
                pictureBytes += picture?.Data.LongLength ?? 0;
                if (pictureBytes > DocxWriter.MaxPackageBytes) throw new IOException(DocxWriter.TooLargeMessage);
            }
        }
        StatusMessage = format == OutputFormat.Word ? Loc.T("Writing the Word document…") : Loc.T("Writing the text file…");
        NotifyAll();
        byte[] bytes = await Task.Run(() =>
        {
            if (format != OutputFormat.Word) return TextExport.Encode(ocrPages);
            if (DocxWriter.PackageSize(ocrPages, pictures) > DocxWriter.MaxPackageBytes) throw new IOException(DocxWriter.TooLargeMessage);
            return DocxWriter.Make(ocrPages, pictures);
        }, token);
        string written = await Task.Run(() => TextExport.WriteNewFile(bytes, path), token);
        return (written, TextExport.HasText(ocrPages));
    }

    /// <summary>
    /// The lines of <paramref name="page"/> (<paramref name="image"/> is its pixels as prepared): the ones
    /// kept from an earlier read, else read now and kept, so a cancelled or failed save leaves the
    /// pages it did read for the next one. Cancel stops waiting at once (the recognizer has no
    /// cancellation of its own; its late result is simply ignored).
    /// </summary>
    private async Task<IReadOnlyList<OcrLine>> RecognizeKept(ScannedPage page, RgbaImage image, ScanSettings s, CancellationToken token)
    {
        if (_ocrLines.Get(page, s.OcrLanguage) is { } kept) return kept;
        var lines = await _ocrService.RecognizeLinesAsync(image, OcrLanguages(s)).WaitAsync(token);
        _ocrLines.Store(page, s.OcrLanguage, lines);
        return lines;
    }

    /// <summary>
    /// The lines OCR finds on <paramref name="image"/>, for text the user asked for: a failure is an
    /// error that says why (not a scanner failure, so the troubleshooter does not record it).
    /// </summary>
    private async Task<IReadOnlyList<OcrLine>> RecognizeForText(ScannedPage page, RgbaImage image, ScanSettings s, CancellationToken token)
    {
        try
        {
            return await RecognizeKept(page, image, s, token);
        }
        catch (OperationCanceledException)
        {
            throw;
        }
        catch (Exception e)
        {
            throw new TextUnreadableException(TextExport.RecognitionFailed(e.Message), e);
        }
    }

    /// <summary>
    /// The text of a page could not be read (<see cref="RecognizeForText"/>); the OCR error is the
    /// inner exception. Told apart from a file that could not be written, which has other advice.
    /// </summary>
    private sealed class TextUnreadableException(string message, Exception inner)
        : InvalidOperationException(message, inner);

    /// <summary>
    /// Copy Text on a page in the queue: reads its text with OCR (full resolution, as turned) and
    /// puts it on the clipboard, a blank line between paragraphs.
    /// </summary>
    public Task CopyPageText(Guid id)
    {
        if (IsBusy || IndexOfPage(id) < 0) return Task.CompletedTask;
        return RunExclusive(async token =>
        {
            // A turn clicked just before must be in the text's reading order.
            await Settled(_pageRotateChain);
            int index = IndexOfPage(id);
            if (index < 0) return;
            var page = ScannedPages[index].Page;
            SetStatus(Loc.T("Reading the text of page {0}…", index + 1), new(new StatusHead.ReadingPage(index + 1, null)));
            NotifyAll();
            var prepared = await Task.Run(() => PdfBuilder.PreparePage(page, SpoolImage(page), index + 1), token);
            var lines = await RecognizeForText(page, prepared.Image, Settings, token);
            string text = OcrText.PageText(OcrPage.Of(lines, prepared.PixelWidth, prepared.PixelHeight, page.Dpi));
            if (text.Length > 0)
            {
                try
                {
                    _fileActions.CopyText(text.ReplaceLineEndings("\r\n"));
                }
                catch (Exception e) when (e is not OperationCanceledException)
                {
                    throw new InvalidOperationException(Loc.T("Copy did not work: {0}", e.Message), e);
                }
            }
            StatusMessage = TextExport.CopiedMessage(index + 1, text.Length > 0);
        });
    }

    /// <summary>
    /// "412 KB" for the PDF just saved, "412 KB, password-protected" when it is protected; without a
    /// known size, "password-protected" or null: what the status puts in brackets after its name.
    /// </summary>
    private string? PdfDetail() => PdfNote(LastPdfBytes is { } bytes ? SavedFiles.SizeText(bytes) : null, LastPdfProtected);

    /// <summary>
    /// What is said in brackets after saved PDFs: their size and "password-protected" when they are
    /// ("412 KB, password-protected"); null when there is neither.
    /// </summary>
    private static string? PdfNote(string? size, bool isProtected) =>
        (size, isProtected) switch
        {
            (null, false) => null,
            (null, true) => ProtectedNote,
            (_, false) => size,
            _ => Loc.T("{0}, password-protected", size),
        };

    private static string ProtectedNote => Loc.T("password-protected");

    /// <summary>
    /// The full-resolution UNROTATED pixels from the page's spill file, or null when the page
    /// was never spooled or the file is unreadable (PdfBuilder.PreparePage refuses the latter).
    /// </summary>
    private static RgbaImage? SpoolImage(ScannedPage page)
    {
        if (page.FilePath is null) return null;
        try
        {
            return WpfImageCodec.Load(page.FilePath);
        }
        catch
        {
            return null;
        }
    }

    private static void DeleteSpoolFiles(IEnumerable<ScannedPage> pages)
    {
        foreach (var page in pages)
        {
            foreach (var path in new[] { page.FilePath, page.Alternate?.FilePath })
            {
                if (path is null) continue;
                try { File.Delete(path); } catch { /* best effort */ }
            }
        }
    }

    /// <summary>The counter's last value, without taking the next one (0 when none was taken yet).</summary>
    private int PeekCounter()
    {
        string counterPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Lazy Scan", "counter.txt");
        try
        {
            return File.Exists(counterPath) ? int.Parse(File.ReadAllText(counterPath).Trim()) : _counterFallback;
        }
        catch
        {
            return _counterFallback;
        }
    }

    /// <summary>The running number and time shared by every file of one save.</summary>
    private sealed record SaveStamp(int Counter, DateTime Date);

    /// <summary>The stamp the next save would use; nothing is stored until <see cref="Commit"/>.</summary>
    private SaveStamp NextStamp() => new(PeekCounter() + 1, DateTime.Now);

    /// <summary>Keeps the stamp's running number, once the files of its save were written.</summary>
    private void Commit(SaveStamp stamp)
    {
        // The macOS app keeps the counter in UserDefaults; here a tiny file next to the
        // presets serves the same purpose.
        string counterPath = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData),
            "Lazy Scan", "counter.txt");
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(counterPath)!);
            File.WriteAllText(counterPath, stamp.Counter.ToString());
        }
        catch
        {
            _counterFallback = stamp.Counter;
        }
    }

    /// <summary>
    /// A free file name in the snapshot's destination folder. It is only a proposal: the
    /// writers move into place without replacing and pick the next free name if another
    /// file took this one meanwhile. A save of several files passes one <paramref name="stamp"/> for
    /// all of them and commits it after they are written; without one the running number is taken at once.
    /// </summary>
    private Task<string> OutputPath(ScanSettings s, string fileExtension, int? index = null, DocumentDate? documentDate = null,
                                    string? label = null, string? name = null, SaveStamp? stamp = null) => Task.Run(() =>
    {
        // On a network folder these calls can block for the network timeout.
        string dir = s.ResolveDestination();
        try { Directory.CreateDirectory(dir); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw ScanException.ExportFailed(SaveErrors.Describe(e, dir));
        }
        // A typed name is the whole file name: no template and no running number.
        var used = name is null ? stamp ?? NextStamp() : null;
        if (name is null && stamp is null) Commit(used!);
        string baseName = name is not null
            ? new NamingTemplate("{label}").BaseFilename(new NamingContext(0, DateTime.Now, s.Intent) { Label = name })
            : new NamingTemplate(s.NamingTemplate)
                .BaseFilename(new NamingContext(used!.Counter, used.Date, s.Intent)
                {
                    Index = index,
                    Task = TaskCatalog.Infer(s),
                    DocumentDate = documentDate,
                    Label = label,
                });
        baseName = NamingTemplate.FitToPathLength(dir, baseName, fileExtension);
        string path = NamingTemplate.UniquePath(dir, baseName, fileExtension);
        string folder = Path.GetDirectoryName(path)!;
        try { Directory.CreateDirectory(folder); }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            throw ScanException.ExportFailed(SaveErrors.Describe(e, folder));
        }
        return path;
    });

    private static bool IsCancellation(Exception e) =>
        e is OperationCanceledException || e is ScanException { Kind: ScanErrorKind.Cancelled };

    /// <summary>
    /// Run one long operation at a time; surface errors; manage busy state. The operation
    /// receives a token that Cancel trips; it must check it between heavy work units. The
    /// returned task never faults.
    /// </summary>
    private Task RunExclusive(Func<CancellationToken, Task> operation)
    {
        if (IsBusy) return Task.CompletedTask;
        StopScanAgain();
        _currentOperation = RunExclusiveCore(operation);
        return _currentOperation;
    }

    private async Task RunExclusiveCore(Func<CancellationToken, Task> operation)
    {
        IsBusy = true;
        ShowPreview();
        using var cts = new CancellationTokenSource();
        _operationCts = cts;
        NotifyAll();
        // The state belongs to this thread; the awaits below resume on the UI thread, so the reset runs there too.
        SetThreadExecutionState(EsContinuous | EsSystemRequired);
        try
        {
            await operation(cts.Token);
        }
        catch (PasswordNotGivenException)
        {
            StatusMessage = PdfProtection.NotSavedMessage;
        }
        catch (Exception e) when (IsCancellation(e))
        {
            StatusMessage = Loc.T("Cancelled.");
        }
        catch (Exception e) when (_heldCopy is { } held && ReferenceEquals(held.Failure, e))
        {
            ErrorMessage = held.FromQueue ? e.Message : $"{e.Message} {Loc.T("The copy is still here.")}";
            ErrorAboutCopy = true;
            StatusMessage = Loc.T("Could not print.");
        }
        catch (Exception e)
        {
            ErrorMessage = e.Message;
            StatusMessage = Loc.T("Ready.");
            // A scan the scanner refused (busy, offline, ...) is what the troubleshooter explains.
            if (e is ScanException && _session is { } session) RecordFailure(session.Info.Name, e);
        }
        finally
        {
            SetThreadExecutionState(EsContinuous);
            ForgetPdfPassword();
        }
        _operationCts = null;
        Progress = null;
        IsBusy = false;
        NotifyAll();
        EndOfWork();
    }

    private const uint EsContinuous = 0x80000000;
    private const uint EsSystemRequired = 0x00000001;

    [DllImport("kernel32.dll", ExactSpelling = true)]
    private static extern uint SetThreadExecutionState(uint flags);
}
