using System.Runtime.InteropServices;
using GameTranslator.Application.Ocr;
using Microsoft.Win32;

namespace GameTranslator.Infrastructure.Ocr;

internal sealed partial class VisualCppRuntime(HttpClient client) : IVisualCppRuntime
{
    internal static readonly Uri DownloadUri = new("https://aka.ms/vc14/vc_redist.x64.exe");
    private const string InstallerFile = "vc_redist.x64.exe";
    private static readonly string[] RuntimeLibraries = ["msvcp140.dll", "vcruntime140.dll", "vcruntime140_1.dll", "vcomp140.dll"];
    private static readonly string[] NativeOcrLibraries = ["leptonica-1.85.0.dll", "tesseract55.dll"];

    public VisualCppRuntimeStatus Check() => Check(ReadInstalledVersion, TryLoadLibrary, AppContext.BaseDirectory);

    internal static VisualCppRuntimeStatus Check(
        Func<Version?> readVersion, Func<string, DllImportSearchPath, bool> load, string appDirectory)
    {
        var version = readVersion();
        if (!RuntimeLibraries.All(name => load(name, DllImportSearchPath.System32)))
            return new(VisualCppRuntimeState.RuntimeMissing, version);

        var nativePath = Path.Combine(appDirectory, "x64");
        var flags = DllImportSearchPath.UseDllDirectoryForDependencies | DllImportSearchPath.System32;
        var ready = NativeOcrLibraries.All(name => load(Path.Combine(nativePath, name), flags));
        return new(ready ? VisualCppRuntimeState.Ready : VisualCppRuntimeState.NativeOcrUnavailable, version);
    }

    private static bool TryLoadLibrary(string file, DllImportSearchPath searchPath)
    {
        if (!NativeLibrary.TryLoad(file, typeof(VisualCppRuntime).Assembly, searchPath, out var handle))
            return false;
        NativeLibrary.Free(handle);
        return true;
    }

    internal static Version? ParseVersion(string? version) =>
        Version.TryParse(version?.TrimStart('v', 'V'), out var parsed) ? parsed : null;

    private static Version? ReadInstalledVersion()
    {
        try
        {
            using var root = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64);
            using var key = root.OpenSubKey(@"SOFTWARE\Microsoft\VisualStudio\14.0\VC\Runtimes\x64");
            return key?.GetValue("Installed") is 1 ? ParseVersion(key.GetValue("Version") as string) : null;
        }
        catch (Exception exception) when (exception is UnauthorizedAccessException or System.Security.SecurityException or IOException)
        {
            return null;
        }
    }
}
