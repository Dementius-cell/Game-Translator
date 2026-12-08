namespace GameTranslator.Application.Ocr;

public interface IVisualCppRuntime
{
    VisualCppRuntimeStatus Check();
    Task<VisualCppInstallerResult> PrepareInstallerAsync(IProgress<OcrComponentProgress> progress, CancellationToken cancellationToken);
}

public enum VisualCppRuntimeState { Ready, RuntimeMissing, NativeOcrUnavailable }

public sealed record VisualCppRuntimeStatus(VisualCppRuntimeState State, Version? InstalledVersion = null);

public enum VisualCppInstallerState { ReadyToLaunch, AlreadyReady, SignatureInvalid, NewerVersionPresent, NativeOcrUnavailable }

public sealed record VisualCppInstallerResult(VisualCppInstallerState State, string? InstallerPath = null);
