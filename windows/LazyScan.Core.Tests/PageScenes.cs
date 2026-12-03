using System.Collections.Concurrent;

namespace LazyScan.Core.Tests;

/// <summary>
/// The pages the page vectors (Tests/Fixtures/Pages/page-csharp.json, made from the C# clean-up, cut-out, blank, separator, spine,
/// glare, flatten and adjustment code of LazyScan main bdcf378d) were made from, drawn the same way every time with integer
/// arithmetic and the generator of <see cref="TestPages"/>.
/// </summary>
internal static class PageScenes
{
    private static readonly ConcurrentDictionary<string, (RgbaImage Image, int Dpi)> Cache = new();

    /// <summary>The scene <paramref name="name"/> and the resolution it was scanned at.</summary>
    public static (RgbaImage Image, int Dpi) Scene(string name) => Cache.GetOrAdd(name, Build);

    public static uint Checksum(RgbaImage image) => PhotoScenes.Checksum(image);

    public static readonly string[] EnhanceScenes = ["lit-page", "gray-page", "slide", "print", "board", "small"];
    public static readonly string[] BlankScenes =
    [
        "blank-a", "blank-b", "blank-c", "blank-d", "blank-e", "blank-f", "blank-g", "blank-h",
        "blank-300-text", "blank-300-noisy", "blank-highlighter", "blank-card",
    ];
    public static readonly string[] SpineScenes =
        ["book-shadowed", "book-picture", "book-tint", "book-plain", "book-picture-plain", "book-shadowed-300", "book-picture-300", "book-spread"];
    public static readonly string[] GlareScenes = ["card-plain", "card-glare", "card-specks", "card-edge", "card-white", "card-glare-specks"];
    public static readonly string[] FlattenScenes = ["curved-30", "curved-12", "curved-1", "curved-banner", "curved-none-paper", "curved-none-dark"];
    public static readonly string[] FingerScenes = ["paper-thumb", "paper-plain-fingers", "paper-picture", "paper-island", "paper-warm"];
    public static readonly string[] AdjustScenes = ["gradient", "marker", "checkerboard", "halftone-300", "halftone-600", "yellowed", "specks", "lit-page"];

    public static IEnumerable<string> PatchScenes()
    {
        foreach (var code in PatchCodes.All)
        {
            foreach (bool vertical in new[] { false, true })
            {
                yield return $"patch-{code}-{(vertical ? "down" : "across")}";
                yield return $"patch-{code}-{(vertical ? "down" : "across")}-turned";
            }
        }
        yield return "patch-short";
        yield return "patch-sheet-100";
        yield return "patch-sheet-300";
        yield return "patch-text";
        yield return "patch-table";
        yield return "patch-blank";
    }

    private static (RgbaImage, int) Build(string name)
    {
        // "name:mirror" is the scene mirrored left to right, ":transpose" turned over its diagonal.
        int colon = name.IndexOf(':');
        if (colon > 0)
        {
            var (image, dpi) = Scene(name[..colon]);
            foreach (string change in name[(colon + 1)..].Split('+')) image = change == "mirror" ? Mirrored(image) : Transposed(image);
            return (image, dpi);
        }
        if (name.StartsWith("blank-")) return Blank(name);
        if (name.StartsWith("patch-")) return Patch(name);
        if (name.StartsWith("book-")) return Book(name);
        if (name.StartsWith("card-")) return (Card(name), 100);
        if (name.StartsWith("curved-")) return (Curved(name), 100);
        if (name.StartsWith("paper-")) return (Paper(name), 150);
        return name switch
        {
            "lit-page" => (Lit(TestPages.TextPage()), 100),
            "gray-page" => (TestPages.TextPage().ToRgba(), 100),
            "slide" => (Slide(TestPages.TextPage()), 100),
            "print" => (Print(TestPages.Photo()), 100),
            "board" => (Board(), 100),
            "small" => (Small(), 100),
            "fixture" => (Fixture(640, 480), 300),
            "gradient" => (Gradient(64, 64), 300),
            "marker" => (Marker(96, 80), 300),
            "checkerboard" => (Checker(64, 64), 300),
            "halftone-300" => (Halftone(96, 4), 300),
            "halftone-600" => (Halftone(96, 8), 600),
            "yellowed" => (Yellowed(64, 64), 300),
            "specks" => (Specks(), 300),
            _ => throw new ArgumentException(name),
        };
    }

    // ---- the clean-up

    /// <summary>The text page lit from one corner, tinted warm, with a red stamp.</summary>
    private static RgbaImage Lit(GrayImage page)
    {
        int w = page.Width, h = page.Height;
        var p = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int v = page.Pixels[y * w + x];
                int f = 55 + 45 * (x + y) / (w + h);
                int r = v * f / 100, g = v * f * 96 / 10000, b = v * f * 88 / 10000;
                if (x >= 600 && x < 760 && y >= 80 && y < 150) (r, g, b) = (190 * f / 100, 50 * f / 100, 50 * f / 100);
                int i = (y * w + x) * 4;
                p[i] = TestPages.Clamp(r);
                p[i + 1] = TestPages.Clamp(g);
                p[i + 2] = TestPages.Clamp(b);
                p[i + 3] = 255;
            }
        }
        return new RgbaImage(w, h, p);
    }

    /// <summary>Light print on a dark ground.</summary>
    private static RgbaImage Slide(GrayImage page)
    {
        var p = (byte[])page.Pixels.Clone();
        for (int i = 0; i < p.Length; i++) p[i] = (byte)(255 - p[i]);
        return new GrayImage(page.Width, page.Height, p).ToRgba();
    }

    private static RgbaImage Print(GrayImage page)
    {
        int n = page.Width * page.Height;
        var p = new byte[n * 4];
        for (int i = 0; i < n; i++)
        {
            int v = page.Pixels[i];
            p[i * 4] = (byte)v;
            p[i * 4 + 1] = (byte)(v * 92 / 100);
            p[i * 4 + 2] = (byte)(v * 80 / 100);
            p[i * 4 + 3] = 255;
        }
        return new RgbaImage(page.Width, page.Height, p);
    }

    /// <summary>A whiteboard: grayish white with three marker strokes.</summary>
    private static RgbaImage Board()
    {
        const int w = 640, h = 480;
        var rng = new TestPages.Rng(0xB0A2D001);
        var p = new byte[w * h * 4];
        for (int i = 0; i < w * h; i++)
        {
            byte v = TestPages.Clamp(225 + rng.Noise());
            p[i * 4] = v;
            p[i * 4 + 1] = v;
            p[i * 4 + 2] = v;
            p[i * 4 + 3] = 255;
        }
        void Stroke(int x0, int y0, int x1, int y1, byte r, byte g, byte b)
        {
            int steps = Math.Max(Math.Abs(x1 - x0), Math.Abs(y1 - y0));
            for (int s = 0; s <= steps; s++)
            {
                int cx = x0 + (x1 - x0) * s / steps, cy = y0 + (y1 - y0) * s / steps;
                for (int dy = -2; dy <= 2; dy++)
                {
                    for (int dx = -2; dx <= 2; dx++)
                    {
                        int i = ((cy + dy) * w + cx + dx) * 4;
                        p[i] = r;
                        p[i + 1] = g;
                        p[i + 2] = b;
                    }
                }
            }
        }
        Stroke(60, 80, 560, 120, 200, 40, 40);
        Stroke(80, 220, 520, 200, 40, 70, 200);
        Stroke(100, 340, 540, 400, 30, 150, 60);
        return new RgbaImage(w, h, p);
    }

    private static RgbaImage Small()
    {
        const int w = 41, h = 29;
        var rng = new TestPages.Rng(0x5A11);
        var p = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                int v = 200 + x - y + rng.Noise();
                p[i] = TestPages.Clamp(v);
                p[i + 1] = TestPages.Clamp(v - 6);
                p[i + 2] = TestPages.Clamp(v - 14);
                p[i + 3] = 255;
            }
        }
        for (int x = 8; x < 30; x++) p[(14 * w + x) * 4] = p[(14 * w + x) * 4 + 1] = p[(14 * w + x) * 4 + 2] = 40;
        return new RgbaImage(w, h, p);
    }

    // ---- the cut-out

    /// <summary>A w x h photo whose every byte comes from integer arithmetic on (x, y).</summary>
    public static RgbaImage Fixture(int w, int h)
    {
        var p = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                p[i] = (byte)((x * 37 + y * 11) % 256);
                p[i + 1] = (byte)((x / 4 + y / 4) % 2 == 0 ? 40 + (x * 3) % 160 : 220 - (y * 5) % 120);
                p[i + 2] = (byte)((x * y + 3 * x + 7 * y) % 256);
                p[i + 3] = 255;
            }
        }
        return new RgbaImage(w, h, p);
    }

    // ---- the checks

    private static (RgbaImage, int) Blank(string name)
    {
        var pages = TestPages.All();
        switch (name)
        {
            case "blank-300-text": return (TestPages.Enlarged(TestPages.OneTextLine(), 3), 300);
            case "blank-300-noisy": return (TestPages.Enlarged(TestPages.NoisyBlank(), 3), 300);
            case "blank-highlighter":
            {
                var scan = TestPages.Enlarged(TestPages.NoisyBlank(), 1);
                for (int y = 500; y < 515; y++)
                {
                    for (int x = 200; x < 650; x++)
                    {
                        int i = (y * scan.Width + x) * 4;
                        scan.Pixels[i] = 255;
                        scan.Pixels[i + 1] = 245;
                        scan.Pixels[i + 2] = 100;
                    }
                }
                return (scan, 100);
            }
            case "blank-card":
            {
                var rng = new TestPages.Rng(0xCA2D0001);
                const int w = 200, h = 150;
                var p = new byte[w * h * 4];
                for (int i = 0; i < w * h; i++)
                {
                    byte v = TestPages.Clamp(240 + rng.Noise());
                    p[i * 4] = v;
                    p[i * 4 + 1] = v;
                    p[i * 4 + 2] = v;
                    p[i * 4 + 3] = 255;
                }
                for (int x = 30; x < 120; x++) p[(70 * w + x) * 4] = p[(70 * w + x) * 4 + 1] = p[(70 * w + x) * 4 + 2] = 30;
                return (new RgbaImage(w, h, p), 100);
            }
        }
        return (pages["abcdefgh".IndexOf(name[^1])].Page.ToRgba(), 100);
    }

    private static (RgbaImage, int) Patch(string name)
    {
        switch (name)
        {
            case "patch-short": return (TestPages.PatchPage(PatchCode.PatchT, false, TestPages.Straight, 140).ToRgba(), 100);
            case "patch-sheet-100": return (PatchCodeDetector.RenderSheet(PatchCode.PatchT, 8.5, 11, 100).ToRgba(), 100);
            case "patch-sheet-300": return (PatchCodeDetector.RenderSheet(PatchCode.Patch2, 8.5, 11, 300).ToRgba(), 300);
            case "patch-text": return (TestPages.TextPage().ToRgba(), 100);
            case "patch-table": return (TestPages.RuledTable().ToRgba(), 100);
            case "patch-blank": return (TestPages.CleanBlank().ToRgba(), 100);
        }
        var parts = name.Split('-');
        var code = Enum.Parse<PatchCode>(parts[1]);
        bool vertical = parts[2] == "down";
        var turn = parts.Length > 3 ? TestPages.Plus2Point5 : TestPages.Straight;
        return (TestPages.PatchPage(code, vertical, turn).ToRgba(), 100);
    }

    // ---- the spine

    private static (RgbaImage, int) Book(string name) => name switch
    {
        "book-shadowed" => (TestPages.ShadowedBookPage().ToRgba(), 100),
        "book-picture" => (TestPages.PictureBookPage().ToRgba(), 100),
        "book-tint" => (TestPages.TintBookPage().ToRgba(), 100),
        "book-plain" => (TestPages.UnshadowedBookPage().ToRgba(), 100),
        "book-picture-plain" => (TestPages.UnshadowedPictureBookPage().ToRgba(), 100),
        "book-shadowed-300" => (TestPages.Enlarged(TestPages.ShadowedBookPage(), 3), 300),
        "book-picture-300" => (TestPages.Enlarged(TestPages.PictureBookPage(), 3), 300),
        "book-spread" => (TestPages.ShadowedBookSpread().ToRgba(), 100),
        _ => throw new ArgumentException(name),
    };

    /// <summary>The image mirrored left to right.</summary>
    public static RgbaImage Mirrored(RgbaImage image)
    {
        int w = image.Width, h = image.Height;
        var p = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++) Array.Copy(image.Pixels, (y * w + x) * 4, p, (y * w + w - 1 - x) * 4, 4);
        }
        return new RgbaImage(w, h, p);
    }

    /// <summary>The image transposed: pixel (x, y) moves to (y, x).</summary>
    public static RgbaImage Transposed(RgbaImage image)
    {
        int w = image.Width, h = image.Height;
        var p = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++) Array.Copy(image.Pixels, (y * w + x) * 4, p, (x * h + y) * 4, 4);
        }
        return new RgbaImage(h, w, p);
    }

    // ---- glare

    private static RgbaImage Card(string name)
    {
        const int width = 428, height = 270;
        bool glare = name is "card-glare" or "card-glare-specks";
        bool specks = name is "card-specks" or "card-glare-specks";
        bool edge = name == "card-edge";
        (byte r, byte g, byte b) = name == "card-white" ? ((byte)252, (byte)252, (byte)252) : ((byte)214, (byte)220, (byte)226);
        var pixels = new byte[width * height * 4];
        const long rx = 70, ry = 40, cx = 300, cy = 120;
        long r4 = 4 * rx * rx * ry * ry;
        for (int y = 0; y < height; y++)
        {
            for (int x = 0; x < width; x++)
            {
                int cr = r, cg = g, cb = b;
                if (x >= 24 && x < 124 && y >= 60 && y < 200) (cr, cg, cb) = (150, 130, 120);
                for (int i = 0; i < 6; i++)
                {
                    int top = 70 + 24 * i;
                    if (x >= 150 && x < 400 && y >= top && y < top + 8) (cr, cg, cb) = (40, 44, 52);
                }
                if (glare)
                {
                    long dx = 2 * x + 1 - 2 * cx, dy = 2 * y + 1 - 2 * cy;
                    long d = dx * dx * ry * ry + dy * dy * rx * rx;
                    if (d <= r4) (cr, cg, cb) = (255, 255, 255);
                    else if (d <= 2 * r4) (cr, cg, cb) = ((cr + 256) / 2, (cg + 256) / 2, (cb + 256) / 2);
                }
                if (specks && (y == 20 || y == 21 || y == 240 || y == 241) && x >= 10 && (x - 10) % 30 < 2) (cr, cg, cb) = (255, 255, 255);
                if (edge && x < 6) (cr, cg, cb) = (255, 255, 255);
                int p = (y * width + x) * 4;
                pixels[p] = (byte)cr;
                pixels[p + 1] = (byte)cg;
                pixels[p + 2] = (byte)cb;
                pixels[p + 3] = 255;
            }
        }
        return new RgbaImage(width, height, pixels);
    }

    public static Quad Rect(double x0, double y0, double x1, double y1) =>
        new(new PointD(x0, y0), new PointD(x1, y0), new PointD(x1, y1), new PointD(x0, y1));

    // ---- flatten and fingers

    private const int CurvedWidth = 600, CurvedHeight = 400;
    private static readonly byte[] PaperColor = [238, 234, 224];
    private static readonly double[] LineShares = [0.15, 0.3, 0.45, 0.6, 0.75, 0.9];

    private static RgbaImage Curved(string name)
    {
        switch (name)
        {
            case "curved-none-dark": return RgbaImage.Filled(CurvedWidth, CurvedHeight, 40, 40, 40);
            case "curved-none-paper": return RgbaImage.Filled(CurvedWidth, CurvedHeight, PaperColor[0], PaperColor[1], PaperColor[2]);
        }
        double bend = name switch { "curved-30" or "curved-banner" => 30, "curved-12" => 12, _ => 1 };
        var pixels = new byte[CurvedWidth * CurvedHeight * 4];
        Array.Fill(pixels, (byte)255);
        for (int y = 0; y < CurvedHeight; y++)
        {
            for (int x = 0; x < CurvedWidth; x++)
            {
                double u = (double)x / (CurvedWidth - 1);
                double bump = 4 * u * (1 - u);
                double top = bend * bump, bottom = (CurvedHeight - 1) - bend * bump;
                byte[] color = [50, 45, 40];
                if (y >= top && y <= bottom)
                {
                    color = PaperColor;
                    foreach (double share in LineShares)
                    {
                        if (Math.Abs(y - (top + share * (bottom - top))) < 1.5) color = [30, 30, 30];
                    }
                }
                if (name == "curved-banner" && y < 80 && x < CurvedWidth / 2) color = [50, 45, 40];
                int i = (y * CurvedWidth + x) * 4;
                pixels[i] = color[0];
                pixels[i + 1] = color[1];
                pixels[i + 2] = color[2];
            }
        }
        return new RgbaImage(CurvedWidth, CurvedHeight, pixels);
    }

    private static void Paint(RgbaImage page, byte[] color, Func<int, int, bool> inside)
    {
        for (int y = 0; y < page.Height; y++)
        {
            for (int x = 0; x < page.Width; x++)
            {
                if (!inside(x, y)) continue;
                int i = (y * page.Width + x) * 4;
                page.Pixels[i] = color[0];
                page.Pixels[i + 1] = color[1];
                page.Pixels[i + 2] = color[2];
            }
        }
    }

    private static RgbaImage Paper(string name)
    {
        if (name == "paper-warm")
        {
            var warm = RgbaImage.Filled(900, 600, 225, 205, 160);
            Paint(warm, [40, 40, 40], (x, y) => x >= 300 && x < 600 && y >= 200 && y < 203);
            return warm;
        }
        var page = RgbaImage.Filled(900, 600, PaperColor[0], PaperColor[1], PaperColor[2]);
        Paint(page, [40, 40, 40], (x, y) => y >= 150 && y < 450 && (y - 150) % 30 < 3 && x >= 250 && x < 650);
        byte[] skin = [214, 160, 130];
        switch (name)
        {
            case "paper-thumb":
                Paint(page, skin, (x, y) =>
                {
                    double dx = x / 90.0, dy = (y - 300) / 70.0;
                    return dx * dx + dy * dy <= 1;
                });
                break;
            case "paper-picture": Paint(page, skin, (x, y) => x < 220 && y >= 100 && y < 220); break;
            case "paper-island": Paint(page, skin, (x, y) => x >= 30 && x < 90 && y >= 270 && y < 330); break;
        }
        return page;
    }

    // ---- the adjustments

    private static RgbaImage Gradient(int w, int h)
    {
        var p = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                p[i] = (byte)(x * 255 / (w - 1));
                p[i + 1] = (byte)(y * 255 / (h - 1));
                p[i + 2] = (byte)((x + y) * 255 / (w + h - 2));
                p[i + 3] = 255;
            }
        }
        return new RgbaImage(w, h, p);
    }

    private static RgbaImage Marker(int w, int h)
    {
        var image = RgbaImage.Filled(w, h, 250, 250, 245);
        Paint(image, [220, 30, 30], (x, y) => y >= 10 && y < 20 && x >= 8 && x < w - 8);
        Paint(image, [30, 60, 200], (x, y) => y >= 30 && y < 36 && x >= 20 && x < w - 20);
        Paint(image, [20, 20, 20], (x, y) => y >= 50 && y < 53 && x >= 8 && x < w - 30);
        Paint(image, [250, 230, 40], (x, y) => y >= 60 && y < 72 && x >= 16 && x < w - 40);
        return image;
    }

    private static RgbaImage Checker(int w, int h)
    {
        var p = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int i = (y * w + x) * 4;
                byte v = (byte)((x / 4 + y / 4) % 2 == 0 ? 40 : 215);
                p[i] = v;
                p[i + 1] = v;
                p[i + 2] = v;
                p[i + 3] = 255;
            }
        }
        return new RgbaImage(w, h, p);
    }

    private static RgbaImage Halftone(int size, int period)
    {
        var p = new byte[size * size * 4];
        for (int y = 0; y < size; y++)
        {
            for (int x = 0; x < size; x++)
            {
                int dx = x % period - period / 2, dy = y % period - period / 2;
                byte v = (byte)(dx * dx + dy * dy <= period * period / 8 ? 60 : 230);
                int i = (y * size + x) * 4;
                p[i] = v;
                p[i + 1] = v;
                p[i + 2] = v;
                p[i + 3] = 255;
            }
        }
        return new RgbaImage(size, size, p);
    }

    private static RgbaImage Yellowed(int w, int h)
    {
        var p = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                int v = 40 + (x * 200 / (w - 1)) + y / 8;
                int i = (y * w + x) * 4;
                p[i] = TestPages.Clamp(v);
                p[i + 1] = TestPages.Clamp(v * 90 / 100);
                p[i + 2] = TestPages.Clamp(v * 66 / 100);
                p[i + 3] = 255;
            }
        }
        return new RgbaImage(w, h, p);
    }

    /// <summary>A black and white page with specks of 1 to 9 pixels and a few larger marks.</summary>
    private static RgbaImage Specks()
    {
        const int w = 160, h = 120;
        var image = RgbaImage.Filled(w, h, 255, 255, 255);
        int[] sizes = [1, 2, 3, 4, 5, 6, 9];
        for (int k = 0; k < sizes.Length; k++)
        {
            int s = sizes[k], x0 = 10 + k * 20, y0 = 10;
            Paint(image, [0, 0, 0], (x, y) => x >= x0 && x < x0 + s && y >= y0 && y < y0 + s);
            Paint(image, [0, 0, 0], (x, y) => x >= x0 && x < x0 + s && y >= 60 && y < 60 + 1 + k % 3);
        }
        Paint(image, [0, 0, 0], (x, y) => x >= 40 && x < 100 && y >= 90 && y < 96);
        return image;
    }
}
