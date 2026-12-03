using System.Globalization;

namespace LazyScan.Core;

/// <summary>How a receipt's edges were found (<see cref="ReceiptScanner"/>).</summary>
public enum ReceiptBasis
{
    /// <summary>The paper stands out from the lid: the receipt is cut along its own edges.</summary>
    Paper,
    /// <summary>The paper does not stand out (thermal paper on a white lid): the receipt is cut around its print, with a margin.</summary>
    Text,
}

/// <summary>One receipt found on a scan.</summary>
/// <param name="Region">Where it lies, in the pixels of the image searched.</param>
/// <param name="Basis">What its edges come from.</param>
public sealed record ReceiptRegion(DetectedPhotoRegion Region, ReceiptBasis Basis);

/// <summary>How receipts are looked for.</summary>
public sealed class ReceiptDetectorOptions
{
    /// <summary>At most this many receipts are taken from one scan (the largest).</summary>
    public int MaxReceipts { get; set; } = 12;

    /// <summary>
    /// The scan holds one receipt (a sheet from the feeder): everything printed on it is one
    /// receipt, however far apart.
    /// </summary>
    public bool SingleReceipt { get; set; }
}

/// <summary>
/// Reads the date a receipt was issued from its text (the OCR lines in reading order): numeric dates, dates with month
/// names in the languages of the app, and Chinese, Japanese and Korean dates, between ten years before today and tomorrow.
/// The reading is the Rust scanner's (<see cref="ReceiptScanner.FindDate"/>); this takes the user's region for the order of
/// a short date.
/// </summary>
public static class ReceiptDateExtractor
{
    /// <summary>
    /// The receipt's date in <paramref name="lines"/> (its text in reading order); null when none is found.
    /// <paramref name="today"/> bounds the dates that count; <paramref name="preferDayFirst"/> reads 03/04/2026 as
    /// 3 April (else as 4 March) when nothing else tells. <paramref name="yearFirst"/> reads a date with three short
    /// parts as year, month, day; null follows the user's region.
    /// </summary>
    public static DocumentDate? FindDate(IReadOnlyList<string> lines, DocumentDate today, bool preferDayFirst, bool? yearFirst = null)
    {
        bool yearOrder = yearFirst ?? PrefersYearFirst(CultureInfo.CurrentCulture.DateTimeFormat.ShortDatePattern);
        return ReceiptScanner.FindDate(lines, today, preferDayFirst, yearOrder);
    }

    /// <summary>
    /// Whether a short date pattern (.NET's ShortDatePattern, or the pattern the Mac's formatter
    /// gives for day, month and year) puts the day before the month: "dd.MM.yyyy" and "d/M/yyyy" do,
    /// "M/d/yyyy" and "yyyy-MM-dd" do not.
    /// </summary>
    public static bool PrefersDayFirst(string shortDatePattern)
    {
        int day = shortDatePattern.IndexOf('d'), month = shortDatePattern.IndexOf('M');
        return day >= 0 && (month < 0 || day < month);
    }

    /// <summary>Whether a short date pattern puts the year first: "yy/MM/dd", "yyyy-MM-dd".</summary>
    public static bool PrefersYearFirst(string shortDatePattern)
    {
        int year = shortDatePattern.IndexOf('y'), day = shortDatePattern.IndexOf('d');
        return year >= 0 && (day < 0 || year < day);
    }
}

/// <summary>What the Receipts task shows and saves: titles, the date a file is named by, messages.</summary>
public static class Receipts
{
    /// <summary>"Found 4 receipts", "Found 1 receipt".</summary>
    public static string ReviewTitle(int found) => Loc.Plural(found, "Found {0} receipt", "Found {0} receipts");

    /// <summary>
    /// The review's save button: "Save 3 receipts", "Save 1 receipt"; "Save as One PDF" when the
    /// receipts go into one PDF (<see cref="TaskOptions.ReceiptCombine"/>, several kept).
    /// </summary>
    public static string SaveTitle(int included, bool combine, OutputFormat format) =>
        Combines(combine, format, included)
            ? Loc.T("Save as One PDF")
            : Loc.Plural(included, "Save {0} receipt", "Save {0} receipts");

    /// <summary>The caption of a joined receipt: "2 pieces".</summary>
    public static string PiecesCaption(int pieces) => Loc.Plural(pieces, "{0} piece", "{0} pieces");

    /// <summary>The review's hint under the receipts: what to put in the scanner before Scan more.</summary>
    public static string ScanMoreHint(ScanSource source) => source == ScanSource.DocumentFeeder
        ? Loc.T("Scan more adds to these. Put the next receipts in the feeder first.")
        : Loc.T("Scan more adds to these. Lay the next receipts on the glass first.");

    /// <summary>Makes <paramref name="next"/>, and the pieces joined to it, pieces of <paramref name="previous"/>, after its own.</summary>
    public static void Join(DetectedPhoto previous, DetectedPhoto next)
    {
        previous.Joined.AddRange(next.Pieces);
        next.Joined.Clear();
    }

    /// <summary>
    /// Takes a joined receipt apart: its pieces, each a receipt again, in order, kept as the receipt was.
    /// A single piece comes back alone.
    /// </summary>
    public static IReadOnlyList<DetectedPhoto> Split(DetectedPhoto receipt)
    {
        var pieces = receipt.Pieces;
        receipt.Joined.Clear();
        foreach (var piece in pieces) piece.Included = receipt.Included;
        return pieces;
    }

    /// <summary>The receipts go into one PDF: asked for, saved as PDF, and more than one.</summary>
    public static bool Combines(bool combine, OutputFormat format, int count) =>
        combine && OutputFormats.PageFormat(format) == OutputFormat.Pdf && count > 1;

    /// <summary>
    /// The quarter turns clockwise that make a receipt cut from the glass read upright, found as a page is
    /// (<see cref="OrientationDecision.Check"/>): 0 when it already reads upright, when no way up reads
    /// clearly better, or when <paramref name="scorer"/> cannot read text. The review presets them
    /// (<see cref="DetectedPhoto.RotationQuarterTurns"/>), so Rotate can undo a wrong guess. Twin of
    /// Swift <c>Receipts.uprightTurns</c>.
    /// </summary>
    public static int UprightTurns(RgbaImage cut, int dpi, IOrientationScorer scorer, CancellationToken token = default)
    {
        if (!scorer.IsAvailable) return 0;
        var check = OrientationDecision.Check(cut, dpi, scorer, token);
        return check.Verdict == OrientationVerdict.Turned ? check.QuarterTurns : 0;
    }

    /// <summary>
    /// Whether the files are named by the date printed on each receipt: asked for
    /// (<see cref="TaskOptions.ReceiptNameByDate"/>) and the naming template has {docdate}, the only
    /// place the date goes.
    /// </summary>
    public static bool NamesByDate(ScanSettings settings) =>
        settings.TaskOptions.ReceiptNameByDate && settings.NamingTemplate.Contains("{docdate}", StringComparison.Ordinal);

    /// <summary>
    /// Whether saving reads the receipts' text with OCR: for their date (<see cref="NamesByDate"/>),
    /// a searchable PDF, or the text beside it.
    /// </summary>
    public static bool ReadsText(ScanSettings settings) =>
        NamesByDate(settings)
        || (OutputFormats.PageFormat(settings.Format) == OutputFormat.Pdf && (settings.PdfSearchable || settings.Output.SavesTextBeside));

    /// <summary>
    /// The text of a receipt as the date is looked for in it: the OCR lines in reading order, on a
    /// receipt <paramref name="pixelWidth"/> × <paramref name="pixelHeight"/> pixels.
    /// </summary>
    public static IReadOnlyList<string> TextLines(IReadOnlyList<OcrLine> lines, int pixelWidth, int pixelHeight) =>
        OcrText.ReadingOrder(lines, Math.Max(1, pixelWidth), Math.Max(1, pixelHeight)).Select(l => l.Text).ToList();

    /// <summary>A date typed as year-month-day ("2026-03-12"); null when it is empty or not a real day.</summary>
    public static DocumentDate? ParseDate(string text)
    {
        var parts = text.Trim(' ', '\t').Split('-');
        if (parts.Length != 3 || parts[0].Length != 4 || parts[1].Length != 2 || parts[2].Length != 2
            || !parts.All(p => p.All(char.IsAsciiDigit))) return null;
        return DocumentDate.TryCreate(int.Parse(parts[0]), int.Parse(parts[1]), int.Parse(parts[2]));
    }

    /// <summary>The date one PDF of several receipts is named by: the earliest found; null when none was.</summary>
    public static DocumentDate? CombinedDate(IEnumerable<DocumentDate?> dates)
    {
        DocumentDate? earliest = null;
        foreach (var date in dates)
        {
            if (date is { } d && (earliest is not { } e || d < e)) earliest = d;
        }
        return earliest;
    }

    /// <summary>
    /// After saving: "Saved 3 receipts: a.pdf, b.pdf, c.pdf", "Saved 3 receipts in one PDF: a.pdf",
    /// with ". No date was found on 1 of them; it is named by today's date." when receipts were to be
    /// named by their date (<paramref name="undated"/> of them were not). One PDF is named by the
    /// earliest date found, so it gets the note only when no receipt had a date.
    /// </summary>
    public static string SavedMessage(int count, IReadOnlyList<string> fileNames, bool combined, int undated)
    {
        string saved = combined
            ? Loc.Plural(count, "Saved {0} receipt in one PDF: {1}", "Saved {0} receipts in one PDF: {1}", fileNames.FirstOrDefault())
            : Loc.Plural(count, "Saved {0} receipt: {1}", "Saved {0} receipts: {1}", string.Join(", ", fileNames));
        if (undated <= 0 || (combined && undated < count)) return saved;
        string note = combined ? Loc.T("No date was found on them; the PDF is named by today's date.")
            : count == 1 ? Loc.T("No date was found on it; it is named by today's date.")
            : undated == count ? Loc.T("No date was found on them; they are named by today's date.")
            : Loc.Plural(undated, "No date was found on {0} of them; it is named by today's date.",
                "No date was found on {0} of them; they are named by today's date.");
        return $"{saved}. {note}";
    }
}
