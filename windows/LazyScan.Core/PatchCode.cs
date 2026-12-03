namespace LazyScan.Core;

// Twin of Sources/LazyScanKit/Pipeline/PatchCodeDetector.swift.

/// <summary>
/// The six patch codes of document scanners: four parallel bars, two wide and two narrow, in an
/// order that names the code. Separator sheets carry one (Patch T by convention). A sheet fed the
/// other way round reads its code backwards (<see cref="PatchCodes.Reversed"/>), so every code
/// counts as a separator; the code itself is only shown.
/// </summary>
public enum PatchCode
{
    Patch1,
    Patch2,
    Patch3,
    Patch4,
    Patch6,
    PatchT,
}

public static class PatchCodes
{
    /// <summary>Every code.</summary>
    public static IReadOnlyList<PatchCode> All { get; } =
        [PatchCode.Patch1, PatchCode.Patch2, PatchCode.Patch3, PatchCode.Patch4, PatchCode.Patch6, PatchCode.PatchT];

    /// <summary>"Patch 1" … "Patch 6", "Patch T".</summary>
    public static string Label(this PatchCode code) => code switch
    {
        PatchCode.Patch1 => "Patch 1",
        PatchCode.Patch2 => "Patch 2",
        PatchCode.Patch3 => "Patch 3",
        PatchCode.Patch4 => "Patch 4",
        PatchCode.Patch6 => "Patch 6",
        PatchCode.PatchT => "Patch T",
        _ => code.ToString(),
    };

    /// <summary>Label as the notes and the screen reader say it; the sheet art and the file name keep Label.</summary>
    public static string DisplayLabel(this PatchCode code) => code switch
    {
        PatchCode.Patch1 => Loc.T("Patch 1"),
        PatchCode.Patch2 => Loc.T("Patch 2"),
        PatchCode.Patch3 => Loc.T("Patch 3"),
        PatchCode.Patch4 => Loc.T("Patch 4"),
        PatchCode.Patch6 => Loc.T("Patch 6"),
        PatchCode.PatchT => Loc.T("Patch T"),
        _ => code.ToString(),
    };

    /// <summary>
    /// The bars in reading order (top to bottom, or left to right), true for a wide bar: 1 = wide
    /// wide narrow narrow, 2 = wide narrow narrow wide, 3 = wide narrow wide narrow, 4 = narrow wide
    /// wide narrow, 6 = narrow narrow wide wide, T = narrow wide narrow wide.
    /// </summary>
    public static IReadOnlyList<bool> Bars(this PatchCode code) => code switch
    {
        PatchCode.Patch1 => [true, true, false, false],
        PatchCode.Patch2 => [true, false, false, true],
        PatchCode.Patch3 => [true, false, true, false],
        PatchCode.Patch4 => [false, true, true, false],
        PatchCode.Patch6 => [false, false, true, true],
        _ => [false, true, false, true],
    };

    /// <summary>The code of four bars in reading order (true: wide); null unless exactly two are wide.</summary>
    public static PatchCode? FromBars(bool first, bool second, bool third, bool fourth)
    {
        foreach (var code in All)
        {
            var bars = code.Bars();
            if (bars[0] == first && bars[1] == second && bars[2] == third && bars[3] == fourth) return code;
        }
        return null;
    }

    /// <summary>The code read from the other end: 1 and 6, 3 and T swap; 2 and 4 read the same.</summary>
    public static PatchCode Reversed(this PatchCode code)
    {
        var bars = code.Bars();
        return FromBars(bars[3], bars[2], bars[1], bars[0]) ?? code;
    }
}

/// <summary>
/// A patch code found on a page: the code as read, whether its bars run down the page (the sheet
/// lay sideways) rather than across it, and where its bars are (analysis pixels, top-left origin).
/// <paramref name="Length"/> is how far along the bars it was read, in analysis pixels.
/// </summary>
public sealed record PatchCodeHit(PatchCode Code, bool VerticalBars, RectD Bounds, int Length);

/// <summary>
/// Draws the separator sheet the app prints; the patch code on a scanned page is read by the Rust scanner
/// (<see cref="PageScanner.DetectPatchCode"/>). The sheet's bars are read as one-dimensional barcodes: two wide bars and two narrow ones,
/// narrow 0.08 in, wide 0.20 in, with gaps of 0.08 in, and nothing printed for 0.3 in before and after them.
/// </summary>
public static class PatchCodeDetector
{
    // Sizes in hundredths of an inch (whole numbers, so both platforms compute the same pixels).

    /// <summary>The printed bars: narrow 0.08 in, wide 0.20 in, gaps 0.08 in.</summary>
    public const int NarrowBarHundredths = 8, WideBarHundredths = 20, GapHundredths = 8;

    /// <summary>The separator sheet: bars 6 in long (less on narrow paper), 1 in from the top and the bottom edge.</summary>
    public const int SheetBarLengthHundredths = 600, SheetMarginHundredths = 100;

    private static int Round(int hundredths, double dpi) => (int)Math.Round(hundredths * dpi / 100, MidpointRounding.AwayFromZero);

    // MARK: - The separator sheet

    /// <summary>
    /// The separator sheet to print, <paramref name="widthInches"/> × <paramref name="heightInches"/>
    /// at <paramref name="dpi"/>: white, with <paramref name="code"/> in black bars across the sheet
    /// 1 in from the top and again 1 in from the bottom, turned half a turn there, so the sheet
    /// reads the same code fed either way round; and in the middle "SEPARATOR SHEET", the code and
    /// how to use and print it. Printed at real size, its bars have the standard widths.
    /// </summary>
    public static GrayImage RenderSheet(PatchCode code, double widthInches, double heightInches, int dpi)
    {
        int w = Math.Max(1, (int)Math.Round(widthInches * dpi, MidpointRounding.AwayFromZero));
        int h = Math.Max(1, (int)Math.Round(heightInches * dpi, MidpointRounding.AwayFromZero));
        var pixels = new byte[w * h];
        Array.Fill(pixels, (byte)255);

        int narrow = Math.Max(1, Round(NarrowBarHundredths, dpi));
        int wide = Math.Max(1, Round(WideBarHundredths, dpi));
        int gap = Math.Max(1, Round(GapHundredths, dpi));
        int margin = Round(SheetMarginHundredths, dpi);
        int barLength = Math.Min(Round(SheetBarLengthHundredths, dpi), w - 2 * Round(50, dpi));
        barLength = Math.Max(1, barLength);
        int x0 = (w - barLength) / 2;
        var bars = code.Bars();

        // Near the top, read top to bottom.
        int y = margin;
        foreach (bool isWide in bars)
        {
            int thickness = isWide ? wide : narrow;
            FillRect(pixels, w, h, x0, y, barLength, thickness, 0);
            y += thickness + gap;
        }
        // Near the bottom, half a turn round: read bottom to top.
        y = h - margin;
        foreach (bool isWide in bars)
        {
            int thickness = isWide ? wide : narrow;
            FillRect(pixels, w, h, x0, y - thickness, barLength, thickness, 0);
            y -= thickness + gap;
        }

        // The words, centred, around the middle of the sheet.
        int middle = h / 2;
        int title = Math.Max(1, Round(5, dpi));
        int body = Math.Max(1, Round(2, dpi));
        DrawText(pixels, w, h, "SEPARATOR SHEET", middle - Round(80, dpi), title);
        DrawText(pixels, w, h, code.Label().ToUpperInvariant(), middle - Round(20, dpi), title);
        DrawText(pixels, w, h, "PUT THIS SHEET IN FRONT OF EACH DOCUMENT.", middle + Round(50, dpi), body);
        DrawText(pixels, w, h, "PRINT AT ACTUAL SIZE (100%). DO NOT SHRINK.", middle + Round(80, dpi), body);
        return new GrayImage(w, h, pixels, dpi);
    }

    /// <summary>
    /// Fills the rectangle at (<paramref name="x"/>, <paramref name="y"/>), <paramref name="rw"/> ×
    /// <paramref name="rh"/> pixels, with <paramref name="value"/>, clipped to the sheet. Also used by
    /// the barcode sheets (<see cref="QrSeparatorSheet"/>, <see cref="Code39"/>).
    /// </summary>
    internal static void FillRect(byte[] pixels, int w, int h, int x, int y, int rw, int rh, byte value)
    {
        for (int py = Math.Max(0, y); py < Math.Min(h, y + rh); py++)
        {
            for (int px = Math.Max(0, x); px < Math.Min(w, x + rw); px++) pixels[py * w + px] = value;
        }
    }

    /// <summary>
    /// <paramref name="text"/> in the sheet's 5 × 7 type, each dot <paramref name="cell"/> pixels,
    /// a dot's space between letters, centred across the sheet with its top at <paramref name="top"/>.
    /// Characters the type does not have are spaces. Also used by the barcode sheets.
    /// </summary>
    internal static void DrawText(byte[] pixels, int w, int h, string text, int top, int cell)
    {
        int width = (text.Length * 6 - 1) * cell;
        int x = (w - width) / 2;
        foreach (char c in text)
        {
            if (Glyphs.TryGetValue(c, out var glyph))
            {
                for (int row = 0; row < 7; row++)
                {
                    for (int col = 0; col < 5; col++)
                    {
                        if (glyph[row * 5 + col] == '1') FillRect(pixels, w, h, x + col * cell, top + row * cell, cell, cell, 0);
                    }
                }
            }
            x += 6 * cell;
        }
    }

    /// <summary>Whether the sheet's type has <paramref name="c"/>.</summary>
    internal static bool HasGlyph(char c) => Glyphs.ContainsKey(c);

    /// <summary>The sheet's type: 5 × 7 dots per character, rows top to bottom.</summary>
    private static readonly Dictionary<char, string> Glyphs = new()
    {
        ['A'] = "01110100011000111111100011000110001",
        ['B'] = "11110100011000111110100011000111110",
        ['C'] = "01110100011000010000100001000101110",
        ['D'] = "11110100011000110001100011000111110",
        ['E'] = "11111100001000011110100001000011111",
        ['F'] = "11111100001000011110100001000010000",
        ['G'] = "01110100011000010111100011000101111",
        ['H'] = "10001100011000111111100011000110001",
        ['I'] = "01110001000010000100001000010001110",
        ['J'] = "00111000100001000010000101001001100",
        ['K'] = "10001100101010011000101001001010001",
        ['L'] = "10000100001000010000100001000011111",
        ['M'] = "10001110111010110101100011000110001",
        ['N'] = "10001100011100110101100111000110001",
        ['O'] = "01110100011000110001100011000101110",
        ['P'] = "11110100011000111110100001000010000",
        ['Q'] = "01110100011000110001101011001001101",
        ['R'] = "11110100011000111110101001001010001",
        ['S'] = "01111100001000001110000010000111110",
        ['T'] = "11111001000010000100001000010000100",
        ['U'] = "10001100011000110001100011000101110",
        ['V'] = "10001100011000110001100010101000100",
        ['W'] = "10001100011000110101101011010101010",
        ['X'] = "10001100010101000100010101000110001",
        ['Y'] = "10001100010101000100001000010000100",
        ['Z'] = "11111000010001000100010001000011111",
        ['0'] = "01110100011001110101110011000101110",
        ['1'] = "00100011000010000100001000010001110",
        ['2'] = "01110100010000100010001000100011111",
        ['3'] = "11111000100010000010000011000101110",
        ['4'] = "00010001100101010010111110001000010",
        ['5'] = "11111100001111000001000011000101110",
        ['6'] = "00110010001000011110100011000101110",
        ['7'] = "11111000010001000100010000100001000",
        ['8'] = "01110100011000101110100011000101110",
        ['9'] = "01110100011000101111000010001001100",
        ['.'] = "00000000000000000000000000110001100",
        ['('] = "00010001000100001000010000010000010",
        [')'] = "01000001000001000010000100010001000",
        ['%'] = "11000110010001000100010001001100011",
        ['-'] = "00000000000000011111000000000000000",
        ['?'] = "01110100010000100010001000000000100",
        [':'] = "00000011000110000000011000110000000",
        ['/'] = "00000000010001000100010001000000000",
        ['_'] = "00000000000000000000000000000011111",
        ['#'] = "01010010101111101010111110101001010",
        ['+'] = "00000001000010011111001000010000000",
        [','] = "00000000000000000000011000010001000",
        ['&'] = "01100100101010001000101011001001101",
        ['\''] = "01100001000100000000000000000000000",
        ['!'] = "00100001000010000100001000000000100",
    };
}

/// <summary>
/// The separator sheet as a PDF to print (<see cref="PatchCodeDetector.RenderSheet"/>): Patch T on
/// the paper usual where the user lives, saved in the scans folder, for any printer, here or
/// elsewhere. Twin of the Mac's <c>SeparatorSheet</c>.
/// </summary>
public static class SeparatorSheet
{
    /// <summary>The code on the sheet.</summary>
    public const PatchCode Code = PatchCode.PatchT;

    /// <summary>The sheet's resolution.</summary>
    public const int Dpi = 300;

    /// <summary>Letter or A4: the paper usual in <paramref name="regionCode"/> (<see cref="PaperSizes.DefaultForRegion"/>).</summary>
    public static PaperSize Paper(string? regionCode) => PaperSizes.DefaultForRegion(regionCode);

    /// <summary>"Separator sheet (Patch T, Letter)": the PDF's name, without its extension.</summary>
    public static string FileBaseName(PaperSize paper) => $"Separator sheet ({Code.Label()}, {paper.FileLabel()})";

    /// <summary>The status after the PDF was saved.</summary>
    public static string SavedMessage(string fileName) =>
        Loc.T("Saved the separator sheet: {0}. Print it at actual size (100%), as many as you need, and put one in front of each document after the first.", fileName);
}
