using System.IO.Compression;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using GameTranslator.Application.Abstractions;
using GameTranslator.Application.Ocr;

namespace GameTranslator.Infrastructure.Ocr;

internal sealed class GpuComponentInstaller(HttpClient client, ISettingsService settings, InstalledOcrComponents installed) : IGpuComponentInstaller
{
    private const string DirectoryName = "paddle-win-x64-cpython-3.12.10";
    private const string ComponentFolderSetting = "portable-gpu-component-folder";
    private const long ExpandedByteLimit = 6L * 1024 * 1024 * 1024;
    private static readonly PortableComponentCatalog.GpuCatalog Catalog =
        PortableComponentCatalog.Read<PortableComponentCatalog.GpuCatalog>("portable-gpu-artifacts.json");
    private static readonly string BundledWorker = Path.Combine(AppContext.BaseDirectory, "candidate-detector", "paddle_text_detector_worker.py");
    private static readonly string DefaultComponentDirectory = Path.Combine(AppContext.BaseDirectory, "components");
    private static readonly string BundledArtifactsDirectory = Path.Combine(AppContext.BaseDirectory, "ocr-bootstrap");
    private static readonly PortableArtifact[] Artifacts = [Catalog.Python, .. Catalog.Wheels, .. Catalog.Model];
    private readonly PortableArtifactDownloader downloader = new(client);
    private readonly SemaphoreSlim installation = new(1, 1);

    private string? selectedDirectory = settings.GetValue<string>(ComponentFolderSetting);

    public string ComponentDirectory => Volatile.Read(ref selectedDirectory) ?? DefaultComponentDirectory;
    public bool IsInstalled => File.Exists(ResolveWorkerPaths().Python);
    public string TessdataDirectory => installed.TessdataDirectory;
    public string? ReusedRuntimeDirectory => ResolveWorkerPaths().ModelCache is not null ? installed.RuntimeDirectory : null;

    public bool HasNvidiaDriver
    {
        get
        {
            if (!NativeLibrary.TryLoad("nvcuda.dll", typeof(GpuComponentInstaller).Assembly, DllImportSearchPath.System32, out var driver))
                return false;
            NativeLibrary.Free(driver);
            return true;
        }
    }

    public long DownloadBytes => Artifacts.Where(item => !File.Exists(BundledArtifactPath(item))).Sum(item => item.Bytes);
    public long RequiredFreeBytes => ExpandedByteLimit + Catalog.Wheels.Max(item => item.Bytes) + Catalog.Model.Sum(item => item.Bytes);

    internal (string Python, string Worker, string? ModelCache) ResolveWorkerPaths()
    {
        var runtime = Path.Combine(ComponentDirectory, DirectoryName);
        if (File.Exists(Path.Combine(runtime, ".installed")))
            return (Path.Combine(runtime, "python.exe"), Path.Combine(runtime, Path.GetFileName(BundledWorker)), null);
        return installed.ExistingWorker ??
            (Path.Combine(Path.GetDirectoryName(BundledWorker)!, "python.exe"), BundledWorker, null);
    }

    public async Task InstallAsync(string componentDirectory, IProgress<OcrComponentProgress> progress, CancellationToken cancellationToken)
    {
        if (!await installation.WaitAsync(0, cancellationToken))
            throw new InvalidOperationException("GPU component installation is already running.");

        try
        {
            await InstallCoreAsync(Path.GetFullPath(componentDirectory), progress, cancellationToken);
        }
        finally
        {
            installation.Release();
        }
    }

    private async Task InstallCoreAsync(string directory, IProgress<OcrComponentProgress> progress, CancellationToken token)
    {
        if (IsInstalled)
            return;
        if (!HasNvidiaDriver)
            throw new InvalidOperationException("The NVIDIA driver is unavailable. Install a supported NVIDIA driver first.");
        var finalPath = Path.Combine(directory, DirectoryName);
        if (File.Exists(Path.Combine(finalPath, ".installed")) && File.Exists(Path.Combine(finalPath, "python.exe")))
        {
            RememberDirectory(directory);
            return;
        }

        if (Directory.Exists(finalPath))
            throw new IOException("This component folder already contains an incomplete installation. Choose another folder.");

        PortableArtifactDownloader.CheckFreeSpace(directory, RequiredFreeBytes);
        var stage = Path.Combine(directory, $".gpu-install-{Guid.NewGuid():N}");
        Directory.CreateDirectory(stage);
        var download = Path.Combine(stage, ".download");
        try
        {
            long downloaded = 0;
            long expanded = 0;
            var totalBytes = DownloadBytes;
            foreach (var artifact in Artifacts)
            {
                token.ThrowIfCancellationRequested();
                var bundledPath = BundledArtifactPath(artifact);
                var isBundled = File.Exists(bundledPath);
                if (isBundled)
                {
                    progress.Report(new(artifact.File, OcrComponentStage.Verifying, downloaded, totalBytes));
                    await VerifyBundledArtifactAsync(artifact, bundledPath, token);
                }
                else
                {
                    progress.Report(new(artifact.File, OcrComponentStage.Downloading, downloaded, totalBytes));
                    await downloader.DownloadAsync(artifact, download, token,
                        bytes => progress.Report(new(artifact.File, OcrComponentStage.Downloading, downloaded + bytes, totalBytes)));
                    downloaded += artifact.Bytes;
                }

                var input = isBundled ? bundledPath : download;
                progress.Report(new(artifact.File, OcrComponentStage.Installing, downloaded, totalBytes));

                if (artifact.File.EndsWith(".zip", StringComparison.Ordinal) || artifact.File.EndsWith(".whl", StringComparison.Ordinal))
                {
                    expanded += await ExtractAsync(input, stage, artifact.File.EndsWith(".whl", StringComparison.Ordinal),
                        ExpandedByteLimit - expanded, token);
                    if (!isBundled)
                        File.Delete(download);
                }
                else
                {
                    var modelDirectory = Path.Combine(stage, "paddlex-cache", "official_models", "PP-OCRv6_medium_det");
                    Directory.CreateDirectory(modelDirectory);
                    var destination = Path.Combine(modelDirectory, artifact.File);
                    if (isBundled)
                        File.Copy(input, destination);
                    else
                        File.Move(input, destination);
                }
            }

            // The official embeddable distribution keeps library resolution local to its ._pth file.
            await File.WriteAllTextAsync(Path.Combine(stage, "python312._pth"),
                "python312.zip\n.\nLib\\site-packages\nimport site\n", token);
            var stagedWorker = Path.Combine(stage, Path.GetFileName(BundledWorker));
            File.Copy(BundledWorker, stagedWorker);
            progress.Report(new(string.Empty, OcrComponentStage.CheckingRuntime, totalBytes, totalBytes));
            await VerifyRuntimeAsync(stage, stagedWorker, totalBytes, progress, token);
            await File.WriteAllTextAsync(Path.Combine(stage, ".installed"), DirectoryName, token);
            token.ThrowIfCancellationRequested();
            Directory.Move(stage, finalPath);
            RememberDirectory(directory);
        }
        finally
        {
            if (Directory.Exists(stage))
                Directory.Delete(stage, recursive: true);
        }
    }

    private static string BundledArtifactPath(PortableArtifact artifact) =>
        Path.Combine(BundledArtifactsDirectory, artifact.File);

    private static async Task VerifyBundledArtifactAsync(PortableArtifact artifact, string path, CancellationToken token)
    {
        await using var stream = File.OpenRead(path);
        if (stream.Length != artifact.Bytes || !Convert.ToHexString(await SHA256.HashDataAsync(stream, token))
                .Equals(artifact.Sha256, StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException($"The portable archive contains a damaged file: {artifact.File}. Re-extract the original archive.");
    }

    private static async Task VerifyRuntimeAsync(string stage, string worker, long totalBytes,
        IProgress<OcrComponentProgress> progress, CancellationToken token)
    {
        using var detector = new PaddleOcrTextCandidateDetector(new PaddleOcrTextCandidateDetectorOptions
        {
            PythonExecutablePath = Path.Combine(stage, "python.exe"),
            WorkerScriptPath = worker,
            TimingDiagnosticsEnabled = false,
        });
        try
        {
            var initialization = detector.InitializeAsync();
            while (!initialization.IsCompleted)
            {
                var stageStatus = detector.Status.Stage switch
                {
                    DetectorRuntimeStage.LoadingLibraries => OcrComponentStage.LoadingLibraries,
                    DetectorRuntimeStage.LoadingModel => OcrComponentStage.LoadingModel,
                    _ => OcrComponentStage.CheckingRuntime,
                };
                progress.Report(new(string.Empty, stageStatus, totalBytes, totalBytes));
                await Task.WhenAny(initialization, Task.Delay(250, token));
                token.ThrowIfCancellationRequested();
            }
            await initialization;
            if (detector.Status.State == DetectorRuntimeState.Ready)
                return;
            if (detector.Status.Failure == DetectorRuntimeFailure.CudaUnavailable)
                throw new InvalidOperationException("GPU verification failed. Check that the NVIDIA GPU and its driver support CUDA 12.9.");
            throw new InvalidOperationException("GPU verification failed. The downloaded runtime could not start.");
        }
        finally
        {
            await detector.StopAsync();
        }
    }

    private void RememberDirectory(string directory)
    {
        var selection = string.Equals(directory, DefaultComponentDirectory, StringComparison.OrdinalIgnoreCase) ? null : directory;
        settings.SetValue<string?>(ComponentFolderSetting, selection);
        Volatile.Write(ref selectedDirectory, selection);
    }

    private static async Task<long> ExtractAsync(string archive, string stage, bool wheel, long remaining, CancellationToken token)
    {
        using var zip = ZipFile.OpenRead(archive);
        long extracted = 0;
        var sitePackages = Path.Combine(stage, "Lib", "site-packages");
        foreach (var entry in zip.Entries)
        {
            token.ThrowIfCancellationRequested();
            if (entry.Name.Length == 0)
                continue;
            if (entry.Length > remaining - extracted)
                throw new InvalidDataException("The extracted GPU package exceeds its expected disk usage.");
            extracted += entry.Length;

            var path = wheel ? GetWheelTarget(stage, sitePackages, entry.FullName) : Path.Combine(stage, entry.FullName);
            path = Path.GetFullPath(path);
            if (!path.StartsWith(stage + Path.DirectorySeparatorChar, StringComparison.OrdinalIgnoreCase)
                || path[stage.Length..].Contains(':'))
                throw new InvalidDataException("The GPU archive contains a file outside the component folder.");

            Directory.CreateDirectory(Path.GetDirectoryName(path)!);
            await using var source = entry.Open();
            if (File.Exists(path))
            {
                await using var existing = File.OpenRead(path);
                var incomingHash = await SHA256.HashDataAsync(source, token);
                var existingHash = await SHA256.HashDataAsync(existing, token);
                if (!CryptographicOperations.FixedTimeEquals(incomingHash, existingHash))
                    throw new InvalidDataException($"GPU packages contain different copies of {entry.Name}.");
                continue;
            }
            await using var target = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true);
            await source.CopyToAsync(target, token);
        }

        return extracted;
    }

    private static string GetWheelTarget(string runtime, string sitePackages, string path)
    {
        var parts = path.Split('/', 3);
        if (parts.Length != 3 || !parts[0].EndsWith(".data", StringComparison.Ordinal))
            return Path.Combine(sitePackages, path);

        return parts[1] switch
        {
            "purelib" or "platlib" => Path.Combine(sitePackages, parts[2]),
            "scripts" => Path.Combine(runtime, "Scripts", parts[2]),
            "headers" => Path.Combine(runtime, "include", parts[2]),
            "data" => Path.Combine(runtime, parts[2]),
            _ => throw new InvalidDataException("An unsupported GPU wheel layout was encountered."),
        };
    }
}
