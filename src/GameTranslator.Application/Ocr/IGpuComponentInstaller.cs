namespace GameTranslator.Application.Ocr;

public interface IGpuComponentInstaller
{
    string ComponentDirectory { get; }
    string TessdataDirectory { get; }
    string? ReusedRuntimeDirectory { get; }
    bool IsInstalled { get; }
    bool HasNvidiaDriver { get; }
    long DownloadBytes { get; }
    long RequiredFreeBytes { get; }

    Task InstallAsync(string componentDirectory, IProgress<OcrComponentProgress> progress, CancellationToken cancellationToken);
}

public enum OcrComponentStage { Downloading, Verifying, Installing, CheckingRuntime, LoadingLibraries, LoadingModel }

public sealed record OcrComponentProgress(string File, OcrComponentStage Stage, long DownloadedBytes, long TotalBytes);
