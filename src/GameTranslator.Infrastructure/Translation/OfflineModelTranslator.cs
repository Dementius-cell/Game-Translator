using GameTranslator.Application.Ocr;
using GameTranslator.Application.Translation;

namespace GameTranslator.Infrastructure.Translation;

internal sealed class OfflineModelTranslator(OfflineModelComponent component, OfflineModelSession session)
    : ITranslatorProvider, IOfflineTranslationComponent
{
    public OfflineComputeSettings Compute => session.Compute;
    public bool NeedsGpuBackend => File.Exists(component.Server) && !component.HasGpuBackend;
    public Task InstallGpuBackendAsync(IProgress<OcrComponentProgress> progress, CancellationToken token) =>
        component.InstallGpuBackendAsync(progress, token);
    public string ProviderId => component.ProviderId;
    public bool IsInstalled => component.IsInstalled;
    public long DownloadBytes => component.DownloadBytes;
    public Task InstallAsync(IProgress<OcrComponentProgress> progress, CancellationToken token) =>
        component.InstallAsync(progress, token);
    public void Remove() => session.Remove(component);
    public Task<TranslateResponse> TranslateAsync(TranslateRequest request, CancellationToken cancellationToken = default) =>
        session.TranslateAsync(component, request, cancellationToken);
}
