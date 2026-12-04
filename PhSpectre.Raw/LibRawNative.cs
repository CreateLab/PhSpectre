using System.Reflection;
using System.Runtime.InteropServices;

namespace PhSpectre.Raw;

internal static unsafe class LibRawNative
{
    private const string Library = "phraw";

    static LibRawNative() => NativeLibrary.SetDllImportResolver(typeof(LibRawNative).Assembly, Resolve);

    [DllImport(Library, EntryPoint = "phraw_version")]
    private static extern IntPtr VersionNative();

    [DllImport(Library, EntryPoint = "phraw_identify")]
    public static extern int Identify(byte* data, nuint size, out int width, out int height);

    [DllImport(Library, EntryPoint = "phraw_develop")]
    public static extern int Develop(byte* data, nuint size, int half, int highQuality, out IntPtr image);

    [DllImport(Library, EntryPoint = "phraw_width")]
    public static extern int Width(IntPtr image);

    [DllImport(Library, EntryPoint = "phraw_height")]
    public static extern int Height(IntPtr image);

    [DllImport(Library, EntryPoint = "phraw_pixels")]
    public static extern ushort* Pixels(IntPtr image);

    [DllImport(Library, EntryPoint = "phraw_release")]
    public static extern void Release(IntPtr image);

    public static string Version() => Marshal.PtrToStringAnsi(VersionNative()) ?? string.Empty;

    private static IntPtr Resolve(string name, Assembly assembly, DllImportSearchPath? searchPath)
    {
        if (name != Library) return IntPtr.Zero;
        var file = OperatingSystem.IsWindows() ? "phraw.dll" : OperatingSystem.IsMacOS() ? "libphraw.dylib" : "libphraw.so";
        var path = Path.Combine(AppContext.BaseDirectory, "runtimes", RuntimeFolder(), "native", file);
        if (!File.Exists(path)) return IntPtr.Zero;
        if (OperatingSystem.IsWindows() && Path.Combine(Path.GetDirectoryName(path)!, "vcomp140.dll") is var openMp && File.Exists(openMp))
            NativeLibrary.TryLoad(openMp, out _);
        return NativeLibrary.TryLoad(path, out var handle) ? handle : IntPtr.Zero;
    }

    private static string RuntimeFolder()
    {
        var os = OperatingSystem.IsWindows() ? "win" : OperatingSystem.IsMacOS() ? "osx" : "linux";
        var arch = RuntimeInformation.ProcessArchitecture == Architecture.Arm64 ? "arm64" : "x64";
        return $"{os}-{arch}";
    }
}
