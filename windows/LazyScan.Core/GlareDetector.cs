namespace LazyScan.Core;

/// <summary>
/// How much of a card or a glossy print a camera saw blown out by a reflection (<see cref="PageScanner.MeasureGlare"/>): the
/// share of the measured cells whose every channel is clipped, the share the largest patch of them covers, and whether that patch
/// is large enough to hide what is printed under it.
/// </summary>
public readonly record struct GlareReading(double ClippedShare, double LargestBlobShare, bool HasGlare)
{
    /// <summary>Nothing measured, or no clipped cell.</summary>
    public static GlareReading None => new(0, 0, false);
}

public static class GlareDetector
{
    /// <summary>The camera's one line when a card was taken with glare on it.</summary>
    public static string Hint => Loc.T("Tilt to avoid glare");
}
