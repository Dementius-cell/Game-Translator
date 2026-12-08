using System.IO;
using System.Windows.Input;
using GameTranslator.Application.Abstractions;
using GameTranslator.Application.Ocr;
using GameTranslator.UI.Commands;
using GameTranslator.UI.Localization;

namespace GameTranslator.UI.ViewModels;

public sealed partial class MainViewModel
{
    private IVisualCppRuntime? visualCppRuntime;
    private VisualCppRuntimeStatus? visualCppState;
    private string? preparedVisualCppInstaller;
    private string visualCppStatus = string.Empty;

    public string VisualCppStatus
    {
        get => visualCppStatus;
        private set => SetProperty(ref visualCppStatus, value);
    }

    public bool CanOfferVisualCppInstaller => visualCppState?.State == VisualCppRuntimeState.RuntimeMissing
        && !HasPreparedVisualCppInstaller;
    public bool HasPreparedVisualCppInstaller => preparedVisualCppInstaller is not null;
    public ICommand CheckVisualCppRuntimeCommand { get; private set; } = null!;
    public ICommand DownloadVisualCppInstallerCommand { get; private set; } = null!;
    public ICommand OpenVisualCppInstallerFolderCommand { get; private set; } = null!;

    private void ConfigureVisualCppRuntime(IVisualCppRuntime? runtime)
    {
        visualCppRuntime = runtime;
        CheckVisualCppRuntimeCommand = new AsyncRelayCommand(RefreshVisualCppRuntimeAsync, CanManagePortableComponents);
        DownloadVisualCppInstallerCommand = new AsyncRelayCommand(DownloadVisualCppInstallerAsync,
            () => CanManagePortableComponents() && CanOfferVisualCppInstaller);
        OpenVisualCppInstallerFolderCommand = new RelayCommand(OpenVisualCppInstallerFolder,
            () => CanManagePortableComponents() && HasPreparedVisualCppInstaller);
    }

    private void NotifyVisualCppCommands()
    {
        OnPropertyChanged(nameof(CanOfferVisualCppInstaller));
        OnPropertyChanged(nameof(HasPreparedVisualCppInstaller));
        (CheckVisualCppRuntimeCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        (DownloadVisualCppInstallerCommand as AsyncRelayCommand)?.RaiseCanExecuteChanged();
        (OpenVisualCppInstallerFolderCommand as RelayCommand)?.RaiseCanExecuteChanged();
    }

    private async Task RefreshVisualCppRuntimeAsync()
    {
        if (visualCppRuntime is null || !IsPortableComponentMenuVisible)
            return;

        VisualCppStatus = UiText.Get("PortableVcChecking");
        var state = await Task.Run(visualCppRuntime.Check);
        visualCppState = state;
        if (state.State != VisualCppRuntimeState.RuntimeMissing)
            preparedVisualCppInstaller = null;

        VisualCppStatus = state.State switch
        {
            VisualCppRuntimeState.Ready when state.InstalledVersion is { } version =>
                string.Format(UiText.Get("PortableVcReadyVersion"), version),
            VisualCppRuntimeState.Ready => UiText.Get("PortableVcReady"),
            VisualCppRuntimeState.RuntimeMissing when HasPreparedVisualCppInstaller => UiText.Get("PortableVcPrepared"),
            VisualCppRuntimeState.RuntimeMissing => UiText.Get("PortableVcMissing"),
            _ => UiText.Get("PortableVcNativeUnavailable"),
        };
        NotifyVisualCppCommands();
    }

    private async Task<bool> RequireVisualCppRuntimeAsync(bool forTranslation)
    {
        if (!IsPortableComponentMenuVisible || visualCppRuntime is null)
            return true;
        await RefreshVisualCppRuntimeAsync();
        if (visualCppState?.State == VisualCppRuntimeState.Ready)
            return true;

        SelectedWorkspaceTabIndex = OcrPacksWorkspaceTabIndex;
        if (forTranslation)
        {
            PipelineStatus = VisualCppStatus;
            PipelineStatusSeverity = PipelineStatusSeverity.Warning;
            StatusMessage = VisualCppStatus;
        }

        return false;
    }

    private async Task DownloadVisualCppInstallerAsync()
    {
        if (visualCppRuntime is null || !CanManagePortableComponents() || !CanOfferVisualCppInstaller)
            return;

        if (await dialogService.ShowYesNoCancelDialogAsync(UiText.Get("PortableComponents"),
                UiText.Get("PortableVcDownloadConfirm")) != DialogChoice.Yes)
            return;

        await RunPortableInstallationAsync(async token =>
        {
            var result = await Task.Run(() => visualCppRuntime.PrepareInstallerAsync(ComponentActivity, token), token);
            preparedVisualCppInstaller = result.InstallerPath;
            await RefreshVisualCppRuntimeAsync();
            if (visualCppState?.State == VisualCppRuntimeState.Ready)
                return;

            VisualCppStatus = result.State switch
            {
                VisualCppInstallerState.SignatureInvalid => UiText.Get("PortableVcSignatureInvalid"),
                VisualCppInstallerState.NewerVersionPresent => UiText.Get("PortableVcNewer"),
                VisualCppInstallerState.NativeOcrUnavailable => UiText.Get("PortableVcNativeUnavailable"),
                _ => VisualCppStatus,
            };
        });
    }

    private void OpenVisualCppInstallerFolder()
    {
        if (preparedVisualCppInstaller is not { } path)
            return;
        if (File.Exists(path))
            OpenExternalUri(new Uri(Path.GetDirectoryName(path)! + Path.DirectorySeparatorChar));
        else
        {
            preparedVisualCppInstaller = null;
            VisualCppStatus = UiText.Get("PortableVcMissing");
            NotifyVisualCppCommands();
        }
    }
}
