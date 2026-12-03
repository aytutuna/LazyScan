namespace LazyScan.Core.Tests;

/// <summary>
/// The glass with an ID card on it, and the sides to lay on a page, for the card vectors (Tests/Fixtures/IdCard/idcard-csharp.json,
/// made from the C# card detector, layout and composer of LazyScan main 14adb5fe): flat-colored rectangles on light gray glass.
/// </summary>
internal static class CardScenes
{
    public static readonly SizeD Card = new(IdCardDetector.CardLongSideInches, IdCardDetector.CardShortSideInches);

    /// <summary>One flat-colored rectangle on a synthetic bed, in inches, turned clockwise by <paramref name="AngleDegrees"/>.</summary>
    public sealed record BedItem(PointD Center, SizeD Size, double AngleDegrees, byte R, byte G, byte B);

    public static readonly string[] Beds = ["card-and-squares", "passport-and-photo", "portrait-card", "nothing-card-sized", "only-small-things", "empty-glass"];

    public static int Dpi(string name) => name == "empty-glass" ? 100 : 300;

    public static RgbaImage Bed(string name) => name switch
    {
        "card-and-squares" => Bed(300, 6.5, 6.5,
            new BedItem(new PointD(2.3, 1.7), Card, 7, 40, 90, 160),
            new BedItem(new PointD(1.2, 5.2), new SizeD(1, 1), 0, 60, 60, 60),
            new BedItem(new PointD(4.6, 4.8), new SizeD(2.6, 2.6), -3, 170, 60, 40)),
        "passport-and-photo" => Bed(300, 8, 9,
            new BedItem(new PointD(2.6, 2.1), new SizeD(4.92, 3.46), -2, 120, 40, 40),
            new BedItem(new PointD(4.2, 6.6), new SizeD(6, 4), 0, 50, 140, 70)),
        "portrait-card" => Bed(300, 5, 6, new BedItem(new PointD(2.4, 3), new SizeD(2.125, 3.37), 0, 200, 120, 30)),
        "nothing-card-sized" => Bed(300, 9, 11, new BedItem(new PointD(4.5, 5.5), new SizeD(7, 9), 0, 90, 90, 160)),
        "only-small-things" => Bed(300, 5, 5, new BedItem(new PointD(1.5, 1.5), new SizeD(1.2, 1.2), 0, 60, 60, 60)),
        "empty-glass" => Bed(100, 6, 5),
        _ => throw new ArgumentException(name),
    };

    /// <summary>A flatbed scan: light gray glass (245) with flat rectangles on it. Pixels whose centre lies inside a rectangle take its color.</summary>
    public static RgbaImage Bed(int dpi, double widthInches, double heightInches, params BedItem[] items)
    {
        int width = (int)Math.Round(widthInches * dpi), height = (int)Math.Round(heightInches * dpi);
        var image = RgbaImage.Filled(width, height, 245, 245, 245);
        foreach (var item in items)
        {
            double a = item.AngleDegrees * Math.PI / 180, cos = Math.Cos(a), sin = Math.Sin(a);
            double cx = item.Center.X * dpi, cy = item.Center.Y * dpi;
            double hw = item.Size.Width * dpi / 2, hh = item.Size.Height * dpi / 2;
            double reach = Math.Sqrt(hw * hw + hh * hh) + 2;
            int minX = Math.Max(0, (int)(cx - reach)), maxX = Math.Min(width - 1, (int)(cx + reach));
            int minY = Math.Max(0, (int)(cy - reach)), maxY = Math.Min(height - 1, (int)(cy + reach));
            for (int y = minY; y <= maxY; y++)
            {
                for (int x = minX; x <= maxX; x++)
                {
                    double dx = x + 0.5 - cx, dy = y + 0.5 - cy;
                    double lx = dx * cos + dy * sin, ly = -dx * sin + dy * cos;
                    if (Math.Abs(lx) > hw || Math.Abs(ly) > hh) continue;
                    int i = (y * width + x) * 4;
                    image.Pixels[i] = item.R;
                    image.Pixels[i + 1] = item.G;
                    image.Pixels[i + 2] = item.B;
                }
            }
        }
        return image;
    }

    public static IdCardSide SolidSide(SizeD inches, int dpi, byte r, byte g, byte b) =>
        new(RgbaImage.Filled((int)Math.Round(inches.Width * dpi, MidpointRounding.AwayFromZero),
                             (int)Math.Round(inches.Height * dpi, MidpointRounding.AwayFromZero), r, g, b), dpi);

    public static DetectedPhotoRegion Region(double x, double y, double widthInches, double heightInches, int dpi = 300, double angle = 0) =>
        new(new PointD(x * dpi, y * dpi), new SizeD(widthInches * dpi, heightInches * dpi), angle);

    public static readonly SizeD Letter = PaperSizes.Inches(PaperSize.Letter)!.Value;
    public static readonly SizeD A4 = PaperSizes.Inches(PaperSize.A4)!.Value;

    /// <summary>The front, the back and the paper of each layout case (inches).</summary>
    public static IReadOnlyList<(SizeD Front, SizeD? Back, SizeD Paper)> Places() =>
    [
        (Card, Card, Letter), (Card, Card, A4), (Card, null, Letter), (new SizeD(2.125, 3.37), null, Letter),
        (new SizeD(7, 5), null, Letter), (new SizeD(7, 5), new SizeD(7, 5), Letter), (new SizeD(3.5, 4.9), new SizeD(3.5, 4.9), Letter),
        (new SizeD(4, 12), new SizeD(7, 5), Letter), (new SizeD(9, 2), null, Letter),
    ];

    /// <summary>Two sides, their resolution, the page's, and the paper of each composing case.</summary>
    public static IReadOnlyList<(IdCardSide Front, IdCardSide? Back, int Dpi, SizeD Paper)> Composes() =>
    [
        (SolidSide(Card, 300, 200, 40, 40), SolidSide(Card, 300, 40, 90, 200), 300, Letter),
        (SolidSide(new SizeD(7, 5), 100, 200, 40, 40), SolidSide(new SizeD(7, 5), 100, 40, 90, 200), 100, Letter),
        (SolidSide(Card, 300, 200, 40, 40), null, 300, A4),
        (SolidSide(Card, 150, 10, 120, 60), null, 300, Letter),
        (SolidSide(new SizeD(1, 0.5), 2400, 200, 40, 40), null, 600, A4),
        (SolidSide(new SizeD(2.125, 3.37), 200, 30, 30, 30), SolidSide(Card, 200, 220, 200, 10), 200, Letter),
    ];
}
