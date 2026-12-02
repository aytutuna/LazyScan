using System.Runtime.InteropServices;
using uniffi.lazy_scan_ffi;

namespace LazyScan.Core;

/// <summary>
/// LazyKit's Rust scanner (lazy-scan-ffi) and, when the corner model's file is there, DocAligner's FastViT-T8 on ONNX Runtime's
/// CPU (see Models\DocAligner-LICENSE.txt next to the app). The model and the runtime library are read when the first photo
/// needs them. Without the file there is no model and the page search stands in. Calls into Rust that fail give the answer the
/// code gave before the move (no page found, page not cut) instead of an exception.
/// </summary>
public sealed class ScanEngine : IDisposable
{
    public const string ModelFileName = "fastvit_t8_h_e_bifpn_256_fp32.onnx";

    public static string DefaultModelPath => Path.Combine(AppContext.BaseDirectory, "Models", ModelFileName);

    /// <summary>The library next to the app (a publish), else where the package puts it for the architecture (a build).</summary>
    public static string OnnxRuntimePath
    {
        get
        {
            string beside = Path.Combine(AppContext.BaseDirectory, "onnxruntime.dll");
            if (File.Exists(beside)) return beside;
            string arch = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "win-arm64" : "win-x64";
            return Path.Combine(AppContext.BaseDirectory, "runtimes", arch, "native", "onnxruntime.dll");
        }
    }

    internal Scanner Native { get; }

    public bool HasModel { get; }

    private ScanEngine(Scanner native, bool hasModel)
    {
        Native = native;
        HasModel = hasModel;
    }

    /// <summary>The scanner with the model at <paramref name="modelPath"/> (next to the app by default), or without when it is not there.</summary>
    public static ScanEngine Create(string? modelPath = null, string? onnxRuntimePath = null)
    {
        modelPath ??= DefaultModelPath;
        if (!File.Exists(modelPath)) return new ScanEngine(new Scanner(), false);
        return new ScanEngine(Scanner.WithModel(new ModelFile(modelPath), onnxRuntimePath ?? OnnxRuntimePath, 0), true);
    }

    /// <summary>Loads the model now, so that a start-up check sees it and ONNX Runtime open. False when it does not.</summary>
    public bool TryLoadModel()
    {
        try
        {
            Native.Ready();
            return true;
        }
        catch (Exception)
        {
            return false;
        }
    }

    /// <summary>An upright photo held for its import: its page looked for, then cut along corners.</summary>
    public PhotoScanner Open(RgbaImage photo) => new(this, photo);

    public void Dispose() => Native.Dispose();

    private sealed class ModelFile(string path) : ModelSource
    {
        public byte[] Model() => File.ReadAllBytes(path);
    }

    internal static ScanImage Image(RgbaImage image) => new((uint)image.Width, (uint)image.Height, image.Pixels);

    internal static RgbaImage Image(ScanImage image) => new((int)image.Width, (int)image.Height, image.Pixels);

    internal static ScanQuad Corners(Quad quad) =>
        new(Point(quad.TopLeft), Point(quad.TopRight), Point(quad.BottomRight), Point(quad.BottomLeft));

    internal static Quad Corners(ScanQuad quad) =>
        new(Point(quad.TopLeft), Point(quad.TopRight), Point(quad.BottomRight), Point(quad.BottomLeft));

    private static ScanPoint Point(PointD p) => new(p.X, p.Y);

    private static PointD Point(ScanPoint p) => new(p.X, p.Y);
}
