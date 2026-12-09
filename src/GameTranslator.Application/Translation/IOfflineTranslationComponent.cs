using GameTranslator.Application.Ocr;

namespace GameTranslator.Application.Translation;

public interface IOfflineTranslationComponent
{
    OfflineComputeSettings Compute { get; }
    bool NeedsGpuBackend { get; }
    Task InstallGpuBackendAsync(IProgress<OcrComponentProgress> progress, CancellationToken token);
    string ProviderId { get; }
    bool IsInstalled { get; }
    long DownloadBytes { get; }
    Task InstallAsync(IProgress<OcrComponentProgress> progress, CancellationToken token);
    void Remove();
}
