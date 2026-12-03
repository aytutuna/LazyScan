namespace LazyScan.Core;

/// <summary>
/// A page cut into a one-bit text mask at the page's own resolution (<see cref="Bilevel"/> layout,
/// 0 = ink) and a low-resolution color background with the ink filled in from the paper around it:
/// the two layers of a mixed-raster PDF page. The Rust scanner makes it (<see cref="PageScanner.SplitText(RgbaImage, int)"/>).
/// </summary>
/// <param name="Mask">The ink, packed as <see cref="Bilevel"/>, <paramref name="Width"/> × <paramref name="Height"/> pixels.</param>
/// <param name="Background">The page without its ink, at about <see cref="BackgroundDpi"/>.</param>
public sealed record TextSplit(byte[] Mask, int Width, int Height, RgbaImage Background)
{
    /// <summary>The background's resolution in dots per inch.</summary>
    public const int BackgroundDpi = 100;
}
