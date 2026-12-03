namespace LazyScan.Core.Tests;

/// <summary>
/// The glass with receipts on it, and the receipts to clean up, for the receipt vectors (Tests/Fixtures/Receipt/receipt-csharp.json,
/// made from the C# receipt search, enhancer, stack and date reader of LazyScan main f461b3f9): beds of <see cref="TestPages"/>
/// at 100 dpi, and one of them enlarged to 300.
/// </summary>
internal static class ReceiptScenes
{
    public const byte Ink = 153;     // faded thermal print, 0.6
    public const int Paper = 237;    // thermal paper, 0.93
    public const int Lid = 245;      // a white lid, 0.96

    public static readonly string[] Beds =
    [
        "two-on-white-lid", "two-on-white-lid-300", "paper-as-light-as-lid", "long-receipt", "prices-far-from-items",
        "close-together", "two-blocks-apart", "empty-glass", "scrap",
    ];

    public static int Dpi(string name) => name.EndsWith("-300", StringComparison.Ordinal) ? 300 : 100;

    public static TestPages.Placed Left(int paper = Paper) =>
        new(TestPages.Receipt(300, 800, paper, Ink, 40, 0xC0FFEE01), 220, 585, TestPages.Plus3);

    public static TestPages.Placed Right(int paper = Paper) =>
        new(TestPages.Receipt(300, 800, paper, Ink, 40, 0xC0FFEE02), 630, 585, TestPages.Minus3);

    public static RgbaImage Bed(string name)
    {
        TestPages.Placed At(int width, int height, int paper, int lines, uint seed, int cx, int cy, int priceGap = 0) =>
            new(TestPages.Receipt(width, height, paper, Ink, lines, seed, priceGap), cx, cy, TestPages.Straight);
        switch (name)
        {
            case "two-on-white-lid": return TestPages.ReceiptBed(Lid, 0xBED00001, Left(), Right()).ToRgba();
            case "two-on-white-lid-300": return TestPages.Enlarged(TestPages.ReceiptBed(Lid, 0xBED00001, Left(), Right()), 3);
            case "paper-as-light-as-lid": return TestPages.ReceiptBed(Lid, 0xBED00002, Left(Lid), Right(Lid)).ToRgba();
            case "long-receipt": return TestPages.ReceiptBed(200, 0xBED00003, At(200, 1100, 240, 58, 0xC0FFEE03, 425, 585)).ToRgba();
            case "prices-far-from-items": return TestPages.ReceiptBed(Lid, 0xBED00004, At(300, 700, Lid, 30, 0xC0FFEE04, 300, 500, 120)).ToRgba();
            case "close-together":
                return TestPages.ReceiptBed(Lid, 0xBED00008, At(300, 800, Paper, 40, 0xC0FFEE08, 270, 585), At(300, 800, Paper, 40, 0xC0FFEE09, 585, 585)).ToRgba();
            case "two-blocks-apart":
                return TestPages.ReceiptBed(Lid, 0xBED00005, At(300, 300, Lid, 14, 0xC0FFEE05, 300, 250), At(300, 300, Lid, 14, 0xC0FFEE06, 300, 700)).ToRgba();
            case "empty-glass": return TestPages.ReceiptBed(Lid, 0xBED00006).ToRgba();
            case "scrap": return TestPages.ReceiptBed(Lid, 0xBED00007, At(80, 60, Paper, 2, 0xC0FFEE07, 400, 400)).ToRgba();
            default: throw new ArgumentException(name);
        }
    }

    /// <summary>A 3 × 4 in receipt at 100 dpi: paper darkening from 0.95 at the top to 0.80 at the bottom, with print at 0.62.</summary>
    public static RgbaImage Faded(out bool[] print)
    {
        const int w = 300, h = 400;
        var gray = new byte[w * h];
        print = new bool[w * h];
        for (int y = 0; y < h; y++)
        {
            byte paper = (byte)((242 * (h - 1 - y) + 204 * y) / (h - 1));
            for (int x = 0; x < w; x++) gray[y * w + x] = paper;
        }
        var rng = new TestPages.Rng(0xFADE0001);
        for (int line = 0; line < 20; line++)
        {
            int y = 20 + line * 18;
            int x = 20;
            while (x < w - 40)
            {
                int length = 5 + rng.Below(30);
                for (int py = y; py < y + 6; py++)
                {
                    for (int px = x; px < Math.Min(w - 20, x + length); px++)
                    {
                        gray[py * w + px] = 158;
                        print[py * w + px] = true;
                    }
                }
                x += length + 8 + rng.Below(10);
            }
        }
        var rgba = new byte[w * h * 4];
        for (int i = 0; i < gray.Length; i++)
        {
            rgba[i * 4] = rgba[i * 4 + 1] = rgba[i * 4 + 2] = gray[i];
            rgba[i * 4 + 3] = 255;
        }
        return new RgbaImage(w, h, rgba);
    }

    /// <summary>One short line of print on a whole receipt: under 1 % of the pixels.</summary>
    public static RgbaImage LittlePrint()
    {
        const int w = 300, h = 400;
        var image = RgbaImage.Filled(w, h, 236, 236, 236);
        for (int y = 200; y < 206; y++)
        {
            for (int x = 40; x < 140; x++)
            {
                int i = (y * w + x) * 4;
                image.Pixels[i] = image.Pixels[i + 1] = image.Pixels[i + 2] = 150;
            }
        }
        return image;
    }

    /// <summary>A solid 1 in black block on a receipt.</summary>
    public static RgbaImage DarkLogo()
    {
        const int w = 300, h = 400;
        var image = RgbaImage.Filled(w, h, 236, 236, 236);
        for (int y = 50; y < 150; y++)
        {
            for (int x = 100; x < 200; x++)
            {
                int i = (y * w + x) * 4;
                image.Pixels[i] = image.Pixels[i + 1] = image.Pixels[i + 2] = 30;
            }
        }
        return image;
    }

    public static readonly string[] Enhanced = ["faded", "little-print", "dark-logo"];

    public static RgbaImage ToClean(string name) => name switch
    {
        "faded" => Faded(out _),
        "little-print" => LittlePrint(),
        "dark-logo" => DarkLogo(),
        _ => throw new ArgumentException(name),
    };

    /// <summary>Pieces of one receipt, different widths: two plain, one from the faded receipt.</summary>
    public static IReadOnlyList<RgbaImage> Pieces() =>
        [RgbaImage.Filled(40, 30, 10, 20, 30), RgbaImage.Filled(25, 50, 200, 100, 50), Faded(out _), RgbaImage.Filled(7, 9, 255, 0, 0)];
}
