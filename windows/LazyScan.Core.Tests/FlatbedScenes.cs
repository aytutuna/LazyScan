namespace LazyScan.Core.Tests;

/// <summary>
/// Three scans at 300 dpi, drawn the same way every time, for the flatbed vectors (Tests/Fixtures/Flatbed/flatbed-csharp.json,
/// made from the C# page, sheet and photo code of LazyScan main c473acc7): a text page lying 3 degrees turned, a sheet
/// 2 degrees turned on a dark backdrop, and a bed with three photos.
/// </summary>
internal static class FlatbedScenes
{
    public const int Dpi = 300;

    /// <summary>The photos the Rust scanner finds on <paramref name="image"/> scanned at <paramref name="dpi"/>.</summary>
    public static IReadOnlyList<DetectedPhotoRegion> Detect(RgbaImage image, int dpi, PhotoDetectorOptions? options = null)
    {
        using var scan = FlatbedScanner.Open(image, dpi);
        return scan.DetectPhotoRegions(options ?? new PhotoDetectorOptions());
    }

    public static readonly string[] Names = ["text-page", "sheet-on-backdrop", "three-photos"];

    public static RgbaImage Scene(string name) => name switch
    {
        "text-page" => Enlarged(TestPages.Turned(TestPages.TextPage(), TestPages.Plus3, 245).ToRgba(), 3),
        "sheet-on-backdrop" => Enlarged(TestPages.SheetOnBackdrop(TestPages.Plus2, 245, 250, 2, 0x5EE70001).ToRgba(), 3),
        "three-photos" => Bed(
        [
            (new PointD(600, 700), new SizeD(900, 600), -15, (0.80, 0.12, 0.12)),
            (new PointD(1800, 800), new SizeD(700, 700), 0, (0.10, 0.25, 0.80)),
            (new PointD(1100, 2300), new SizeD(1000, 700), 20, (0.10, 0.60, 0.18)),
        ]),
        _ => throw new ArgumentException(name),
    };

    /// <summary>Every pixel of <paramref name="image"/> as a factor × factor block.</summary>
    private static RgbaImage Enlarged(RgbaImage image, int factor)
    {
        int w = image.Width * factor, h = image.Height * factor;
        var pixels = new byte[w * h * 4];
        for (int y = 0; y < h; y++)
        {
            for (int x = 0; x < w; x++)
            {
                Array.Copy(image.Pixels, ((y / factor) * image.Width + x / factor) * 4, pixels, (y * w + x) * 4, 4);
            }
        }
        return new RgbaImage(w, h, pixels);
    }

    /// <summary>Light-gray glass with filled rectangles turned about their centers (positive angles clockwise on screen).</summary>
    private static RgbaImage Bed(IReadOnlyList<(PointD Center, SizeD Size, double Angle, (double R, double G, double B) Color)> photos)
    {
        const int width = 2550, height = 3300;
        byte bg = (byte)Math.Round(0.96 * 255);
        var image = RgbaImage.Filled(width, height, bg, bg, bg);
        foreach (var photo in photos)
        {
            double angle = photo.Angle * Math.PI / 180, cos = Math.Cos(angle), sin = Math.Sin(angle);
            double hw = photo.Size.Width / 2, hh = photo.Size.Height / 2, halfDiag = Math.Sqrt(hw * hw + hh * hh);
            byte r = (byte)Math.Round(photo.Color.R * 255), g = (byte)Math.Round(photo.Color.G * 255), b = (byte)Math.Round(photo.Color.B * 255);
            for (int py = Math.Max(0, (int)(photo.Center.Y - halfDiag)); py <= Math.Min(height - 1, (int)Math.Ceiling(photo.Center.Y + halfDiag)); py++)
            {
                for (int px = Math.Max(0, (int)(photo.Center.X - halfDiag)); px <= Math.Min(width - 1, (int)Math.Ceiling(photo.Center.X + halfDiag)); px++)
                {
                    double dx = px + 0.5 - photo.Center.X, dy = py + 0.5 - photo.Center.Y;
                    if (Math.Abs(dx * cos + dy * sin) > hw || Math.Abs(-dx * sin + dy * cos) > hh) continue;
                    int i = (py * width + px) * 4;
                    image.Pixels[i] = r;
                    image.Pixels[i + 1] = g;
                    image.Pixels[i + 2] = b;
                }
            }
        }
        return image;
    }
}
