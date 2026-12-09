using System.IO;
using GameTranslator.Application.Translation;
using System.Windows.Input;
using GameTranslator.Application.Abstractions;
using GameTranslator.Application.Ocr;
using GameTranslator.Domain.Profiles;
using GameTranslator.UI.Commands;
using GameTranslator.UI.Localization;
using Microsoft.Win32;

namespace GameTranslator.UI.ViewModels;

public sealed partial class MainViewModel
{
    private readonly IReadOnlyList<IOfflineTranslationComponent> offlineModels;
    public OfflineComputeSettings? OfflineCompute => offlineModels.FirstOrDefault()?.Compute;
    public IOfflineTranslationComponent? SelectedOfflineModel => offlineModels.FirstOrDefault(model =>
        string.Equals(model.ProviderId, TranslatorProvider, StringComparison.OrdinalIgnoreCase));
    public bool IsOfflineProvider => string.Equals(TranslatorProvider, "Hy-MT3", StringComparison.OrdinalIgnoreCase) ||
        string.Equals(TranslatorProvider, "TranslateGemma 4B", StringComparison.OrdinalIgnoreCase);
    public ICommand ManageOfflineTranslationCommand { get; private set; } = null!;
    public string OfflineComponentAction => UiText.Get(SelectedOfflineModel?.IsInstalled == true ? "HyMtRemove" : "HyMtInstall");

    public ICommand InstallLlmGpuCommand { get; private set; } = null!;

    private async Task InstallLlmGpuAsync()
    {
        var model = SelectedOfflineModel;
        if (model?.NeedsGpuBackend != true) return;
        if (await dialogService.ShowYesNoCancelDialogAsync("GPU", UiText.Get("LlmGpuConfirm")) != DialogChoice.Yes) return;
        await RunPortableInstallationAsync(token => Task.Run(() => model.InstallGpuBackendAsync(ComponentActivity, token), token));
        OnPropertyChanged(nameof(SelectedOfflineModel));
    }

    private async Task ManageOfflineTranslationAsync()
    {
        var offlineTranslation = SelectedOfflineModel;
        if (offlineTranslation is null) return;
        bool removing = offlineTranslation.IsInstalled;
        var prompt = removing ? string.Format(UiText.Get("HyMtRemoveConfirm"), offlineTranslation.ProviderId) :
            string.Format(UiText.Get(offlineTranslation.ProviderId == "TranslateGemma 4B" ? "GemmaConfirm" : "HyMtConfirm"), FormatComponentSize(offlineTranslation.DownloadBytes));
        if (await dialogService.ShowYesNoCancelDialogAsync(offlineTranslation.ProviderId, prompt) != DialogChoice.Yes) return;
        await RunPortableInstallationAsync(async token =>
        {
            if (removing) await Task.Run(offlineTranslation.Remove, token);
            else await Task.Run(() => offlineTranslation.InstallAsync(ComponentActivity, token), token);
            ComponentStatus = string.Format(UiText.Get(removing ? "HyMtRemoved" : "HyMtReady"), offlineTranslation.ProviderId);
        });
        OnPropertyChanged(nameof(SelectedOfflineModel));
        OnPropertyChanged(nameof(OfflineComponentAction));
    }

    private IGpuComponentInstaller? gpuComponents;
    private CancellationTokenSource? componentCancellation;
    private string? componentFolder;
    private string? portableLanguage = "eng";
    private string componentStatus = string.Empty;
    private bool useEmergencyWindowsOcr;

    public IReadOnlyList<TesseractLanguageInfo> PortableLanguages => TesseractLanguageCatalog.Languages;

    public bool UseEmergencyWindowsOcr
    {
        get => useEmergencyWindowsOcr;
        set
        {
            if (CanManagePortableComponents())
                SetProperty(ref useEmergencyWindowsOcr, value);
        }
    }

    private async Task<bool> IsPortableOcrReadyAsync(GameProfile profile)
    {
        if (!UseEmergencyWindowsOcr)
            return await RequireVisualCppRuntimeAsync(forTranslation: true);

        if (profile.OcrSettings.OrientationMode != OcrOrientationMode.Horizontal
            || profile.OcrSettings.ExperimentalMultilingual
            || !string.Equals(profile.OcrSettings.Engine, OcrSettings.WindowsEngineId, StringComparison.OrdinalIgnoreCase))
        {
            PipelineStatus = UiText.Get("PortableEmergencyProfile");
            StatusMessage = PipelineStatus;
            return false;
        }

        foreach (var language in profile.OcrZones.Select(zone => zone.ResolveOcrLanguage(profile.TranslatorSettings.SourceLanguage)).Distinct())
        {
            var status = await ocrLanguagePackService.CheckAsync(OcrSettings.WindowsEngineId, language, OcrOrientationMode.Horizontal);
            if (!status.IsReady)
            {
                PipelineStatus = status.Message;
                StatusMessage = PipelineStatus;
                return false;
            }
        }

        return true;
    }

    public bool IsPortableComponentMenuVisible => gpuComponents is not null &&
        File.Exists(Path.Combine(AppContext.BaseDirectory, "portable-components.enabled"));

    public string? PortableLanguage
    {
        get => portableLanguage;
        set => SetProperty(ref portableLanguage, value);
    }

    public string ComponentStatus
    {
        get => componentStatus;
        private set => SetProperty(ref componentStatus, value);
    }

    public PortableComponentActivity ComponentActivity { get; } = new();

    public ICommand OpenPortableComponentsCommand { get; private set; } = null!;
    public ICommand SelectComponentFolderCommand { get; private set; } = null!;
    public ICommand InstallGpuComponentsCommand { get; private set; } = null!;
    public ICommand InstallPortableLanguageCommand { get; private set; } = null!;
    public ICommand CancelPortableComponentCommand { get; private set; } = null!;

    private void ConfigurePortableComponents(IGpuComponentInstaller? installer)
    {
        InstallLlmGpuCommand = new AsyncRelayCommand(InstallLlmGpuAsync, () => !IsBusy && !IsLiveTranslationRunning);
        ManageOfflineTranslationCommand = new AsyncRelayCommand(ManageOfflineTranslationAsync,
            () => SelectedOfflineModel is not null && !IsBusy && !IsLiveTranslationRunning);
        gpuComponents = installer;
        componentFolder = installer?.ComponentDirectory;
        OpenPortableComponentsCommand = new RelayCommand(() =>
        {
            SelectedWorkspaceTabIndex = OcrPacksWorkspaceTabIndex;
            if (!IsBusy)
                ReportComponentStatus();
        });
        SelectComponentFolderCommand = new RelayCommand(SelectComponentFolder, CanManagePortableComponents);
        InstallGpuComponentsCommand = new AsyncRelayCommand(InstallGpuComponentsAsync, CanManagePortableComponents);
        InstallPortableLanguageCommand = new AsyncRelayCommand(InstallPortableLanguageAsync, CanManagePortableComponents);
        CancelPortableComponentCommand = new RelayCommand(CancelPortableComponentInstall, () => componentCancellation is { IsCancellationRequested: false });
    }

    public bool CanChangePortableComponents => IsPortableComponentMenuVisible && !IsBusy && !IsLiveTranslationRunning;
    private bool CanManagePortableComponents() => CanChangePortableComponents;

    private void NotifyPortableComponentCommandState()
    {
        OnPropertyChanged(nameof(CanChangePortableComponents));
        (SelectComponentFolderCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (InstallGpuComponentsCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        (InstallPortableLanguageCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        (CancelPortableComponentCommand as RelayCommand)?.RaiseCanExecuteChanged();
        (InstallLlmGpuCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        (ManageOfflineTranslationCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        NotifyVisualCppCommands();
    }

    internal void CancelPortableComponentInstall()
    {
        if (componentCancellation is not { IsCancellationRequested: false } cancellation)
            return;
        cancellation.Cancel();
        ComponentActivity.RequestCancellation();
        NotifyPortableComponentCommandState();
    }

    private void SelectComponentFolder()
    {
        var dialog = new OpenFolderDialog { Title = UiText.Get("PortableChooseFolder") };
        if (dialog.ShowDialog() == true)
        {
            componentFolder = dialog.FolderName;
            ReportComponentStatus();
        }
    }

    private void ReportComponentStatus()
    {
        if (gpuComponents is null)
            return;
        if (gpuComponents.ReusedRuntimeDirectory is { } shared)
        {
            ComponentStatus = string.Format(UiText.Get("PortableGpuReuse"), shared);
            return;
        }

        var state = gpuComponents.IsInstalled ? "PortableGpuInstalled"
            : gpuComponents.HasNvidiaDriver ? "PortableGpuMissing" : "PortableDriverMissing";
        ComponentStatus = UiText.Get(state) + "\n" + string.Format(UiText.Get("PortableFolder"), componentFolder);
    }

    private async Task InstallGpuComponentsAsync()
    {
        if (!CanManagePortableComponents() || gpuComponents is null || componentFolder is null)
            return;
        if (gpuComponents.IsInstalled)
        {
            ReportComponentStatus();
            return;
        }
        if (!await RequireVisualCppRuntimeAsync(forTranslation: false))
            return;
        if (!gpuComponents.HasNvidiaDriver)
        {
            ComponentStatus = UiText.Get("PortableDriverMissing");
            return;
        }

        var folder = componentFolder;
        var message = string.Format(UiText.Get("PortableGpuConfirm"), FormatComponentSize(gpuComponents.DownloadBytes),
            FormatComponentSize(gpuComponents.RequiredFreeBytes), folder);
        if (await dialogService.ShowYesNoCancelDialogAsync(UiText.Get("PortableComponents"), message) != DialogChoice.Yes)
            return;

        await RunPortableInstallationAsync(async token =>
        {
            await Task.Run(() => gpuComponents.InstallAsync(folder, ComponentActivity, token), token);
            ReportComponentStatus();
            if (detectorRuntime?.Status.State is DetectorRuntimeState.Unavailable or DetectorRuntimeState.NotStarted)
                _ = detectorRuntime.InitializeAsync(retry: true);
        });
    }

    private async Task InstallPortableLanguageAsync()
    {
        if (!CanManagePortableComponents() || string.IsNullOrEmpty(PortableLanguage))
            return;

        var language = PortableLanguage;
        var status = await ocrLanguagePackService.CheckAsync(OcrSettings.TesseractEngineId, language, OcrOrientationMode.Horizontal);
        if (!status.CanInstall)
        {
            ComponentStatus = status.Message;
            return;
        }

        var folder = gpuComponents!.TessdataDirectory;
        var message = string.Format(UiText.Get("PortableLanguageConfirm"), language, FormatComponentSize(status.DownloadBytes), folder);
        if (await dialogService.ShowYesNoCancelDialogAsync(UiText.Get("PortableComponents"), message) != DialogChoice.Yes)
            return;

        await RunPortableInstallationAsync(async token =>
        {
            ComponentStatus = string.Format(UiText.Get("PortableLanguageInstalling"), language);
            var result = await Task.Run(() => ocrLanguagePackService.InstallAsync(
                OcrSettings.TesseractEngineId, language, OcrOrientationMode.Horizontal, ComponentActivity, token), token);
            ComponentStatus = result.Message;
            RefreshValidationState();
        });
    }

    private async Task RunPortableInstallationAsync(Func<CancellationToken, Task> install)
    {
        using var lifetime = new CancellationTokenSource();
        componentCancellation = lifetime;
        ComponentStatus = string.Empty;
        ComponentActivity.Start();
        IsBusy = true;
        try
        {
            await install(lifetime.Token);
        }
        catch (OperationCanceledException) when (lifetime.IsCancellationRequested)
        {
            ComponentStatus = UiText.Get("PortableCancelled");
        }
        catch (UnauthorizedAccessException)
        {
            ComponentStatus = UiText.Get("PortableAccessDenied");
        }
        catch (IOException exception) when ((exception.HResult & 0xFFFF) is 39 or 112)
        {
            ComponentStatus = UiText.Get("PortableDiskFull");
        }
        catch (Exception exception) when (exception is IOException or InvalidOperationException or InvalidDataException or ArgumentException)
        {
            ComponentStatus = exception.Message;
        }
        finally
        {
            ComponentActivity.Stop();
            componentCancellation = null;
            IsBusy = false;
        }
    }

    private Task<OcrLanguagePackInstallResult> InstallListedLanguageAsync(
        string engine, string language, OcrOrientationMode orientation, CancellationToken token) =>
        IsPortableComponentMenuVisible
            ? Task.Run(() => ocrLanguagePackService.InstallAsync(engine, language, orientation, ComponentActivity, token), token)
            : ocrLanguagePackService.InstallAsync(engine, language, orientation, token);

    private static string FormatComponentSize(long bytes) => PortableComponentActivity.FormatSize(bytes);
}
