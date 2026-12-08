using GameTranslator.Application.Ocr;
using GameTranslator.Domain.Profiles;
using Windows.Globalization;
using Windows.Media.Ocr;

namespace GameTranslator.Infrastructure.Ocr;

public sealed class OcrLanguagePackService : IOcrLanguagePackService
{
    private static readonly Uri WindowsLanguageSettingsUri = new("ms-settings:regionlanguage");
    private static readonly Uri TesseractFastDataBaseUri = new("https://github.com/tesseract-ocr/tessdata_fast");
    private static readonly IReadOnlyDictionary<string, PortableArtifact> Catalog =
        PortableComponentCatalog.Read<PortableArtifact[]>("portable-tesseract-artifacts.json")
            .ToDictionary(item => Path.GetFileNameWithoutExtension(item.File), StringComparer.Ordinal);

    private readonly PortableArtifactDownloader downloader;
    private readonly IReadOnlyDictionary<string, PortableArtifact> artifacts;
    private readonly string tessdataPath;

    public OcrLanguagePackService(HttpClient httpClient)
        : this(httpClient, Path.Combine(AppContext.BaseDirectory, "tessdata"))
    {
    }

    public OcrLanguagePackService(HttpClient httpClient, string tessdataPath)
        : this(httpClient, tessdataPath, Catalog)
    {
    }

    internal OcrLanguagePackService(HttpClient httpClient, string tessdataPath, IReadOnlyDictionary<string, PortableArtifact> artifacts)
    {
        downloader = new(httpClient ?? throw new ArgumentNullException(nameof(httpClient)));
        this.artifacts = artifacts;
        this.tessdataPath = string.IsNullOrWhiteSpace(tessdataPath)
            ? Path.Combine(AppContext.BaseDirectory, "tessdata")
            : tessdataPath.Trim();
    }

    public Task<OcrLanguagePackStatus> CheckAsync(
        string engineId,
        string languageTag,
        OcrOrientationMode orientationMode,
        CancellationToken cancellationToken = default)
    {
        cancellationToken.ThrowIfCancellationRequested();
        ArgumentException.ThrowIfNullOrWhiteSpace(engineId);
        ArgumentException.ThrowIfNullOrWhiteSpace(languageTag);

        if (string.Equals(engineId, OcrSettings.WindowsEngineId, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(CheckWindowsOcrLanguage(languageTag, orientationMode));
        }

        if (string.Equals(engineId, OcrSettings.TesseractEngineId, StringComparison.OrdinalIgnoreCase))
        {
            return Task.FromResult(CheckTesseractLanguage(languageTag, orientationMode));
        }

        return Task.FromResult(new OcrLanguagePackStatus(
            engineId,
            languageTag,
            orientationMode,
            IsReady: false,
            CanInstall: false,
            $"OCR engine '{engineId}' is not supported for language pack management."));
    }

    public Task<OcrLanguagePackInstallResult> InstallAsync(
        string engineId, string languageTag, OcrOrientationMode orientationMode,
        CancellationToken cancellationToken = default) =>
        InstallAsync(engineId, languageTag, orientationMode, progress: null, cancellationToken: cancellationToken);

    public async Task<OcrLanguagePackInstallResult> InstallAsync(
        string engineId, string languageTag, OcrOrientationMode orientationMode,
        IProgress<OcrComponentProgress>? progress, CancellationToken cancellationToken = default)
    {
        var status = await CheckAsync(engineId, languageTag, orientationMode, cancellationToken);
        if (status.IsReady)
        {
            return new OcrLanguagePackInstallResult(true, status.Message);
        }

        if (string.Equals(engineId, OcrSettings.WindowsEngineId, StringComparison.OrdinalIgnoreCase))
        {
            return new OcrLanguagePackInstallResult(
                false,
                "Windows OCR language packs are installed through Windows language settings. Add the language and OCR/handwriting features there, then check again.",
                WindowsLanguageSettingsUri);
        }

        if (!status.CanInstall || !string.Equals(engineId, OcrSettings.TesseractEngineId, StringComparison.OrdinalIgnoreCase))
        {
            return new OcrLanguagePackInstallResult(false, status.Message);
        }

        var requiredLanguages = GetRequiredTesseractLanguages(languageTag, orientationMode);
        try
        {
            var missing = requiredLanguages.Where(language => !File.Exists(Path.Combine(tessdataPath, $"{language}.traineddata")))
                .Select(language => artifacts[language]).ToArray();
            var total = missing.Sum(artifact => artifact.Bytes);
            PortableArtifactDownloader.CheckFreeSpace(tessdataPath, total);
            Directory.CreateDirectory(tessdataPath);
            long downloaded = 0;
            foreach (var artifact in missing)
            {
                await DownloadTesseractLanguageAsync(artifact, downloaded, total, progress, cancellationToken);
                downloaded += artifact.Bytes;
            }
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or InvalidOperationException)
        {
            return new OcrLanguagePackInstallResult(false, exception.Message);
        }

        return new OcrLanguagePackInstallResult(
            true,
            $"Ready: Tesseract OCR {DescribeTesseractLanguage(languageTag, orientationMode)} uses {FormatTrainedDataFiles(requiredLanguages)}.");
    }

    private static OcrLanguagePackStatus CheckWindowsOcrLanguage(
        string languageTag,
        OcrOrientationMode orientationMode)
    {
        try
        {
            var language = new Language(languageTag);
            if (OcrEngine.TryCreateFromLanguage(language) is not null)
            {
                return new OcrLanguagePackStatus(
                    OcrSettings.WindowsEngineId,
                    languageTag,
                    orientationMode,
                    IsReady: true,
                    CanInstall: false,
                    $"Windows OCR language '{languageTag}' is installed and available.");
            }

            var installedLanguages = OcrEngine.AvailableRecognizerLanguages
                .Select(item => item.LanguageTag)
                .OrderBy(item => item, StringComparer.OrdinalIgnoreCase)
                .ToArray();
            var installedSummary = installedLanguages.Length == 0
                ? "No Windows OCR languages are currently reported by the system."
                : $"Installed Windows OCR languages: {string.Join(", ", installedLanguages)}.";

            return new OcrLanguagePackStatus(
                OcrSettings.WindowsEngineId,
                languageTag,
                orientationMode,
                IsReady: false,
                CanInstall: true,
                $"Windows OCR language '{languageTag}' is not installed or not available. {installedSummary}",
                WindowsLanguageSettingsUri);
        }
        catch (Exception)
        {
            return new OcrLanguagePackStatus(
                OcrSettings.WindowsEngineId,
                languageTag,
                orientationMode,
                IsReady: false,
                CanInstall: false,
                "Windows OCR is unavailable on this system.");
        }
    }

    private OcrLanguagePackStatus CheckTesseractLanguage(
        string languageTag,
        OcrOrientationMode orientationMode)
    {
        string[] requiredLanguages;
        try
        {
            requiredLanguages = GetRequiredTesseractLanguages(languageTag, orientationMode);
        }
        catch (OcrEngineException exception)
        {
            return new OcrLanguagePackStatus(
                OcrSettings.TesseractEngineId,
                languageTag,
                orientationMode,
                IsReady: false,
                CanInstall: false,
                exception.Message);
        }

        var missingLanguages = requiredLanguages
            .Where(language => !File.Exists(Path.Combine(tessdataPath, $"{language}.traineddata")))
            .ToArray();
        if (missingLanguages.Length == 0)
        {
            return new OcrLanguagePackStatus(
                OcrSettings.TesseractEngineId,
                languageTag,
                orientationMode,
                IsReady: true,
                CanInstall: false,
                $"Ready: Tesseract OCR {DescribeTesseractLanguage(languageTag, orientationMode)} uses {FormatTrainedDataFiles(requiredLanguages)}.");
        }

        return new OcrLanguagePackStatus(
            OcrSettings.TesseractEngineId,
            languageTag,
            orientationMode,
            IsReady: false,
            CanInstall: missingLanguages.All(artifacts.ContainsKey),
            $"Missing: Tesseract OCR {DescribeTesseractLanguage(languageTag, orientationMode)} needs {FormatTrainedDataFiles(missingLanguages)}.",
            TesseractFastDataBaseUri)
        {
            DownloadBytes = missingLanguages.Where(artifacts.ContainsKey).Sum(language => artifacts[language].Bytes),
        };
    }

    private static string DescribeTesseractLanguage(string languageTag, OcrOrientationMode orientationMode)
    {
        return $"{languageTag} {orientationMode}";
    }

    private static string FormatTrainedDataFiles(IEnumerable<string> languages)
    {
        return string.Join(", ", languages.Select(language => $"{language}.traineddata"));
    }

    private static string[] GetRequiredTesseractLanguages(string languageTag, OcrOrientationMode orientationMode)
    {
        var languages = TesseractOcrEngine.MapLanguage(languageTag, orientationMode);
        if (orientationMode == OcrOrientationMode.Auto)
            languages += "+" + TesseractOcrEngine.MapLanguage(languageTag, OcrOrientationMode.Vertical);
        return languages
            .Split('+', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Distinct(StringComparer.Ordinal)
            .ToArray();
    }

    private async Task DownloadTesseractLanguageAsync(PortableArtifact artifact, long downloaded, long total,
        IProgress<OcrComponentProgress>? progress, CancellationToken cancellationToken)
    {
        var target = Path.Combine(tessdataPath, artifact.File);
        var temporary = $"{target}.{Guid.NewGuid():N}.download";
        try
        {
            await downloader.DownloadAsync(artifact, temporary, cancellationToken,
                bytes => progress?.Report(new(artifact.File, OcrComponentStage.Downloading, downloaded + bytes, total)));
            progress?.Report(new(artifact.File, OcrComponentStage.Installing, downloaded + artifact.Bytes, total));
            cancellationToken.ThrowIfCancellationRequested();
            try
            {
                File.Move(temporary, target);
            }
            catch (IOException) when (File.Exists(target))
            {
                // A concurrent install finished first.
            }
        }
        finally
        {
            File.Delete(temporary);
        }
    }
}
