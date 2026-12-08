using System.IO;
using System.Runtime.InteropServices;
using GameTranslator.Application.Ocr;
using GameTranslator.Infrastructure.Ocr;

namespace GameTranslator.Tests.Infrastructure;

public sealed class VisualCppRuntimeTests
{
    [Fact]
    public void MissingSystemLibrary_DoesNotTryTheNativeOcrLibraries()
    {
        var checkedFiles = new List<string>();
        var status = VisualCppRuntime.Check(() => null, (file, flags) =>
        {
            checkedFiles.Add(file);
            Assert.Equal(DllImportSearchPath.System32, flags);
            return file != "vcruntime140_1.dll";
        }, @"C:\portable");

        Assert.Equal(VisualCppRuntimeState.RuntimeMissing, status.State);
        Assert.Equal(new[] { "msvcp140.dll", "vcruntime140.dll", "vcruntime140_1.dll" }, checkedFiles);
    }

    [Fact]
    public void MissingOpenMpRuntime_IsReportedBeforeInstallingGpuComponents()
    {
        var status = VisualCppRuntime.Check(() => new Version(14, 51), (file, flags) =>
        {
            Assert.Equal(DllImportSearchPath.System32, flags);
            return file != "vcomp140.dll";
        }, @"C:\portable");

        Assert.Equal(VisualCppRuntimeState.RuntimeMissing, status.State);
    }

    [Theory]
    [InlineData(true, VisualCppRuntimeState.Ready)]
    [InlineData(false, VisualCppRuntimeState.NativeOcrUnavailable)]
    public void ExistingSystemRuntime_UsesBundledOcrLoadResult(bool canLoadOcr, VisualCppRuntimeState expected)
    {
        var version = new Version(14, 51, 36247, 0);
        var checkedNativeFiles = new List<string>();
        var status = VisualCppRuntime.Check(() => version, (file, flags) =>
        {
            if (flags == DllImportSearchPath.System32)
                return true;
            Assert.Equal(DllImportSearchPath.UseDllDirectoryForDependencies | DllImportSearchPath.System32, flags);
            checkedNativeFiles.Add(file);
            return !file.EndsWith("tesseract55.dll", StringComparison.OrdinalIgnoreCase) || canLoadOcr;
        }, @"C:\portable");

        Assert.Equal(expected, status.State);
        Assert.Equal(version, status.InstalledVersion);
        Assert.Equal(new[] { @"C:\portable\x64\leptonica-1.85.0.dll", @"C:\portable\x64\tesseract55.dll" }, checkedNativeFiles);
    }

    [Fact]
    public void UnsignedFile_IsRejectedByAuthenticodeCheck()
    {
        var path = Path.GetTempFileName();
        try
        {
            File.WriteAllText(path, "unsigned synthetic input");
            Assert.False(MicrosoftInstallerSignature.IsValid(path));
        }
        finally
        {
            File.Delete(path);
        }
    }
}
