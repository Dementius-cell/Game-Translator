using System.Diagnostics;
using GameTranslator.Application.Ocr;

namespace GameTranslator.Infrastructure.Ocr;

internal sealed partial class VisualCppRuntime
{
    private const long InstallerMaxBytes = 100_000_000;

    public async Task<VisualCppInstallerResult> PrepareInstallerAsync(
        IProgress<OcrComponentProgress> progress, CancellationToken cancellationToken)
    {
        var before = Check();
        if (before.State != VisualCppRuntimeState.RuntimeMissing)
            return ResultWithoutInstaller(before);

        var folder = Directory.CreateTempSubdirectory("gt-visual-cpp-");
        var path = Path.Combine(folder.FullName, InstallerFile);
        var keepVerifiedInstaller = false;
        try
        {
            await DownloadAsync(path, progress, cancellationToken);
            progress.Report(new(InstallerFile, OcrComponentStage.Verifying, 0, 0));
            if (!MicrosoftInstallerSignature.IsValid(path))
                return new(VisualCppInstallerState.SignatureInvalid);

            cancellationToken.ThrowIfCancellationRequested();
            before = Check();
            if (before.State != VisualCppRuntimeState.RuntimeMissing)
                return ResultWithoutInstaller(before);

            var packageVersion = ParseVersion(FileVersionInfo.GetVersionInfo(path).ProductVersion?.Split(' ').FirstOrDefault());
            if (before.InstalledVersion is { } installed && (packageVersion is null || installed > packageVersion))
                return new(VisualCppInstallerState.NewerVersionPresent);

            keepVerifiedInstaller = true;
            return new(VisualCppInstallerState.ReadyToLaunch, path);
        }
        finally
        {
            if (!keepVerifiedInstaller)
            {
                try { folder.Delete(recursive: true); }
                catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { }
            }
        }
    }

    private static VisualCppInstallerResult ResultWithoutInstaller(VisualCppRuntimeStatus status) =>
        new(status.State == VisualCppRuntimeState.Ready
            ? VisualCppInstallerState.AlreadyReady : VisualCppInstallerState.NativeOcrUnavailable);

    private async Task DownloadAsync(string path, IProgress<OcrComponentProgress> progress, CancellationToken cancellationToken)
    {
        progress.Report(new(InstallerFile, OcrComponentStage.Downloading, 0, 0));
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromMinutes(3));
        var token = timeout.Token;
        try
        {
            using var response = await client.GetAsync(DownloadUri, HttpCompletionOption.ResponseHeadersRead, token);
            response.EnsureSuccessStatusCode();
            if (response.RequestMessage?.RequestUri?.Scheme != Uri.UriSchemeHttps)
                throw new InvalidDataException("The Visual C++ download did not use HTTPS.");
            var total = response.Content.Headers.ContentLength ?? 0;
            if (total > InstallerMaxBytes)
                throw new InvalidDataException("The Visual C++ installer exceeds the download size limit.");

            await using var source = await response.Content.ReadAsStreamAsync(token);
            await using var destination = new FileStream(path, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true);
            var buffer = new byte[65536];
            long downloaded = 0;
            int count;
            while ((count = await source.ReadAsync(buffer.AsMemory(), token)) != 0)
            {
                downloaded += count;
                if (downloaded > InstallerMaxBytes)
                    throw new InvalidDataException("The Visual C++ installer exceeds the download size limit.");
                await destination.WriteAsync(buffer.AsMemory(0, count), token);
                progress.Report(new(InstallerFile, OcrComponentStage.Downloading, downloaded, total));
            }
        }
        catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
        {
            throw new InvalidOperationException("The Visual C++ download timed out. Check the connection and try again.");
        }
        catch (HttpRequestException exception)
        {
            throw new InvalidOperationException("Could not download Visual C++ from Microsoft. Check the connection and try again.", exception);
        }
    }
}
