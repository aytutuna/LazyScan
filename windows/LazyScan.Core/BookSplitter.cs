using System.Globalization;

namespace LazyScan.Core;

// Twin of Sources/LazyScanKit/Pipeline/BookSplitter.swift: same constants, same steps.

/// <summary>Which way the gutter of an open book runs across a scan (<see cref="GutterResult"/>).</summary>
public enum GutterAxis
{
    /// <summary>Up and down the scan: the two pages lie side by side.</summary>
    Vertical,
    /// <summary>Across the scan: the two pages lie one above the other (the book lay sideways on the glass).</summary>
    Horizontal,
}

/// <summary>What showed where the gutter is.</summary>
public enum GutterKind
{
    /// <summary>The dark shadow along the spine, where the pages curve away from the glass.</summary>
    Shadow,
    /// <summary>The blank inner margins of the two pages, between their text.</summary>
    Margin,
    /// <summary>The user placed the cut.</summary>
    Manual,
}

/// <summary>Where a spread is cut into its two pages.</summary>
/// <param name="Axis">Which way the cut runs.</param>
/// <param name="Position">
/// Where the scan is cut, in its pixels from its left edge (<see cref="GutterAxis.Vertical"/>) or its top
/// edge (<see cref="GutterAxis.Horizontal"/>): one page is the pixels before it, the other the pixels
/// from it on. Between 1 and the length of the axis less 1.
/// </param>
/// <param name="Confidence">
/// How clear the gutter is: the depth of the shadow (its darkening, 0...1), or the length of the blank
/// margin as a share of the axis; 1 for a cut placed by the user.
/// </param>
/// <param name="Kind">What showed it.</param>
public sealed record GutterResult(GutterAxis Axis, int Position, double Confidence, GutterKind Kind)
{
    /// <summary>The cut's place along its axis on a scan <paramref name="width"/> × <paramref name="height"/>, 0...1.</summary>
    public double Fraction(int width, int height) =>
        (double)Position / Math.Max(1, Axis == GutterAxis.Vertical ? width : height);
}

/// <summary>
/// A page cut from a spread (<see cref="ScannedPage.Spread"/>; in memory only, never saved): the spread
/// it was cut from, which part of the scan it is, and where the scan was cut. Unsplitting and
/// splitting again start from the spread.
/// </summary>
/// <param name="SpreadId">The spread: the id of the page as scanned.</param>
/// <param name="Part">
/// 0 for the part before the cut (left, or top), 1 for the part after it (right, or bottom); null when
/// the spread was not split and the page is the whole spread.
/// </param>
/// <param name="Gutter">Where the spread was cut; null when it was not.</param>
/// <param name="Left">
/// Whether the page is the spread's left page, as worked out when the spread was cut
/// (<see cref="PageProcessor.ProcessSpread"/>): the page first in reading order then, or the other one
/// for a book read from right to left. Null when not recorded: then the part before the cut is the left
/// page (<see cref="IsLeft"/>).
/// </param>
public sealed record SpreadPart(Guid SpreadId, int? Part, GutterResult? Gutter, bool? Left = null)
{
    /// <summary>The page is a whole spread: it was not split (the spine was not found, or the user joined it).</summary>
    public bool IsWhole => Part is null;

    /// <summary>The page is the spread's left page (<see cref="Left"/>); it keeps its side wherever it is moved in the queue.</summary>
    public bool IsLeft => Left ?? Part == 0;
}

/// <summary>Where a spread is cut when it is scanned (<see cref="TaskOptions.BookCutAt"/>). Stored by its camelCase name.</summary>
public enum BookCutAt
{
    /// <summary>At the gutter found (<see cref="BookScanner.FindGutter"/>); at the middle when none is clear.</summary>
    Automatic,
    /// <summary>At the middle, without looking for a gutter.</summary>
    Middle,
    /// <summary>At the place of the cut made by hand last (<see cref="TaskOptions.BookLastCut"/>); at the middle before any.</summary>
    SameAsLast,
}

/// <summary>How the pages of a spread are turned and put in order (<see cref="BookScanner.Split"/>).</summary>
/// <param name="RotationQuarterTurns">Quarter turns clockwise every page of the book is turned (the book lay sideways or upside down on the glass).</param>
/// <param name="RightToLeft">The book reads from right to left (Arabic, Hebrew, manga): the right page comes first.</param>
/// <param name="Straightens">A scanned spread is turned level (<see cref="FlatbedScanner.Correct"/>, as the Straighten setting) before its gutter is found.</param>
/// <param name="CutAt">Where a spread is cut.</param>
/// <param name="LastCut">The place of the last cut made by hand, 0...1 along the spread; null before any.</param>
public sealed record BookSplitOptions(int RotationQuarterTurns = 0, bool RightToLeft = false, bool Straightens = false,
                                      BookCutAt CutAt = BookCutAt.Automatic, double? LastCut = null)
{
    /// <summary>The options of <paramref name="settings"/> (<see cref="TaskOptions.BookRotationQuarterTurns"/>, <see cref="TaskOptions.BookRightToLeft"/>).</summary>
    public static BookSplitOptions Of(ScanSettings settings) =>
        new(BookSplitter.NormalizedTurns(settings.TaskOptions.BookRotationQuarterTurns), settings.TaskOptions.BookRightToLeft,
            settings.Document.AutoStraighten, settings.TaskOptions.BookCutAt, settings.TaskOptions.BookLastCut);
}

/// <summary>
/// The cut of an open book: where a spread is cut when none is found, the halves it is cut into, the order the pages
/// come in. Finding the gutter is the Rust scanner's (<see cref="BookScanner"/>).
/// </summary>
public static class BookSplitter
{
    /// <summary>The axis a spread <paramref name="width"/> × <paramref name="height"/> is cut along when no gutter says: across its longer side.</summary>
    public static GutterAxis DefaultAxis(int width, int height) => width >= height ? GutterAxis.Vertical : GutterAxis.Horizontal;

    /// <summary>A cut the user placed: at <paramref name="fraction"/> (0...1) of the axis of a scan <paramref name="width"/> × <paramref name="height"/>.</summary>
    public static GutterResult Manual(GutterAxis axis, double fraction, int width, int height)
    {
        int length = axis == GutterAxis.Vertical ? width : height;
        double f = double.IsFinite(fraction) ? Math.Clamp(fraction, 0, 1) : 0.5;
        int position = (int)Math.Round(f * length, MidpointRounding.AwayFromZero);
        return new GutterResult(axis, ClampPosition(position, length), 1, GutterKind.Manual);
    }

    private static int ClampPosition(int position, int length) => Math.Clamp(position, 1, Math.Max(1, length - 1));

    /// <summary>
    /// The two parts of <paramref name="image"/> cut at <paramref name="gutter"/>, as they lie on the scan:
    /// left then right, or top then bottom. Together they are exactly the scan.
    /// </summary>
    public static (RgbaImage First, RgbaImage Second) Halves(RgbaImage image, GutterResult gutter)
    {
        bool vertical = gutter.Axis == GutterAxis.Vertical;
        int length = vertical ? image.Width : image.Height;
        int cut = ClampPosition(gutter.Position, length);
        var first = vertical
            ? image.Cropped(new RectD(0, 0, cut, image.Height))
            : image.Cropped(new RectD(0, 0, image.Width, cut));
        var second = vertical
            ? image.Cropped(new RectD(cut, 0, image.Width - cut, image.Height))
            : image.Cropped(new RectD(0, cut, image.Width, image.Height - cut));
        if (first is null || second is null) throw new ArgumentException("The scan is too small to split.", nameof(image));
        return (first, second);
    }

    /// <summary>
    /// Whether the part before the cut (left, or top, on the scan) comes first once the spread is turned
    /// <paramref name="quarterTurns"/> quarter turns clockwise: when it then lies on the left (on the right
    /// with <paramref name="rightToLeft"/>), or on top.
    /// </summary>
    public static bool FirstPartLeads(GutterAxis axis, int quarterTurns, bool rightToLeft)
    {
        // Clockwise, left goes to the top, the top to the right, the right to the bottom: 0 left, 1 top, 2 right, 3 bottom.
        int place = ((axis == GutterAxis.Vertical ? 0 : 1) + NormalizedTurns(quarterTurns)) % 4;
        return place switch
        {
            0 => !rightToLeft,
            2 => rightToLeft,
            1 => true,
            _ => false,
        };
    }

    /// <summary>
    /// The quarter turns clockwise the spread was turned in all to make its pages upright: the book's
    /// rotation, and the turn reading the pages' text gave them (<see cref="UprightTurn"/>) when the two
    /// agree, or when only one page was turned (the other unread, blank or unsure). Pages turned
    /// different ways tell nothing.
    /// </summary>
    public static int TotalTurns(int rotationQuarterTurns, UprightTurn? first, UprightTurn? second)
    {
        int? a = first is { Undone: false } ta ? ta.QuarterTurns : null;
        int? b = second is { Undone: false } tb ? tb.QuarterTurns : null;
        int extra = a == b ? a ?? 0
            : a is null ? b!.Value
            : b is null ? a.Value
            : 0;
        return NormalizedTurns(rotationQuarterTurns + extra);
    }

    /// <summary>
    /// The total turn (<see cref="TotalTurns"/>) that more than half of the split spreads in
    /// <paramref name="spreads"/> (each the two pages cut from one spread) were given by reading their text;
    /// null when no turn has that many. Spreads kept whole are not counted.
    /// </summary>
    public static int? MajorityTurn(int rotation, IEnumerable<IReadOnlyList<ScannedPage>> spreads)
    {
        var pairs = spreads.Where(s => s.Count == 2).ToList();
        var counts = new Dictionary<int, int>();
        foreach (var pair in pairs.Where(p => p.Any(page => page.Upright is { Undone: false })))
        {
            int total = TotalTurns(rotation, pair[0].Upright, pair[1].Upright);
            counts[total] = counts.GetValueOrDefault(total) + 1;
        }
        if (counts.Count == 0) return null;
        var best = counts.MaxBy(pair => pair.Value);
        return best.Value * 2 > pairs.Count ? best.Key : null;
    }

    /// <summary>The pages of <paramref name="pages"/> cut from the same spread, one list per spread in order of first appearance.</summary>
    public static List<IReadOnlyList<ScannedPage>> SplitSpreads(IEnumerable<ScannedPage> pages) =>
        pages.Where(p => p.Spread is { IsWhole: false }).GroupBy(p => p.Spread!.SpreadId)
            .Select(g => (IReadOnlyList<ScannedPage>)g.ToList()).ToList();

    /// <summary><paramref name="quarterTurns"/> as 0 to 3.</summary>
    public static int NormalizedTurns(int quarterTurns) => ((quarterTurns % 4) + 4) % 4;
}

/// <summary>What the page strip says about a page cut from a spread (<see cref="BookPages.Labels"/>).</summary>
/// <param name="Label">The badge: "2 · left", "2 · right", "2 · not split".</param>
/// <param name="Help">The badge spelled out for screen readers: "Spread 2, left page", "Spread 2, not split".</param>
public sealed record BookPageLabel(string Label, string Help);

/// <summary>Which book option changed since the spreads were last cut (<see cref="BookReorderOffer"/>).</summary>
public enum BookReorderChange { Order, Rotation, Both }

/// <summary>The offer to redo the spreads already scanned after the book's reading order or rotation changed.</summary>
/// <param name="Count">The spreads in the queue that are split and can be cut again.</param>
/// <param name="Changed">Which option changed since the spreads were last cut.</param>
public sealed record BookReorderOffer(int Count, BookReorderChange Changed);

/// <summary>
/// What the page strip, the status and the inspector say about books and magazines: a label on each page
/// cut from a spread, the page's split and join actions, and the notes after a scan or a split.
/// </summary>
public static class BookPages
{
    /// <summary>
    /// Scans with these settings capture one side of each sheet (<see cref="DocumentSides.Effective"/>
    /// is off): facing pages are split only then. The pages of a two-sided scan are paired by sheet and
    /// side, so they are kept as scanned.
    /// </summary>
    public static bool ScansOneSide(ScanSettings settings) => DocumentSides.Effective(settings, null) == DuplexMode.Off;

    /// <summary>The badge of a spread kept as one page; the page offers Split… next to it.</summary>
    public static string NotSplitBadge => Loc.T("Not split");

    /// <summary>Why Split facing pages is greyed out while both sides of each sheet are scanned.</summary>
    public static string NotWithTwoSidedReason => Loc.T("Not with two-sided");

    /// <summary>
    /// The badge and its spoken form for every page of the queue, in one pass: "2 · left" and "2 · right"
    /// ("Spread 2, left page") for the pages cut from the second spread in the queue, each page keeping
    /// the side it was given when the spread was cut (<see cref="SpreadPart.IsLeft"/>), wherever it is
    /// moved and whatever the reading order is set to later; "2 · not split" ("Spread 2, not split") for
    /// a spread kept whole; null for a page not scanned as part of a spread.
    /// </summary>
    public static IReadOnlyList<BookPageLabel?> Labels(IReadOnlyList<ScannedPage> pages)
    {
        var numbers = new Dictionary<Guid, int>();
        var result = new BookPageLabel?[pages.Count];
        for (int i = 0; i < pages.Count; i++)
        {
            if (pages[i].Spread is not { } part) continue;
            if (!numbers.TryGetValue(part.SpreadId, out int number))
            {
                number = numbers.Count + 1;
                numbers[part.SpreadId] = number;
            }
            string shown = number.ToString("D", CultureInfo.CurrentCulture);
            if (part.IsWhole)
            {
                result[i] = new BookPageLabel(Loc.T("{0} · not split", shown), Loc.T("Spread {0}, not split", shown));
                continue;
            }
            result[i] = part.IsLeft
                ? new BookPageLabel(Loc.T("{0} · left", shown), Loc.T("Spread {0}, left page", shown))
                : new BookPageLabel(Loc.T("{0} · right", shown), Loc.T("Spread {0}, right page", shown));
        }
        return result;
    }

    /// <summary>The badge of the page at <paramref name="index"/> (<see cref="Labels"/>); null for a page not scanned as part of a spread.</summary>
    public static string? Label(IReadOnlyList<ScannedPage> pages, int index) =>
        index < 0 || index >= pages.Count || pages[index].Spread is null ? null : Labels(pages)[index]?.Label;

    /// <summary>The badge spelled out for screen readers ("Spread 2, left page").</summary>
    public static string? Help(IReadOnlyList<ScannedPage> pages, int index) =>
        index < 0 || index >= pages.Count || pages[index].Spread is null ? null : Labels(pages)[index]?.Help;

    /// <summary>
    /// The pages that take the place of a spread's pages in the queue when it is joined or split again:
    /// <paramref name="fresh"/> (<see cref="PageProcessor.ProcessSpread"/>), carrying what the user decided
    /// about <paramref name="queued"/> (the spread's pages in the queue, in queue order). When the spread
    /// was split and is split again, each new page replaces the queued page of the same part, with its
    /// document break, document name, keep or skip and the turns the user gave it, and a part the user
    /// removed from the queue stays out. Otherwise (joined, or a whole spread split) every new page is
    /// used: the first takes the first queued page's document break and the first document name among
    /// them, and every one the keep or skip they share (automatic when they differ).
    /// </summary>
    public static IReadOnlyList<ScannedPage> ReplacementPages(IReadOnlyList<ScannedPage> queued, IReadOnlyList<ScannedPage> fresh)
    {
        if (queued.Count == 0) return fresh;
        if (queued.All(IsCut) && fresh.All(IsCut))
        {
            var kept = new List<ScannedPage>();
            foreach (var page in fresh)
            {
                if (queued.FirstOrDefault(old => old.Spread!.Part == page.Spread!.Part) is not { } old) continue;
                var turned = page;
                for (int turn = 0; turn < old.RotationQuarterTurns; turn++) turned = turned.RotatedClockwise();
                kept.Add(turned.WithDocumentBreak(old.DocumentBreak).WithDocumentLabel(old.DocumentLabel).WithInclusion(old.Inclusion));
            }
            return kept;
        }
        var first = queued[0];
        var inclusion = queued.All(page => page.Inclusion == first.Inclusion) ? first.Inclusion : PageInclusion.Automatic;
        string? label = queued.Select(page => page.DocumentLabel).FirstOrDefault(name => name is not null);
        return fresh.Select((page, i) => i == 0
                ? page.WithDocumentBreak(first.DocumentBreak).WithDocumentLabel(label).WithInclusion(inclusion)
                : page.WithInclusion(inclusion))
            .ToList();
    }

    private static bool IsCut(ScannedPage page) => page.Spread is { Part: not null };

    /// <summary>
    /// Where <paramref name="replacement"/> (from <see cref="ReplacementPages"/>) goes when the spread's
    /// <paramref name="queued"/> pages, at the queue positions <paramref name="indices"/>, are taken out:
    /// each page with the index to insert it at, in insertion order. A page that replaces a queued page of
    /// the same part goes where that one was, so a page the user moved stays moved; every other page goes
    /// in at the first queued page's place.
    /// </summary>
    public static IReadOnlyList<(ScannedPage Page, int Index)> Placements(
        IReadOnlyList<ScannedPage> replacement, IReadOnlyList<ScannedPage> queued, IReadOnlyList<int> indices)
    {
        bool sameParts = queued.All(IsCut) && replacement.All(IsCut);
        var placed = new List<(ScannedPage Page, int Slot)>();
        foreach (var page in replacement)
        {
            int slot = 0;
            if (sameParts)
            {
                int found = queued.ToList().FindIndex(old => old.Spread!.Part == page.Spread!.Part);
                if (found >= 0) slot = found;
            }
            placed.Add((page, slot));
        }
        if (sameParts) placed.Sort((a, b) => a.Slot.CompareTo(b.Slot));
        return placed.Select((item, k) => (item.Page, indices[item.Slot] - item.Slot + k)).ToList();
    }

    /// <summary>"Split this spread…" for a spread kept whole, "Change the split…" for a page cut from one; null for other pages.</summary>
    public static string? SplitActionLabel(ScannedPage page) => page.Spread switch
    {
        null => null,
        { IsWhole: true } => Loc.T("Split this spread…"),
        _ => Loc.T("Change the split…"),
    };

    /// <summary>"Join the two pages" for a page cut from a spread; null for other pages.</summary>
    public static string? JoinActionLabel(ScannedPage page) =>
        page.Spread is { IsWhole: false } ? Loc.T("Join the two pages") : null;

    /// <summary>How many spreads <paramref name="added"/> has split into pages.</summary>
    public static int SplitCount(IEnumerable<ScannedPage> added) =>
        added.Select(p => p.Spread).OfType<SpreadPart>().Where(p => !p.IsWhole).Select(p => p.SpreadId).Distinct().Count();

    /// <summary>
    /// The status after a scan's pages were queued, when spreads were split or kept whole: " 2 spreads
    /// split into pages." and " The spine of 1 spread was not found: it was added as one page (Split… on
    /// it splits it)." (leading space; empty for no spread).
    /// </summary>
    public static string ScanNote(IEnumerable<ScannedPage> added)
    {
        var parts = added.Select(p => p.Spread).OfType<SpreadPart>().ToList();
        int split = SplitCount(added);
        int whole = parts.Where(p => p.IsWhole).Select(p => p.SpreadId).Distinct().Count();
        string note = split == 0 ? "" : " " + Loc.Plural(split, "{0} spread split into pages.", "{0} spreads split into pages.");
        if (whole > 0)
        {
            note += " " + Loc.Plural(whole, "The spine of {0} spread was not found: it was added as one page (Split… on it splits it).",
                "The spine of {0} spreads was not found: they were added as one page each (Split… on one splits it).");
        }
        return note;
    }

    /// <summary>
    /// The line after a scan when reading the text turned most of the queue's spreads the same way and the
    /// book's rotation is not set to that: " Most spreads were turned upright. Set Book rotation to 180° to
    /// turn every spread." (leading space; empty otherwise, and when only one spread is split).
    /// </summary>
    public static string RotationNote(IEnumerable<ScannedPage> queue, int rotation)
    {
        var spreads = BookSplitter.SplitSpreads(queue);
        if (spreads.Count < 2 || BookSplitter.MajorityTurn(rotation, spreads) is not { } turn
            || turn == BookSplitter.NormalizedTurns(rotation)) return "";
        return " " + Loc.T("Most spreads were turned upright. Set Book rotation to {0} to turn every spread.", RotationLabel(turn));
    }

    /// <summary>"Spread 2 is split into two pages." or "Spread 2 is one page again."</summary>
    public static string SplitNote(int spreadNumber, bool split)
    {
        string shown = spreadNumber.ToString("D", CultureInfo.CurrentCulture);
        return split ? Loc.T("Spread {0} is split into two pages.", shown) : Loc.T("Spread {0} is one page again.", shown);
    }

    /// <summary>"Reads left to right" or "Reads right to left": the order the pages of a spread come in.</summary>
    public static string ReadingOrderLine(bool rightToLeft) =>
        rightToLeft ? Loc.T("Reads right to left") : Loc.T("Reads left to right");

    /// <summary>"Apply to the 5 spreads already scanned?"</summary>
    public static string ReorderOfferText(int count) =>
        Loc.Plural(count, "Apply to the spread already scanned?", "Apply to the {0} spreads already scanned?");

    /// <summary>The button of the offer: "Apply to the 5 spreads already scanned".</summary>
    public static string ReorderButtonText(int count) =>
        Loc.Plural(count, "Apply to the spread already scanned", "Apply to the {0} spreads already scanned");

    /// <summary>Why the offer is there: "Pages already scanned keep the old order."</summary>
    public static string ReorderHint(BookReorderChange changed) => changed switch
    {
        BookReorderChange.Order => Loc.T("Pages already scanned keep the old order."),
        BookReorderChange.Rotation => Loc.T("Pages already scanned keep the old rotation."),
        _ => Loc.T("Pages already scanned keep the old order and rotation."),
    };

    /// <summary>The offer spoken: "Apply the new reading order to the 5 spreads already scanned?", naming what changed.</summary>
    public static string ReorderOfferLabel(int count, BookReorderChange changed) => changed switch
    {
        BookReorderChange.Order => Loc.Plural(count, "Apply the new reading order to the spread already scanned?",
                                              "Apply the new reading order to the {0} spreads already scanned?"),
        BookReorderChange.Rotation => Loc.Plural(count, "Apply the new rotation to the spread already scanned?",
                                                 "Apply the new rotation to the {0} spreads already scanned?"),
        _ => Loc.Plural(count, "Apply the new settings to the spread already scanned?",
                        "Apply the new settings to the {0} spreads already scanned?"),
    };

    /// <summary>"Reordering the pages…", while the spreads are cut again.</summary>
    public static string ReorderingStatus => Loc.T("Reordering the pages…");

    /// <summary>"Reordered 1 spread" or "Reordered 5 spreads": what the hold for Undo is called.</summary>
    public static string ReorderedNote(int count) => Loc.Plural(count, "Reordered {0} spread", "Reordered {0} spreads");

    /// <summary>"Automatic", "Middle", "Same as last".</summary>
    public static string CutAtLabel(BookCutAt cutAt) => cutAt switch
    {
        BookCutAt.Middle => Loc.T("Middle"),
        BookCutAt.SameAsLast => Loc.T("Same as last"),
        _ => Loc.T("Automatic"),
    };

    /// <summary>The choices of the book's rotation (quarter turns clockwise), as the inspector lists them.</summary>
    public static IReadOnlyList<int> RotationChoices { get; } = [0, 1, 2, 3];

    /// <summary>"As scanned", "90° clockwise", "180°", "90° counterclockwise".</summary>
    public static string RotationLabel(int quarterTurns) => BookSplitter.NormalizedTurns(quarterTurns) switch
    {
        1 => Loc.T("90° clockwise"),
        2 => "180°",
        3 => Loc.T("90° counterclockwise"),
        _ => Loc.T("As scanned"),
    };

    /// <summary>
    /// The tooltip of "Split facing pages": why it is off for copies, receipts, scans saved at once and
    /// two-sided scans (those show <see cref="NotWithTwoSidedReason"/> next to it), else what it does.
    /// </summary>
    public static string Hint(ScanSettings settings)
    {
        var flow = TaskCatalog.FlowOf(settings);
        if (flow == TaskFlowKind.Copy) return Loc.T("Copies print every page as scanned: spreads are not split.");
        if (flow == TaskFlowKind.ReceiptSplit) return Loc.T("Receipts are found on the glass one by one.");
        if (!settings.DocumentMultiPage) return Loc.T("Only for pages collected before saving: a scan saved at once is kept as scanned.");
        if (!ScansOneSide(settings)) return Loc.T("Only for one side of each sheet: pages scanned on both sides are kept as scanned.");
        return Loc.T("Each book scan becomes two pages, cut at the spine.");
    }
}
