using System.Globalization;
using System.IO;
using System.Net;
using System.Reflection;
using System.Runtime.Loader;
using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using GameTranslator.Application.Abstractions;
using GameTranslator.Application.Cache;
using GameTranslator.Application.Capture;
using GameTranslator.Application.Credentials;
using GameTranslator.Application.Debug;
using GameTranslator.Application.Hotkeys;
using GameTranslator.Application.Ocr;
using GameTranslator.Application.Overlay;
using GameTranslator.Application.Pipeline;
using GameTranslator.Application.Profiles;
using GameTranslator.Application.Translation;
using GameTranslator.Application.Updates;
using GameTranslator.Domain.Profiles;

namespace GameTranslator.Tests.Smoke;

public sealed class ProfileManagerViewModelTests
{
    private sealed class TestGamepads : IGamepadInputSource
    {
        public GamepadInputState?[] States { get; } = new GamepadInputState?[4];
        public int Calls { get; private set; }
        public bool Fail { get; set; }
        public GamepadInputState? Read(int slot)
        {
            Calls++;
            if (Fail) throw new System.ComponentModel.Win32Exception(5);
            return States[slot];
        }
    }

    [Fact]
    public void GamepadTracker_RecordsEdgesCombinationsAndReconnectWithoutReservedBits()
    {
        var type = LoadUiAssembly().GetType("GameTranslator.UI.Services.GamepadButtonTracker", true)!;
        var tracker = Activator.CreateInstance(type)!;
        string[] Observe(GamepadInputState? state) => ((IEnumerable<string>)type.GetMethod("Observe")!.Invoke(tracker, [state])!).ToArray();
        Assert.Empty(Observe(null));
        Assert.Equal(new[] { "Connected", "DPadUp", "Start", "Back", "LeftStick", "RightStick", "LB", "RB", "A", "B", "X", "Y" },
            Observe(new(0xfff1, 0, 0, 0, 0, 0, 0)));
        Assert.Empty(Observe(new(0xfff1, 0, 0, 0, 0, 0, 0)));
        Assert.Empty(Observe(new(0, 0, 0, 0, 0, 0, 0)));
        Assert.Equal(new[] { "A" }, Observe(new(0x1000, 0, 0, 0, 0, 0, 0)));
        Assert.Equal(new[] { "Disconnected" }, Observe(null));
        Assert.Empty(Observe(null));
        Assert.Equal(new[] { "Connected", "A" }, Observe(new(0x1000, 0, 0, 0, 0, 0, 0)));
    }

    [Fact]
    public void GamepadTracker_AnalogHysteresisSuppressesJitterAndRearmsAfterRelease()
    {
        var type = LoadUiAssembly().GetType("GameTranslator.UI.Services.GamepadButtonTracker", true)!;
        var tracker = Activator.CreateInstance(type)!;
        string[] Observe(GamepadInputState state) => ((IEnumerable<string>)type.GetMethod("Observe")!.Invoke(tracker, [state])!).ToArray();
        Assert.Equal(new[] { "Connected" }, Observe(new(0, 30, 30, 16000, -16000, 16000, -16000)));
        Assert.Equal(new[] { "LT", "RT", "LeftStickRight", "LeftStickDown", "RightStickLeft", "RightStickUp" },
            Observe(new(0, 31, 255, 16001, short.MinValue, short.MinValue, short.MaxValue)));
        Assert.Empty(Observe(new(0, 25, 25, 13000, -13000, -13000, 13000)));
        Assert.Empty(Observe(new(0, 20, 20, 12000, -12000, -12000, 12000)));
        Assert.Equal(new[] { "LT", "LeftStickLeft", "RightStickDown" }, Observe(new(0, 31, 0, short.MinValue, 0, 0, short.MinValue)));
    }

    [Fact]
    public async Task GamepadRecorder_UsesSlotsAndStopsOnOptOutStopAndDispose()
    {
        await RunOnStaThreadAsync(() =>
        {
            var vm = CreateMainViewModel(new InMemoryProfileRepository(), new TestSettingsService());
            var window = new Window();
            new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
            var pads = new TestGamepads();
            pads.States[0] = new(0x1000, 0, 0, 0, 0, 0, 0);
            pads.States[3] = new(0x2000, 0, 0, 0, 0, 0, 0);
            var type = LoadUiAssembly().GetType("GameTranslator.UI.Services.LiveButtonRecorder", true)!;
            using var recorder = (IDisposable)Activator.CreateInstance(type,
                BindingFlags.Instance | BindingFlags.NonPublic, null, [window, vm, pads], null)!;
            var poll = type.GetMethod("PollGamepads", BindingFlags.Instance | BindingFlags.NonPublic)!;
            var timer = (System.Windows.Threading.DispatcherTimer)type.GetField("gamepadTimer", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(recorder)!;
            void Poll() => poll.Invoke(recorder, [null, EventArgs.Empty]);
            Poll();
            Assert.Equal(0, pads.Calls);
            SetPropertyValue(vm, "DiagnosticsButtons", true);
            SetPropertyValue(vm, "IsLiveTranslationRunning", true);
            Assert.True(timer.IsEnabled);
            Poll();
            Poll();
            Assert.Equal(6, pads.Calls); // Connected slots repeat; absent slots are throttled.
            var report = new StringBuilder();
            vm.GetType().GetMethod("AppendButtonLog", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(vm, [report]);
            Assert.Contains("Button=Gamepad1.A", report.ToString());
            Assert.Contains("Button=Gamepad4.B", report.ToString());
            Assert.Equal(1, report.ToString().Split("Button=Gamepad1.A").Length - 1);
            SetPropertyValue(vm, "DiagnosticsInput", false);
            Assert.False(timer.IsEnabled);
            Poll();
            Assert.Equal(6, pads.Calls);
            SetPropertyValue(vm, "DiagnosticsInput", true);
            Assert.True(timer.IsEnabled);
            Poll();
            Assert.Equal(10, pads.Calls);
            SetPropertyValue(vm, "IsLiveTranslationRunning", false);
            Assert.False(timer.IsEnabled);
            Poll();
            Assert.Equal(10, pads.Calls);
            SetPropertyValue(vm, "IsLiveTranslationRunning", true);
            pads.Fail = true;
            Poll();
            Assert.False(timer.IsEnabled);
            Assert.Contains("XInput unavailable", (string)vm.GetType().GetProperty("GamepadCaptureStatus", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(vm)!);
            recorder.Dispose();
            var calls = pads.Calls;
            Poll();
            Assert.Equal(calls, pads.Calls);
            window.Close();
        });
    }

    [Fact]
    public async Task ClearDiagnostics_DeletesOwnedFilesAndPreservesCustomDirectoryContent()
    {
        var sandbox = Path.Combine(Path.GetTempPath(), "gt-cleanup-" + Guid.NewGuid());
        var root = Path.Combine(sandbox, "Diagnostics");
        var custom = Path.Combine(sandbox, "custom");
        Directory.CreateDirectory(custom);
        foreach (var folder in new[] { "Live", "Frames/session", "Detector" })
        {
            Directory.CreateDirectory(Path.Combine(root, folder));
            File.WriteAllText(Path.Combine(root, folder, "sample.txt"), "synthetic");
        }
        File.WriteAllText(Path.Combine(custom, "game-translator-live-test.txt"), "synthetic");
        File.WriteAllText(Path.Combine(custom, "keep.txt"), "unrelated");
        File.WriteAllText(Path.Combine(sandbox, "settings.json"), "{}");
        try
        {
            var type = LoadUiAssembly().GetType("GameTranslator.UI.Services.DiagnosticsCleanupService", true)!;
            var service = (IDiagnosticsCleanupService)Activator.CreateInstance(type, new TestApplicationLogger(), root)!;
            var result = await service.ClearAsync(custom);
            Assert.Equal(4, result.DeletedFiles);
            Assert.Equal(36, result.DeletedBytes);
            Assert.Equal(0, result.SkippedEntries);
            Assert.True(File.Exists(Path.Combine(custom, "keep.txt")));
            Assert.True(File.Exists(Path.Combine(sandbox, "settings.json")));
            Assert.False(Directory.Exists(Path.Combine(root, "Frames/session")));
            Assert.Equal(0, (await service.ClearAsync(custom)).DeletedFiles);
        }
        finally { Directory.Delete(sandbox, true); }
    }

    [Fact]
    public async Task ClearDiagnostics_SkipsLockedFilesAndLinkedDirectories()
    {
        var sandbox = Path.Combine(Path.GetTempPath(), "gt-cleanup-" + Guid.NewGuid());
        var root = Path.Combine(sandbox, "Diagnostics");
        var live = Path.Combine(root, "Live");
        var outside = Path.Combine(sandbox, "outside");
        Directory.CreateDirectory(live);
        Directory.CreateDirectory(outside);
        var kept = Path.Combine(outside, "keep.txt");
        File.WriteAllText(kept, "synthetic");
        var link = Path.Combine(live, "linked");
        try
        {
            // Directory junctions exercise reparse handling without symlink privileges.
            var start = new System.Diagnostics.ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = true };
            start.ArgumentList.Add("-NoProfile");
            start.ArgumentList.Add("-NonInteractive");
            start.ArgumentList.Add("-Command");
            start.ArgumentList.Add($"New-Item -ItemType Junction -Path '{link.Replace("'", "''")}' -Target '{outside.Replace("'", "''")}' -ErrorAction Stop | Out-Null");
            using var process = System.Diagnostics.Process.Start(start)!;
            await process.WaitForExitAsync();
            Assert.Equal(0, process.ExitCode);
            var type = LoadUiAssembly().GetType("GameTranslator.UI.Services.DiagnosticsCleanupService", true)!;
            var service = (IDiagnosticsCleanupService)Activator.CreateInstance(type, new TestApplicationLogger(), root)!;
            var locked = Path.Combine(live, "locked.txt");
            using (var stream = new FileStream(locked, FileMode.Create, FileAccess.ReadWrite, FileShare.None))
            {
                File.WriteAllText(Path.Combine(live, "available.txt"), "synthetic");
                var result = await service.ClearAsync(live);
                Assert.Equal(1, result.DeletedFiles);
                Assert.Equal(2, result.SkippedEntries);
                Assert.True(File.Exists(kept));
                Assert.True(File.Exists(locked));
            }
            Assert.Equal(1, (await service.ClearAsync(live)).DeletedFiles);
            // A configured report directory must not follow a linked ancestor either.
            Assert.Equal(2, (await service.ClearAsync(link)).SkippedEntries);
            Assert.True(File.Exists(kept));
        }
        finally
        {
            if (Directory.Exists(link)) Directory.Delete(link);
            Directory.Delete(sandbox, true);
        }
    }

    [Theory]
    [InlineData("IsBusy")]
    [InlineData("IsLiveTranslationRunning")]
    public async Task ClearDiagnostics_IsUnavailableDuringWork(string property)
    {
        var model = CreateMainViewModel(new InMemoryProfileRepository(), new TestSettingsService());
        SetPropertyValue(model, property, true);
        var command = Assert.IsAssignableFrom<ICommand>(GetPropertyValue(model, "ClearDiagnosticsCommand"));
        Assert.False(command.CanExecute(null));
        await InvokeTaskMethodAsync(model, "ClearDiagnosticsAsync");
        Assert.Equal(string.Empty, GetPropertyValue(model, "DiagnosticsCleanupStatus"));
        SetPropertyValue(model, property, false);
        Assert.True(command.CanExecute(null));
    }

    [Fact]
    public async Task TranslateOnceHotkey_WhenBusy_DoesNotStartOrStopWork()
    {
        var model = CreateMainViewModel(new InMemoryProfileRepository(), new TestSettingsService());
        SetPropertyValue(model, "IsBusy", true);
        var method = model.GetType().GetMethod("HandleGlobalHotkeyAsync", BindingFlags.Instance | BindingFlags.NonPublic)!;
        await (Task)method.Invoke(model, new object[] { GlobalHotkeyAction.TranslateOnce })!;
        Assert.True((bool)GetPropertyValue(model, "IsBusy")!);
        Assert.Contains("wait for the current operation", (string)GetPropertyValue(model, "StatusMessage")!, StringComparison.Ordinal);
    }

    [Fact]
    public async Task StaticMenu_PersistsPerZoneAndSurvivesEditorReload()
    {
        var repository = new InMemoryProfileRepository();
        var model = CreateMainViewModel(repository, new TestSettingsService());
        InvokeMethod(model, "BeginCreateProfile");
        SetPropertyValue(model, "ProfileName", "Synthetic menu");
        SetPropertyValue(model, "TranslatorProvider", "Google");
        SetPropertyValue(model, "SourceLanguage", "en");
        SetPropertyValue(model, "TargetLanguage", "ru");
        InvokeMethod(model, "AddZone");
        var zone = GetPropertyValue(model, "SelectedZone")!;
        SetPropertyValue(zone, "ContentLayoutMode", ContentLayoutMode.StaticMenu);
        Assert.Equal("Menu / Interface", GetPropertyValue(zone, "ContentLayoutModeSummary"));
        await InvokeTaskMethodAsync(model, "SaveAsync");
        var saved = Assert.Single(await repository.ListAsync());
        Assert.Equal(ContentLayoutMode.StaticMenu, Assert.Single(saved.OcrZones).ContentLayoutMode);
        var editorType = zone.GetType();
        var reloaded = editorType.GetMethod("FromModel")!.Invoke(null, new object[] { saved.OcrZones[0] })!;
        Assert.Equal(ContentLayoutMode.StaticMenu, GetPropertyValue(reloaded, "ContentLayoutMode"));
    }

    [Theory]
    [InlineData("ru-RU", "jpn+chi_sim+chi_tra", 3)]
    [InlineData("en-US", "jpn+chi_sim+chi_tra", 3)]
    [InlineData("ru-RU", "jpn+eng", 1)]
    [InlineData("en-US", "rus+eng", 1)]
    [InlineData("en-US", "chi_sim+chi_tra", 2)]
    [InlineData("ru-RU", "jpn_vert+chi_tra_vert", 2)]
    [InlineData("en-US", "", 1)]
    public void AutoOcrAdvice_ExplainsSelectionWithoutChangingIt(string culture, string selection, int paragraphs)
    {
        var previous = CultureInfo.CurrentUICulture;
        try
        {
            CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            var model = CreateMainViewModel(new InMemoryProfileRepository(), new TestSettingsService());
            var changed = new List<string>();
            ((System.ComponentModel.INotifyPropertyChanged)model).PropertyChanged += (_, e) => changed.Add(e.PropertyName!);
            SetPropertyValue(model, "AutoOcrLanguageSelection", selection);
            var advice = (string)GetPropertyValue(model, "AutoOcrLanguageAdvice")!;
            Assert.Equal(paragraphs, advice.Split("\n\n").Length);
            Assert.StartsWith(culture == "ru-RU" ? "Выбирайте" : "Select only", advice);
            Assert.Equal(selection, GetPropertyValue(model, "AutoOcrLanguageSelection"));
            Assert.Contains("AutoOcrLanguageAdvice", changed);
            SetPropertyValue(model, "AutoOcrLanguageSearch", "no-such-language");
            Assert.Equal(advice, GetPropertyValue(model, "AutoOcrLanguageAdvice"));
            SetPropertyValue(model, "AutoOcrLanguageSelection", "eng");
            Assert.Single(((string)GetPropertyValue(model, "AutoOcrLanguageAdvice")!).Split("\n\n"));
        }
        finally { CultureInfo.CurrentUICulture = previous; }
    }

    [Fact]
    public async Task InstallAllTesseractLanguages_UsesEntireCatalogWithoutChangingAutoSelection()
    {
        var packs = new TestOcrLanguagePackService();
        var model = CreateMainViewModel(new InMemoryProfileRepository(), new TestSettingsService(), ocrLanguagePackService: packs);
        SetPropertyValue(model, "AutoOcrLanguageSelection", "chi_tra+eng");
        await InvokeTaskMethodAsync(model, "InstallAllTesseractLanguagesAsync");
        Assert.Equal(TesseractLanguageCatalog.Languages.Select(l => l.Code), packs.Installs.Select(i => i.LanguageTag));
        Assert.All(packs.Installs, i => Assert.Equal(OcrSettings.TesseractEngineId, i.EngineId));
        Assert.Equal("chi_tra+eng", GetPropertyValue(model, "AutoOcrLanguageSelection"));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public async Task InstallAllTesseractLanguages_HandlesFailureOrCancellationAndCanRetry(bool cancel)
    {
        var packs = new TestOcrLanguagePackService();
        var model = CreateMainViewModel(new InMemoryProfileRepository(), new TestSettingsService(), ocrLanguagePackService: packs);
        packs.OnInstall = () =>
        {
            if (cancel) ((ICommand)GetPropertyValue(model, "CancelAllTesseractLanguagesCommand")!).Execute(null);
            else throw new IOException("Test download failure");
        };
        await InvokeTaskMethodAsync(model, "InstallAllTesseractLanguagesAsync");
        Assert.Equal(cancel ? 1 : TesseractLanguageCatalog.Languages.Count, packs.Installs.Count);
        Assert.Equal(false, GetPropertyValue(model, "IsBusy"));
        Assert.True(((ICommand)GetPropertyValue(model, "InstallAllTesseractLanguagesCommand")!).CanExecute(null));
        Assert.False(((ICommand)GetPropertyValue(model, "CancelAllTesseractLanguagesCommand")!).CanExecute(null));
        packs.OnInstall = null;
        packs.Installs.Clear();
        await InvokeTaskMethodAsync(model, "InstallAllTesseractLanguagesAsync");
        Assert.Equal(TesseractLanguageCatalog.Languages.Count, packs.Installs.Count);
    }

    [Fact]
    public void AutoOcrLanguages_CheckboxesUpdateSelectionAndRejectEmptySet()
    {
        var model = CreateMainViewModel(new InMemoryProfileRepository(), new TestSettingsService());
        ConfigureValidDraftProfile(model, "Selected languages");
        SetPropertyValue(model, "OcrEngine", "Tesseract");
        SetPropertyValue(model, "ExperimentalMultilingualOcr", true);
        SetPropertyValue(model, "AutoOcrLanguageSelection", "chi_tra+eng");
        var items = ((System.Collections.IEnumerable)GetPropertyValue(model, "AutoOcrLanguages")!).Cast<object>().ToArray();
        var selectedCollection = GetPropertyValue(model, "SelectedAutoOcrLanguages")!;
        var changes = new List<System.Collections.Specialized.NotifyCollectionChangedAction>();
        ((System.Collections.Specialized.INotifyCollectionChanged)selectedCollection).CollectionChanged += (_, e) => changes.Add(e.Action);
        Assert.Equal(new[] { "chi_tra", "eng" }, items.Where(i => (bool)GetPropertyValue(i, "IsSelected")!).Select(i => GetPropertyValue(i, "Code")));
        SetPropertyValue(items.Single(i => (string)GetPropertyValue(i, "Code")! == "eng"), "IsSelected", false);
        Assert.Same(selectedCollection, GetPropertyValue(model, "SelectedAutoOcrLanguages"));
        Assert.Equal(new[] { System.Collections.Specialized.NotifyCollectionChangedAction.Remove }, changes);
        Assert.Equal("chi_tra", GetPropertyValue(model, "AutoOcrLanguageSelection"));
        SetPropertyValue(model, "AutoOcrLanguageSearch", " JAPAN ");
        var filtered = ((System.Collections.IEnumerable)GetPropertyValue(model, "FilteredAutoOcrLanguages")!).Cast<object>();
        Assert.Equal("jpn", GetPropertyValue(Assert.Single(filtered), "Code"));
        var selected = ((System.Collections.IEnumerable)GetPropertyValue(model, "SelectedAutoOcrLanguages")!).Cast<object>();
        Assert.Equal("chi_tra", GetPropertyValue(Assert.Single(selected), "Code"));
        SetPropertyValue(model, "AutoOcrLanguageSearch", "традиционный");
        filtered = ((System.Collections.IEnumerable)GetPropertyValue(model, "FilteredAutoOcrLanguages")!).Cast<object>();
        Assert.Equal("chi_tra", GetPropertyValue(Assert.Single(filtered), "Code"));
        SetPropertyValue(model, "AutoOcrLanguageSearch", "no-such-language");
        Assert.Empty(((System.Collections.IEnumerable)GetPropertyValue(model, "FilteredAutoOcrLanguages")!).Cast<object>());

        SetPropertyValue(items.Single(i => (string)GetPropertyValue(i, "Code")! == "chi_tra"), "IsSelected", false);
        Assert.Equal(true, GetPropertyValue(model, "HasOcrEngineValidationError"));
    }

    [Fact]
    public void MultilingualOrientationSelector_UpdatesWhenAutoOcrTogglesWithEnglishSource()
    {
        var model = CreateMainViewModel(new InMemoryProfileRepository(), new TestSettingsService());
        ConfigureValidDraftProfile(model, "Orientation selector");
        SetPropertyValue(model, "SourceLanguage", "en");
        SetPropertyValue(model, "OcrEngine", "Tesseract");
        SetPropertyValue(model, "ExperimentalMultilingualOcr", false);
        Assert.Equal(true, GetPropertyValue(model, "IsOcrOrientationSelectionEnabled"));
        var changed = new List<string>();
        ((System.ComponentModel.INotifyPropertyChanged)model).PropertyChanged += (_, e) => changed.Add(e.PropertyName!);
        SetPropertyValue(model, "ExperimentalMultilingualOcr", true);
        Assert.Equal(true, GetPropertyValue(model, "IsOcrOrientationSelectionEnabled"));
        Assert.Contains("IsOcrOrientationSelectionEnabled", changed);
        Assert.Contains("OcrOrientationSelectionToolTip", changed);
        Assert.Contains("OcrOrientations", changed);
        foreach (var mode in Enum.GetValues<OcrOrientationMode>())
        {
            SetPropertyValue(model, "OcrOrientationMode", mode);
            Assert.Equal(mode, GetPropertyValue(model, "OcrOrientationMode"));
        }
        SetPropertyValue(model, "ExperimentalMultilingualOcr", false);
        Assert.Equal(true, GetPropertyValue(model, "IsOcrOrientationSelectionEnabled"));
    }

    [Theory]
    [InlineData(OcrOrientationMode.Horizontal)]
    [InlineData(OcrOrientationMode.Auto)]
    [InlineData(OcrOrientationMode.Vertical)]
    public async Task MultilingualExperiment_PersistsAndDisablesWithoutChangingSavedSourceLanguage(OcrOrientationMode orientation)
    {
        var repository = new InMemoryProfileRepository();
        var settings = new TestSettingsService();
        var model = CreateMainViewModel(repository, settings);
        ConfigureValidDraftProfile(model, "Mixed languages");
        SetPropertyValue(model, "TranslatorProvider", "GoogleWeb");
        SetPropertyValue(model, "SourceLanguage", "ja");
        SetPropertyValue(model, "OcrEngine", "Tesseract");
        SetPropertyValue(model, "ExperimentalMultilingualOcr", true);
        SetPropertyValue(model, "AutoDetectSourceLanguage", true);
        Assert.Equal(true, GetPropertyValue(model, "IsOcrOrientationSelectionEnabled"));
        SetPropertyValue(model, "AutoOcrLanguageSelection", "chi_tra+eng");
        SetPropertyValue(model, "OcrOrientationMode", orientation);
        await InvokeTaskMethodAsync(model, "SaveAsync");
        var stored = Assert.Single(await repository.ListAsync());
        Assert.True(stored.OcrSettings.ExperimentalMultilingual);
        Assert.True(stored.TranslatorSettings.AutoDetectSourceLanguage);
        Assert.Equal("chi_tra+eng", stored.OcrSettings.MultilingualLanguages);
        Assert.Equal(orientation, stored.OcrSettings.OrientationMode);
        Assert.Equal("ja", stored.TranslatorSettings.SourceLanguage);
        var reloaded = CreateMainViewModel(repository, settings);
        await InvokeTaskMethodAsync(reloaded, "LoadAsync");
        Assert.Equal(true, GetPropertyValue(reloaded, "ExperimentalMultilingualOcr"));
        Assert.Equal(true, GetPropertyValue(reloaded, "IsOcrOrientationSelectionEnabled"));
        Assert.Equal(true, GetPropertyValue(reloaded, "AutoDetectSourceLanguage"));
        Assert.Equal("chi_tra+eng", GetPropertyValue(reloaded, "AutoOcrLanguageSelection"));
        Assert.Equal(orientation, GetPropertyValue(reloaded, "OcrOrientationMode"));
        SetPropertyValue(reloaded, "ExperimentalMultilingualOcr", false);
        await InvokeTaskMethodAsync(reloaded, "SaveAsync");
        stored = Assert.Single(await repository.ListAsync());
        Assert.False(stored.OcrSettings.ExperimentalMultilingual);
        Assert.True(stored.TranslatorSettings.AutoDetectSourceLanguage);
        SetPropertyValue(reloaded, "AutoDetectSourceLanguage", false);
        await InvokeTaskMethodAsync(reloaded, "SaveAsync");
        Assert.False(Assert.Single(await repository.ListAsync()).TranslatorSettings.AutoDetectSourceLanguage);
        Assert.Equal("ja", stored.TranslatorSettings.SourceLanguage);
    }

    [Theory]
    [InlineData(false, false)]
    [InlineData(true, false)]
    [InlineData(false, true)]
    public async Task ApplicationInfo_ShowsVersionAdaptersAndRecoverableFailure(bool empty, bool fail)
    {
        var service = new TestApplicationInfoService(empty, fail);
        var type = LoadUiAssembly().GetType("GameTranslator.UI.ViewModels.ApplicationInfoViewModel", true)!;
        var model = Activator.CreateInstance(type, service, new TestApplicationLogger())!;
        await InvokeTaskMethodAsync(model, "LoadAsync");
        Assert.Equal("1.2.3-test", GetPropertyValue(model, "Version"));
        var adapters = Assert.IsType<string>(GetPropertyValue(model, "Adapters"));
        Assert.Contains(fail ? "Не удалось" : empty ? "Windows не сообщил" : "Test GPU", adapters);
    }

    private sealed class TestApplicationInfoService(bool empty, bool fail) : IApplicationInfoService
    {
        public string Version => "1.2.3-test";
        public Task<IReadOnlyList<string>> GetDisplayAdaptersAsync() => fail
            ? Task.FromException<IReadOnlyList<string>>(new InvalidOperationException("Test failure"))
            : Task.FromResult<IReadOnlyList<string>>(empty ? Array.Empty<string>() : new[] { "Test GPU" });
    }

    [Fact]
    public void ProfileNavigation_MapsFourTabsAndPreservesGlobalNavigation()
    {
        var model = CreateMainViewModel(new InMemoryProfileRepository(), new TestSettingsService());
        var workspaceIndices = new[] { 0, 6, 1, 2 };
        for (var index = 0; index < workspaceIndices.Length; index++)
        {
            SetPropertyValue(model, "SelectedProfileTabIndex", index);
            Assert.Equal(workspaceIndices[index], GetPropertyValue(model, "SelectedWorkspaceTabIndex"));
            Assert.Equal(index, GetPropertyValue(model, "SelectedProfileTabIndex"));
            Assert.Equal(true, GetPropertyValue(model, "IsProfileWorkspace"));
        }
        foreach (var destination in new[] { 3, 4, 5 })
        {
            SetPropertyValue(model, "SelectedWorkspaceTabIndex", destination);
            Assert.Equal(-1, GetPropertyValue(model, "SelectedProfileTabIndex"));
            Assert.Equal(false, GetPropertyValue(model, "IsProfileWorkspace"));
            SetPropertyValue(model, "SelectedProfileTabIndex", -1);
            Assert.Equal(destination, GetPropertyValue(model, "SelectedWorkspaceTabIndex"));
        }
        SetPropertyValue(model, "SelectedProfileTabIndex", 1);
        Assert.Equal(true, GetPropertyValue(model, "IsRecognitionTabSelected"));
        SetPropertyValue(model, "ProfileName", "Имя профиля");
        Assert.Equal("Имя профиля", GetPropertyValue(model, "WorkspaceTitle"));
    }

    [Fact]
    public void WorkspaceTabs_DefaultToZonesAndExposeOneSelectedSection()
    {
        var viewModel = CreateMainViewModel(new InMemoryProfileRepository(), new TestSettingsService());

        Assert.Equal(0, GetPropertyValue(viewModel, "SelectedWorkspaceTabIndex"));
        Assert.True(Assert.IsType<bool>(GetPropertyValue(viewModel, "IsZonesOcrTabSelected")));
        Assert.False(Assert.IsType<bool>(GetPropertyValue(viewModel, "IsTranslationTabSelected")));
        Assert.False(Assert.IsType<bool>(GetPropertyValue(viewModel, "IsOverlayTabSelected")));
        Assert.False(Assert.IsType<bool>(GetPropertyValue(viewModel, "IsLiveDiagnosticsTabSelected")));
        Assert.False(Assert.IsType<bool>(GetPropertyValue(viewModel, "IsOcrPacksTabSelected")));
        Assert.False(Assert.IsType<bool>(GetPropertyValue(viewModel, "IsHotkeysSettingsTabSelected")));

        SetPropertyValue(viewModel, "SelectedWorkspaceTabIndex", 3);

        Assert.False(Assert.IsType<bool>(GetPropertyValue(viewModel, "IsZonesOcrTabSelected")));
        Assert.True(Assert.IsType<bool>(GetPropertyValue(viewModel, "IsLiveDiagnosticsTabSelected")));
        Assert.True(Assert.IsType<bool>(GetPropertyValue(viewModel, "IsZonesOcrOrLiveDiagnosticsTabSelected")));

        SetPropertyValue(viewModel, "SelectedWorkspaceTabIndex", 4);
        Assert.True(Assert.IsType<bool>(GetPropertyValue(viewModel, "IsOcrPacksTabSelected")));
        Assert.False(Assert.IsType<bool>(GetPropertyValue(viewModel, "IsHotkeysSettingsTabSelected")));

        SetPropertyValue(viewModel, "SelectedWorkspaceTabIndex", 5);
        Assert.False(Assert.IsType<bool>(GetPropertyValue(viewModel, "IsOcrPacksTabSelected")));
        Assert.True(Assert.IsType<bool>(GetPropertyValue(viewModel, "IsHotkeysSettingsTabSelected")));
    }

    [Fact]
    public async Task LoadAsync_FirstRunShowsWelcomeTourAndClosePersistsDismissal()
    {
        var repository = new InMemoryProfileRepository();
        var settings = new TestSettingsService();
        var viewModel = CreateMainViewModel(repository, settings);

        await InvokeTaskMethodAsync(viewModel, "LoadAsync");

        Assert.True(Assert.IsType<bool>(GetPropertyValue(viewModel, "IsWelcomeTourVisible")));
        Assert.Equal(1, GetPropertyValue(viewModel, "WelcomeTourStepNumber"));
        Assert.Equal(7, GetPropertyValue(viewModel, "WelcomeTourStepCount"));
        Assert.Contains("Добро пожаловать", Assert.IsType<string>(GetPropertyValue(viewModel, "WelcomeTourTitle")));

        ExecuteCommand(viewModel, "CloseWelcomeTourCommand");

        Assert.False(Assert.IsType<bool>(GetPropertyValue(viewModel, "IsWelcomeTourVisible")));
        Assert.True(settings.GetValue<bool>("shell.welcomeTour.completed.v1"));

        var restartedViewModel = CreateMainViewModel(repository, settings);
        await InvokeTaskMethodAsync(restartedViewModel, "LoadAsync");

        Assert.False(Assert.IsType<bool>(GetPropertyValue(restartedViewModel, "IsWelcomeTourVisible")));
    }

    [Fact]
    public void WelcomeTour_NavigationSelectsRelevantTabsAndCompletionPersists()
    {
        var settings = new TestSettingsService();
        var viewModel = CreateMainViewModel(new InMemoryProfileRepository(), settings);

        ExecuteCommand(viewModel, "ShowWelcomeTourCommand");

        Assert.True(Assert.IsType<bool>(GetPropertyValue(viewModel, "IsWelcomeTourVisible")));
        Assert.Equal(0, GetPropertyValue(viewModel, "SelectedWorkspaceTabIndex"));
        Assert.False(Assert.IsType<bool>(GetPropertyValue(viewModel, "WelcomeTourCanGoBack")));
        Assert.Equal("Далее", GetPropertyValue(viewModel, "WelcomeTourPrimaryActionText"));
        Assert.Equal("WorkspaceHeaderActions", GetPropertyValue(viewModel, "WelcomeTourTargetElementName"));

        ExecuteCommand(viewModel, "NextWelcomeTourStepCommand");
        Assert.Equal(2, GetPropertyValue(viewModel, "WelcomeTourStepNumber"));
        Assert.Equal(0, GetPropertyValue(viewModel, "SelectedWorkspaceTabIndex"));
        Assert.True(Assert.IsType<bool>(GetPropertyValue(viewModel, "WelcomeTourCanGoBack")));
        Assert.Equal("ProfileRail", GetPropertyValue(viewModel, "WelcomeTourTargetElementName"));

        ExecuteCommand(viewModel, "NextWelcomeTourStepCommand");
        Assert.Equal(3, GetPropertyValue(viewModel, "WelcomeTourStepNumber"));
        Assert.Equal(1, GetPropertyValue(viewModel, "SelectedWorkspaceTabIndex"));
        Assert.Equal("TranslationSettingsCard", GetPropertyValue(viewModel, "WelcomeTourTargetElementName"));

        ExecuteCommand(viewModel, "PreviousWelcomeTourStepCommand");
        Assert.Equal(2, GetPropertyValue(viewModel, "WelcomeTourStepNumber"));
        Assert.Equal(0, GetPropertyValue(viewModel, "SelectedWorkspaceTabIndex"));
        Assert.Equal("ProfileRail", GetPropertyValue(viewModel, "WelcomeTourTargetElementName"));

        for (var step = 2; step < 7; step++)
        {
            ExecuteCommand(viewModel, "NextWelcomeTourStepCommand");
            if (step == 4)
            {
                Assert.Equal(5, GetPropertyValue(viewModel, "WelcomeTourStepNumber"));
                Assert.Contains(
                    "Проверить язык OCR",
                    Assert.IsType<string>(GetPropertyValue(viewModel, "WelcomeTourBody")),
                    StringComparison.Ordinal);
                var ocrGuidance = Assert.IsType<string>(GetPropertyValue(viewModel, "WelcomeTourGuidance"));
                Assert.Contains("Missing", ocrGuidance, StringComparison.Ordinal);
                Assert.Contains("Установить язык OCR", ocrGuidance, StringComparison.Ordinal);
                Assert.Contains("снова нажмите Проверить язык OCR", ocrGuidance, StringComparison.Ordinal);
            }
        }

        Assert.True(Assert.IsType<bool>(GetPropertyValue(viewModel, "IsWelcomeTourVisible")));
        Assert.Equal(7, GetPropertyValue(viewModel, "WelcomeTourStepNumber"));
        Assert.Equal(3, GetPropertyValue(viewModel, "SelectedWorkspaceTabIndex"));
        Assert.Equal("Готово", GetPropertyValue(viewModel, "WelcomeTourPrimaryActionText"));
        Assert.Equal("WelcomeTourLiveControls", GetPropertyValue(viewModel, "WelcomeTourTargetElementName"));

        ExecuteCommand(viewModel, "NextWelcomeTourStepCommand");

        Assert.False(Assert.IsType<bool>(GetPropertyValue(viewModel, "IsWelcomeTourVisible")));
        Assert.True(settings.GetValue<bool>("shell.welcomeTour.completed.v1"));
    }

    [Fact]
    public async Task LoadAsync_RestoresSelectedProfileFromSettings()
    {
        var repository = new InMemoryProfileRepository();
        var alpha = CreateProfile("Alpha", "Google", "en", "ru");
        var beta = CreateProfile("Beta", "Azure", "ja", "en");
        await repository.SaveAsync(alpha);
        await repository.SaveAsync(beta);

        var settings = new TestSettingsService();
        settings.SetValue("profiles.selectedId", beta.Id);

        var viewModel = CreateMainViewModel(repository, settings);
        await InvokeTaskMethodAsync(viewModel, "LoadAsync");

        var selectedProfile = GetPropertyValue(viewModel, "SelectedProfile");

        Assert.NotNull(selectedProfile);
        Assert.Equal(beta.Id, GetPropertyValue(selectedProfile!, "Id"));
        Assert.Equal("Beta", GetPropertyValue(viewModel, "ActiveProfileName"));
    }

    [Fact]
    public async Task CreateNewProfileAsync_CreatesDistinctProfilesAndPersistsSelection()
    {
        var repository = new InMemoryProfileRepository();
        var settings = new TestSettingsService();
        var viewModel = CreateMainViewModel(repository, settings);
        Assert.Empty(await repository.ListAsync());

        await InvokeTaskMethodAsync(viewModel, "CreateNewProfileAsync");
        var first = Assert.Single(await repository.ListAsync());
        Assert.Equal("new", first.Name);
        Assert.Equal(first.Id, settings.GetValue<string>("profiles.selectedId"));
        Assert.Equal(first.Id, GetPropertyValue(GetPropertyValue(viewModel, "SelectedProfile")!, "Id"));

        SetPropertyValue(viewModel, "ProfileName", "Unsaved edit");
        await InvokeTaskMethodAsync(viewModel, "CreateNewProfileAsync");
        var profiles = await repository.ListAsync();
        Assert.Equal(2, profiles.Count);
        Assert.Contains(profiles, profile => profile.Id == first.Id && profile.Name == "new");
        var second = Assert.Single(profiles, profile => profile.Name == "new (2)");
        Assert.NotEqual(first.Id, second.Id);
        Assert.Equal(second.Id, settings.GetValue<string>("profiles.selectedId"));
        Assert.Equal("new (2)", GetPropertyValue(viewModel, "ProfileName"));
    }

    [Fact]
    public void MultipleAutoOcrLanguages_EnableTranslationAutoOnlyOnSelectionChanges()
    {
        var model = CreateMainViewModel(new InMemoryProfileRepository(), new TestSettingsService());
        SetPropertyValue(model, "TranslatorProvider", "BingWeb");
        SetPropertyValue(model, "SourceLanguage", "ja");
        SetPropertyValue(model, "AutoOcrLanguageSelection", "jpn");
        SetPropertyValue(model, "AutoDetectSourceLanguage", false);
        SetPropertyValue(model, "ExperimentalMultilingualOcr", true);
        Assert.Equal(false, GetPropertyValue(model, "AutoDetectSourceLanguage"));
        SetPropertyValue(model, "AutoOcrLanguageSelection", "eng+jpn");
        Assert.Equal(true, GetPropertyValue(model, "AutoDetectSourceLanguage"));
        Assert.Equal("ja", GetPropertyValue(model, "SourceLanguage"));
        SetPropertyValue(model, "AutoOcrLanguageSelection", "jpn");
        Assert.Equal(true, GetPropertyValue(model, "AutoDetectSourceLanguage"));
        SetPropertyValue(model, "ExperimentalMultilingualOcr", false);
        SetPropertyValue(model, "AutoDetectSourceLanguage", false);
        SetPropertyValue(model, "AutoOcrLanguageSelection", "eng+jpn");
        Assert.Equal(false, GetPropertyValue(model, "AutoDetectSourceLanguage"));
        SetPropertyValue(model, "ExperimentalMultilingualOcr", true);
        Assert.Equal(true, GetPropertyValue(model, "AutoDetectSourceLanguage"));
    }

    [Fact]
    public void PreparationModeSwitch_RetainsManualValuesAndPersistsAdaptiveDraft()
    {
        var repository = new InMemoryProfileRepository();
        var settings = new TestSettingsService();
        var model = CreateMainViewModel(repository, settings);
        SetPropertyValue(model, "OcrPreprocessingModeIndex", 1);
        SetPropertyValue(model, "OcrPreprocessingContrast", 2.5);
        SetPropertyValue(model, "OcrPreprocessingScale", 2d);
        SetPropertyValue(model, "OcrPreprocessingModeIndex", 2);
        Assert.Equal(false, GetPropertyValue(model, "IsManualOcrPreparation"));
        var restored = CreateMainViewModel(repository, settings);
        Assert.Equal(2, GetPropertyValue(restored, "OcrPreprocessingModeIndex"));
        Assert.Equal(2.5, GetPropertyValue(restored, "OcrPreprocessingContrast"));
        SetPropertyValue(restored, "OcrPreprocessingModeIndex", 0);
        SetPropertyValue(restored, "OcrPreprocessingModeIndex", 1);
        Assert.Equal(true, GetPropertyValue(restored, "IsManualOcrPreparation"));
        Assert.Equal(2d, GetPropertyValue(restored, "OcrPreprocessingScale"));
    }

    [Fact]
    public async Task PreparationOptions_PersistDraftAndSavedProfile()
    {
        var repository = new InMemoryProfileRepository();
        var settings = new TestSettingsService();
        var model = CreateMainViewModel(repository, settings);
        SetPropertyValue(model, "OcrPreprocessingEnabled", true);
        SetPropertyValue(model, "OcrPreprocessingInvertColors", true);
        SetPropertyValue(model, "OcrPreprocessingAdaptiveThresholding", true);
        SetPropertyValue(model, "OcrPreprocessingAddWhiteBorder", true);
        SetPropertyValue(model, "OcrPreprocessingScale", .5);
        var restored = CreateMainViewModel(repository, settings);
        Assert.Equal(true, GetPropertyValue(restored, "OcrPreprocessingInvertColors"));
        Assert.Equal(true, GetPropertyValue(restored, "OcrPreprocessingAdaptiveThresholding"));
        Assert.Equal(true, GetPropertyValue(restored, "OcrPreprocessingAddWhiteBorder"));
        Assert.Equal(.5, GetPropertyValue(restored, "OcrPreprocessingScale"));
        SetPropertyValue(restored, "ProfileName", "Preparation");
        SetPropertyValue(restored, "TranslatorProvider", "Google");
        SetPropertyValue(restored, "SourceLanguage", "ja");
        SetPropertyValue(restored, "TargetLanguage", "en");
        await InvokeTaskMethodAsync(restored, "SaveAsync");
        var profile = Assert.Single(await repository.ListAsync());
        Assert.True(profile.OcrPreprocessingSettings.InvertColors);
        Assert.True(profile.OcrPreprocessingSettings.AdaptiveThresholding);
        Assert.True(profile.OcrPreprocessingSettings.AddWhiteBorder);
        Assert.Equal(.5, profile.OcrPreprocessingSettings.Scale);
        Assert.Equal(true, GetPropertyValue(restored, "OcrPreprocessingAddWhiteBorder"));
    }

    [Fact]
    public async Task SaveAsync_WhenDraftIsValid_CreatesProfileAndPersistsSelection()
    {
        var repository = new InMemoryProfileRepository();
        var settings = new TestSettingsService();
        var viewModel = CreateMainViewModel(repository, settings);

        InvokeMethod(viewModel, "BeginCreateProfile");
        SetPropertyValue(viewModel, "ProfileName", "Cyberpunk 2077");
        SetPropertyValue(viewModel, "ProfileDescription", "Main subtitles profile.");
        SetPropertyValue(viewModel, "TranslatorProvider", "Google");
        SetPropertyValue(viewModel, "SourceLanguage", "ja");
        SetPropertyValue(viewModel, "TargetLanguage", "en");
        SetPropertyValue(viewModel, "OcrOrientationMode", OcrOrientationMode.Vertical);
        SetPropertyValue(viewModel, "WatermarkFilterMode", WatermarkFilterMode.Strong);

        await InvokeTaskMethodAsync(viewModel, "SaveAsync");

        var storedProfiles = await repository.ListAsync();

        Assert.Single(storedProfiles);
        Assert.Equal("Cyberpunk 2077", storedProfiles[0].Name);
        Assert.Equal("Google", storedProfiles[0].TranslatorSettings.Provider);
        Assert.Equal(OcrOrientationMode.Vertical, storedProfiles[0].OcrSettings.OrientationMode);
        Assert.Equal(WatermarkFilterMode.Strong, storedProfiles[0].OcrSettings.WatermarkFilter);
        Assert.Equal(storedProfiles[0].Id, settings.GetValue<string>("profiles.selectedId"));
        Assert.Equal(storedProfiles[0].Id, GetPropertyValue(GetPropertyValue(viewModel, "SelectedProfile")!, "Id"));
    }

    [Fact]
    public void BeginCreateProfile_RestoresDraftTranslatorAndOverlayDefaultsFromSettings()
    {
        var repository = new InMemoryProfileRepository();
        var settings = new TestSettingsService();
        settings.SetValue("shell.draft.profile.name", "Draft profile");
        settings.SetValue("shell.draft.profile.description", "Draft description");
        settings.SetValue("shell.draft.translator.provider", "Azure");
        settings.SetValue("shell.draft.translator.sourceLanguage", "ja");
        settings.SetValue("shell.draft.translator.targetLanguage", "en");
        settings.SetValue("shell.draft.ocr.orientationMode", OcrOrientationMode.Vertical);
        settings.SetValue("shell.draft.ocr.watermarkFilter", WatermarkFilterMode.Cautious);
        settings.SetValue("shell.draft.overlay.maskMode", OverlayMaskMode.Darken);
        settings.SetValue("shell.draft.overlay.maskColor", "#202020");
        settings.SetValue("shell.draft.overlay.opacity", 0.65);
        settings.SetValue("shell.draft.overlay.padding", 12d);
        settings.SetValue("shell.draft.ocrZones", new[]
        {
            new OcrZone
            {
                Id = "zone-a",
                Name = "Draft zone",
                AbsoluteBounds = new AbsoluteRectangle(10, 20, 300, 80),
                RelativeBounds = new RelativeRectangle(0.1, 0.2, 0.3, 0.1),
                ContentLayoutMode = ContentLayoutMode.DialogComic,
                TranslationGroupingMode = TranslationGroupingMode.NearbyBlocks,
                TextGrouping = new OcrZoneTextGroupingSettings
                {
                    MergeDistancePercent = 6.5,
                },
            },
        });
        settings.SetValue("shell.draft.selectedZoneId", "zone-a");

        var viewModel = CreateMainViewModel(repository, settings);
        InvokeMethod(viewModel, "BeginCreateProfile");

        Assert.Equal("Draft profile", GetPropertyValue(viewModel, "ProfileName"));
        Assert.Equal("Draft description", GetPropertyValue(viewModel, "ProfileDescription"));
        Assert.Equal("Azure", GetPropertyValue(viewModel, "TranslatorProvider"));
        Assert.Equal("ja", GetPropertyValue(viewModel, "SourceLanguage"));
        Assert.Equal("en", GetPropertyValue(viewModel, "TargetLanguage"));
        Assert.Equal(OcrOrientationMode.Vertical, GetPropertyValue(viewModel, "OcrOrientationMode"));
        Assert.Equal(WatermarkFilterMode.Cautious, GetPropertyValue(viewModel, "WatermarkFilterMode"));
        Assert.Equal(OverlayMaskMode.Darken, GetPropertyValue(viewModel, "OverlayMaskMode"));
        Assert.Equal("#202020", GetPropertyValue(viewModel, "OverlayMaskColor"));
        Assert.Equal(0.65, GetPropertyValue(viewModel, "OverlayOpacity"));
        Assert.Equal(12d, GetPropertyValue(viewModel, "OverlayPadding"));
        var selectedZone = GetPropertyValue(viewModel, "SelectedZone")
            ?? throw new InvalidOperationException("Selected draft zone was not restored.");
        Assert.Equal("zone-a", GetPropertyValue(selectedZone, "Id"));
        Assert.Equal("X 10  Y 20  W 300  H 80", GetPropertyValue(selectedZone, "AbsoluteBoundsSummary"));
        Assert.Equal(3d, GetPropertyValue(selectedZone, "RelativeAreaPercent"));
        Assert.Equal(ContentLayoutMode.DialogComic, GetPropertyValue(selectedZone, "ContentLayoutMode"));
        Assert.Equal(TranslationGroupingMode.NearbyBlocks, GetPropertyValue(selectedZone, "TranslationGroupingMode"));
        Assert.Equal(6.5d, GetPropertyValue(selectedZone, "TextGroupMergeDistancePercent"));
    }

    [Fact]
    public void DraftEditor_WhenTranslatorAndOverlayChange_PersistsShellDefaults()
    {
        var repository = new InMemoryProfileRepository();
        var settings = new TestSettingsService();
        var viewModel = CreateMainViewModel(repository, settings);

        InvokeMethod(viewModel, "BeginCreateProfile");
        SetPropertyValue(viewModel, "ProfileName", "Draft shell");
        SetPropertyValue(viewModel, "ProfileDescription", "Persistent draft");
        SetPropertyValue(viewModel, "TranslatorProvider", "Yandex");
        SetPropertyValue(viewModel, "SourceLanguage", "ru");
        SetPropertyValue(viewModel, "TargetLanguage", "en");
        SetPropertyValue(viewModel, "OcrOrientationMode", OcrOrientationMode.Horizontal);
        SetPropertyValue(viewModel, "OverlayMaskMode", OverlayMaskMode.Darken);
        SetPropertyValue(viewModel, "OverlayMaskColor", "#303030");
        SetPropertyValue(viewModel, "OverlayOpacity", 0.55);
        SetPropertyValue(viewModel, "OverlayPadding", 10d);
        InvokeMethod(viewModel, "AddZone");
        var selectedZone = GetPropertyValue(viewModel, "SelectedZone")
            ?? throw new InvalidOperationException("Selected zone was not created.");
        SetPropertyValue(selectedZone, "OverlayFontFamily", "Arial");
        SetPropertyValue(selectedZone, "OverlayFontSize", 20d);
        SetPropertyValue(selectedZone, "OverlayIsBold", false);
        SetPropertyValue(selectedZone, "OverlayIsItalic", true);
        SetPropertyValue(selectedZone, "OverlayCanExpandBeyondSource", true);
        SetPropertyValue(selectedZone, "OcrLanguage", "jpn_vert");
        SetPropertyValue(selectedZone, "DetectorPreset", TextCandidateDetectorPreset.ChineseExperimental);
        SetPropertyValue(selectedZone, "TranslationGroupingMode", TranslationGroupingMode.NearbyBlocks);
        SetPropertyValue(selectedZone, "TextGroupMergeDistancePercent", 6.5d);

        Assert.Equal("Draft shell", settings.GetValue<string>("shell.draft.profile.name"));
        Assert.Equal("Persistent draft", settings.GetValue<string>("shell.draft.profile.description"));
        Assert.Equal("Yandex", settings.GetValue<string>("shell.draft.translator.provider"));
        Assert.Equal("ru", settings.GetValue<string>("shell.draft.translator.sourceLanguage"));
        Assert.Equal("en", settings.GetValue<string>("shell.draft.translator.targetLanguage"));
        Assert.Equal(OcrOrientationMode.Horizontal, settings.GetValue<OcrOrientationMode>("shell.draft.ocr.orientationMode"));
        Assert.Equal(OverlayMaskMode.Darken, settings.GetValue<OverlayMaskMode>("shell.draft.overlay.maskMode"));
        Assert.Equal("#303030", settings.GetValue<string>("shell.draft.overlay.maskColor"));
        Assert.Equal(0.55, settings.GetValue<double>("shell.draft.overlay.opacity"));
        Assert.Equal(10d, settings.GetValue<double>("shell.draft.overlay.padding"));
        var persistedZone = Assert.Single(settings.GetValue<OcrZone[]>("shell.draft.ocrZones") ?? Array.Empty<OcrZone>());
        Assert.Equal("Arial", persistedZone.TextStyle.FontFamily);
        Assert.Equal(20d, persistedZone.TextStyle.FontSize);
        Assert.False(persistedZone.TextStyle.IsBold);
        Assert.True(persistedZone.TextStyle.IsItalic);
        Assert.Equal(OverlayTextLayoutMode.ExpandFromSourceCenter, persistedZone.TextStyle.LayoutMode);
        Assert.Equal("jpn_vert", persistedZone.OcrLanguage);
        Assert.Equal(ContentLayoutMode.DialogComic, persistedZone.ContentLayoutMode);
        Assert.Equal(TextCandidateDetectorPreset.ChineseExperimental, persistedZone.DetectorPreset);
        Assert.Equal(TranslationGroupingMode.NearbyBlocks, persistedZone.TranslationGroupingMode);
        Assert.Equal(6.5d, persistedZone.TextGrouping.MergeDistancePercent);
        Assert.Equal(
            GetPropertyValue(GetPropertyValue(viewModel, "SelectedZone")!, "Id"),
            settings.GetValue<string>("shell.draft.selectedZoneId"));
    }

    [Fact]
    public void LiveTranslationTimingPreset_WhenChanged_PersistsAppSetting()
    {
        var repository = new InMemoryProfileRepository();
        var settings = new TestSettingsService();
        var uiAssembly = LoadUiAssembly();
        var presetType = uiAssembly.GetType(
            "GameTranslator.UI.ViewModels.LiveTranslationTimingPreset",
            throwOnError: true)
            ?? throw new InvalidOperationException("LiveTranslationTimingPreset type was not found.");
        var conservativePreset = Enum.Parse(presetType, "Conservative");
        settings.SetValue("shell.live.translationTimingPreset", conservativePreset);

        var viewModel = CreateMainViewModel(repository, settings);

        Assert.Equal(conservativePreset, GetPropertyValue(viewModel, "LiveTranslationTimingPreset"));
        Assert.Contains("320 ms", Assert.IsType<string>(GetPropertyValue(viewModel, "LiveTranslationTimingSummary")));

        var fastPreset = Enum.Parse(presetType, "Fast");
        SetPropertyValue(viewModel, "LiveTranslationTimingPreset", fastPreset);

        Assert.Equal(fastPreset, settings.GetValue<object>("shell.live.translationTimingPreset"));
        var summary = Assert.IsType<string>(GetPropertyValue(viewModel, "LiveTranslationTimingSummary"));
        Assert.Contains("100 ms", summary);
        Assert.Contains("200 ms", summary);
    }

    [Fact]
    public void OcrPreprocessingPreset_WhenChanged_AppliesAndPersistsDraftSettings()
    {
        var settings = new TestSettingsService();
        var viewModel = CreateMainViewModel(new InMemoryProfileRepository(), settings);
        var presets = Assert.IsAssignableFrom<System.Collections.IEnumerable>(
                GetPropertyValue(viewModel, "OcrPreprocessingPresets"))
            .Cast<object>()
            .ToArray();
        var aggressivePreset = presets.Single(
            preset => string.Equals(GetPropertyValue(preset, "DisplayName")?.ToString(), "Strong (2x)", StringComparison.Ordinal));

        SetPropertyValue(viewModel, "SelectedOcrPreprocessingPreset", aggressivePreset);

        Assert.True(Assert.IsType<bool>(GetPropertyValue(viewModel, "OcrPreprocessingEnabled")));
        Assert.Equal(1.7d, Assert.IsType<double>(GetPropertyValue(viewModel, "OcrPreprocessingContrast")));
        Assert.Equal(10, Assert.IsType<int>(GetPropertyValue(viewModel, "OcrPreprocessingBrightness")));
        Assert.Equal(1.2d, Assert.IsType<double>(GetPropertyValue(viewModel, "OcrPreprocessingSharpness")));
        Assert.True(Assert.IsType<bool>(GetPropertyValue(viewModel, "OcrPreprocessingThresholdingEnabled")));
        Assert.Equal(150, Assert.IsType<int>(GetPropertyValue(viewModel, "OcrPreprocessingThreshold")));
        Assert.Equal(2d, Assert.IsType<double>(GetPropertyValue(viewModel, "OcrPreprocessingScale")));
        Assert.True(Assert.IsType<bool>(GetPropertyValue(viewModel, "OcrPreprocessingNoiseReductionEnabled")));
        Assert.True(settings.GetValue<bool>("shell.draft.ocr.preprocessing.enabled"));
        Assert.Equal(1.7d, settings.GetValue<double>("shell.draft.ocr.preprocessing.contrast"));
        Assert.Equal(150, settings.GetValue<int>("shell.draft.ocr.preprocessing.threshold"));
        Assert.Equal(
            "Strong (2x)",
            GetPropertyValue(GetPropertyValue(viewModel, "SelectedOcrPreprocessingPreset")!, "DisplayName"));

        SetPropertyValue(viewModel, "OcrPreprocessingContrast", 1.8d);

        Assert.Equal(
            "Custom",
            GetPropertyValue(GetPropertyValue(viewModel, "SelectedOcrPreprocessingPreset")!, "DisplayName"));
    }

    [Fact]
    public void OcrPreprocessingPreset_SmallSourceHeavy_IsAnExplicitThreeTimesUpscaleProfile()
    {
        var settings = new TestSettingsService();
        var viewModel = CreateMainViewModel(new InMemoryProfileRepository(), settings);
        var smallSourcePreset = Assert.IsAssignableFrom<System.Collections.IEnumerable>(
                GetPropertyValue(viewModel, "OcrPreprocessingPresets"))
            .Cast<object>()
            .Single(preset => string.Equals(
                GetPropertyValue(preset, "DisplayName")?.ToString(),
                "Tiny source - heavy (3x)",
                StringComparison.Ordinal));

        SetPropertyValue(viewModel, "SelectedOcrPreprocessingPreset", smallSourcePreset);

        Assert.True(Assert.IsType<bool>(GetPropertyValue(viewModel, "OcrPreprocessingEnabled")));
        Assert.Equal(3d, Assert.IsType<double>(GetPropertyValue(viewModel, "OcrPreprocessingScale")));
        Assert.True(Assert.IsType<bool>(GetPropertyValue(viewModel, "OcrPreprocessingThresholdingEnabled")));
        Assert.True(Assert.IsType<bool>(GetPropertyValue(viewModel, "OcrPreprocessingNoiseReductionEnabled")));
        Assert.Equal(3d, settings.GetValue<double>("shell.draft.ocr.preprocessing.scale"));
    }

    [Fact]
    public void OcrOrientation_WhenConfiguredLanguageHasNoVerticalLayout_KeepsSelectorAndRejectsVertical()
    {
        var viewModel = CreateMainViewModel(new InMemoryProfileRepository(), new TestSettingsService());

        InvokeMethod(viewModel, "BeginCreateProfile");
        SetPropertyValue(viewModel, "SourceLanguage", "th");
        SetPropertyValue(viewModel, "OcrOrientationMode", OcrOrientationMode.Vertical);

        Assert.True(Assert.IsType<bool>(GetPropertyValue(viewModel, "IsOcrOrientationSelectionEnabled")));
        Assert.Equal(OcrOrientationMode.Horizontal, GetPropertyValue(viewModel, "OcrOrientationMode"));
        Assert.DoesNotContain(OcrOrientationMode.Vertical,
            Assert.IsAssignableFrom<IEnumerable<OcrOrientationMode>>(GetPropertyValue(viewModel, "OcrOrientations")));

        SetPropertyValue(viewModel, "SourceLanguage", "ja");
        SetPropertyValue(viewModel, "OcrOrientationMode", OcrOrientationMode.Vertical);

        Assert.True(Assert.IsType<bool>(GetPropertyValue(viewModel, "IsOcrOrientationSelectionEnabled")));
        Assert.Equal(OcrOrientationMode.Vertical, GetPropertyValue(viewModel, "OcrOrientationMode"));
        Assert.Contains(OcrOrientationMode.Vertical,
            Assert.IsAssignableFrom<IEnumerable<OcrOrientationMode>>(GetPropertyValue(viewModel, "OcrOrientations")));

        SetPropertyValue(viewModel, "SourceLanguage", "en");

        Assert.True(Assert.IsType<bool>(GetPropertyValue(viewModel, "IsOcrOrientationSelectionEnabled")));
        Assert.Equal(OcrOrientationMode.Horizontal, GetPropertyValue(viewModel, "OcrOrientationMode"));
    }

    [Theory]
    [InlineData(OcrOrientationMode.Auto)]
    [InlineData(OcrOrientationMode.Horizontal)]
    public async Task EnglishOrientation_RemainsSelectableAndPersists(OcrOrientationMode direction)
    {
        var repository = new InMemoryProfileRepository();
        var model = CreateMainViewModel(repository, new TestSettingsService());
        ConfigureValidDraftProfile(model, "English direction");
        SetPropertyValue(model, "SourceLanguage", "en");
        SetPropertyValue(model, "OcrEngine", "Tesseract");
        SetPropertyValue(model, "ExperimentalMultilingualOcr", false);
        Assert.Equal(new[] { OcrOrientationMode.Auto, OcrOrientationMode.Horizontal },
            Assert.IsAssignableFrom<IEnumerable<OcrOrientationMode>>(GetPropertyValue(model, "OcrOrientations")));
        SetPropertyValue(model, "OcrOrientationMode", direction);
        await InvokeTaskMethodAsync(model, "SaveAsync");
        Assert.Equal(direction, Assert.Single(await repository.ListAsync()).OcrSettings.OrientationMode);
        var reloaded = CreateMainViewModel(repository, new TestSettingsService());
        await InvokeTaskMethodAsync(reloaded, "LoadAsync");
        Assert.Equal(direction, GetPropertyValue(reloaded, "OcrOrientationMode"));
        Assert.Equal(true, GetPropertyValue(reloaded, "IsOcrOrientationSelectionEnabled"));
    }

    [Fact]
    public void LanguageOptions_ExposeGoogleWebLanguagesAndKeepTesseractModelsInOcrOptions()
    {
        var viewModel = CreateMainViewModel(new InMemoryProfileRepository(), new TestSettingsService());

        var languages = Assert.IsAssignableFrom<System.Collections.IEnumerable>(GetPropertyValue(viewModel, "LanguageOptions"))
            .Cast<object>()
            .ToArray();

        Assert.Contains(languages, language => IsLanguageOption(language, "ar", "ar Arabic"));
        Assert.Contains(languages, language => IsLanguageOption(language, "hi", "hi Hindi"));
        Assert.Contains(languages, language => IsLanguageOption(language, "ja", "ja Japanese"));
        Assert.Contains(languages, language => IsLanguageOption(language, "ko", "ko Korean"));
        Assert.Contains(languages, language => IsLanguageOption(language, "ru", "ru Russian"));
        Assert.Contains(languages, language => IsLanguageOption(language, "zh-CN", "zh-CN Chinese (Simplified)"));
        Assert.Contains(languages, language => IsLanguageOption(language, "zh-TW", "zh-TW Chinese (Traditional)"));
        Assert.DoesNotContain(languages, language => IsLanguageOption(language, "tha", "tha Thai (Tesseract OCR)"));

        var ocrLanguages = Assert.IsAssignableFrom<System.Collections.IEnumerable>(GetPropertyValue(viewModel, "OcrLanguageOptions"))
            .Cast<object>()
            .ToArray();

        Assert.Contains(ocrLanguages, language => IsLanguageOption(language, string.Empty, "Inherit translator source language"));
        Assert.Contains(ocrLanguages, language => IsLanguageOption(language, "tha", "tha Thai (Tesseract OCR)"));
        Assert.Contains(ocrLanguages, language => IsLanguageOption(language, "chi_tra_vert", "chi_tra_vert Chinese (Traditional vertical) (Tesseract OCR)"));
    }

    [Fact]
    public async Task InlineProfileRename_PersistsOnlyTheSelectedProfileName()
    {
        var repository = new InMemoryProfileRepository();
        var profile = CreateProfile("Original name", "GoogleWeb", "en", "ru");
        await repository.SaveAsync(profile);
        var viewModel = CreateMainViewModel(repository, new TestSettingsService());
        await InvokeTaskMethodAsync(viewModel, "LoadAsync");

        InvokeMethodWithArguments(viewModel, "BeginProfileRename", profile.Id);

        Assert.True(Assert.IsType<bool>(GetPropertyValue(viewModel, "IsProfileRenameActive")));
        Assert.Equal("Original name", GetPropertyValue(viewModel, "ProfileRenameText"));

        SetPropertyValue(viewModel, "ProfileRenameText", "Renamed profile");
        await InvokeTaskMethodAsync(viewModel, "CommitProfileRenameAsync");

        var storedProfile = Assert.Single(await repository.ListAsync());
        Assert.Equal("Renamed profile", storedProfile.Name);
        Assert.Equal("en", storedProfile.TranslatorSettings.SourceLanguage);
        Assert.False(Assert.IsType<bool>(GetPropertyValue(viewModel, "IsProfileRenameActive")));
    }

    [Fact]
    public void TranslatorLanguageFields_NormalizeTesseractModelTagsToGoogleWebTags()
    {
        var viewModel = CreateMainViewModel(new InMemoryProfileRepository(), new TestSettingsService());

        SetPropertyValue(viewModel, "SourceLanguage", "tha");
        SetPropertyValue(viewModel, "TargetLanguage", "rus");

        Assert.Equal("th", GetPropertyValue(viewModel, "SourceLanguage"));
        Assert.Equal("ru", GetPropertyValue(viewModel, "TargetLanguage"));

        SetPropertyValue(viewModel, "SourceLanguage", "zh");
        Assert.Equal("zh-CN", GetPropertyValue(viewModel, "SourceLanguage"));
    }

    [Fact]
    public void TranslatorProvider_ExposesCredentialFieldsOnlyForStoredCredentialProviders()
    {
        var viewModel = CreateMainViewModel(new InMemoryProfileRepository(), new TestSettingsService());
        var providerOptions = Assert.IsAssignableFrom<IReadOnlyList<string>>(
            GetPropertyValue(viewModel, "TranslatorProviderOptions"));

        Assert.Contains("TranslateGemma 4B", providerOptions);
        SetPropertyValue(viewModel, "TranslatorProvider", "TranslateGemma 4B");
        Assert.True(Assert.IsType<bool>(GetPropertyValue(viewModel, "IsOfflineProvider")));
        Assert.False(Assert.IsType<bool>(GetPropertyValue(viewModel, "RequiresStoredTranslatorCredentials")));
        Assert.Contains("Hy-MT3", providerOptions);
        SetPropertyValue(viewModel, "TranslatorProvider", "Hy-MT3");
        Assert.False(Assert.IsType<bool>(GetPropertyValue(viewModel, "RequiresStoredTranslatorCredentials")));
        Assert.Contains("GoogleWeb", providerOptions);
        Assert.Contains("BingWeb", providerOptions);
        Assert.Contains("YandexWeb", providerOptions);
        Assert.DoesNotContain("WebAuto", providerOptions);
        Assert.DoesNotContain("glhf", providerOptions);

        SetPropertyValue(viewModel, "TranslatorProvider", "GoogleWeb");
        Assert.False(Assert.IsType<bool>(GetPropertyValue(viewModel, "RequiresStoredTranslatorCredentials")));

        SetPropertyValue(viewModel, "TranslatorProvider", "Google");
        Assert.True(Assert.IsType<bool>(GetPropertyValue(viewModel, "RequiresStoredTranslatorCredentials")));
    }

    [Theory]
    [InlineData("WebAuto")]
    [InlineData("glhf")]
    public void TranslatorProvider_WhenLegacyRemovedValueIsLoaded_RequiresExplicitReplacement(string provider)
    {
        var viewModel = CreateMainViewModel(new InMemoryProfileRepository(), new TestSettingsService());

        SetPropertyValue(viewModel, "TranslatorProvider", provider);

        Assert.Equal(provider, GetPropertyValue(viewModel, "TranslatorProvider"));
        Assert.False(Assert.IsType<bool>(GetPropertyValue(viewModel, "RequiresStoredTranslatorCredentials")));
        Assert.True(Assert.IsType<bool>(GetPropertyValue(viewModel, "HasValidationErrors")));
        Assert.Contains(
            Assert.IsAssignableFrom<IReadOnlyList<string>>(GetPropertyValue(viewModel, "ValidationErrors")),
            error => error.Contains("no longer supported", StringComparison.Ordinal));
        Assert.Contains(
            "no longer supported",
            GetPropertyValue(viewModel, "TranslatorCredentialStatus")?.ToString() ?? string.Empty,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckOcrLanguagePackAsync_UsesSelectedZoneOcrLanguage()
    {
        var languagePackService = new TestOcrLanguagePackService();
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            ocrLanguagePackService: languagePackService);
        ConfigureValidDraftProfile(viewModel, "OCR language check");
        SetPropertyValue(viewModel, "OcrEngine", OcrSettings.TesseractEngineId);
        SetPropertyValue(viewModel, "OcrOrientationMode", OcrOrientationMode.Vertical);
        InvokeMethod(viewModel, "AddZone");
        var selectedZone = GetPropertyValue(viewModel, "SelectedZone")
            ?? throw new InvalidOperationException("Selected zone was not created.");
        SetPropertyValue(selectedZone, "OcrLanguage", "chi_tra_vert");

        await InvokeTaskMethodAsync(viewModel, "CheckOcrLanguagePackAsync");

        var check = Assert.Single(languagePackService.Checks);
        Assert.Equal(OcrSettings.TesseractEngineId, check.EngineId);
        Assert.Equal("chi_tra_vert", check.LanguageTag);
        Assert.Equal(OcrOrientationMode.Vertical, check.OrientationMode);
        Assert.Contains("chi_tra_vert", GetPropertyValue(viewModel, "OcrLanguagePackStatus")?.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckOcrLanguagePackAsync_NormalizesTheSelectedEngineBeforeReportingReadiness()
    {
        var languagePackService = new TestOcrLanguagePackService();
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            ocrLanguagePackService: languagePackService);
        ConfigureValidDraftProfile(viewModel, "OCR language normalization");
        SetPropertyValue(viewModel, "OcrEngine", " Tesseract ");
        InvokeMethod(viewModel, "AddZone");

        await InvokeTaskMethodAsync(viewModel, "CheckOcrLanguagePackAsync");

        Assert.Equal(OcrSettings.TesseractEngineId, GetPropertyValue(viewModel, "OcrEngine"));
        Assert.Empty(((System.ComponentModel.INotifyDataErrorInfo)viewModel)
            .GetErrors("OcrEngine")
            .Cast<object>());
        Assert.False((bool)(GetPropertyValue(viewModel, "HasOcrEngineValidationError") ?? true));
        Assert.Null(GetPropertyValue(viewModel, "OcrEngineValidationMessage"));
        Assert.Equal("#9AA5B1", GetPropertyValue(viewModel, "OcrEngineBorderBrush"));
        Assert.Equal(OcrSettings.TesseractEngineId, Assert.Single(languagePackService.Checks).EngineId);
    }

    [Fact]
    public async Task CheckOcrLanguagePackChecklistAsync_ChecksCommonWindowsAndTesseractPacks()
    {
        var languagePackService = new TestOcrLanguagePackService();
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            ocrLanguagePackService: languagePackService);

        await InvokeTaskMethodAsync(viewModel, "CheckOcrLanguagePackChecklistAsync");

        Assert.Equal(16, languagePackService.Checks.Count);
        Assert.Contains(languagePackService.Checks, check =>
            check.EngineId == OcrSettings.WindowsEngineId && check.LanguageTag == "ja-JP");
        Assert.Contains(languagePackService.Checks, check =>
            check.EngineId == OcrSettings.WindowsEngineId && check.LanguageTag == "th-TH");
        Assert.Contains(languagePackService.Checks, check =>
            check.EngineId == OcrSettings.TesseractEngineId && check.LanguageTag == "tha");
        Assert.Contains(languagePackService.Checks, check =>
            check.EngineId == OcrSettings.TesseractEngineId
            && check.LanguageTag == "chi_sim"
            && check.OrientationMode == OcrOrientationMode.Vertical);

        var items = Assert.IsAssignableFrom<System.Collections.IEnumerable>(
                GetPropertyValue(viewModel, "OcrLanguagePackChecklistItems"))
            .Cast<object>()
            .ToArray();
        Assert.Contains(items, item => string.Equals(
            GetPropertyValue(item, "DisplayName")?.ToString(),
            "Tesseract Japanese vertical",
            StringComparison.Ordinal));
        Assert.Contains(
            "Ready 16, missing 0, blocked 0, not checked 0",
            GetPropertyValue(viewModel, "OcrLanguagePackStatus")?.ToString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task InstallTesseractLanguagePackChecklistAsync_InstallsOnlyTesseractPacks()
    {
        var languagePackService = new TestOcrLanguagePackService();
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            ocrLanguagePackService: languagePackService);

        await InvokeTaskMethodAsync(viewModel, "InstallTesseractLanguagePackChecklistAsync");

        Assert.Equal(9, languagePackService.Installs.Count);
        Assert.DoesNotContain(languagePackService.Installs, install => install.EngineId == OcrSettings.WindowsEngineId);
        Assert.Contains(languagePackService.Installs, install =>
            install.LanguageTag == "eng" && install.OrientationMode == OcrOrientationMode.Horizontal);
        Assert.Contains(languagePackService.Installs, install =>
            install.LanguageTag == "jpn" && install.OrientationMode == OcrOrientationMode.Vertical);
        Assert.Contains(languagePackService.Installs, install =>
            install.LanguageTag == "tha" && install.OrientationMode == OcrOrientationMode.Horizontal);
        Assert.Contains(languagePackService.Installs, install =>
            install.LanguageTag == "chi_tra" && install.OrientationMode == OcrOrientationMode.Vertical);
        Assert.Contains(
            "Ready 9, missing 0, blocked 0, not checked 7",
            GetPropertyValue(viewModel, "OcrLanguagePackStatus")?.ToString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task ShowWindowsOcrLanguagePackHelpAsync_ShowsOcrOnlyPowerShellCommand()
    {
        var dialog = new TestDialogService();
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            dialog);

        await InvokeTaskMethodAsync(viewModel, "ShowWindowsOcrLanguagePackHelpAsync");

        var message = Assert.Single(dialog.InformationMessages);
        Assert.Contains("Windows OCR language packs", message, StringComparison.Ordinal);
        Assert.Contains("Language.OCR~~~$lang", message, StringComparison.Ordinal);
        Assert.Contains("Add-WindowsCapability -Online", message, StringComparison.Ordinal);
        Assert.Contains("does not add Language.Basic", message, StringComparison.Ordinal);
        Assert.DoesNotContain("Set-WinUserLanguageList", message, StringComparison.Ordinal);
    }

    [Fact]
    public async Task WindowsOcrEngine_WithTesseractLanguageCode_BlocksPreviewWithValidationMessage()
    {
        var ocrEngine = new TestOcrEngine();
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            ocrEngine: ocrEngine);
        ConfigureValidDraftProfile(viewModel, "Windows OCR language mismatch");
        SetPropertyValue(viewModel, "OcrEngine", OcrSettings.WindowsEngineId);
        InvokeMethod(viewModel, "AddZone");

        var selectedZone = GetPropertyValue(viewModel, "SelectedZone")
            ?? throw new InvalidOperationException("Selected zone was not created.");
        SetPropertyValue(selectedZone, "OcrLanguage", "chi_sim");

        var validationErrors = Assert.IsAssignableFrom<System.Collections.IEnumerable>(
            GetPropertyValue(viewModel, "ValidationErrors"));
        Assert.Contains(
            validationErrors.Cast<object>().Select(error => error.ToString()),
            error => error?.Contains("uses Tesseract OCR language 'chi_sim'", StringComparison.Ordinal) == true);

        await InvokeTaskMethodAsync(viewModel, "RecognizeOcrPreviewAsync");

        Assert.Empty(ocrEngine.Requests);
        Assert.Contains(
            "uses Tesseract OCR language 'chi_sim'",
            GetPropertyValue(viewModel, "OcrPreviewStatus")?.ToString() ?? string.Empty,
            StringComparison.Ordinal);

        SetPropertyValue(viewModel, "OcrEngine", OcrSettings.TesseractEngineId);

        validationErrors = Assert.IsAssignableFrom<System.Collections.IEnumerable>(
            GetPropertyValue(viewModel, "ValidationErrors"));
        Assert.DoesNotContain(
            validationErrors.Cast<object>().Select(error => error.ToString()),
            error => error?.Contains("uses Tesseract OCR language 'chi_sim'", StringComparison.Ordinal) == true);
    }

    [Fact]
    public void PickScreenZone_WhenPickerReturnsRegion_CreatesZoneFromScreenCoordinates()
    {
        var repository = new InMemoryProfileRepository();
        var settings = new TestSettingsService();
        var uiAssembly = LoadUiAssembly();
        var picker = CreateScreenRegionPicker(
            uiAssembly,
            CreateScreenRegionSelectionResult(uiAssembly, 96, 108, 384, 216, 1920, 1080));
        var viewModel = CreateMainViewModel(repository, settings, screenRegionPickerService: picker);

        ConfigureValidDraftProfile(viewModel, "Screen zone");
        InvokeMethod(viewModel, "PickScreenZone");

        var zones = Assert.IsAssignableFrom<System.Collections.IEnumerable>(GetPropertyValue(viewModel, "OcrZones"))
            .Cast<object>()
            .ToArray();
        var zone = Assert.Single(zones);
        var persistedZone = Assert.Single(settings.GetValue<OcrZone[]>("shell.draft.ocrZones") ?? Array.Empty<OcrZone>());

        Assert.Same(zone, GetPropertyValue(viewModel, "SelectedZone"));
        Assert.Equal(96, GetPropertyValue(zone, "AbsoluteX"));
        Assert.Equal(108, GetPropertyValue(zone, "AbsoluteY"));
        Assert.Equal(384, GetPropertyValue(zone, "AbsoluteWidth"));
        Assert.Equal(216, GetPropertyValue(zone, "AbsoluteHeight"));
        Assert.Equal(0.05d, GetPropertyValue(zone, "RelativeX"));
        Assert.Equal(0.1d, GetPropertyValue(zone, "RelativeY"));
        Assert.Equal(0.2d, GetPropertyValue(zone, "RelativeWidth"));
        Assert.Equal(0.2d, GetPropertyValue(zone, "RelativeHeight"));
        Assert.Equal(ContentLayoutMode.DialogComic, GetPropertyValue(zone, "ContentLayoutMode"));
        Assert.Equal(new AbsoluteRectangle(96, 108, 384, 216), persistedZone.AbsoluteBounds);
        Assert.Equal(ContentLayoutMode.DialogComic, persistedZone.ContentLayoutMode);
        Assert.Equal("Created zone 'Zone 1' from screen selection.", GetPropertyValue(viewModel, "StatusMessage"));
    }

    [Theory]
    [InlineData(1920, 1080)]
    [InlineData(2560, 1440)]
    [InlineData(3840, 2160)]
    public async Task ZonePreview_KeepsScreenResolutionThroughMoveResizeAndReload(int width, int height)
    {
        var repository = new InMemoryProfileRepository();
        var settings = new TestSettingsService();
        var uiAssembly = LoadUiAssembly();
        var picker = CreateScreenRegionPicker(uiAssembly,
            CreateScreenRegionSelectionResult(uiAssembly, width / 4, height / 4, width / 2, height / 2, width, height));
        var viewModel = CreateMainViewModel(repository, settings, screenRegionPickerService: picker);
        ConfigureValidDraftProfile(viewModel, "Resolution test");
        InvokeMethod(viewModel, "PickScreenZone");
        var zone = GetPropertyValue(viewModel, "SelectedZone")!;
        Assert.Equal(160d, GetPropertyValue(zone, "SurfaceX"));
        Assert.Equal(90d, GetPropertyValue(zone, "SurfaceY"));
        Assert.Equal(320d, GetPropertyValue(zone, "SurfaceWidth"));
        InvokeMethodWithArguments(viewModel, "StartSelectedZoneMove", 160d, 90d);
        InvokeMethodWithArguments(viewModel, "CompleteSelectedZoneMove", 320d, 180d);
        Assert.Equal(width / 2, GetPropertyValue(zone, "AbsoluteX"));
        Assert.Equal(height / 2, GetPropertyValue(zone, "AbsoluteY"));
        InvokeMethod(viewModel, "StartSelectedZoneResize");
        InvokeMethodWithArguments(viewModel, "CompleteSelectedZoneResize", 480d, 270d);
        Assert.Equal(width / 4, GetPropertyValue(zone, "AbsoluteWidth"));
        Assert.Equal(height / 4, GetPropertyValue(zone, "AbsoluteHeight"));
        await InvokeTaskMethodAsync(viewModel, "SaveAsync");
        var savedZone = Assert.Single(Assert.Single(await repository.ListAsync()).OcrZones);
        var zoneType = uiAssembly.GetType("GameTranslator.UI.ViewModels.OcrZoneEditorViewModel", true)!;
        var reloaded = zoneType.GetMethod("FromModel")!.Invoke(null, new object[] { savedZone })!;
        Assert.Equal(width, GetPropertyValue(reloaded, "CoordinateReferenceWidth"));
        Assert.Equal(height, GetPropertyValue(reloaded, "CoordinateReferenceHeight"));
        Assert.Equal(320d, GetPropertyValue(reloaded, "SurfaceX"));
        var duplicate = zoneType.GetMethod("CreateDuplicate")!.Invoke(reloaded, new object[] { "Copy" })!;
        Assert.Equal(160d, GetPropertyValue(duplicate, "SurfaceWidth"));
    }

    [Fact]
    public void PickScreenZone_WhenPickerReturnsNull_DoesNotCreateZone()
    {
        var repository = new InMemoryProfileRepository();
        var settings = new TestSettingsService();
        var uiAssembly = LoadUiAssembly();
        var picker = CreateScreenRegionPicker(uiAssembly, result: null);
        var viewModel = CreateMainViewModel(repository, settings, screenRegionPickerService: picker);

        ConfigureValidDraftProfile(viewModel, "Canceled zone");
        InvokeMethod(viewModel, "PickScreenZone");

        var zones = Assert.IsAssignableFrom<System.Collections.IEnumerable>(GetPropertyValue(viewModel, "OcrZones"));

        Assert.Empty(zones.Cast<object>());
        Assert.Equal("Screen zone selection canceled.", GetPropertyValue(viewModel, "StatusMessage"));
        Assert.Empty(settings.GetValue<OcrZone[]>("shell.draft.ocrZones") ?? Array.Empty<OcrZone>());
    }

    [Fact]
    public void InvalidZoneField_ExposesFieldLevelValidationErrors()
    {
        var repository = new InMemoryProfileRepository();
        var viewModel = CreateMainViewModel(repository, new TestSettingsService());

        InvokeMethod(viewModel, "BeginCreateProfile");
        SetPropertyValue(viewModel, "ProfileName", "Zone errors");
        SetPropertyValue(viewModel, "TranslatorProvider", "Google");
        SetPropertyValue(viewModel, "SourceLanguage", "ja");
        SetPropertyValue(viewModel, "TargetLanguage", "en");
        InvokeMethod(viewModel, "AddZone");

        var selectedZone = GetPropertyValue(viewModel, "SelectedZone")
            ?? throw new InvalidOperationException("Selected zone was not created.");
        SetPropertyValue(selectedZone, "AbsoluteWidth", 0);

        var getErrors = selectedZone.GetType().GetMethod("GetErrors")
            ?? throw new InvalidOperationException("GetErrors method was not found.");
        var errors = Assert.IsAssignableFrom<System.Collections.IEnumerable>(
            getErrors.Invoke(selectedZone, new object?[] { "AbsoluteWidth" }));

        Assert.Contains(
            errors.Cast<object>().Select(error => error.ToString()),
            error => string.Equals(error, "Absolute width and height must be positive.", StringComparison.Ordinal));
    }

    [Fact]
    public void DuplicateAndReorderZone_PersistDraftZoneOrderAndSelection()
    {
        var repository = new InMemoryProfileRepository();
        var settings = new TestSettingsService();
        var viewModel = CreateMainViewModel(repository, settings);

        InvokeMethod(viewModel, "BeginCreateProfile");
        SetPropertyValue(viewModel, "ProfileName", "Zone manager");
        SetPropertyValue(viewModel, "TranslatorProvider", "Google");
        SetPropertyValue(viewModel, "SourceLanguage", "ja");
        SetPropertyValue(viewModel, "TargetLanguage", "en");
        InvokeMethod(viewModel, "AddZone");
        var firstZone = GetPropertyValue(viewModel, "SelectedZone")
            ?? throw new InvalidOperationException("First zone was not created.");
        SetPropertyValue(firstZone, "Name", "Primary");
        InvokeMethod(viewModel, "DuplicateSelectedZone");

        var duplicatedZone = GetPropertyValue(viewModel, "SelectedZone")
            ?? throw new InvalidOperationException("Duplicated zone was not selected.");
        Assert.Equal("Primary Copy", GetPropertyValue(duplicatedZone, "Name"));

        InvokeMethod(viewModel, "MoveSelectedZoneUp");

        var persistedZones = settings.GetValue<OcrZone[]>("shell.draft.ocrZones")
            ?? throw new InvalidOperationException("Persisted zones were not found.");

        Assert.Equal(2, persistedZones.Length);
        Assert.Equal("Primary Copy", persistedZones[0].Name);
        Assert.Equal("Primary", persistedZones[1].Name);
        Assert.Equal(GetPropertyValue(duplicatedZone, "Id"), settings.GetValue<string>("shell.draft.selectedZoneId"));
    }

    [Fact]
    public async Task SaveAsync_PersistsOverlayAndZoneEdits()
    {
        var repository = new InMemoryProfileRepository();
        var viewModel = CreateMainViewModel(repository, new TestSettingsService());

        InvokeMethod(viewModel, "BeginCreateProfile");
        SetPropertyValue(viewModel, "ProfileName", "NieR");
        SetPropertyValue(viewModel, "TranslatorProvider", "Google");
        SetPropertyValue(viewModel, "SourceLanguage", "ja");
        SetPropertyValue(viewModel, "TargetLanguage", "en");
        SetPropertyValue(viewModel, "OcrEngine", OcrSettings.TesseractEngineId);
        SetPropertyValue(viewModel, "OcrOrientationMode", OcrOrientationMode.Horizontal);
        SetPropertyValue(viewModel, "OverlayMaskMode", OverlayMaskMode.Darken);
        SetPropertyValue(viewModel, "OverlayMaskColor", "#101010");
        SetPropertyValue(viewModel, "OverlayOpacity", 0.75);
        SetPropertyValue(viewModel, "OverlayPadding", 8d);
        InvokeMethod(viewModel, "AddZone");

        var selectedZone = GetPropertyValue(viewModel, "SelectedZone")
            ?? throw new InvalidOperationException("Selected zone was not created.");
        SetPropertyValue(selectedZone, "Name", "Subtitles");
        SetPropertyValue(selectedZone, "AbsoluteX", 10);
        SetPropertyValue(selectedZone, "AbsoluteY", 20);
        SetPropertyValue(selectedZone, "AbsoluteWidth", 300);
        SetPropertyValue(selectedZone, "AbsoluteHeight", 80);
        SetPropertyValue(selectedZone, "RelativeX", 0.1);
        SetPropertyValue(selectedZone, "RelativeY", 0.2);
        SetPropertyValue(selectedZone, "RelativeWidth", 0.4);
        SetPropertyValue(selectedZone, "RelativeHeight", 0.1);
        SetPropertyValue(selectedZone, "OcrLanguage", "jpn_vert");
        SetPropertyValue(selectedZone, "ContentLayoutMode", ContentLayoutMode.DialogComic);
        SetPropertyValue(selectedZone, "DetectorPreset", TextCandidateDetectorPreset.ChineseStrictExperimental);
        SetPropertyValue(selectedZone, "TranslationGroupingMode", TranslationGroupingMode.NearbyBlocks);
        SetPropertyValue(selectedZone, "TextGroupMergeDistancePercent", 6.5d);

        await InvokeTaskMethodAsync(viewModel, "SaveAsync");

        var storedProfile = Assert.Single(await repository.ListAsync());
        Assert.Equal(OverlayMaskMode.Darken, storedProfile.OverlaySettings.MaskMode);
        Assert.Equal("#101010", storedProfile.OverlaySettings.MaskColor);
        Assert.Equal(0.75, storedProfile.OverlaySettings.Opacity);
        Assert.Equal(8d, storedProfile.OverlaySettings.Padding);
        Assert.Single(storedProfile.OcrZones);
        Assert.Equal("Subtitles", storedProfile.OcrZones[0].Name);
        Assert.Equal(new AbsoluteRectangle(10, 20, 300, 80), storedProfile.OcrZones[0].AbsoluteBounds);
        Assert.Equal("jpn_vert", storedProfile.OcrZones[0].OcrLanguage);
        Assert.Equal(ContentLayoutMode.DialogComic, storedProfile.OcrZones[0].ContentLayoutMode);
        Assert.Equal(TextCandidateDetectorPreset.ChineseStrictExperimental, storedProfile.OcrZones[0].DetectorPreset);
        Assert.Equal(TranslationGroupingMode.NearbyBlocks, storedProfile.OcrZones[0].TranslationGroupingMode);
        Assert.Equal(6.5d, storedProfile.OcrZones[0].TextGrouping.MergeDistancePercent);
    }

    [Fact]
    public async Task SaveAsync_WithInvalidOverlayAndTranslatorInputs_DoesNotPersistProfile()
    {
        var repository = new InMemoryProfileRepository();
        var viewModel = CreateMainViewModel(repository, new TestSettingsService());

        InvokeMethod(viewModel, "BeginCreateProfile");
        SetPropertyValue(viewModel, "ProfileName", "Broken profile");
        SetPropertyValue(viewModel, "TranslatorProvider", string.Empty);
        SetPropertyValue(viewModel, "SourceLanguage", string.Empty);
        SetPropertyValue(viewModel, "TargetLanguage", string.Empty);
        SetPropertyValue(viewModel, "OverlayMaskColor", "red");
        SetPropertyValue(viewModel, "OverlayOpacity", 1.5);
        SetPropertyValue(viewModel, "OverlayPadding", -5d);

        await InvokeTaskMethodAsync(viewModel, "SaveAsync");

        Assert.Empty(await repository.ListAsync());
        Assert.True((bool)(GetPropertyValue(viewModel, "HasValidationErrors") ?? false));

        var validationErrors = Assert.IsAssignableFrom<System.Collections.IEnumerable>(
            GetPropertyValue(viewModel, "ValidationErrors"));
        Assert.Contains(
            validationErrors.Cast<object>().Select(error => error.ToString()),
            error => string.Equals(error, "Overlay opacity must be between 0 and 1.", StringComparison.Ordinal));
    }

    [Fact]
    public void AddZone_WithOverlappingBounds_ProducesValidationError()
    {
        var repository = new InMemoryProfileRepository();
        var viewModel = CreateMainViewModel(repository, new TestSettingsService());

        InvokeMethod(viewModel, "BeginCreateProfile");
        SetPropertyValue(viewModel, "ProfileName", "Overlap test");
        SetPropertyValue(viewModel, "TranslatorProvider", "Google");
        SetPropertyValue(viewModel, "SourceLanguage", "ja");
        SetPropertyValue(viewModel, "TargetLanguage", "en");
        InvokeMethod(viewModel, "AddZone");
        SetPropertyValue(GetPropertyValue(viewModel, "SelectedZone")!, "Name", "Zone A");
        SetPropertyValue(GetPropertyValue(viewModel, "SelectedZone")!, "AbsoluteWidth", 100);
        SetPropertyValue(GetPropertyValue(viewModel, "SelectedZone")!, "AbsoluteHeight", 40);
        InvokeMethod(viewModel, "AddZone");

        var secondZone = GetPropertyValue(viewModel, "SelectedZone")
            ?? throw new InvalidOperationException("Second zone was not selected.");
        SetPropertyValue(secondZone, "Name", "Zone B");
        SetPropertyValue(secondZone, "AbsoluteX", 20);
        SetPropertyValue(secondZone, "AbsoluteY", 10);
        SetPropertyValue(secondZone, "AbsoluteWidth", 120);
        SetPropertyValue(secondZone, "AbsoluteHeight", 30);

        Assert.True((bool)(GetPropertyValue(viewModel, "HasValidationErrors") ?? false));

        var validationErrors = Assert.IsAssignableFrom<System.Collections.IEnumerable>(
            GetPropertyValue(viewModel, "ValidationErrors"));
        Assert.Contains(
            validationErrors.Cast<object>().Select(error => error.ToString()),
            error => string.Equals(error, "OCR zones 'Zone A' and 'Zone B' overlap.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task InteractiveZoneSelection_CreatesZoneAndPersistsCoordinatesOnSave()
    {
        var repository = new InMemoryProfileRepository();
        var viewModel = CreateMainViewModel(repository, new TestSettingsService());

        InvokeMethod(viewModel, "BeginCreateProfile");
        SetPropertyValue(viewModel, "ProfileName", "Surface zone");
        SetPropertyValue(viewModel, "TranslatorProvider", "Google");
        SetPropertyValue(viewModel, "SourceLanguage", "ja");
        SetPropertyValue(viewModel, "TargetLanguage", "en");

        InvokeMethodWithArguments(viewModel, "StartZoneSelection", 10d, 20d);
        InvokeMethodWithArguments(viewModel, "UpdateZoneSelection", 110d, 70d);
        InvokeMethodWithArguments(viewModel, "CompleteZoneSelection", 110d, 70d);
        await InvokeTaskMethodAsync(viewModel, "SaveAsync");

        var storedProfile = Assert.Single(await repository.ListAsync());
        var storedZone = Assert.Single(storedProfile.OcrZones);

        Assert.Equal(new AbsoluteRectangle(30, 60, 300, 150), storedZone.AbsoluteBounds);
        Assert.Equal(new RelativeRectangle(0.0156, 0.0556, 0.1563, 0.1389), storedZone.RelativeBounds);
    }

    [Fact]
    public async Task InteractiveZoneResize_UpdatesSelectedZoneBounds()
    {
        var repository = new InMemoryProfileRepository();
        var viewModel = CreateMainViewModel(repository, new TestSettingsService());

        InvokeMethod(viewModel, "BeginCreateProfile");
        SetPropertyValue(viewModel, "ProfileName", "Resize zone");
        SetPropertyValue(viewModel, "TranslatorProvider", "Google");
        SetPropertyValue(viewModel, "SourceLanguage", "ja");
        SetPropertyValue(viewModel, "TargetLanguage", "en");

        InvokeMethodWithArguments(viewModel, "StartZoneSelection", 10d, 20d);
        InvokeMethodWithArguments(viewModel, "CompleteZoneSelection", 110d, 70d);
        InvokeMethod(viewModel, "StartSelectedZoneResize");
        InvokeMethodWithArguments(viewModel, "UpdateSelectedZoneResize", 150d, 100d);
        InvokeMethodWithArguments(viewModel, "CompleteSelectedZoneResize", 150d, 100d);
        await InvokeTaskMethodAsync(viewModel, "SaveAsync");

        var storedProfile = Assert.Single(await repository.ListAsync());
        var storedZone = Assert.Single(storedProfile.OcrZones);

        Assert.Equal(new AbsoluteRectangle(30, 60, 420, 240), storedZone.AbsoluteBounds);
    }

    [Fact]
    public async Task InteractiveZoneMove_UpdatesSelectedZonePositionWithoutChangingItsSize()
    {
        var repository = new InMemoryProfileRepository();
        var viewModel = CreateMainViewModel(repository, new TestSettingsService());

        ConfigureValidDraftProfile(viewModel, "Move zone");
        InvokeMethodWithArguments(viewModel, "StartZoneSelection", 10d, 20d);
        InvokeMethodWithArguments(viewModel, "CompleteZoneSelection", 110d, 70d);
        InvokeMethodWithArguments(viewModel, "StartSelectedZoneMove", 50d, 40d);
        InvokeMethodWithArguments(viewModel, "UpdateSelectedZoneMove", 150d, 90d);
        InvokeMethodWithArguments(viewModel, "CompleteSelectedZoneMove", 150d, 90d);
        await InvokeTaskMethodAsync(viewModel, "SaveAsync");

        var storedProfile = Assert.Single(await repository.ListAsync());
        var storedZone = Assert.Single(storedProfile.OcrZones);
        Assert.Equal(new AbsoluteRectangle(330, 210, 300, 150), storedZone.AbsoluteBounds);
    }

    [Fact]
    public async Task InteractiveZoneSelection_WhenDraggedInReverse_CreatesNormalizedBounds()
    {
        var repository = new InMemoryProfileRepository();
        var viewModel = CreateMainViewModel(repository, new TestSettingsService());

        ConfigureValidDraftProfile(viewModel, "Reverse drag zone");

        InvokeMethodWithArguments(viewModel, "StartZoneSelection", 110d, 70d);
        InvokeMethodWithArguments(viewModel, "UpdateZoneSelection", 10d, 20d);
        InvokeMethodWithArguments(viewModel, "CompleteZoneSelection", 10d, 20d);
        await InvokeTaskMethodAsync(viewModel, "SaveAsync");

        var storedProfile = Assert.Single(await repository.ListAsync());
        var storedZone = Assert.Single(storedProfile.OcrZones);

        Assert.Equal(new AbsoluteRectangle(30, 60, 300, 150), storedZone.AbsoluteBounds);
        Assert.Equal(new RelativeRectangle(0.0156, 0.0556, 0.1563, 0.1389), storedZone.RelativeBounds);
    }

    [Fact]
    public async Task InteractiveZoneSelection_WhenDraggedOutsideSurface_ClampsToReferenceBounds()
    {
        var repository = new InMemoryProfileRepository();
        var viewModel = CreateMainViewModel(repository, new TestSettingsService());

        ConfigureValidDraftProfile(viewModel, "Clamped create zone");

        InvokeMethodWithArguments(viewModel, "StartZoneSelection", -20d, -30d);
        InvokeMethodWithArguments(viewModel, "UpdateZoneSelection", 700d, 420d);
        InvokeMethodWithArguments(viewModel, "CompleteZoneSelection", 700d, 420d);
        await InvokeTaskMethodAsync(viewModel, "SaveAsync");

        var storedProfile = Assert.Single(await repository.ListAsync());
        var storedZone = Assert.Single(storedProfile.OcrZones);

        Assert.Equal(new AbsoluteRectangle(0, 0, 1920, 1080), storedZone.AbsoluteBounds);
        Assert.Equal(new RelativeRectangle(0, 0, 1, 1), storedZone.RelativeBounds);
    }

    [Fact]
    public async Task InteractiveZoneResize_WhenDraggedOutsideSurface_ClampsToReferenceBounds()
    {
        var repository = new InMemoryProfileRepository();
        var viewModel = CreateMainViewModel(repository, new TestSettingsService());

        ConfigureValidDraftProfile(viewModel, "Clamped resize zone");

        InvokeMethodWithArguments(viewModel, "StartZoneSelection", 100d, 100d);
        InvokeMethodWithArguments(viewModel, "CompleteZoneSelection", 200d, 200d);
        InvokeMethod(viewModel, "StartSelectedZoneResize");
        InvokeMethodWithArguments(viewModel, "UpdateSelectedZoneResize", 800d, 500d);
        InvokeMethodWithArguments(viewModel, "CompleteSelectedZoneResize", 800d, 500d);

        Assert.False(
            (bool)(GetPropertyValue(viewModel, "HasValidationErrors") ?? false),
            $"{GetPropertyValue(GetPropertyValue(viewModel, "SelectedZone")!, "RelativeBoundsSummary")} | {string.Join(" | ", GetValidationErrorMessages(viewModel))}");

        await InvokeTaskMethodAsync(viewModel, "SaveAsync");

        var storedProfile = Assert.Single(await repository.ListAsync());
        var storedZone = Assert.Single(storedProfile.OcrZones);

        Assert.Equal(new AbsoluteRectangle(300, 300, 1620, 780), storedZone.AbsoluteBounds);
        Assert.Equal(1920, storedZone.AbsoluteBounds.X + storedZone.AbsoluteBounds.Width);
        Assert.Equal(1080, storedZone.AbsoluteBounds.Y + storedZone.AbsoluteBounds.Height);
    }

    [Fact]
    public void InteractiveZoneSelection_WhenDragIsTooSmall_DoesNotCreateBrokenZone()
    {
        var repository = new InMemoryProfileRepository();
        var viewModel = CreateMainViewModel(repository, new TestSettingsService());

        ConfigureValidDraftProfile(viewModel, "Tiny drag zone");

        InvokeMethodWithArguments(viewModel, "StartZoneSelection", 100d, 100d);
        InvokeMethodWithArguments(viewModel, "UpdateZoneSelection", 102d, 103d);
        InvokeMethodWithArguments(viewModel, "CompleteZoneSelection", 102d, 103d);

        var zones = Assert.IsAssignableFrom<System.Collections.IEnumerable>(
            GetPropertyValue(viewModel, "OcrZones"));

        Assert.Empty(zones.Cast<object>());
        Assert.Equal("Zone selection canceled.", GetPropertyValue(viewModel, "StatusMessage"));
    }

    [Fact]
    public async Task InteractiveZoneSelection_WhenCreatedZoneOverlaps_BlocksSave()
    {
        var repository = new InMemoryProfileRepository();
        var viewModel = CreateMainViewModel(repository, new TestSettingsService());

        ConfigureValidDraftProfile(viewModel, "Overlapping create zone");

        InvokeMethodWithArguments(viewModel, "StartZoneSelection", 10d, 10d);
        InvokeMethodWithArguments(viewModel, "CompleteZoneSelection", 110d, 70d);
        InvokeMethodWithArguments(viewModel, "StartZoneSelection", 50d, 30d);
        InvokeMethodWithArguments(viewModel, "CompleteZoneSelection", 150d, 90d);
        await InvokeTaskMethodAsync(viewModel, "SaveAsync");

        Assert.Empty(await repository.ListAsync());
        Assert.True((bool)(GetPropertyValue(viewModel, "HasValidationErrors") ?? false));

        var validationErrors = Assert.IsAssignableFrom<System.Collections.IEnumerable>(
            GetPropertyValue(viewModel, "ValidationErrors"));
        Assert.Contains(
            validationErrors.Cast<object>().Select(error => error.ToString()),
            error => error is not null && error.Contains("overlap", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task InteractiveZoneResize_WhenResizedZoneOverlaps_BlocksSave()
    {
        var repository = new InMemoryProfileRepository();
        var viewModel = CreateMainViewModel(repository, new TestSettingsService());

        ConfigureValidDraftProfile(viewModel, "Overlapping resize zone");

        InvokeMethodWithArguments(viewModel, "StartZoneSelection", 10d, 10d);
        InvokeMethodWithArguments(viewModel, "CompleteZoneSelection", 60d, 60d);
        var firstZone = GetPropertyValue(viewModel, "SelectedZone")
            ?? throw new InvalidOperationException("First zone was not selected.");

        InvokeMethodWithArguments(viewModel, "StartZoneSelection", 120d, 10d);
        InvokeMethodWithArguments(viewModel, "CompleteZoneSelection", 170d, 60d);
        InvokeMethodWithArguments(viewModel, "SelectZone", GetPropertyValue(firstZone, "Id"));
        InvokeMethod(viewModel, "StartSelectedZoneResize");
        InvokeMethodWithArguments(viewModel, "UpdateSelectedZoneResize", 140d, 60d);
        InvokeMethodWithArguments(viewModel, "CompleteSelectedZoneResize", 140d, 60d);
        await InvokeTaskMethodAsync(viewModel, "SaveAsync");

        Assert.Empty(await repository.ListAsync());
        Assert.True((bool)(GetPropertyValue(viewModel, "HasValidationErrors") ?? false));

        var validationErrors = Assert.IsAssignableFrom<System.Collections.IEnumerable>(
            GetPropertyValue(viewModel, "ValidationErrors"));
        Assert.Contains(
            validationErrors.Cast<object>().Select(error => error.ToString()),
            error => error is not null && error.Contains("overlap", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public void RemoveSelectedZone_UpdatesSelectionAndDraftState()
    {
        var repository = new InMemoryProfileRepository();
        var settings = new TestSettingsService();
        var viewModel = CreateMainViewModel(repository, settings);

        ConfigureValidDraftProfile(viewModel, "Delete selected zone");

        InvokeMethodWithArguments(viewModel, "StartZoneSelection", 10d, 10d);
        InvokeMethodWithArguments(viewModel, "CompleteZoneSelection", 60d, 60d);
        var firstZone = GetPropertyValue(viewModel, "SelectedZone")
            ?? throw new InvalidOperationException("First zone was not selected.");
        var firstZoneId = Assert.IsType<string>(GetPropertyValue(firstZone, "Id"));

        InvokeMethodWithArguments(viewModel, "StartZoneSelection", 120d, 10d);
        InvokeMethodWithArguments(viewModel, "CompleteZoneSelection", 170d, 60d);
        InvokeMethod(viewModel, "RemoveSelectedZone");

        var selectedZone = GetPropertyValue(viewModel, "SelectedZone")
            ?? throw new InvalidOperationException("A remaining zone should be selected.");
        var persistedZones = settings.GetValue<OcrZone[]>("shell.draft.ocrZones")
            ?? throw new InvalidOperationException("Persisted draft zones were not found.");

        Assert.Equal(firstZoneId, GetPropertyValue(selectedZone, "Id"));
        Assert.True((bool)(GetPropertyValue(selectedZone, "IsSelected") ?? false));
        Assert.Single(persistedZones);
        Assert.Equal(firstZoneId, persistedZones[0].Id);
        Assert.Equal(firstZoneId, settings.GetValue<string>("shell.draft.selectedZoneId"));
    }

    [Fact]
    public async Task CloneAndDeleteSelectedProfileAsync_UpdateProfileCollection()
    {
        var repository = new InMemoryProfileRepository();
        var source = CreateProfile("Persona 5", "Google", "ja", "ru");
        await repository.SaveAsync(source);

        var viewModel = CreateMainViewModel(repository, new TestSettingsService());
        await InvokeTaskMethodAsync(viewModel, "LoadAsync");
        await InvokeTaskMethodAsync(viewModel, "CloneSelectedProfileAsync");

        var profilesAfterClone = await repository.ListAsync();
        Assert.Equal(2, profilesAfterClone.Count);

        await InvokeTaskMethodAsync(viewModel, "DeleteSelectedProfileAsync");

        var profilesAfterDelete = await repository.ListAsync();
        Assert.Single(profilesAfterDelete);
        Assert.Equal(source.Id, profilesAfterDelete[0].Id);
    }

    [Fact]
    public async Task ImportProfileAsync_WhenDialogReturnsPath_ImportsProfileAndSelectsIt()
    {
        var repository = new InMemoryProfileRepository();
        var dialog = new TestDialogService
        {
            OpenFilePath = "import.json",
        };
        var exchangeGateway = new TestProfileExchangeGateway
        {
            ImportedProfile = CreateProfile("Imported profile", "Azure", "ja", "en"),
        };
        var viewModel = CreateMainViewModel(repository, new TestSettingsService(), dialog, exchangeGateway);

        await InvokeTaskMethodAsync(viewModel, "ImportProfileAsync");

        var storedProfiles = await repository.ListAsync();
        var storedProfile = Assert.Single(storedProfiles);
        Assert.Equal("Imported profile", storedProfile.Name);
        Assert.Equal(storedProfile.Id, GetPropertyValue(GetPropertyValue(viewModel, "SelectedProfile")!, "Id"));
        Assert.Contains(dialog.InformationMessages, message => message.Contains("Imported profile", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ImportProfileAsync_WhenNameConflictsAndDialogReturnsYes_ReplacesExistingProfile()
    {
        var repository = new InMemoryProfileRepository();
        var existingProfile = CreateProfile("Shared profile", "Google", "ja", "en");
        await repository.SaveAsync(existingProfile);

        var dialog = new TestDialogService
        {
            OpenFilePath = "import.json",
            YesNoCancelChoice = DialogChoice.Yes,
        };
        var exchangeGateway = new TestProfileExchangeGateway
        {
            ImportedProfile = CreateProfile("Shared profile", "Azure", "ja", "ru"),
        };
        var viewModel = CreateMainViewModel(repository, new TestSettingsService(), dialog, exchangeGateway);
        await InvokeTaskMethodAsync(viewModel, "LoadAsync");

        await InvokeTaskMethodAsync(viewModel, "ImportProfileAsync");

        var storedProfiles = await repository.ListAsync();
        var storedProfile = Assert.Single(storedProfiles);
        Assert.Equal(existingProfile.Id, storedProfile.Id);
        Assert.Equal("Azure", storedProfile.TranslatorSettings.Provider);
        Assert.Equal("ru", storedProfile.TranslatorSettings.TargetLanguage);
    }

    [Fact]
    public async Task ImportProfileAsync_WhenNameConflictsAndDialogReturnsNo_KeepsBothProfiles()
    {
        var repository = new InMemoryProfileRepository();
        await repository.SaveAsync(CreateProfile("Shared profile", "Google", "ja", "en"));

        var dialog = new TestDialogService
        {
            OpenFilePath = "import.json",
            YesNoCancelChoice = DialogChoice.No,
        };
        var exchangeGateway = new TestProfileExchangeGateway
        {
            ImportedProfile = CreateProfile("Shared profile", "Azure", "ja", "ru"),
        };
        var viewModel = CreateMainViewModel(repository, new TestSettingsService(), dialog, exchangeGateway);
        await InvokeTaskMethodAsync(viewModel, "LoadAsync");

        await InvokeTaskMethodAsync(viewModel, "ImportProfileAsync");

        var storedProfiles = await repository.ListAsync();
        Assert.Equal(2, storedProfiles.Count);
        Assert.Contains(storedProfiles, profile => string.Equals(profile.Name, "Shared profile", StringComparison.Ordinal));
        Assert.Contains(storedProfiles, profile => string.Equals(profile.Name, "Shared profile Imported 2", StringComparison.Ordinal));
    }

    [Fact]
    public async Task ImportProfileAsync_WhenNameConflictsAndDialogReturnsCancel_DoesNotChangeProfiles()
    {
        var repository = new InMemoryProfileRepository();
        var existingProfile = CreateProfile("Shared profile", "Google", "ja", "en");
        await repository.SaveAsync(existingProfile);

        var dialog = new TestDialogService
        {
            OpenFilePath = "import.json",
            YesNoCancelChoice = DialogChoice.Cancel,
        };
        var exchangeGateway = new TestProfileExchangeGateway
        {
            ImportedProfile = CreateProfile("Shared profile", "Azure", "ja", "ru"),
        };
        var viewModel = CreateMainViewModel(repository, new TestSettingsService(), dialog, exchangeGateway);
        await InvokeTaskMethodAsync(viewModel, "LoadAsync");

        await InvokeTaskMethodAsync(viewModel, "ImportProfileAsync");

        var storedProfiles = await repository.ListAsync();
        var storedProfile = Assert.Single(storedProfiles);
        Assert.Equal(existingProfile.Id, storedProfile.Id);
        Assert.Equal("Google", storedProfile.TranslatorSettings.Provider);
        Assert.Equal("Profile import canceled.", GetPropertyValue(viewModel, "StatusMessage"));
    }

    [Fact]
    public async Task ExportSelectedProfileAsync_WhenProfileSelected_ExportsSelectedProfile()
    {
        var repository = new InMemoryProfileRepository();
        var profile = CreateProfile("Export me", "Google", "ja", "en");
        await repository.SaveAsync(profile);

        var dialog = new TestDialogService
        {
            SaveFilePath = "export.json",
        };
        var exchangeGateway = new TestProfileExchangeGateway();
        var viewModel = CreateMainViewModel(repository, new TestSettingsService(), dialog, exchangeGateway);
        await InvokeTaskMethodAsync(viewModel, "LoadAsync");

        await InvokeTaskMethodAsync(viewModel, "ExportSelectedProfileAsync");

        Assert.NotNull(exchangeGateway.ExportedProfile);
        Assert.Equal("Export me", exchangeGateway.ExportedProfile!.Name);
        Assert.Equal("export.json", exchangeGateway.ExportedPath);
        Assert.Contains(dialog.InformationMessages, message => message.Contains("export.json", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RefreshCapturePreviewAsync_WhenZoneSelected_CapturesSelectedZoneAndExposesPreview()
    {
        var repository = new InMemoryProfileRepository();
        var frameSource = new TestCaptureFrameSource();
        var viewModel = CreateMainViewModel(
            repository,
            new TestSettingsService(),
            frameSource: frameSource);
        ConfigureValidDraftProfile(viewModel, "Capture preview");
        InvokeMethod(viewModel, "AddZone");

        var selectedZone = GetPropertyValue(viewModel, "SelectedZone")
            ?? throw new InvalidOperationException("Selected zone was not created.");
        SetPropertyValue(selectedZone, "AbsoluteX", 10);
        SetPropertyValue(selectedZone, "AbsoluteY", 20);
        SetPropertyValue(selectedZone, "AbsoluteWidth", 4);
        SetPropertyValue(selectedZone, "AbsoluteHeight", 3);

        await InvokeTaskMethodAsync(viewModel, "RefreshCapturePreviewAsync");

        Assert.Equal(new[] { new CaptureRegion(10, 20, 4, 3) }, frameSource.CapturedRegions);
        Assert.True((bool)(GetPropertyValue(viewModel, "HasCapturePreview") ?? false));
        Assert.NotNull(GetPropertyValue(viewModel, "CapturePreviewImage"));
        Assert.Equal("Captured 4x3 at 12:00:01.", GetPropertyValue(viewModel, "CapturePreviewStatus"));
    }

    [Fact]
    public async Task RefreshCapturePreviewAsync_WhenCaptureFails_ReportsStatusAndLogsError()
    {
        var repository = new InMemoryProfileRepository();
        var logger = new TestApplicationLogger();
        var viewModel = CreateMainViewModel(
            repository,
            new TestSettingsService(),
            logger: logger,
            frameSource: new TestCaptureFrameSource
            {
                Failure = new CaptureFrameSourceException("capture source unavailable"),
            });
        ConfigureValidDraftProfile(viewModel, "Capture failure");
        InvokeMethod(viewModel, "AddZone");

        await InvokeTaskMethodAsync(viewModel, "RefreshCapturePreviewAsync");

        Assert.Equal(
            "Capture preview failed: capture source unavailable",
            GetPropertyValue(viewModel, "CapturePreviewStatus"));
        Assert.False((bool)(GetPropertyValue(viewModel, "HasCapturePreview") ?? true));
        Assert.Contains(logger.Errors, error => error.Contains("Capture preview failed.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task MeasureCaptureRefreshAsync_WhenZoneSelected_CapturesThirtyFramesAndReportsFps()
    {
        var repository = new InMemoryProfileRepository();
        var frameSource = new TestCaptureFrameSource();
        var viewModel = CreateMainViewModel(
            repository,
            new TestSettingsService(),
            frameSource: frameSource);
        ConfigureValidDraftProfile(viewModel, "Capture refresh");
        InvokeMethod(viewModel, "AddZone");

        var selectedZone = GetPropertyValue(viewModel, "SelectedZone")
            ?? throw new InvalidOperationException("Selected zone was not created.");
        SetPropertyValue(selectedZone, "AbsoluteX", 10);
        SetPropertyValue(selectedZone, "AbsoluteY", 20);
        SetPropertyValue(selectedZone, "AbsoluteWidth", 4);
        SetPropertyValue(selectedZone, "AbsoluteHeight", 3);

        await InvokeTaskMethodAsync(viewModel, "MeasureCaptureRefreshAsync");

        Assert.Equal(30, frameSource.CapturedRegions.Count);
        Assert.All(frameSource.CapturedRegions, region => Assert.Equal(new CaptureRegion(10, 20, 4, 3), region));
        Assert.True((bool)(GetPropertyValue(viewModel, "HasCapturePreview") ?? false));

        var summary = Assert.IsType<string>(GetPropertyValue(viewModel, "CaptureRefreshMetricsSummary"));
        Assert.Contains("30 frames", summary, StringComparison.Ordinal);
        Assert.Contains("FPS", summary, StringComparison.Ordinal);
        Assert.Contains("target 30+", summary, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RecognizeOcrPreviewAsync_WhenZoneSelected_CapturesZoneAndExposesTextBlocks()
    {
        var repository = new InMemoryProfileRepository();
        var frameSource = new TestCaptureFrameSource();
        var ocrEngine = new TestOcrEngine
        {
            BlocksFactory = _ => new[]
            {
                new OcrTextBlock("Press start", new BoundingBox(0, 0, 3, 1)),
                new OcrTextBlock("to continue", new BoundingBox(0, 1, 4, 2)),
            },
        };
        var viewModel = CreateMainViewModel(
            repository,
            new TestSettingsService(),
            frameSource: frameSource,
            ocrEngine: ocrEngine);
        ConfigureValidDraftProfile(viewModel, "OCR preview");
        InvokeMethod(viewModel, "AddZone");

        var selectedZone = GetPropertyValue(viewModel, "SelectedZone")
            ?? throw new InvalidOperationException("Selected zone was not created.");
        SetPropertyValue(selectedZone, "AbsoluteX", 10);
        SetPropertyValue(selectedZone, "AbsoluteY", 20);
        SetPropertyValue(selectedZone, "AbsoluteWidth", 4);
        SetPropertyValue(selectedZone, "AbsoluteHeight", 3);
        SetPropertyValue(selectedZone, "OcrLanguage", "ja");

        await InvokeTaskMethodAsync(viewModel, "RecognizeOcrPreviewAsync");

        Assert.Equal(new[] { new CaptureRegion(10, 20, 4, 3) }, frameSource.CapturedRegions);
        var request = Assert.Single(ocrEngine.Requests);
        Assert.Equal(new CaptureRegion(10, 20, 4, 3), request.Region);
        Assert.Equal("ja", request.Language);
        Assert.Equal(GetPropertyValue(selectedZone, "Id"), request.ZoneId);
        Assert.Equal(OcrOrientationMode.Auto, request.OrientationMode);
        Assert.True((bool)(GetPropertyValue(viewModel, "HasCapturePreview") ?? false));
        Assert.True((bool)(GetPropertyValue(viewModel, "HasOcrPreview") ?? false));
        Assert.Equal(4, GetPropertyValue(viewModel, "CapturePreviewWidth"));
        Assert.Equal(3, GetPropertyValue(viewModel, "CapturePreviewHeight"));
        Assert.Equal("Press start\r\nto continue", GetPropertyValue(viewModel, "OcrPreviewText"));
        Assert.Equal("Recognized 2 text block(s) for 'Zone 1'.", GetPropertyValue(viewModel, "OcrPreviewStatus"));

        var debugBlocks = Assert.IsAssignableFrom<System.Collections.IEnumerable>(
            GetPropertyValue(viewModel, "OcrDebugTextBlocks"));
        var debugBlockArray = debugBlocks.Cast<object>().ToArray();
        Assert.Equal(2, debugBlockArray.Length);
        Assert.Equal("X 0  Y 0  W 3  H 1", GetPropertyValue(debugBlockArray[0], "CoordinatesSummary"));
        Assert.Equal("X 0  Y 1  W 4  H 2", GetPropertyValue(debugBlockArray[1], "CoordinatesSummary"));
        Assert.Equal("X 0  Y 0  W 3  H 1 | Press start", GetPropertyValue(debugBlockArray[0], "DebugLabel"));
    }

    [Fact]
    public async Task GlobalHotkeyPressed_ForRecognizeOcrPreview_CapturesSelectedZone()
    {
        var hotkeyRegistrar = new TestGlobalHotkeyRegistrar();
        var ocrEngine = new TestOcrEngine
        {
            BlocksFactory = _ => new[]
            {
                new OcrTextBlock("Fullscreen text", new BoundingBox(0, 0, 3, 1)),
            },
        };
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            ocrEngine: ocrEngine,
            hotkeyRegistrar: hotkeyRegistrar);
        ConfigureValidDraftProfile(viewModel, "OCR hotkey preview");
        InvokeMethod(viewModel, "AddZone");

        var selectedZone = GetPropertyValue(viewModel, "SelectedZone")
            ?? throw new InvalidOperationException("Selected zone was not created.");
        SetPropertyValue(selectedZone, "AbsoluteX", 10);
        SetPropertyValue(selectedZone, "AbsoluteY", 20);
        SetPropertyValue(selectedZone, "AbsoluteWidth", 4);
        SetPropertyValue(selectedZone, "AbsoluteHeight", 3);
        InvokeMethod(viewModel, "ResetGlobalHotkeys");

        var registration = Assert.Single(
            hotkeyRegistrar.Registered,
            hotkey => hotkey.Action == GlobalHotkeyAction.RecognizeOcrPreview);
        hotkeyRegistrar.RaisePressed(registration.Id);
        await WaitForConditionAsync(() => ocrEngine.Requests.Count == 1);

        Assert.Equal(new CaptureRegion(10, 20, 4, 3), Assert.Single(ocrEngine.Requests).Region);
        Assert.Equal("Fullscreen text", GetPropertyValue(viewModel, "OcrPreviewText"));
        Assert.Equal("Recognized 1 text block(s) for 'Zone 1'.", GetPropertyValue(viewModel, "OcrPreviewStatus"));
    }

    [Fact]
    public async Task CollectDebugInfoAsync_WhenZoneSelected_ExportsDebugReport()
    {
        var filePath = Path.Combine(Path.GetTempPath(), $"game-translator-debug-{Guid.NewGuid():N}.txt");
        var dialog = new TestDialogService
        {
            SaveFilePath = filePath,
        };
        var ocrEngine = new TestOcrEngine
        {
            BlocksFactory = _ => new[]
            {
                new OcrTextBlock("Manual smoke text", new BoundingBox(0, 0, 3, 1)),
            },
        };
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            ocrEngine: ocrEngine,
            dialog: dialog);
        ConfigureValidDraftProfile(viewModel, "SECRET_PROFILE_NOTE");
        InvokeMethod(viewModel, "AddZone");

        var selectedZone = GetPropertyValue(viewModel, "SelectedZone")
            ?? throw new InvalidOperationException("Selected zone was not created.");
        SetPropertyValue(selectedZone, "AbsoluteX", 10);
        SetPropertyValue(selectedZone, "AbsoluteY", 20);
        SetPropertyValue(selectedZone, "AbsoluteWidth", 4);
        SetPropertyValue(selectedZone, "AbsoluteHeight", 3);
        dialog.BeforeSaveFileDialogReturns = () => SetPropertyValue(selectedZone, "AbsoluteX", 999);

        try
        {
            await InvokeTaskMethodAsync(viewModel, "CollectDebugInfoAsync");

            var report = await File.ReadAllTextAsync(filePath);
            Assert.Contains("Game Translator debug info", report, StringComparison.Ordinal);
            Assert.Contains("Privacy: profile free-text fields and credential values are omitted.", report, StringComparison.Ordinal);
            Assert.Contains("OcrPreviewBlockCount: 1", report, StringComparison.Ordinal);
            Assert.Contains("Absolute: X 10  Y 20  W 4  H 3", report, StringComparison.Ordinal);
            Assert.DoesNotContain("Absolute: X 999", report, StringComparison.Ordinal);
            Assert.Contains("X 0  Y 0  W 3  H 1", report, StringComparison.Ordinal);
            Assert.Contains("Text=Manual smoke text", report, StringComparison.Ordinal);
            Assert.Contains("Overlay snapshot", report, StringComparison.Ordinal);
            Assert.DoesNotContain("SECRET_PROFILE_NOTE", report, StringComparison.Ordinal);
            Assert.Contains(dialog.InformationMessages, message => message.Contains(filePath, StringComparison.Ordinal));
        }
        finally
        {
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }
        }
    }

    [Fact]
    public async Task GlobalHotkeyPressed_ForCollectDebugInfo_ExportsDebugReport()
    {
        var filePath = Path.Combine(Path.GetTempPath(), $"game-translator-debug-{Guid.NewGuid():N}.txt");
        var hotkeyRegistrar = new TestGlobalHotkeyRegistrar();
        var dialog = new TestDialogService
        {
            SaveFilePath = filePath,
        };
        var ocrEngine = new TestOcrEngine
        {
            BlocksFactory = _ => new[]
            {
                new OcrTextBlock("Hotkey debug text", new BoundingBox(0, 0, 4, 2)),
            },
        };
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            ocrEngine: ocrEngine,
            hotkeyRegistrar: hotkeyRegistrar,
            dialog: dialog);
        ConfigureValidDraftProfile(viewModel, "Debug hotkey export");
        InvokeMethod(viewModel, "AddZone");
        InvokeMethod(viewModel, "ResetGlobalHotkeys");

        try
        {
            var registration = Assert.Single(
                hotkeyRegistrar.Registered,
                hotkey => hotkey.Action == GlobalHotkeyAction.CollectDebugInfo);
            Assert.Equal("Ctrl+Shift+F9", registration.Gesture.DisplayText);
            hotkeyRegistrar.RaisePressed(registration.Id);
            await WaitForConditionAsync(() => string.Equals(
                GetPropertyValue(viewModel, "StatusMessage") as string,
                $"Debug info exported to '{filePath}'.",
                StringComparison.Ordinal));
            Assert.True(File.Exists(filePath));

            var report = await File.ReadAllTextAsync(filePath);
            Assert.Contains("Text=Hotkey debug text", report, StringComparison.Ordinal);
        }
        finally
        {
            if (File.Exists(filePath))
            {
                File.Delete(filePath);
            }
        }
    }

    [Fact]
    public async Task ShowOverlayPreview_WhenOcrPreviewExists_PositionsTextFromOcrBounds()
    {
        var overlay = new TestOverlayService();
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            frameSource: new TestCaptureFrameSource(),
            ocrEngine: new TestOcrEngine
            {
                BlocksFactory = _ => new[]
                {
                    new OcrTextBlock("Press start", new BoundingBox(2, 1, 3, 2)),
                },
            },
            overlayService: overlay);
        ConfigureValidDraftProfile(viewModel, "OCR overlay positioning");
        InvokeMethod(viewModel, "AddZone");

        var selectedZone = GetPropertyValue(viewModel, "SelectedZone")
            ?? throw new InvalidOperationException("Selected zone was not created.");
        SetPropertyValue(selectedZone, "AbsoluteX", 10);
        SetPropertyValue(selectedZone, "AbsoluteY", 20);
        SetPropertyValue(selectedZone, "AbsoluteWidth", 8);
        SetPropertyValue(selectedZone, "AbsoluteHeight", 6);

        await InvokeTaskMethodAsync(viewModel, "RecognizeOcrPreviewAsync");
        InvokeMethod(viewModel, "ShowOverlayPreview");

        Assert.True(overlay.IsVisible);
        Assert.Equal(
            "Overlay preview shown with 1 OCR text item(s).",
            GetPropertyValue(viewModel, "OverlayPreviewStatus"));
        var item = Assert.Single(overlay.CurrentSnapshot?.TextItems ?? Array.Empty<OverlayTextItem>());
        Assert.Equal("Press start", item.Text);
        Assert.Equal(12, item.X);
        Assert.Equal(21, item.Y);
        Assert.Equal(3, item.Width);
        Assert.Equal(2, item.Height);
    }

    [Fact]
    public async Task RecognizeOcrPreviewAsync_WhenOverlayVisible_UpdatesOverlayFromLatestOcrBounds()
    {
        var overlay = new TestOverlayService();
        var frameSource = new TestCaptureFrameSource
        {
            OnCapture = () => Assert.False(overlay.IsVisible),
        };
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            frameSource: frameSource,
            ocrEngine: new TestOcrEngine
            {
                BlocksFactory = _ => new[]
                {
                    new OcrTextBlock("Updated text", new BoundingBox(1, 2, 4, 3)),
                },
            },
            overlayService: overlay);
        ConfigureValidDraftProfile(viewModel, "OCR overlay auto update");
        InvokeMethod(viewModel, "AddZone");

        var selectedZone = GetPropertyValue(viewModel, "SelectedZone")
            ?? throw new InvalidOperationException("Selected zone was not created.");
        SetPropertyValue(selectedZone, "AbsoluteX", 30);
        SetPropertyValue(selectedZone, "AbsoluteY", 40);
        SetPropertyValue(selectedZone, "AbsoluteWidth", 8);
        SetPropertyValue(selectedZone, "AbsoluteHeight", 6);

        InvokeMethod(viewModel, "ShowOverlayPreview");
        await InvokeTaskMethodAsync(viewModel, "RecognizeOcrPreviewAsync");

        Assert.True(overlay.IsVisible);
        Assert.Equal(new[] { "Show:2", "Hide", "Show:1" }, overlay.Events);
        Assert.Equal(
            "Overlay preview updated with 1 OCR text item(s).",
            GetPropertyValue(viewModel, "OverlayPreviewStatus"));
        var item = Assert.Single(overlay.CurrentSnapshot?.TextItems ?? Array.Empty<OverlayTextItem>());
        Assert.Equal("Updated text", item.Text);
        Assert.Equal(31, item.X);
        Assert.Equal(42, item.Y);
        Assert.Equal(4, item.Width);
        Assert.Equal(3, item.Height);
    }

    [Fact]
    public async Task RecognizeOcrPreviewAsync_WhenOverlayIsExcludedFromCapture_KeepsOverlayVisibleDuringCapture()
    {
        var overlay = new TestOverlayService
        {
            IsExcludedFromCapture = true,
        };
        var frameSource = new TestCaptureFrameSource
        {
            OnCapture = () => Assert.True(overlay.IsVisible),
        };
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            frameSource: frameSource,
            ocrEngine: new TestOcrEngine
            {
                BlocksFactory = _ => new[]
                {
                    new OcrTextBlock("Updated text", new BoundingBox(1, 2, 4, 3)),
                },
            },
            overlayService: overlay);
        ConfigureValidDraftProfile(viewModel, "OCR overlay no flicker");
        InvokeMethod(viewModel, "AddZone");

        var selectedZone = GetPropertyValue(viewModel, "SelectedZone")
            ?? throw new InvalidOperationException("Selected zone was not created.");
        SetPropertyValue(selectedZone, "AbsoluteX", 30);
        SetPropertyValue(selectedZone, "AbsoluteY", 40);
        SetPropertyValue(selectedZone, "AbsoluteWidth", 8);
        SetPropertyValue(selectedZone, "AbsoluteHeight", 6);

        InvokeMethod(viewModel, "ShowOverlayPreview");
        await InvokeTaskMethodAsync(viewModel, "RecognizeOcrPreviewAsync");

        Assert.True(overlay.IsVisible);
        Assert.Equal(new[] { "Show:2", "Show:1" }, overlay.Events);
        Assert.Equal(
            "Overlay preview updated with 1 OCR text item(s).",
            GetPropertyValue(viewModel, "OverlayPreviewStatus"));
        var item = Assert.Single(overlay.CurrentSnapshot?.TextItems ?? Array.Empty<OverlayTextItem>());
        Assert.Equal("Updated text", item.Text);
    }

    [Fact]
    public async Task RecognizeOcrPreviewAsync_WhenOverlayVisibleAndOcrBoundsJitter_KeepsPreviousOverlayBounds()
    {
        var overlay = new TestOverlayService();
        var recognitionCount = 0;
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            frameSource: new TestCaptureFrameSource
            {
                OnCapture = () => Assert.False(overlay.IsVisible),
            },
            ocrEngine: new TestOcrEngine
            {
                BlocksFactory = _ =>
                {
                    recognitionCount++;
                    return recognitionCount == 1
                        ? new[] { new OcrTextBlock("Stable text", new BoundingBox(1, 2, 4, 3)) }
                        : new[] { new OcrTextBlock("Stable text", new BoundingBox(3, 0, 6, 5)) };
                },
            },
            overlayService: overlay);
        ConfigureValidDraftProfile(viewModel, "OCR overlay jitter");
        InvokeMethod(viewModel, "AddZone");

        var selectedZone = GetPropertyValue(viewModel, "SelectedZone")
            ?? throw new InvalidOperationException("Selected zone was not created.");
        SetPropertyValue(selectedZone, "AbsoluteX", 30);
        SetPropertyValue(selectedZone, "AbsoluteY", 40);
        SetPropertyValue(selectedZone, "AbsoluteWidth", 8);
        SetPropertyValue(selectedZone, "AbsoluteHeight", 6);

        InvokeMethod(viewModel, "ShowOverlayPreview");
        await InvokeTaskMethodAsync(viewModel, "RecognizeOcrPreviewAsync");
        await InvokeTaskMethodAsync(viewModel, "RecognizeOcrPreviewAsync");

        Assert.True(overlay.IsVisible);
        Assert.Equal(new[] { "Show:2", "Hide", "Show:1", "Hide", "Show:1" }, overlay.Events);
        var item = Assert.Single(overlay.CurrentSnapshot?.TextItems ?? Array.Empty<OverlayTextItem>());
        Assert.Equal("Stable text", item.Text);
        Assert.Equal(31, item.X);
        Assert.Equal(42, item.Y);
        Assert.Equal(4, item.Width);
        Assert.Equal(3, item.Height);
    }

    [Fact]
    public async Task RecognizeOcrPreviewAsync_WhenOverlayVisibleAndOcrFails_RestoresPreviousOverlay()
    {
        var overlay = new TestOverlayService();
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            frameSource: new TestCaptureFrameSource
            {
                OnCapture = () => Assert.False(overlay.IsVisible),
            },
            ocrEngine: new TestOcrEngine
            {
                Failure = new OcrEngineException("ocr engine unavailable"),
            },
            overlayService: overlay);
        ConfigureValidDraftProfile(viewModel, "OCR overlay restore");
        InvokeMethod(viewModel, "AddZone");

        InvokeMethod(viewModel, "ShowOverlayPreview");
        var previousSnapshot = overlay.CurrentSnapshot;
        await InvokeTaskMethodAsync(viewModel, "RecognizeOcrPreviewAsync");

        Assert.True(overlay.IsVisible);
        Assert.Same(previousSnapshot, overlay.CurrentSnapshot);
        Assert.Equal(new[] { "Show:2", "Hide", "Show:2" }, overlay.Events);
        Assert.Equal(
            "OCR preview failed: ocr engine unavailable",
            GetPropertyValue(viewModel, "OcrPreviewStatus"));
        Assert.Equal(
            "Overlay preview shown with 2 test text item(s).",
            GetPropertyValue(viewModel, "OverlayPreviewStatus"));
    }

    [Fact]
    public async Task RecognizeOcrPreviewAsync_WhenOcrFails_ReportsStatusAndLogsError()
    {
        var repository = new InMemoryProfileRepository();
        var logger = new TestApplicationLogger();
        var viewModel = CreateMainViewModel(
            repository,
            new TestSettingsService(),
            logger: logger,
            frameSource: new TestCaptureFrameSource(),
            ocrEngine: new TestOcrEngine
            {
                Failure = new OcrEngineException("ocr engine unavailable"),
            });
        ConfigureValidDraftProfile(viewModel, "OCR failure");
        InvokeMethod(viewModel, "AddZone");

        await InvokeTaskMethodAsync(viewModel, "RecognizeOcrPreviewAsync");

        Assert.Equal(
            "OCR preview failed: ocr engine unavailable",
            GetPropertyValue(viewModel, "OcrPreviewStatus"));
        Assert.False((bool)(GetPropertyValue(viewModel, "HasOcrPreview") ?? true));
        Assert.Contains(logger.Errors, error => error.Contains("OCR preview failed.", StringComparison.Ordinal));
    }

    [Fact]
    public async Task RecognizeOcrPreviewAsync_DebugOutputDoesNotExposeProfileSettings()
    {
        var repository = new InMemoryProfileRepository();
        var viewModel = CreateMainViewModel(
            repository,
            new TestSettingsService(),
            frameSource: new TestCaptureFrameSource(),
            ocrEngine: new TestOcrEngine
            {
                BlocksFactory = _ => new[]
                {
                    new OcrTextBlock("Visible game text", new BoundingBox(0, 0, 4, 2)),
                },
            });
        ConfigureValidDraftProfile(viewModel, "OCR debug privacy");
        SetPropertyValue(viewModel, "ProfileDescription", "SECRET_PROFILE_NOTE");
        SetPropertyValue(viewModel, "TranslatorProvider", "SECRET_PROVIDER_TOKEN");
        SetPropertyValue(viewModel, "TargetLanguage", "SECRET_TARGET_LANGUAGE");
        InvokeMethod(viewModel, "AddZone");

        await InvokeTaskMethodAsync(viewModel, "RecognizeOcrPreviewAsync");

        var debugBlocks = Assert.IsAssignableFrom<System.Collections.IEnumerable>(
            GetPropertyValue(viewModel, "OcrDebugTextBlocks"));
        var debugText = string.Join(
            " ",
            debugBlocks.Cast<object>().Select(block => GetPropertyValue(block, "DebugLabel")?.ToString() ?? string.Empty));
        debugText += " " + (GetPropertyValue(viewModel, "OcrPreviewStatus")?.ToString() ?? string.Empty);
        debugText += " " + (GetPropertyValue(viewModel, "OcrPreviewText")?.ToString() ?? string.Empty);

        Assert.DoesNotContain("SECRET_PROFILE_NOTE", debugText, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET_PROVIDER_TOKEN", debugText, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET_TARGET_LANGUAGE", debugText, StringComparison.Ordinal);
        Assert.Contains("Visible game text", debugText, StringComparison.Ordinal);
        Assert.Contains("X 0  Y 0  W 4  H 2", debugText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task SaveTranslatorCredentialsAsync_StoresCredentialsOnlyInCredentialStorage()
    {
        var repository = new InMemoryProfileRepository();
        var settings = new TestSettingsService();
        var credentialStorage = new TestCredentialStorage();
        var viewModel = CreateMainViewModel(
            repository,
            settings,
            credentialStorage: credentialStorage);
        ConfigureValidDraftProfile(viewModel, "Credential privacy");
        SetPropertyValue(viewModel, "TranslatorCredentialProjectId", "project-a");
        SetPropertyValue(viewModel, "TranslatorCredentialLocation", "us-central1");
        SetPropertyValue(viewModel, "TranslatorCredentialEndpoint", "https://translation.test");
        SetPropertyValue(viewModel, "TranslatorCredentialSecret", "SECRET_TRANSLATOR_TOKEN");

        await InvokeTaskMethodAsync(viewModel, "SaveTranslatorCredentialsAsync");
        await InvokeTaskMethodAsync(viewModel, "SaveAsync");

        var storedCredential = await credentialStorage.ReadAsync("Google");
        var storedProfiles = await repository.ListAsync();
        var profileJson = JsonSerializer.Serialize(storedProfiles);
        var statusText = $"{GetPropertyValue(viewModel, "TranslatorCredentialStatus")} {GetPropertyValue(viewModel, "StatusMessage")}";

        Assert.NotNull(storedCredential);
        Assert.Equal("SECRET_TRANSLATOR_TOKEN", storedCredential.AccessToken);
        Assert.Equal(string.Empty, GetPropertyValue(viewModel, "TranslatorCredentialSecret"));
        Assert.True((bool)(GetPropertyValue(viewModel, "HasStoredTranslatorCredentials") ?? false));
        Assert.DoesNotContain("SECRET_TRANSLATOR_TOKEN", profileJson, StringComparison.Ordinal);
        Assert.False(settings.ContainsSerializedText("SECRET_TRANSLATOR_TOKEN"));
        Assert.DoesNotContain("SECRET_TRANSLATOR_TOKEN", statusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task ValidateTranslatorCredentialsAsync_LoadsStoredMetadataWithoutExposingSecret()
    {
        var credentialStorage = new TestCredentialStorage();
        await credentialStorage.SaveAsync(
            new TranslatorCredentialRecord(
                "Google",
                "SECRET_TRANSLATOR_TOKEN",
                "project-a",
                "us-central1",
                new Uri("https://translation.test")));
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            credentialStorage: credentialStorage);
        SetPropertyValue(viewModel, "TranslatorProvider", "Google");

        await InvokeTaskMethodAsync(viewModel, "ValidateTranslatorCredentialsAsync");

        var statusText = GetPropertyValue(viewModel, "TranslatorCredentialStatus")?.ToString() ?? string.Empty;

        Assert.Equal("project-a", GetPropertyValue(viewModel, "TranslatorCredentialProjectId"));
        Assert.Equal("us-central1", GetPropertyValue(viewModel, "TranslatorCredentialLocation"));
        Assert.Equal("https://translation.test/", GetPropertyValue(viewModel, "TranslatorCredentialEndpoint"));
        Assert.Equal(string.Empty, GetPropertyValue(viewModel, "TranslatorCredentialSecret"));
        Assert.True((bool)(GetPropertyValue(viewModel, "HasStoredTranslatorCredentials") ?? false));
        Assert.DoesNotContain("SECRET_TRANSLATOR_TOKEN", statusText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task DeleteTranslatorCredentialsAsync_RemovesCredentialAndClearsSecret()
    {
        var credentialStorage = new TestCredentialStorage();
        await credentialStorage.SaveAsync(
            new TranslatorCredentialRecord(
                "Google",
                "SECRET_TRANSLATOR_TOKEN",
                "project-a",
                "global",
                new Uri("https://translation.test")));
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            credentialStorage: credentialStorage);
        SetPropertyValue(viewModel, "TranslatorProvider", "Google");
        SetPropertyValue(viewModel, "TranslatorCredentialSecret", "SECRET_TRANSLATOR_TOKEN");

        await InvokeTaskMethodAsync(viewModel, "DeleteTranslatorCredentialsAsync");

        Assert.Null(await credentialStorage.ReadAsync("Google"));
        Assert.Equal(string.Empty, GetPropertyValue(viewModel, "TranslatorCredentialSecret"));
        Assert.False((bool)(GetPropertyValue(viewModel, "HasStoredTranslatorCredentials") ?? true));
        Assert.DoesNotContain(
            "SECRET_TRANSLATOR_TOKEN",
            GetPropertyValue(viewModel, "TranslatorCredentialStatus")?.ToString() ?? string.Empty,
            StringComparison.Ordinal);
    }

    [Fact]
    public void ShowOverlayPreview_ShowsTestTextSnapshotAndUpdatesStatus()
    {
        var overlay = new TestOverlayService();
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            overlayService: overlay);

        InvokeMethod(viewModel, "ShowOverlayPreview");

        Assert.True(overlay.IsVisible);
        Assert.True((bool)(GetPropertyValue(viewModel, "IsOverlayPreviewVisible") ?? false));
        Assert.Equal(
            "Overlay preview shown with 2 test text item(s).",
            GetPropertyValue(viewModel, "OverlayPreviewStatus"));
        Assert.NotNull(overlay.CurrentSnapshot);
        Assert.Equal(2, overlay.CurrentSnapshot.TextItems.Count);
        Assert.Contains(
            overlay.CurrentSnapshot.TextItems,
            item => string.Equals(item.Text, "Game Translator overlay test", StringComparison.Ordinal));
        Assert.All(
            overlay.CurrentSnapshot.TextItems,
            item =>
            {
                Assert.True(item.Width > 0);
                Assert.True(item.Height > 0);
            });
    }


    [Fact]
    public void ShowOverlayPreview_WhenDebugOverlayEnabled_AddsDebugItemsAndMetrics()
    {
        var overlay = new TestOverlayService();
        var settings = new TestSettingsService();
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            settings,
            overlayService: overlay);
        SetPropertyValue(viewModel, "IsDebugOverlayEnabled", true);

        InvokeMethod(viewModel, "ShowOverlayPreview");

        Assert.True(overlay.IsVisible);
        Assert.NotNull(overlay.CurrentSnapshot);
        Assert.Equal(2, overlay.CurrentSnapshot.DebugItems.Count);
        Assert.Contains(overlay.CurrentSnapshot.DebugMetricLines, line => line.StartsWith("CPU:", StringComparison.Ordinal));
        Assert.Contains(overlay.CurrentSnapshot.DebugMetricLines, line => line.StartsWith("Cache:", StringComparison.Ordinal));
        Assert.Contains(
            "Debug overlay preview shows 2 box(es).",
            GetPropertyValue(viewModel, "DebugOverlayStatus")?.ToString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public void DebugVerticalSourceWidthMultiplier_UpdatesOnlyTheSessionLayoutTuning()
    {
        var settings = new TestSettingsService();
        var positioningService = new OverlayPositioningService();
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            settings,
            overlayPositioningService: positioningService);

        SetPropertyValue(viewModel, "DebugVerticalSourceWidthMultiplier", 2.5d);

        Assert.Equal(2.5d, GetPropertyValue(viewModel, "DebugVerticalSourceWidthMultiplier"));
        Assert.Equal(2.5d, positioningService.SessionVerticalSourceWidthMultiplier);
        Assert.Null(settings.GetValue<double?>("debug.overlay.verticalSourceWidthMultiplier"));
    }

    [Fact]
    public void HideOverlayPreview_HidesOverlayAndUpdatesStatus()
    {
        var overlay = new TestOverlayService();
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            overlayService: overlay);

        InvokeMethod(viewModel, "ShowOverlayPreview");
        InvokeMethod(viewModel, "HideOverlayPreview");

        Assert.False(overlay.IsVisible);
        Assert.False((bool)(GetPropertyValue(viewModel, "IsOverlayPreviewVisible") ?? true));
        Assert.Equal("Overlay preview hidden.", GetPropertyValue(viewModel, "OverlayPreviewStatus"));
    }

    [Fact]
    public async Task RunTranslationPipelineAsync_UsesSelectedZoneCredentialsAndShowsTranslatedOverlay()
    {
        var credentialStorage = new TestCredentialStorage();
        await credentialStorage.SaveAsync(
            new TranslatorCredentialRecord(
                "Google",
                "SECRET_TRANSLATOR_TOKEN",
                "project-a",
                "global",
                new Uri("https://translation.test")));
        var translator = new TestTranslatorProvider("Google", new[] { "Translated subtitle" });
        var overlay = new TestOverlayService();
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            ocrEngine: new TestOcrEngine
            {
                BlocksFactory = _ => new[]
                {
                    new OcrTextBlock("Original subtitle", new BoundingBox(0, 0, 40, 12)),
                },
            },
            translatorProvider: translator,
            overlayService: overlay,
            credentialStorage: credentialStorage);

        ConfigureValidDraftProfile(viewModel, "Pipeline draft");
        InvokeMethodWithArguments(viewModel, "StartZoneSelection", 10d, 20d);
        InvokeMethodWithArguments(viewModel, "CompleteZoneSelection", 110d, 70d);
        var selectedZone = GetPropertyValue(viewModel, "SelectedZone")
            ?? throw new InvalidOperationException("Selected zone was not created.");
        SetPropertyValue(selectedZone, "AbsoluteX", 300);
        SetPropertyValue(selectedZone, "AbsoluteY", 200);
        SetPropertyValue(selectedZone, "AbsoluteWidth", 300);
        SetPropertyValue(selectedZone, "AbsoluteHeight", 150);
        SetPropertyValue(selectedZone, "OverlayFontFamily", "Arial");
        SetPropertyValue(selectedZone, "OverlayFontSize", 20d);
        SetPropertyValue(selectedZone, "OverlayCanExpandBeyondSource", true);

        await InvokeTaskMethodAsync(viewModel, "RunTranslationPipelineAsync");

        Assert.NotNull(translator.Request);
        Assert.Equal("SECRET_TRANSLATOR_TOKEN", translator.Request?.Credentials.AccessToken);
        Assert.True(overlay.IsVisible);
        var overlayItem = Assert.Single(overlay.CurrentSnapshot!.TextItems);
        Assert.Equal("Translated subtitle", overlayItem.Text);
        Assert.True(overlayItem.X >= 300);
        Assert.True(overlayItem.Y >= 200);
        Assert.True(overlayItem.X + overlayItem.Width <= 600);
        Assert.True(overlayItem.Y + overlayItem.Height <= 350);
        Assert.True(overlayItem.Width > 40);
        Assert.True(overlayItem.Height > 12);
        Assert.Equal("Arial", overlayItem.TextStyle.FontFamily);
        Assert.Equal(20d, overlayItem.TextStyle.FontSize);
        Assert.Equal(OverlayTextLayoutMode.ExpandFromSourceCenter, overlayItem.TextStyle.LayoutMode);
        Assert.Contains(
            "Full pipeline translated 1 text block(s)",
            GetPropertyValue(viewModel, "PipelineStatus")?.ToString(),
            StringComparison.Ordinal);
        Assert.DoesNotContain(
            "SECRET_TRANSLATOR_TOKEN",
            GetPropertyValue(viewModel, "PipelineStatus")?.ToString() ?? string.Empty,
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task FullApplicationSmoke_FromInteractiveSettingsSelection_CapturesOverlayEvidenceAndVerifiesGrouping()
    {
        var zones = new List<FullAppSmokeZoneEvidence>();
        var frameSource = new TestCaptureFrameSource();
        var ocrEngine = new TestOcrEngine
        {
            EngineId = OcrSettings.TesseractEngineId,
            ResultFactory = request => CreateFullAppSmokeOcrResult(request, zones),
        };
        var translator = new TestTranslatorProvider("GoogleWeb");
        var overlay = new TestOverlayService();
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            frameSource: frameSource,
            ocrEngine: ocrEngine,
            translatorProvider: translator,
            overlayService: overlay);

        InvokeMethod(viewModel, "BeginCreateProfile");
        SetPropertyValue(viewModel, "ProfileName", "Full app overlay smoke");
        SetPropertyValue(viewModel, "TranslatorProvider", "GoogleWeb");
        SetPropertyValue(viewModel, "SourceLanguage", "ja");
        SetPropertyValue(viewModel, "TargetLanguage", "ru");
        SetPropertyValue(viewModel, "OcrEngine", OcrSettings.TesseractEngineId);
        SetPropertyValue(viewModel, "OcrOrientationMode", OcrOrientationMode.Auto);
        SetPropertyValue(viewModel, "OverlayMaskMode", OverlayMaskMode.Solid);
        SetPropertyValue(viewModel, "OverlayMaskColor", "#202020");
        SetPropertyValue(viewModel, "OverlayOpacity", 0.8d);
        SetPropertyValue(viewModel, "OverlayPadding", 4d);

        zones.Add(CreateFullAppSmokeZone(
            viewModel,
            "dialog subtitle",
            startSurfaceX: 40,
            startSurfaceY: 220,
            endSurfaceX: 260,
            endSurfaceY: 290,
            ocrLanguage: "jpn",
            groupingMode: TranslationGroupingMode.BlockByBlock,
            fontSize: 22));
        zones.Add(CreateFullAppSmokeZone(
            viewModel,
            "vertical command menu",
            startSurfaceX: 300,
            startSurfaceY: 20,
            endSurfaceX: 390,
            endSurfaceY: 210,
            ocrLanguage: "jpn_vert",
            groupingMode: TranslationGroupingMode.WholeZone,
            fontSize: 24));
        zones.Add(CreateFullAppSmokeZone(
            viewModel,
            "dense nearby hud",
            startSurfaceX: 410,
            startSurfaceY: 230,
            endSurfaceX: 620,
            endSurfaceY: 330,
            ocrLanguage: "jpn",
            groupingMode: TranslationGroupingMode.NearbyBlocks,
            fontSize: 18));

        Assert.False(
            (bool)(GetPropertyValue(viewModel, "HasValidationErrors") ?? true),
            string.Join(" | ", GetValidationErrorMessages(viewModel)));

        await InvokeTaskMethodAsync(viewModel, "RunTranslationPipelineAsync");

        Assert.Equal(3, frameSource.CapturedRegions.Count);
        Assert.Equal(3, ocrEngine.Requests.Count);
        Assert.Equal(new[] { "jpn", "jpn_vert", "jpn" }, ocrEngine.Requests.Select(request => request.Language));
        Assert.All(ocrEngine.Requests, request => Assert.Equal(OcrSettings.TesseractEngineId, request.EngineId));
        Assert.True(
            translator.Requests.Count == 3,
            GetPropertyValue(viewModel, "PipelineStatus")?.ToString());
        Assert.All(translator.Requests, request =>
        {
            Assert.Equal("ja", request.SourceLanguage);
            Assert.Equal("ru", request.TargetLanguage);
        });
        Assert.Equal(new[] { "Press start The old road is blocked ahead" }, translator.Requests[0].Texts);
        Assert.Equal(new[] { "Options Load Save" }, translator.Requests[1].Texts);
        Assert.Equal(new[] { "Quest updated reward ready HP +25" }, translator.Requests[2].Texts);

        Assert.True(overlay.IsVisible);
        var snapshot = overlay.CurrentSnapshot ?? throw new InvalidOperationException("Overlay snapshot was not shown.");
        Assert.Equal(3, snapshot.TextItems.Count);
        Assert.Equal(3, snapshot.MaskItems.Count);
        Assert.Equal(OverlayMaskMode.Solid, snapshot.OverlaySettings.MaskMode);
        Assert.Equal("#202020", snapshot.OverlaySettings.MaskColor);
        Assert.Equal(0.8d, snapshot.OverlaySettings.Opacity);
        Assert.All(snapshot.TextItems, item =>
        {
            Assert.Equal(OverlayTextLayoutMode.ExpandFromSourceCenter, item.TextStyle.LayoutMode);
            Assert.InRange(item.X, 0, 1919);
            Assert.InRange(item.Y, 0, 1079);
            Assert.InRange(item.X + item.Width, 1, 1920);
            Assert.InRange(item.Y + item.Height, 1, 1080);
        });
        Assert.Contains(snapshot.TextItems, item => string.Equals(item.Text, "Translated Options Load Save", StringComparison.Ordinal));
        Assert.Contains(
            "Full pipeline translated 3 text block(s) across 3 OCR zone(s).",
            GetPropertyValue(viewModel, "PipelineStatus")?.ToString(),
            StringComparison.Ordinal);

        var artifactDirectory = Path.Combine(
            RepositoryRoot.Find(),
            "artifacts",
            "manual-smoke",
            "full-app-overlay-smoke");
        Directory.CreateDirectory(artifactDirectory);
        var evidencePath = Path.Combine(artifactDirectory, "full-app-overlay-smoke.png");
        var summaryPath = Path.Combine(artifactDirectory, "full-app-overlay-smoke.md");

        await RunOnStaThreadAsync(() => WriteFullAppSmokeEvidenceImage(
            evidencePath,
            zones,
            ocrEngine.Results,
            snapshot));
        await File.WriteAllTextAsync(
            summaryPath,
            BuildFullAppSmokeSummary(
                evidencePath,
                zones,
                ocrEngine.Requests,
                translator.Requests,
                snapshot,
                GetPropertyValue(viewModel, "PipelineStatus")?.ToString() ?? string.Empty));

        Assert.True(File.Exists(evidencePath), $"Evidence image was not created: {evidencePath}");
        Assert.True(new FileInfo(evidencePath).Length > 1_000);
        Assert.True(File.Exists(summaryPath), $"Smoke summary was not created: {summaryPath}");
    }

    [Fact]
    public async Task MasterSwitch_DiscardsQueuedReportsAcrossDisableAndEnable()
    {
        var directory = Path.Combine(Path.GetTempPath(), "gt-queued-" + Guid.NewGuid());
        var settings = new TestSettingsService();
        settings.SetValue("diagnostics.live.directory", directory);
        var vm = CreateMainViewModel(new InMemoryProfileRepository(), settings);
        var gate = (SemaphoreSlim)vm.GetType().GetField("diagnosticsFileGate", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(vm)!;
        var preferences = (GameTranslator.Application.Settings.LiveDiagnosticsPreferences)vm.GetType()
            .GetField("diagnostics", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(vm)!;
        await gate.WaitAsync();
        var pending = (Task)vm.GetType().GetMethod("SaveLiveDiagnosticsSnapshotAsync", BindingFlags.Instance | BindingFlags.NonPublic)!
            .Invoke(vm, ["test", DateTimeOffset.UtcNow, 1, "synthetic", preferences.CollectionGeneration])!;
        try
        {
            SetPropertyValue(vm, "DiagnosticsEnabled", false);
            SetPropertyValue(vm, "DiagnosticsEnabled", true);
        }
        finally { gate.Release(); }
        await pending;
        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public async Task DisabledDiagnostics_PersistsAcrossViewModelsAndSkipsReports()
    {
        var directory = Path.Combine(Path.GetTempPath(), "gt-disabled-" + Guid.NewGuid());
        var settings = new TestSettingsService();
        settings.SetValue("diagnostics.live.directory", directory);
        var first = CreateMainViewModel(new InMemoryProfileRepository(), settings);
        SetPropertyValue(first, "DiagnosticsEnabled", false);
        SetPropertyValue(first, "DiagnosticsButtons", true);
        SetPropertyValue(first, "DiagnosticsFrames", true);
        SetPropertyValue(first, "DiagnosticsFramesMiB", 16);
        var second = CreateMainViewModel(new InMemoryProfileRepository(), settings);
        Assert.Equal(false, GetPropertyValue(second, "DiagnosticsEnabled"));
        Assert.Equal(true, GetPropertyValue(second, "DiagnosticsButtons"));
        Assert.Equal(true, GetPropertyValue(second, "DiagnosticsFrames"));
        Assert.Equal(16, GetPropertyValue(second, "DiagnosticsFramesMiB"));
        ConfigureValidDraftProfile(second, "Disabled diagnostics");
        InvokeMethod(second, "AddZone");
        await InvokeTaskMethodAsync(second, "StartLiveTranslationAsync");
        InvokeMethod(second, "StopLiveTranslation");
        await WaitForConditionAsync(() => !(bool)GetPropertyValue(second, "IsLiveTranslationRunning")!);
        Assert.False(Directory.Exists(directory));
    }

    [Fact]
    public void ButtonRecorder_AutomaticWindowIsSessionScopedAndManualWindowHasPriority()
    {
        var vm = CreateMainViewModel(new InMemoryProfileRepository(), new TestSettingsService());
        var type = vm.GetType();
        var manual = type.GetProperty("KeyboardWindow")!;
        var effective = type.GetProperty("EffectiveKeyboardWindow", BindingFlags.NonPublic | BindingFlags.Instance)!;
        var start = type.GetMethod("SetKeyboardSession", BindingFlags.NonPublic | BindingFlags.Instance)!;
        object Window(int id) => Activator.CreateInstance(manual.PropertyType, "game", id, new IntPtr(id), 1L)!;
        var game = Window(1);
        var other = Window(2);
        manual.SetValue(vm, Window(0));
        start.Invoke(vm, [game]);
        Assert.Same(game, effective.GetValue(vm));
        manual.SetValue(vm, other);
        start.Invoke(vm, [game]);
        Assert.Same(other, effective.GetValue(vm));
        manual.SetValue(vm, null);
        start.Invoke(vm, [null]);
        Assert.Null(effective.GetValue(vm));
    }

    [Fact]
    public async Task ButtonRecorder_RegistersAndUnregistersWithLiveSettings()
    {
        await RunOnStaThreadAsync(() =>
        {
            var vm = CreateMainViewModel(new InMemoryProfileRepository(), new TestSettingsService());
            var window = new Window();
            new System.Windows.Interop.WindowInteropHelper(window).EnsureHandle();
            var type = LoadUiAssembly().GetType("GameTranslator.UI.Services.LiveButtonRecorder", true)!;
            using var recorder = (IDisposable)Activator.CreateInstance(type,
                BindingFlags.Instance | BindingFlags.NonPublic, null, [window, vm], null)!;
            var registered = type.GetField("registered", BindingFlags.Instance | BindingFlags.NonPublic)!;
            Assert.Equal(false, registered.GetValue(recorder));
            SetPropertyValue(vm, "DiagnosticsButtons", true);
            SetPropertyValue(vm, "IsLiveTranslationRunning", true);
            Assert.Equal(true, registered.GetValue(recorder));
            var key = type.GetMethod("RecordKey", BindingFlags.Instance | BindingFlags.NonPublic)!;
            foreach (var (code, released) in new[] { (0x51, false), (0x51, false), (0x51, true),
                (0x45, false), (0x45, true), (0x51, false), (0x41, false) })
                key.Invoke(recorder, [(ushort)code, released]);
            var report = new StringBuilder();
            vm.GetType().GetMethod("AppendButtonLog", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(vm, [report]);
            var buttons = report.ToString().Split(Environment.NewLine)
                .Where(line => line.Contains(" Button=", StringComparison.Ordinal))
                .Select(line => line.Split(" Button=")[1]);
            Assert.Equal(new[] { "Q", "E", "Q" }, buttons);
            var gameKey = type.GetMethod("RecordGameKey", BindingFlags.Instance | BindingFlags.NonPublic)!;
            void Press(ushort vk, bool released = false, bool foreground = true, ushort flags = 0) =>
                gameKey.Invoke(recorder, [vk, (ushort)0, flags, released, foreground]);
            Press(0x42, foreground: false);
            Press(0x42);
            Press(0x42);
            Press(0x42, released: true, foreground: false);
            Press(0x42);
            Press(0x74);
            Press(0x0D, flags: 2);
            report.Clear();
            vm.GetType().GetMethod("AppendButtonLog", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(vm, [report]);
            Assert.Equal(new[] { "Q", "E", "Q", "B", "B", "F5", "NumPadEnter" },
                report.ToString().Split(Environment.NewLine).Where(line => line.Contains(" Button=", StringComparison.Ordinal))
                    .Select(line => line.Split(" Button=")[1]));
            SetPropertyValue(vm, "DiagnosticsEnabled", false);
            Assert.Equal(false, registered.GetValue(recorder));
            SetPropertyValue(vm, "DiagnosticsEnabled", true);
            Assert.Equal(true, registered.GetValue(recorder));
            SetPropertyValue(vm, "IsLiveTranslationRunning", false);
            Assert.Equal(false, registered.GetValue(recorder));
            var names = type.GetMethod("NavigationName", BindingFlags.Static | BindingFlags.NonPublic)!;
            Assert.Equal("Enter", names.Invoke(null, [(ushort)13]));
            Assert.Null(names.Invoke(null, [(ushort)65]));
            window.Close();
        });
    }

    [Fact]
    public void ButtonDiagnostics_OnlyCollectsDuringOptedInSessionAndHonorsBound()
    {
        var vm = CreateMainViewModel(new InMemoryProfileRepository(), new TestSettingsService());
        var record = vm.GetType().GetMethod("RecordButton", BindingFlags.Instance | BindingFlags.NonPublic)!;
        var append = vm.GetType().GetMethod("AppendButtonLog", BindingFlags.Instance | BindingFlags.NonPublic)!;
        SetPropertyValue(vm, "DiagnosticsButtons", true);
        record.Invoke(vm, ["MouseLeft"]);
        var initial = new StringBuilder();
        append.Invoke(vm, [initial]);
        Assert.DoesNotContain("Button=MouseLeft", initial.ToString());
        SetPropertyValue(vm, "IsLiveTranslationRunning", true);
        for (var i = 0; i < 4100; i++) record.Invoke(vm, ["MouseLeft"]);
        SetPropertyValue(vm, "IsLiveTranslationRunning", false);
        record.Invoke(vm, ["WheelUp"]);
        var report = new StringBuilder();
        append.Invoke(vm, [report]);
        Assert.Contains("dropped oldest: 4", report.ToString());
        Assert.Equal(4096, report.ToString().Split("Button=MouseLeft").Length - 1);
        Assert.DoesNotContain("WheelUp", report.ToString());
        SetPropertyValue(vm, "DiagnosticsInput", false);
        var disabled = new StringBuilder();
        append.Invoke(vm, [disabled]);
        Assert.Empty(disabled.ToString());
    }

    [Fact]
    public async Task LiveTranslation_AutomaticallySavesDiagnosticsAtStartAndStop()
    {
        var diagnosticsDirectory = Path.Combine(
            Path.GetTempPath(),
            "GameTranslator.Tests",
            "live-diagnostics",
            Guid.NewGuid().ToString("N"));
        var settings = new TestSettingsService();
        settings.SetValue("diagnostics.live.directory", diagnosticsDirectory);
        var logger = new TestApplicationLogger();
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            settings,
            logger: logger);
        SetPropertyValue(viewModel, "DiagnosticsReportMiB", 4);
        SetPropertyValue(viewModel, "DiagnosticsButtons", true);
        ConfigureValidDraftProfile(viewModel, "Live diagnostics");
        InvokeMethod(viewModel, "AddZone");

        try
        {
            await InvokeTaskMethodAsync(viewModel, "StartLiveTranslationAsync");
            await WaitForConditionAsync(() => Directory.Exists(diagnosticsDirectory)
                && Directory.EnumerateFiles(diagnosticsDirectory, "*.txt").Any(
                    path => Path.GetFileName(path).Contains("start-live", StringComparison.Ordinal)));

            var record = viewModel.GetType().GetMethod("RecordButton", BindingFlags.Instance | BindingFlags.NonPublic)!;
            record.Invoke(viewModel, ["Q"]);
            record.Invoke(viewModel, ["E"]);
            InvokeMethod(viewModel, "StopLiveTranslation");
            await WaitForConditionAsync(() => !(bool)(GetPropertyValue(viewModel, "IsLiveTranslationRunning") ?? true));
            // File creation precedes completion of the asynchronous write and handle disposal.
            await WaitForConditionAsync(() => logger.InformationMessages.Count(
                message => message.StartsWith("Live diagnostics saved for", StringComparison.Ordinal)) >= 3);

            var reportPaths = Directory.EnumerateFiles(diagnosticsDirectory, "*.txt").ToArray();
            Assert.Contains(reportPaths, path => Path.GetFileName(path).Contains("start-live", StringComparison.Ordinal));
            Assert.Contains(reportPaths, path => Path.GetFileName(path).Contains("stop-live-requested", StringComparison.Ordinal));
            var stoppedReportPath = Assert.Single(
                reportPaths,
                path => Path.GetFileName(path).Contains("live-stopped", StringComparison.Ordinal));
            var stoppedReport = await File.ReadAllTextAsync(stoppedReportPath);

            Assert.Contains("Trigger: live-stopped", stoppedReport, StringComparison.Ordinal);
            Assert.Contains("Live candidate pipeline", stoppedReport, StringComparison.Ordinal);
            Assert.Contains("Candidate grouping geometry", stoppedReport, StringComparison.Ordinal);
            Assert.Contains("Live candidate lifecycle", stoppedReport, StringComparison.Ordinal);
            Assert.Contains(" Button=Q", stoppedReport, StringComparison.Ordinal);
            Assert.Contains(" Button=E", stoppedReport, StringComparison.Ordinal);
            Assert.Contains("LiveTimingPreset: Balanced", stoppedReport, StringComparison.Ordinal);
            Assert.Contains("RequiredGroupingObservations: 3", stoppedReport, StringComparison.Ordinal);
            Assert.Contains("MinimumGroupingDurationMs: 250", stoppedReport, StringComparison.Ordinal);
            Assert.Contains("RequiredOcrTextObservations: 3", stoppedReport, StringComparison.Ordinal);
            Assert.Contains("OcrPreprocessingPresetAtLastStart:", stoppedReport, StringComparison.Ordinal);
            Assert.Contains("TranslatorProviderAtLastStart: Google", stoppedReport, StringComparison.Ordinal);
            Assert.Contains("Text diagnostics: bounded OCR, translation-input, and translated text are recorded locally", stoppedReport, StringComparison.Ordinal);
            Assert.Contains("Storage: local files only; no diagnostics upload is performed.", stoppedReport, StringComparison.Ordinal);
            Assert.Contains("Privacy: profile free-text fields and credential values are omitted.", stoppedReport, StringComparison.Ordinal);
            Assert.Contains("MaximumUtf8Bytes: 4194304", stoppedReport, StringComparison.Ordinal);
            Assert.True(new FileInfo(stoppedReportPath).Length <= 4 * 1024 * 1024);
        }
        finally
        {
            if (Directory.Exists(diagnosticsDirectory))
            {
                Directory.Delete(diagnosticsDirectory, recursive: true);
            }
        }
    }

    [Fact]
    public void LiveDiagnosticsReportLimit_PreservesUtf8AndKeepsTheNewestTail()
    {
        var mainViewModelType = LoadUiAssembly().GetType(
            "GameTranslator.UI.ViewModels.MainViewModel",
            throwOnError: true)
            ?? throw new InvalidOperationException("MainViewModel type was not found.");
        var limitMethod = mainViewModelType.GetMethod(
            "LimitLiveDiagnosticsReport",
            BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("Live diagnostics limit method was not found.");
        const int maximumUtf8Bytes = 160;
        var report = string.Concat(
            "header\r\n",
            string.Concat(Enumerable.Repeat("日本語😀", 100)),
            "\r\nlatest lifecycle tail");

        var limitedReport = Assert.IsType<string>(
            limitMethod.Invoke(null, new object[] { report, maximumUtf8Bytes }));

        Assert.True(Encoding.UTF8.GetByteCount(limitedReport) <= maximumUtf8Bytes);
        Assert.Contains("[diagnostics truncated:", limitedReport, StringComparison.Ordinal);
        Assert.StartsWith("header", limitedReport, StringComparison.Ordinal);
        Assert.EndsWith("latest lifecycle tail", limitedReport, StringComparison.Ordinal);
    }

    [Fact]
    public void LiveDiagnosticsFailureMessage_IsQuotedAndEscapedOnOneLifecycleLine()
    {
        var mainViewModelType = LoadUiAssembly().GetType(
            "GameTranslator.UI.ViewModels.MainViewModel",
            throwOnError: true)
            ?? throw new InvalidOperationException("MainViewModel type was not found.");
        var appendMethod = mainViewModelType.GetMethod(
            "AppendLifecycleQuotedField",
            BindingFlags.NonPublic | BindingFlags.Static)
            ?? throw new InvalidOperationException("AppendLifecycleQuotedField was not found.");
        var builder = new StringBuilder();

        appendMethod.Invoke(
            null,
            new object[]
            {
                builder,
                "FailureRootCauseMessage",
                "Could not load \"x64\\tesseract55.dll\".",
            });

        Assert.Equal(
            " FailureRootCauseMessage=\"Could not load \\\"x64\\\\tesseract55.dll\\\".\"",
            builder.ToString());
    }

    [Theory]
    [InlineData("Fast")]
    [InlineData("Balanced")]
    [InlineData("Conservative")]
    public void ProductLiveTimingEnablesIncrementalMenuDetection(string preset)
    {
        var viewModel = CreateMainViewModel(new InMemoryProfileRepository(), new TestSettingsService());
        var method = viewModel.GetType().GetMethod("CreateLiveTranslationTiming", BindingFlags.NonPublic | BindingFlags.Static)!;
        var value = Enum.Parse(method.GetParameters()[0].ParameterType, preset);
        var timing = method.Invoke(null, [value])!;
        var options = (TranslationPipelineRunOptions)timing.GetType().GetProperty("RunOptions")!.GetValue(timing)!;
        Assert.True(options.EnableIncrementalMenuDetection);
    }

    [Theory]
    [InlineData(TranslationProviderWaitStage.Queue, "translation queue")]
    [InlineData(TranslationProviderWaitStage.Credentials, "initializing")]
    [InlineData(TranslationProviderWaitStage.Response, "translation response")]
    public void LiveBingWaitStatus_IsVisibleAndClearsWhenRequestLeaves(TranslationProviderWaitStage stage, string expected)
    {
        var viewModel = CreateMainViewModel(new InMemoryProfileRepository(), new TestSettingsService());
        var profile = CreateProfile("Wait", "BingWeb", "en", "ru");
        var batch = new TranslationPipelineBatchResult(profile.Id, [], [],
            new OverlaySnapshot([], DateTimeOffset.UtcNow, OverlaySettings.Default));
        var pending = new TranslationProviderRequestDiagnostics(new[] { "Hello" }, DateTimeOffset.UtcNow.AddSeconds(-6))
            .CreateSnapshot() with { WaitStage = stage };
        viewModel.GetType().GetMethod("ApplyLiveTranslationUpdate", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(viewModel, new object[] { profile,
            new LiveTranslationPipelineUpdate(batch, false, pendingTranslations: new[] { pending }), CancellationToken.None });
        var status = viewModel.GetType().GetProperty("PipelineStatus")!;
        Assert.Contains(expected, Assert.IsType<string>(status.GetValue(viewModel)));
        Assert.Equal("Warning", viewModel.GetType().GetProperty("PipelineStatusSeverity")!.GetValue(viewModel)!.ToString());
        viewModel.GetType().GetMethod("ApplyLiveTranslationUpdate", BindingFlags.NonPublic | BindingFlags.Instance)!.Invoke(viewModel, new object[] { profile,
            new LiveTranslationPipelineUpdate(batch, false), CancellationToken.None });
        Assert.DoesNotContain("BingWeb is", Assert.IsType<string>(status.GetValue(viewModel)));
        Assert.Equal("Normal", viewModel.GetType().GetProperty("PipelineStatusSeverity")!.GetValue(viewModel)!.ToString());
    }

    [Fact]
    public void LiveDiagnosticsLifecycle_IncludesBoundedOrderedGeometryAndLocalTextEvidence()
    {
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService());
        var lifecycleEventsField = viewModel.GetType().GetField(
            "latestCandidateLifecycleEvents",
            BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException("Lifecycle event buffer was not found.");
        var lifecycleEvents = Assert.IsType<List<LiveCandidateLifecycleEvent>>(
            lifecycleEventsField.GetValue(viewModel));
        lifecycleEvents.Add(new LiveCandidateLifecycleEvent(
            sequence: 1,
            refreshSequence: 1,
            occurredAt: DateTimeOffset.UnixEpoch,
            kind: LiveCandidateLifecycleEventKind.CandidateWorkCompleted,
            orderedOcrBlockBounds: new[]
            {
                new BoundingBox(2, 4, 8, 30),
                new BoundingBox(26, 4, 8, 30),
            },
            orderedGroupedMemberBounds: new[]
            {
                new BoundingBox(26, 4, 8, 30),
                new BoundingBox(2, 4, 8, 30),
            },
            ocrTexts: new[] { "First source", "Second\nsource" },
            translationInputTexts: new[] { "Second source First source" },
            translatedTexts: new[] { "Translated \"value\"" },
            writingSystemGroupingProfile: WritingSystemGroupingProfile.CjkVertical,
            ocrOrientationMode: OcrOrientationMode.Vertical,
            requestedDetectorPreset: TextCandidateDetectorPreset.ChineseExperimental,
            effectiveDetectorPreset: TextCandidateDetectorPreset.ChineseExperimental,
            detectorThreshold: 0.30,
            detectorBoxThreshold: 0.65,
            detectorUnclipRatio: 1.20,
            rawDetectorCandidateCount: 7,
            minimumDetectorConfidence: 0.66,
            maximumDetectorConfidence: 0.94,
            averageDetectorConfidence: 0.81,
            candidateConfidence: 0.91));
        var nextRetryAt = new DateTimeOffset(2026, 9, 2, 18, 30, 0, TimeSpan.Zero);
        lifecycleEvents.Add(new LiveCandidateLifecycleEvent(
            sequence: 2,
            refreshSequence: 2,
            occurredAt: nextRetryAt - TimeSpan.FromSeconds(60),
            kind: LiveCandidateLifecycleEventKind.CandidateWorkFailed,
            failureStage: TranslationPipelineStage.Translation,
            failureProviderId: "BingWeb",
            failureProviderKind: TranslatorProviderFailureKind.Throttled,
            failureProviderHttpStatusCode: 429,
            failureProviderPaused: true,
            failureProviderRetryAfter: TimeSpan.FromSeconds(60),
            failureProviderNextRetryAt: nextRetryAt,
            failureProviderConsecutiveFailureCount: 2));
        var providerQueuedAt = nextRetryAt.AddSeconds(-3);
        var providerStartedAt = nextRetryAt.AddSeconds(-2);
        var networkStartedAt = nextRetryAt.AddSeconds(-1);
        lifecycleEvents.Add(new LiveCandidateLifecycleEvent(
            sequence: 3,
            refreshSequence: 2,
            occurredAt: nextRetryAt,
            kind: LiveCandidateLifecycleEventKind.CandidateProviderRequestObserved,
            providerDiagnosticRequestId: "request-1",
            providerRequestQueuedAt: providerQueuedAt,
            providerInvocationStartedAt: providerStartedAt,
            providerInvocationCompletedAt: nextRetryAt,
            providerInvocationOutcome: TranslationProviderInvocationOutcome.Failed,
            providerNetworkAttemptId: "request-1:1",
            providerNetworkRequestKind: TranslationProviderNetworkRequestKind.Translation,
            providerNetworkRequestSent: true,
            providerNetworkRequestStartedAt: networkStartedAt,
            providerNetworkRequestCompletedAt: nextRetryAt,
            providerNetworkRequestOutcome: TranslationProviderNetworkRequestOutcome.HttpError,
            providerNetworkHttpStatusCode: 429,
            translationInputTexts: new[] { "bounded local input" }));
        lifecycleEvents.Add(new LiveCandidateLifecycleEvent(
            sequence: 4,
            refreshSequence: 3,
            occurredAt: nextRetryAt.AddSeconds(5),
            kind: LiveCandidateLifecycleEventKind.CandidateEmptyOcrRetryScheduled,
            emptyOcrRetryCount: 3,
            emptyOcrRetryDelay: TimeSpan.FromSeconds(20),
            emptyOcrGroupingReset: true));
        lifecycleEvents.Add(new LiveCandidateLifecycleEvent(
            sequence: 5, refreshSequence: 4, occurredAt: DateTimeOffset.UnixEpoch.AddSeconds(6),
            kind: LiveCandidateLifecycleEventKind.CandidateWorkCompleted,
            ocrLineRecognition: new OcrLineRecognitionDiagnostics(2, 1))
        {
            Menu = new MenuLiveDiagnostics(7, 3, Guid.Empty, 1200, 500, true, 2, true, true,
                1, 1, 14, 0, "text-observed", 250),
            RegionRefresh = new RegionDetectionDiagnostics("local-change", false, 2, 128,
                [new BoundingBox(64, 128, 192, 96)], 12, 1, 18432)
            { Detail = "cached-no-baseline", BaselineState = "no-confirmed-translation",
                BaselineAfter = "discarded-after-full-scan", SourceAgeMs = 123.5, CachedReuse = true },
        });
        var appendMethod = viewModel.GetType().GetMethod(
            "AppendLiveCandidateLifecycleDebugInfo",
            BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException("Lifecycle report formatter was not found.");
        var builder = new StringBuilder();

        appendMethod.Invoke(viewModel, new object[] { builder });

        var report = builder.ToString();
        Assert.Contains("MenuGeneration=7", report, StringComparison.Ordinal);
        Assert.Contains("MenuTextVersion=3", report, StringComparison.Ordinal);
        Assert.Contains("MenuSourceAgeMs=500.0", report, StringComparison.Ordinal);
        Assert.Contains("MenuCachedReuse=True", report, StringComparison.Ordinal);
        Assert.Contains("MenuReplacedPending=14", report, StringComparison.Ordinal);
        Assert.Contains("MenuDecision=text-observed", report, StringComparison.Ordinal);
        Assert.DoesNotContain("MenuPendingContradiction=", report, StringComparison.Ordinal);
        Assert.DoesNotContain("MenuContradictionRemainingMs=", report, StringComparison.Ordinal);
        Assert.Contains("RegionRefreshReason=local-change", report, StringComparison.Ordinal);
        Assert.Contains("RegionRefreshDetail=cached-no-baseline", report, StringComparison.Ordinal);
        Assert.Contains("RegionBaselineState=no-confirmed-translation", report, StringComparison.Ordinal);
        Assert.Contains("RegionBaselineAfter=discarded-after-full-scan", report, StringComparison.Ordinal);
        Assert.Contains("RegionSourceAgeMs=123.5", report, StringComparison.Ordinal);
        Assert.Contains("RegionCachedReuse=True", report, StringComparison.Ordinal);
        Assert.Contains("RegionDetectorCalls=1", report, StringComparison.Ordinal);
        Assert.Contains("RegionProcessedPixels=18432", report, StringComparison.Ordinal);
        Assert.Contains("RegionAreas=X64,Y128,W192,H96", report, StringComparison.Ordinal);
        Assert.Contains("WritingSystemProfile=CjkVertical", report, StringComparison.Ordinal);
        Assert.Contains("OcrOrientation=Vertical", report, StringComparison.Ordinal);
        Assert.Contains("DetectorPresetRequested=ChineseExperimental", report, StringComparison.Ordinal);
        Assert.Contains("DetectorPresetEffective=ChineseExperimental", report, StringComparison.Ordinal);
        Assert.Contains("DetectorThreshold=0.3", report, StringComparison.Ordinal);
        Assert.Contains("DetectorBoxThreshold=0.65", report, StringComparison.Ordinal);
        Assert.Contains("DetectorUnclipRatio=1.2", report, StringComparison.Ordinal);
        Assert.Contains("RawDetectorCandidates=7", report, StringComparison.Ordinal);
        Assert.Contains("DetectorConfidenceMin=0.66", report, StringComparison.Ordinal);
        Assert.Contains("DetectorConfidenceMax=0.94", report, StringComparison.Ordinal);
        Assert.Contains("DetectorConfidenceAverage=0.81", report, StringComparison.Ordinal);
        Assert.Contains("CandidateConfidence=0.91", report, StringComparison.Ordinal);
        Assert.Contains("OrderedOcrBlocks=2", report, StringComparison.Ordinal);
        Assert.Contains("OrderedOcrBounds=X2,Y4,W8,H30;X26,Y4,W8,H30", report, StringComparison.Ordinal);
        Assert.Contains("OrderedGroupedMembers=2", report, StringComparison.Ordinal);
        Assert.Contains("OrderedGroupedMemberBounds=X26,Y4,W8,H30;X2,Y4,W8,H30", report, StringComparison.Ordinal);
        Assert.Contains("OrderedOcrBoundsFingerprint=", report, StringComparison.Ordinal);
        Assert.Contains("OrderedGroupedMemberBoundsFingerprint=", report, StringComparison.Ordinal);
        Assert.Contains("OcrTextEntries=2", report, StringComparison.Ordinal);
        Assert.Contains("OcrText=\"First source || Second source\"", report, StringComparison.Ordinal);
        Assert.Contains("TranslationInputEntries=1", report, StringComparison.Ordinal);
        Assert.Contains("TranslationInputText=\"Second source First source\"", report, StringComparison.Ordinal);
        Assert.Contains("TranslatedTextEntries=1", report, StringComparison.Ordinal);
        Assert.Contains("TranslatedText=\"Translated \\\"value\\\"\"", report, StringComparison.Ordinal);
        Assert.Contains("FailureProvider=BingWeb", report, StringComparison.Ordinal);
        Assert.Contains("FailureProviderKind=Throttled", report, StringComparison.Ordinal);
        Assert.Contains("FailureHttpStatus=429", report, StringComparison.Ordinal);
        Assert.Contains("FailureProviderPaused=True", report, StringComparison.Ordinal);
        Assert.Contains("FailureProviderRetryAfterMs=60000.0", report, StringComparison.Ordinal);
        Assert.Contains($"FailureProviderNextRetryAt={nextRetryAt:O}", report, StringComparison.Ordinal);
        Assert.Contains("FailureProviderConsecutiveFailures=2", report, StringComparison.Ordinal);
        Assert.Contains("ProviderDiagnosticRequestId=request-1", report, StringComparison.Ordinal);
        Assert.Contains($"ProviderRequestQueuedAt={providerQueuedAt:O}", report, StringComparison.Ordinal);
        Assert.Contains("ProviderQueueWaitMs=1000.0", report, StringComparison.Ordinal);
        Assert.Contains("ProviderInvocationOutcome=Failed", report, StringComparison.Ordinal);
        Assert.Contains("ProviderNetworkAttemptId=request-1:1", report, StringComparison.Ordinal);
        Assert.Contains("ProviderNetworkKind=Translation", report, StringComparison.Ordinal);
        Assert.Contains("ProviderNetworkRequestSent=True", report, StringComparison.Ordinal);
        Assert.Contains("ProviderNetworkOutcome=HttpError", report, StringComparison.Ordinal);
        Assert.Contains("ProviderNetworkHttpStatus=429", report, StringComparison.Ordinal);
        Assert.Contains("Event=CandidateEmptyOcrRetryScheduled", report, StringComparison.Ordinal);
        Assert.Contains("EmptyOcrRetryCount=3", report, StringComparison.Ordinal);
        Assert.Contains("OcrRecognition=DetectorRawLine", report, StringComparison.Ordinal);
        Assert.Contains("OcrExpectedLines=2", report, StringComparison.Ordinal);
        Assert.Contains("OcrRecognizedLines=1", report, StringComparison.Ordinal);
        Assert.Contains("OcrMissingLines=1", report, StringComparison.Ordinal);
        Assert.Contains("EmptyOcrRetryDelayMs=20000.0", report, StringComparison.Ordinal);
        Assert.Contains("EmptyOcrGroupingReset=True", report, StringComparison.Ordinal);
        Assert.Contains("Storage: local files only; no diagnostics upload is performed.", report, StringComparison.Ordinal);

        var providerHealthAppendMethod = viewModel.GetType().GetMethod(
            "AppendLiveTranslatorProviderFailureDebugInfo",
            BindingFlags.NonPublic | BindingFlags.Instance)
            ?? throw new InvalidOperationException("Provider failure report formatter was not found.");
        var providerHealthBuilder = new StringBuilder();

        providerHealthAppendMethod.Invoke(
            viewModel,
            new object[] { providerHealthBuilder, nextRetryAt - TimeSpan.FromSeconds(30) });

        var providerHealthReport = providerHealthBuilder.ToString();
        Assert.Contains("Live translator provider failure", providerHealthReport, StringComparison.Ordinal);
        Assert.Contains("StateAtReport: Paused", providerHealthReport, StringComparison.Ordinal);
        Assert.Contains("FailureKind: Throttled", providerHealthReport, StringComparison.Ordinal);
        Assert.Contains("HttpStatus: 429", providerHealthReport, StringComparison.Ordinal);
        Assert.Contains($"NextRetryAt: {nextRetryAt:O}", providerHealthReport, StringComparison.Ordinal);
    }

    [Fact]
    public void PipelineCommands_WhenDraftHasOcrValidationErrors_AreDisabled()
    {
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService());
        ConfigureValidDraftProfile(viewModel, "Validation-gated pipeline commands");
        InvokeMethod(viewModel, "AddZone");
        SetPropertyValue(viewModel, "OcrEngine", OcrSettings.WindowsEngineId);
        SetPropertyValue(viewModel, "SourceLanguage", "en");
        var selectedZone = GetPropertyValue(viewModel, "SelectedZone");
        SetPropertyValue(selectedZone!, "OcrLanguage", "chi_sim");

        Assert.True((bool)(GetPropertyValue(viewModel, "HasValidationErrors") ?? false));
        var validationErrors = GetValidationErrorMessages(viewModel);
        Assert.Contains(
            validationErrors,
            error => error.Contains("Tesseract OCR language 'chi_sim'", StringComparison.Ordinal));
        Assert.True((bool)(GetPropertyValue(viewModel, "HasOcrEngineValidationError") ?? false));
        Assert.Contains(
            "Tesseract OCR language 'chi_sim'",
            GetPropertyValue(viewModel, "OcrEngineValidationMessage")?.ToString(),
            StringComparison.Ordinal);
        Assert.Equal("#C84B4B", GetPropertyValue(viewModel, "OcrEngineBorderBrush"));

        var runAllCommand = Assert.IsAssignableFrom<System.Windows.Input.ICommand>(
            GetPropertyValue(viewModel, "RunTranslationPipelineCommand"));
        var startLiveCommand = Assert.IsAssignableFrom<System.Windows.Input.ICommand>(
            GetPropertyValue(viewModel, "StartLiveTranslationCommand"));

        Assert.False(runAllCommand.CanExecute(null));
        Assert.False(startLiveCommand.CanExecute(null));
    }

    [Fact]
    public void StopLiveTranslationCommand_WhenOverlayIsVisibleWithoutLiveSession_IsEnabledAndHidesOverlay()
    {
        var overlay = new TestOverlayService();
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            overlayService: overlay);
        overlay.Show(new OverlaySnapshot(
            new[] { new OverlayTextItem("Stale overlay", 10, 20, 220, 48) },
            DateTimeOffset.UtcNow));

        var stopLiveCommand = Assert.IsAssignableFrom<System.Windows.Input.ICommand>(
            GetPropertyValue(viewModel, "StopLiveTranslationCommand"));

        Assert.True(stopLiveCommand.CanExecute(null));

        stopLiveCommand.Execute(null);

        Assert.False(overlay.IsVisible);
        Assert.Equal("Live translation overlay hidden.", GetPropertyValue(viewModel, "OverlayPreviewStatus"));
    }

    [Fact]
    public async Task StartPauseHotkey_WhenStaleOverlayIsVisible_HidesOverlayInsteadOfStartingAnotherLiveSession()
    {
        var hotkeyRegistrar = new TestGlobalHotkeyRegistrar();
        var overlay = new TestOverlayService();
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            overlayService: overlay,
            hotkeyRegistrar: hotkeyRegistrar);
        ConfigureValidDraftProfile(viewModel, "Hotkey stale overlay");
        InvokeMethod(viewModel, "AddZone");
        InvokeMethod(viewModel, "ResetGlobalHotkeys");
        overlay.Show(new OverlaySnapshot(
            new[] { new OverlayTextItem("Stale overlay", 10, 20, 220, 48) },
            DateTimeOffset.UtcNow));

        var registration = Assert.Single(
            hotkeyRegistrar.Registered,
            hotkey => hotkey.Action == GlobalHotkeyAction.StartPausePipeline);
        hotkeyRegistrar.RaisePressed(registration.Id);

        await WaitForConditionAsync(() => !overlay.IsVisible);

        Assert.False((bool)(GetPropertyValue(viewModel, "IsLiveTranslationRunning") ?? true));
        Assert.Equal("Live translation overlay hidden.", GetPropertyValue(viewModel, "OverlayPreviewStatus"));
    }

    [Fact]
    public async Task StopLiveTranslation_HidesTranslatedOverlay()
    {
        var credentialStorage = new TestCredentialStorage();
        await credentialStorage.SaveAsync(
            new TranslatorCredentialRecord(
                "Google",
                "SECRET_TRANSLATOR_TOKEN",
                "project-a",
                "global",
                new Uri("https://translation.test")));
        var overlay = new TestOverlayService();
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            ocrEngine: new TestOcrEngine
            {
                BlocksFactory = _ => new[]
                {
                    new OcrTextBlock("Original subtitle", new BoundingBox(0, 0, 40, 12)),
                },
            },
            translatorProvider: new TestTranslatorProvider("Google", new[] { "Translated subtitle" }),
            overlayService: overlay,
            credentialStorage: credentialStorage);

        ConfigureValidDraftProfile(viewModel, "Live stop draft");
        InvokeMethodWithArguments(viewModel, "StartZoneSelection", 10d, 20d);
        InvokeMethodWithArguments(viewModel, "CompleteZoneSelection", 110d, 70d);
        await InvokeTaskMethodAsync(viewModel, "StartLiveTranslationAsync");
        overlay.Show(new OverlaySnapshot(
            new[] { new OverlayTextItem("Translated subtitle", 10, 20, 220, 48) },
            DateTimeOffset.UtcNow));

        InvokeMethod(viewModel, "StopLiveTranslation");
        await WaitForConditionAsync(() => !(bool)(GetPropertyValue(viewModel, "IsLiveTranslationRunning") ?? true));

        Assert.False(overlay.IsVisible);
        Assert.Equal("Hide", overlay.Events.Last());
        Assert.Equal("Live translation overlay hidden.", GetPropertyValue(viewModel, "OverlayPreviewStatus"));
        Assert.Equal("Live translation stopped.", GetPropertyValue(viewModel, "PipelineStatus"));
    }

    [Fact]
    public async Task StopLiveTranslation_WhenCaptureCancellationRestoresOverlay_HidesOverlayAfterLoopStops()
    {
        var captureStarted = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var frameSource = new TestCaptureFrameSource
        {
            CaptureFactory = async (_, cancellationToken) =>
            {
                captureStarted.TrySetResult(true);
                await Task.Delay(TimeSpan.FromSeconds(5), cancellationToken);
                throw new InvalidOperationException("Capture should have been canceled.");
            },
        };
        var overlay = new TestOverlayService();
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            frameSource: frameSource,
            overlayService: overlay);

        ConfigureValidDraftProfile(viewModel, "Live stop during capture");
        InvokeMethodWithArguments(viewModel, "StartZoneSelection", 10d, 20d);
        InvokeMethodWithArguments(viewModel, "CompleteZoneSelection", 110d, 70d);
        overlay.Show(new OverlaySnapshot(
            new[] { new OverlayTextItem("Previous translation", 10, 20, 220, 48) },
            DateTimeOffset.UtcNow));

        await InvokeTaskMethodAsync(viewModel, "StartLiveTranslationAsync");
        await captureStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));

        InvokeMethod(viewModel, "StopLiveTranslation");
        await WaitForConditionAsync(() => !(bool)(GetPropertyValue(viewModel, "IsLiveTranslationRunning") ?? true));

        Assert.False(overlay.IsVisible);
        Assert.Equal("Hide", overlay.Events.Last());
        Assert.Contains("Show:1", overlay.Events);
        Assert.Equal("Live translation overlay hidden.", GetPropertyValue(viewModel, "OverlayPreviewStatus"));
        Assert.Equal("Live translation stopped.", GetPropertyValue(viewModel, "PipelineStatus"));
    }

    [Fact]
    public async Task RunTranslationPipelineAsync_WhenAllZonesFail_ShowsFirstFailureStageAndDetail()
    {
        var credentialStorage = new TestCredentialStorage();
        await credentialStorage.SaveAsync(
            new TranslatorCredentialRecord(
                "Google",
                "SECRET_TRANSLATOR_TOKEN",
                "project-a",
                "global",
                new Uri("https://translation.test")));
        var cacheRepository = new TestTranslationCacheRepository
        {
            GetFailure = new InvalidOperationException("SQLite native dependency missing."),
        };
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            ocrEngine: new TestOcrEngine
            {
                BlocksFactory = _ => new[]
                {
                    new OcrTextBlock("Original subtitle", new BoundingBox(0, 0, 40, 12)),
                },
            },
            credentialStorage: credentialStorage,
            translationCacheRepository: cacheRepository);

        ConfigureValidDraftProfile(viewModel, "Pipeline failure draft");
        InvokeMethodWithArguments(viewModel, "StartZoneSelection", 10d, 20d);
        InvokeMethodWithArguments(viewModel, "CompleteZoneSelection", 110d, 70d);

        await InvokeTaskMethodAsync(viewModel, "RunTranslationPipelineAsync");

        var pipelineStatus = GetPropertyValue(viewModel, "PipelineStatus")?.ToString() ?? string.Empty;
        Assert.Contains("Full pipeline failed for all 1 OCR zone(s).", pipelineStatus, StringComparison.Ordinal);
        Assert.Contains("failed during Cache", pipelineStatus, StringComparison.Ordinal);
        Assert.Contains("SQLite native dependency missing.", pipelineStatus, StringComparison.Ordinal);
        Assert.DoesNotContain("SECRET_TRANSLATOR_TOKEN", pipelineStatus, StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunTranslationPipelineAsync_WhenWebProviderParseFails_ShowsProviderFailureCategory()
    {
        var translator = new TestTranslatorProvider(
            "GoogleWeb",
            failure: new TranslatorProviderException(
                "GoogleWeb",
                TranslatorProviderFailureKind.Parse,
                "GoogleWeb translation response could not be parsed."));
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            ocrEngine: new TestOcrEngine
            {
                BlocksFactory = _ => new[]
                {
                    new OcrTextBlock("Original subtitle", new BoundingBox(0, 0, 40, 12)),
                },
            },
            translatorProvider: translator);

        ConfigureValidDraftProfile(viewModel, "Web provider diagnostics");
        SetPropertyValue(viewModel, "TranslatorProvider", "GoogleWeb");
        InvokeMethodWithArguments(viewModel, "StartZoneSelection", 10d, 20d);
        InvokeMethodWithArguments(viewModel, "CompleteZoneSelection", 110d, 70d);

        await InvokeTaskMethodAsync(viewModel, "RunTranslationPipelineAsync");

        var pipelineStatus = GetPropertyValue(viewModel, "PipelineStatus")?.ToString() ?? string.Empty;
        Assert.Contains("failed during Translation", pipelineStatus, StringComparison.Ordinal);
        Assert.Contains("Provider GoogleWeb parse failure", pipelineStatus, StringComparison.Ordinal);
        Assert.Contains("could not be parsed", pipelineStatus, StringComparison.Ordinal);
        Assert.DoesNotContain("Original subtitle", pipelineStatus, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData("BingWeb", TranslatorProviderFailureKind.Timeout, 1, false, "Warning")]
    [InlineData("BingWeb", TranslatorProviderFailureKind.Timeout, 2, true, "Error")]
    [InlineData("BingWeb", TranslatorProviderFailureKind.Throttled, 1, true, "Error")]
    [InlineData("YandexWeb", TranslatorProviderFailureKind.UserVerificationRequired, 0, false, "Error")]
    [InlineData("GoogleWeb", TranslatorProviderFailureKind.Dns, 0, false, "Warning")]
    [InlineData("YandexWeb", TranslatorProviderFailureKind.Connection, 0, false, "Warning")]
    [InlineData("GoogleWeb", TranslatorProviderFailureKind.Tls, 0, false, "Warning")]
    [InlineData("YandexWeb", TranslatorProviderFailureKind.Throttled, 0, true, "Error")]
    public async Task RunTranslationPipelineAsync_WhenWebProviderIsUnhealthy_SetsVisibleStatusSeverity(
        string providerId,
        TranslatorProviderFailureKind failureKind,
        int consecutiveFailureCount,
        bool hasRetryAfter,
        string expectedSeverity)
    {
        TimeSpan? retryAfter = hasRetryAfter ? TimeSpan.FromSeconds(60) : null;
        var providerFailure = failureKind == TranslatorProviderFailureKind.Throttled
            ? new TranslatorProviderException(
                providerId,
                HttpStatusCode.TooManyRequests,
                failureKind,
                "BingWeb returned HTTP 429 and has been paused.",
                retryAfter: retryAfter,
                consecutiveFailureCount: consecutiveFailureCount)
            : new TranslatorProviderException(
                providerId,
                failureKind,
                "BingWeb did not respond within 15 seconds.",
                retryAfter: retryAfter,
                consecutiveFailureCount: consecutiveFailureCount);
        var translator = new TestTranslatorProvider(providerId, failure: providerFailure);
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            ocrEngine: new TestOcrEngine
            {
                BlocksFactory = _ => new[]
                {
                    new OcrTextBlock("Original subtitle", new BoundingBox(0, 0, 40, 12)),
                },
            },
            translatorProvider: translator);

        ConfigureValidDraftProfile(viewModel, "BingWeb provider health");
        SetPropertyValue(viewModel, "TranslatorProvider", providerId);
        InvokeMethodWithArguments(viewModel, "StartZoneSelection", 10d, 20d);
        InvokeMethodWithArguments(viewModel, "CompleteZoneSelection", 110d, 70d);

        await InvokeTaskMethodAsync(viewModel, "RunTranslationPipelineAsync");

        Assert.Equal(expectedSeverity, GetPropertyValue(viewModel, "PipelineStatusSeverity")?.ToString());
        Assert.Contains(providerId, GetPropertyValue(viewModel, "PipelineStatus")?.ToString(), StringComparison.Ordinal);
    }

    [Fact]
    public async Task RunTranslationPipelineAsync_WhenCredentialsAreMissing_ShowsOcrPreviewAcrossAllZones()
    {
        var ocrEngine = new TestOcrEngine
        {
            BlocksFactory = request => new[]
            {
                new OcrTextBlock($"Text {request.ZoneId}", new BoundingBox(0, 0, 40, 12)),
            },
        };
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            ocrEngine: ocrEngine,
            credentialStorage: new TestCredentialStorage());

        ConfigureValidDraftProfile(viewModel, "Pipeline OCR batch draft");
        InvokeMethodWithArguments(viewModel, "StartZoneSelection", 10d, 20d);
        InvokeMethodWithArguments(viewModel, "CompleteZoneSelection", 110d, 70d);
        InvokeMethodWithArguments(viewModel, "StartZoneSelection", 150d, 20d);
        InvokeMethodWithArguments(viewModel, "CompleteZoneSelection", 250d, 70d);
        InvokeMethodWithArguments(viewModel, "StartZoneSelection", 290d, 20d);
        InvokeMethodWithArguments(viewModel, "CompleteZoneSelection", 390d, 70d);

        await InvokeTaskMethodAsync(viewModel, "RunTranslationPipelineAsync");

        Assert.Equal(3, ocrEngine.Requests.Count);
        var ocrPreviewText = GetPropertyValue(viewModel, "OcrPreviewText")?.ToString() ?? string.Empty;
        Assert.Contains("[Zone 1 candidate] Text", ocrPreviewText, StringComparison.Ordinal);
        Assert.Contains("[Zone 2 candidate] Text", ocrPreviewText, StringComparison.Ordinal);
        Assert.Contains("[Zone 3 candidate] Text", ocrPreviewText, StringComparison.Ordinal);
        Assert.Equal(
            "Recognized 3 text block(s) across 3 OCR zone(s). Preview image shows 'Zone 1 candidate'.",
            GetPropertyValue(viewModel, "OcrPreviewStatus"));

        var pipelineStatus = GetPropertyValue(viewModel, "PipelineStatus")?.ToString() ?? string.Empty;
        Assert.Contains("failed during Credentials", pipelineStatus, StringComparison.Ordinal);
        Assert.Contains("OCR recognized 3 text block(s) before the failure.", pipelineStatus, StringComparison.Ordinal);

        var debugBlocks = Assert.IsAssignableFrom<System.Collections.IEnumerable>(
            GetPropertyValue(viewModel, "OcrDebugTextBlocks"));
        var debugBlockArray = debugBlocks.Cast<object>().ToArray();
        Assert.Equal(3, debugBlockArray.Length);
        Assert.Equal(
            1,
            debugBlockArray.Count(block => (bool)(GetPropertyValue(block, "IsVisibleOnCapturePreview") ?? false)));
    }

    [Fact]
    public async Task CleanupTranslationCacheAsync_RemovesAllEntriesAndUpdatesStatus()
    {
        var cacheRepository = new TestTranslationCacheRepository();
        var key = new TranslationCacheKey("Google", "en", "ru", "Hello");
        await cacheRepository.SaveAsync(
            new TranslationCacheEntry(
                key,
                "Expired",
                new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero),
                DateTimeOffset.UtcNow.AddDays(30),
                new DateTimeOffset(2026, 6, 1, 12, 0, 0, TimeSpan.Zero),
                hitCount: 0));
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            translationCacheRepository: cacheRepository);

        await InvokeTaskMethodAsync(viewModel, "CleanupTranslationCacheAsync");

        Assert.Empty(cacheRepository.Entries);
        Assert.Contains(
            "Translation cache cleared from memory and disk.",
            GetPropertyValue(viewModel, "TranslationCacheStatus")?.ToString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task CheckForUpdatesAsync_WhenProviderCompletes_UpdatesStatus()
    {
        var updateProvider = new TestApplicationUpdateProvider
        {
            Result = ApplicationUpdateResult.CheckCompleted(),
        };
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            updateProvider: updateProvider);

        await InvokeTaskMethodAsync(viewModel, "CheckForUpdatesAsync");

        Assert.Equal(new[] { ApplicationUpdateCheckMode.Manual }, updateProvider.CheckModes);
        Assert.Contains(
            "Squirrel.Windows update check completed",
            GetPropertyValue(viewModel, "UpdateStatus")?.ToString(),
            StringComparison.Ordinal);
    }

    [Fact]
    public async Task LoadAsync_ChecksForUpdatesAtStartup()
    {
        var updateProvider = new TestApplicationUpdateProvider();
        var viewModel = CreateMainViewModel(
            new InMemoryProfileRepository(),
            new TestSettingsService(),
            updateProvider: updateProvider);

        await InvokeTaskMethodAsync(viewModel, "LoadAsync");

        Assert.Contains(ApplicationUpdateCheckMode.Startup, updateProvider.CheckModes);
        Assert.Equal(
            "Squirrel.Windows installation was not detected; update check skipped.",
            GetPropertyValue(viewModel, "UpdateStatus"));
    }

    private static FullAppSmokeZoneEvidence CreateFullAppSmokeZone(
        object viewModel,
        string name,
        double startSurfaceX,
        double startSurfaceY,
        double endSurfaceX,
        double endSurfaceY,
        string ocrLanguage,
        TranslationGroupingMode groupingMode,
        double fontSize)
    {
        InvokeMethodWithArguments(viewModel, "StartZoneSelection", startSurfaceX, startSurfaceY);
        InvokeMethodWithArguments(viewModel, "UpdateZoneSelection", endSurfaceX, endSurfaceY);
        InvokeMethodWithArguments(viewModel, "CompleteZoneSelection", endSurfaceX, endSurfaceY);

        var selectedZone = GetPropertyValue(viewModel, "SelectedZone")
            ?? throw new InvalidOperationException("Full app smoke zone was not selected.");
        SetPropertyValue(selectedZone, "Name", name);
        SetPropertyValue(selectedZone, "OcrLanguage", ocrLanguage);
        SetPropertyValue(selectedZone, "TranslationGroupingMode", groupingMode);
        SetPropertyValue(selectedZone, "OverlayFontFamily", "Segoe UI");
        SetPropertyValue(selectedZone, "OverlayFontSize", fontSize);
        SetPropertyValue(selectedZone, "OverlayIsBold", true);
        SetPropertyValue(selectedZone, "OverlayIsItalic", false);
        SetPropertyValue(selectedZone, "OverlayCanExpandBeyondSource", true);
        SetPropertyValue(selectedZone, "TextGroupMergeDistancePercent", 5.5d);

        return new FullAppSmokeZoneEvidence(
            GetPropertyValue(selectedZone, "Id")?.ToString() ?? string.Empty,
            name,
            (int)(GetPropertyValue(selectedZone, "AbsoluteX") ?? 0),
            (int)(GetPropertyValue(selectedZone, "AbsoluteY") ?? 0),
            (int)(GetPropertyValue(selectedZone, "AbsoluteWidth") ?? 0),
            (int)(GetPropertyValue(selectedZone, "AbsoluteHeight") ?? 0),
            ocrLanguage,
            groupingMode);
    }

    private static OcrResult CreateFullAppSmokeOcrResult(
        OcrRequest request,
        IReadOnlyList<FullAppSmokeZoneEvidence> zones)
    {
        var requestZoneId = request.ZoneId
            ?? throw new InvalidOperationException("Full app smoke OCR request must identify its source zone.");
        var zoneMatch = zones
            .Select((candidate, index) => new { Zone = candidate, Index = index })
            .FirstOrDefault(candidate => string.Equals(candidate.Zone.Id, requestZoneId, StringComparison.Ordinal)
                || requestZoneId.StartsWith(candidate.Zone.Id + ":candidate:", StringComparison.Ordinal));
        if (zoneMatch is null)
        {
            throw new InvalidOperationException($"Unknown full app smoke OCR zone '{requestZoneId}'.");
        }

        var zoneIndex = zoneMatch;
        var blocks = zoneIndex.Zone.GroupingMode switch
        {
            TranslationGroupingMode.WholeZone => new[]
            {
                CreateFullAppSmokeBlock("Save", 26, 22, 48, 170, OcrOrientationMode.Vertical),
                CreateFullAppSmokeBlock("Load", 92, 26, 50, 178, OcrOrientationMode.Vertical),
                CreateFullAppSmokeBlock("Options", 154, 34, 56, 260, OcrOrientationMode.Vertical),
            },
            TranslationGroupingMode.NearbyBlocks => new[]
            {
                CreateFullAppSmokeBlock("Quest updated", 18, 18, 180, 42, OcrOrientationMode.Horizontal),
                CreateFullAppSmokeBlock("reward ready", 210, 22, 160, 38, OcrOrientationMode.Horizontal),
                CreateFullAppSmokeBlock("HP +25", 510, 190, 95, 38, OcrOrientationMode.Horizontal),
            },
            _ => new[]
            {
                CreateFullAppSmokeBlock("Press start", 18, 18, 180, 36, OcrOrientationMode.Horizontal),
                CreateFullAppSmokeBlock("The old road is blocked ahead", 18, 78, 520, 42, OcrOrientationMode.Horizontal),
            },
        };

        return new OcrResult(
            request,
            blocks.Select(block => block.TextBlock),
            new DateTimeOffset(2026, 7, 2, 12, 0, zoneIndex.Index + 1, TimeSpan.Zero),
            blocks.Select(block => block.Source));
    }

    private static FullAppSmokeOcrBlock CreateFullAppSmokeBlock(
        string text,
        int x,
        int y,
        int width,
        int height,
        OcrOrientationMode orientationMode)
    {
        var bounds = new BoundingBox(x, y, width, height);

        return new FullAppSmokeOcrBlock(
            new OcrTextBlock(text, bounds),
            new OcrTextBlockSource(bounds, new[] { bounds }, orientationMode));
    }

    private static async Task RunOnStaThreadAsync(Action action)
    {
        var completion = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try
            {
                action();
                completion.SetResult();
            }
            catch (Exception exception)
            {
                completion.SetException(exception);
            }
        });
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();

        await completion.Task;
        thread.Join();
    }

    private static void WriteFullAppSmokeEvidenceImage(
        string evidencePath,
        IReadOnlyList<FullAppSmokeZoneEvidence> zones,
        IReadOnlyList<OcrResult> ocrResults,
        OverlaySnapshot snapshot)
    {
        const int width = 1920;
        const int height = 1080;
        var visual = new DrawingVisual();
        using (var context = visual.RenderOpen())
        {
            context.DrawRectangle(new SolidColorBrush(Color.FromRgb(25, 28, 34)), null, new Rect(0, 0, width, height));
            context.DrawRectangle(
                new SolidColorBrush(Color.FromRgb(40, 44, 52)),
                new Pen(new SolidColorBrush(Color.FromRgb(72, 79, 91)), 2),
                new Rect(48, 48, width - 96, height - 96));
            DrawFullAppSmokeText(context, "Game Translator full-app overlay smoke", 72, 68, 900, 24, Brushes.White);
            DrawFullAppSmokeText(
                context,
                "blue: selected OCR zones | yellow: OCR blocks | black: overlay masks | green: translated overlay text",
                72,
                102,
                1200,
                18,
                Brushes.Gainsboro);

            foreach (var zone in zones)
            {
                var rect = new Rect(zone.X, zone.Y, zone.Width, zone.Height);
                context.DrawRectangle(
                    new SolidColorBrush(Color.FromArgb(28, 64, 156, 255)),
                    new Pen(new SolidColorBrush(Color.FromRgb(64, 156, 255)), 4),
                    rect);
                DrawFullAppSmokeText(
                    context,
                    $"{zone.Name} | OCR {zone.OcrLanguage} | {zone.GroupingMode}",
                    zone.X + 8,
                    Math.Max(0, zone.Y - 30),
                    Math.Max(160, zone.Width),
                    18,
                    Brushes.LightSkyBlue);
            }

            foreach (var result in ocrResults)
            {
                var zone = zones.FirstOrDefault(candidate => string.Equals(candidate.Id, result.ZoneId, StringComparison.Ordinal));
                if (zone is null)
                {
                    continue;
                }

                foreach (var block in result.TextBlocks)
                {
                    var rect = new Rect(
                        zone.X + block.Bounds.X,
                        zone.Y + block.Bounds.Y,
                        block.Bounds.Width,
                        block.Bounds.Height);
                    context.DrawRectangle(
                        new SolidColorBrush(Color.FromArgb(70, 255, 210, 64)),
                        new Pen(new SolidColorBrush(Color.FromRgb(255, 210, 64)), 3),
                        rect);
                    DrawFullAppSmokeText(context, block.Text, rect.X + 4, rect.Y + 4, Math.Max(20, rect.Width - 8), 14, Brushes.White);
                }
            }

            foreach (var mask in snapshot.MaskItems)
            {
                context.DrawRectangle(
                    new SolidColorBrush(Color.FromArgb((byte)Math.Round(180 * mask.Opacity), 0, 0, 0)),
                    new Pen(new SolidColorBrush(Color.FromRgb(210, 210, 210)), 1),
                    new Rect(mask.X, mask.Y, mask.Width, mask.Height));
            }

            foreach (var item in snapshot.TextItems)
            {
                var rect = new Rect(item.X, item.Y, item.Width, item.Height);
                context.DrawRectangle(
                    new SolidColorBrush(Color.FromArgb(66, 36, 190, 110)),
                    new Pen(new SolidColorBrush(Color.FromRgb(60, 235, 142)), 4),
                    rect);
                DrawFullAppSmokeText(
                    context,
                    item.Text,
                    rect.X + 6,
                    rect.Y + 6,
                    Math.Max(20, rect.Width - 12),
                    Math.Min(18, Math.Max(12, item.TextStyle.FontSize - 2)),
                    Brushes.White);
            }
        }

        var bitmap = new RenderTargetBitmap(width, height, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = File.Create(evidencePath);
        encoder.Save(stream);
    }

    private static void DrawFullAppSmokeText(
        DrawingContext context,
        string text,
        double x,
        double y,
        double maxWidth,
        double fontSize,
        Brush brush)
    {
        var formattedText = new FormattedText(
            text,
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface("Segoe UI"),
            fontSize,
            brush,
            1)
        {
            MaxTextWidth = Math.Max(1, maxWidth),
            Trimming = TextTrimming.CharacterEllipsis,
        };

        context.DrawText(formattedText, new Point(x, y));
    }

    private static string BuildFullAppSmokeSummary(
        string evidencePath,
        IReadOnlyList<FullAppSmokeZoneEvidence> zones,
        IReadOnlyList<OcrRequest> ocrRequests,
        IReadOnlyList<TranslateRequest> translateRequests,
        OverlaySnapshot snapshot,
        string pipelineStatus)
    {
        var builder = new StringBuilder();
        builder.AppendLine("# Full App Overlay Smoke");
        builder.AppendLine();
        builder.AppendLine($"- Evidence image: `{evidencePath}`");
        builder.AppendLine($"- Zones selected: {zones.Count}");
        builder.AppendLine($"- OCR calls: {ocrRequests.Count}");
        builder.AppendLine($"- Translation calls: {translateRequests.Count}");
        builder.AppendLine($"- Overlay text items: {snapshot.TextItems.Count}");
        builder.AppendLine($"- Overlay mask items: {snapshot.MaskItems.Count}");
        builder.AppendLine($"- Pipeline status: {pipelineStatus}");
        builder.AppendLine();
        builder.AppendLine("## Zones");
        foreach (var zone in zones)
        {
            builder.AppendLine($"- {zone.Name}: X {zone.X} Y {zone.Y} W {zone.Width} H {zone.Height}; OCR {zone.OcrLanguage}; grouping {zone.GroupingMode}");
        }

        builder.AppendLine();
        builder.AppendLine("## Translation Requests");
        for (var index = 0; index < translateRequests.Count; index++)
        {
            var request = translateRequests[index];
            builder.AppendLine($"- Request {index + 1}: {request.SourceLanguage}->{request.TargetLanguage}; texts: {string.Join(" | ", request.Texts)}");
        }

        return builder.ToString();
    }

    private sealed record FullAppSmokeZoneEvidence(
        string Id,
        string Name,
        int X,
        int Y,
        int Width,
        int Height,
        string OcrLanguage,
        TranslationGroupingMode GroupingMode);

    private sealed record FullAppSmokeOcrBlock(
        OcrTextBlock TextBlock,
        OcrTextBlockSource Source);

    private static object CreateMainViewModel(
        InMemoryProfileRepository repository,
        TestSettingsService settings,
        TestDialogService? dialog = null,
        TestProfileExchangeGateway? exchangeGateway = null,
        TestApplicationLogger? logger = null,
        TestCaptureFrameSource? frameSource = null,
        TestOcrEngine? ocrEngine = null,
        TestTranslatorProvider? translatorProvider = null,
        TestOverlayService? overlayService = null,
        TestCredentialStorage? credentialStorage = null,
        TestTranslationCacheRepository? translationCacheRepository = null,
        TestApplicationUpdateProvider? updateProvider = null,
        TestGlobalHotkeyRegistrar? hotkeyRegistrar = null,
        TestOcrLanguagePackService? ocrLanguagePackService = null,
        object? screenRegionPickerService = null,
        OverlayPositioningService? overlayPositioningService = null,
        ITextCandidateDetector? candidateDetector = null)
    {
        var profileService = new ProfileService(repository, new ProfileValidator());
        var profileExchangeService = new ProfileExchangeService(
            exchangeGateway ?? new TestProfileExchangeGateway(),
            new ProfileMigrationService(),
            new ProfileValidator());
        var captureService = new CaptureService(frameSource ?? new TestCaptureFrameSource());
        var effectiveOcrEngine = ocrEngine ?? new TestOcrEngine();
        var ocrEngines = string.Equals(
            effectiveOcrEngine.EngineId,
            OcrSettings.TesseractEngineId,
            StringComparison.OrdinalIgnoreCase)
            ? new IOcrEngine[] { effectiveOcrEngine }
            : new IOcrEngine[] { effectiveOcrEngine, new TestTesseractOcrEngine(effectiveOcrEngine) };
        var ocrService = new OcrService(ocrEngines);
        var credentialService = new TranslatorCredentialService(credentialStorage ?? new TestCredentialStorage());
        var effectiveOverlayPositioningService = overlayPositioningService ?? new OverlayPositioningService();
        var overlay = overlayService ?? new TestOverlayService();
        var translationCacheService = new TranslationCacheService(
            translationCacheRepository ?? new TestTranslationCacheRepository(),
            new TranslationCacheOptions());
        var applicationUpdateService = new ApplicationUpdateService(
            updateProvider ?? new TestApplicationUpdateProvider(),
            new ApplicationUpdateOptions("https://updates.test"));
        var translationPipelineService = new TranslationPipelineService(
            captureService,
            ocrService,
            new TranslatorManager(new ITranslatorProvider[] { translatorProvider ?? new TestTranslatorProvider("Google") }),
            credentialService,
            translationCacheService,
            effectiveOverlayPositioningService,
            overlay,
            candidateRegionOcrService: new TextCandidateRegionOcrService(
                candidateDetector ?? new TestFullZoneCandidateDetector(),
                ocrService));
        var applicationLogger = logger ?? new TestApplicationLogger();
        var globalHotkeyService = new GlobalHotkeyService(settings, hotkeyRegistrar ?? new TestGlobalHotkeyRegistrar());
        var assembly = LoadUiAssembly();
        var viewModelType = assembly.GetType(
            "GameTranslator.UI.ViewModels.MainViewModel",
            throwOnError: true)
            ?? throw new InvalidOperationException("MainViewModel type was not found.");

        var effectiveScreenRegionPickerService = screenRegionPickerService;
        if (effectiveScreenRegionPickerService is null && ocrLanguagePackService is not null)
        {
            effectiveScreenRegionPickerService = CreateScreenRegionPicker(assembly, result: null);
        }

        object[] constructorArguments;
        if (ocrLanguagePackService is not null)
        {
            constructorArguments = new object[]
            {
                profileService,
                profileExchangeService,
                captureService,
                ocrService,
                credentialService,
                translationPipelineService,
                translationCacheService,
                applicationUpdateService,
                globalHotkeyService,
                new DebugMetricFormatter(),
                new TestDebugResourceMonitor(),
                overlay,
                effectiveOverlayPositioningService,
                dialog ?? new TestDialogService(),
                effectiveScreenRegionPickerService!,
                ocrLanguagePackService,
                settings,
                applicationLogger,
            };
        }
        else if (effectiveScreenRegionPickerService is null)
        {
            constructorArguments = new object[]
            {
                profileService,
                profileExchangeService,
                captureService,
                ocrService,
                credentialService,
                translationPipelineService,
                translationCacheService,
                applicationUpdateService,
                globalHotkeyService,
                new DebugMetricFormatter(),
                new TestDebugResourceMonitor(),
                overlay,
                effectiveOverlayPositioningService,
                dialog ?? new TestDialogService(),
                settings,
                applicationLogger,
            };
        }
        else
        {
            constructorArguments = new object[]
            {
                profileService,
                profileExchangeService,
                captureService,
                ocrService,
                credentialService,
                translationPipelineService,
                translationCacheService,
                applicationUpdateService,
                globalHotkeyService,
                new DebugMetricFormatter(),
                new TestDebugResourceMonitor(),
                overlay,
                effectiveOverlayPositioningService,
                dialog ?? new TestDialogService(),
                effectiveScreenRegionPickerService,
                settings,
                applicationLogger,
            };
        }

        return Activator.CreateInstance(viewModelType, constructorArguments)
            ?? throw new InvalidOperationException("MainViewModel instance was not created.");
    }

    private static void ConfigureValidDraftProfile(object viewModel, string name)
    {
        InvokeMethod(viewModel, "BeginCreateProfile");
        SetPropertyValue(viewModel, "ProfileName", name);
        SetPropertyValue(viewModel, "TranslatorProvider", "Google");
        SetPropertyValue(viewModel, "SourceLanguage", "ja");
        SetPropertyValue(viewModel, "TargetLanguage", "en");
    }

    private static Task InvokeTaskMethodAsync(object instance, string methodName)
    {
        var method = instance.GetType().GetMethod(methodName)
            ?? throw new InvalidOperationException($"Method '{methodName}' was not found.");
        var result = method.Invoke(instance, Array.Empty<object?>())
            ?? throw new InvalidOperationException($"Method '{methodName}' returned null.");

        return (Task)result;
    }

    private static async Task WaitForConditionAsync(Func<bool> condition)
    {
        for (var attempt = 0; attempt < 50; attempt++)
        {
            if (condition())
            {
                return;
            }

            await Task.Delay(10);
        }

        Assert.True(condition());
    }

    private static void InvokeMethod(object instance, string methodName)
    {
        var method = instance.GetType().GetMethod(methodName)
            ?? throw new InvalidOperationException($"Method '{methodName}' was not found.");

        method.Invoke(instance, Array.Empty<object?>());
    }

    private static void InvokeMethodWithArguments(object instance, string methodName, params object?[] arguments)
    {
        var method = instance.GetType().GetMethod(methodName)
            ?? throw new InvalidOperationException($"Method '{methodName}' was not found.");

        method.Invoke(instance, arguments);
    }

    private static object? GetPropertyValue(object instance, string propertyName)
    {
        return instance.GetType().GetProperty(propertyName)?.GetValue(instance);
    }

    private static void ExecuteCommand(object instance, string propertyName)
    {
        var command = Assert.IsAssignableFrom<ICommand>(GetPropertyValue(instance, propertyName));
        Assert.True(command.CanExecute(null));
        command.Execute(null);
    }

    private static bool IsLanguageOption(object instance, string code, string displayName)
    {
        return string.Equals(GetPropertyValue(instance, "Code")?.ToString(), code, StringComparison.Ordinal)
            && string.Equals(GetPropertyValue(instance, "DisplayName")?.ToString(), displayName, StringComparison.Ordinal);
    }

    private static IReadOnlyList<string> GetValidationErrorMessages(object viewModel)
    {
        var validationErrors = Assert.IsAssignableFrom<System.Collections.IEnumerable>(
            GetPropertyValue(viewModel, "ValidationErrors"));

        return validationErrors.Cast<object>()
            .Select(error => error.ToString() ?? string.Empty)
            .ToArray();
    }

    private static void SetPropertyValue(object instance, string propertyName, object? value)
    {
        var property = instance.GetType().GetProperty(propertyName)
            ?? throw new InvalidOperationException($"Property '{propertyName}' was not found.");

        property.SetValue(instance, value);
    }

    private static object CreateScreenRegionSelectionResult(
        Assembly uiAssembly,
        int x,
        int y,
        int width,
        int height,
        int referenceWidth,
        int referenceHeight)
    {
        var resultType = uiAssembly.GetType(
            "GameTranslator.UI.Services.ScreenRegionSelectionResult",
            throwOnError: true)
            ?? throw new InvalidOperationException("ScreenRegionSelectionResult type was not found.");

        return Activator.CreateInstance(resultType, x, y, width, height, referenceWidth, referenceHeight)
            ?? throw new InvalidOperationException("ScreenRegionSelectionResult instance was not created.");
    }

    private static object CreateScreenRegionPicker(Assembly uiAssembly, object? result)
    {
        var pickerType = uiAssembly.GetType(
            "GameTranslator.UI.Services.IScreenRegionPickerService",
            throwOnError: true)
            ?? throw new InvalidOperationException("IScreenRegionPickerService type was not found.");
        var proxy = DispatchProxy.Create(pickerType, typeof(TestScreenRegionPickerProxy));
        ((TestScreenRegionPickerProxy)proxy).Result = result;

        return proxy;
    }

    private static Assembly LoadUiAssembly()
    {
        var root = RepositoryRoot.Find();
        var configuration = AppContext.BaseDirectory.Contains(
            $"{Path.DirectorySeparatorChar}Release{Path.DirectorySeparatorChar}",
            StringComparison.OrdinalIgnoreCase)
            ? "Release"
            : "Debug";
        var assemblyPath = Path.Combine(
            root,
            "src",
            "GameTranslator.UI",
            "bin",
            configuration,
            "net9.0-windows10.0.19041.0",
            "GameTranslator.UI.dll");

        Assert.True(File.Exists(assemblyPath), $"UI assembly is missing. Build the solution first: {assemblyPath}");
        LoadOutputDependencies(Path.GetDirectoryName(assemblyPath)!);

        var loadedAssembly = AssemblyLoadContext.Default.Assemblies.FirstOrDefault(
            assembly => string.Equals(assembly.GetName().Name, "GameTranslator.UI", StringComparison.Ordinal));
        if (loadedAssembly is not null)
        {
            return loadedAssembly;
        }

        return AssemblyLoadContext.Default.LoadFromAssemblyPath(assemblyPath);
    }

    private static void LoadOutputDependencies(string outputDirectory)
    {
        foreach (var dependencyPath in Directory.EnumerateFiles(outputDirectory, "*.dll"))
        {
            var assemblyName = Path.GetFileNameWithoutExtension(dependencyPath);
            if (string.Equals(assemblyName, "GameTranslator.UI", StringComparison.Ordinal)
                || AssemblyLoadContext.Default.Assemblies.Any(assembly =>
                    string.Equals(assembly.GetName().Name, assemblyName, StringComparison.Ordinal)))
            {
                continue;
            }

            try
            {
                AssemblyLoadContext.Default.LoadFromAssemblyPath(dependencyPath);
            }
            catch (FileLoadException)
            {
            }
            catch (BadImageFormatException)
            {
            }
        }
    }

    private static GameProfile CreateProfile(
        string name,
        string provider,
        string sourceLanguage,
        string targetLanguage)
    {
        return new GameProfile
        {
            Name = name,
            TranslatorSettings = new TranslatorSettings
            {
                Provider = provider,
                SourceLanguage = sourceLanguage,
                TargetLanguage = targetLanguage,
            },
        };
    }

    private sealed class TestSettingsService : ISettingsService
    {
        private readonly Dictionary<string, object?> values = new(StringComparer.Ordinal);

        public TValue? GetValue<TValue>(string key)
        {
            return values.TryGetValue(key, out var value)
                ? (TValue?)value
                : default;
        }

        public void SetValue<TValue>(string key, TValue? value)
        {
            values[key] = value;
        }

        public bool ContainsSerializedText(string text)
        {
            return JsonSerializer.Serialize(values).Contains(text, StringComparison.Ordinal);
        }
    }

    private class TestScreenRegionPickerProxy : DispatchProxy
    {
        public object? Result { get; set; }

        protected override object? Invoke(MethodInfo? targetMethod, object?[]? args)
        {
            if (string.Equals(targetMethod?.Name, "PickRegion", StringComparison.Ordinal))
            {
                return Result;
            }

            throw new InvalidOperationException($"Unexpected screen region picker method: {targetMethod?.Name}.");
        }
    }

    private sealed class TestDialogService : IDialogService
    {
        public string? OpenFilePath { get; set; }

        public string? SaveFilePath { get; set; }

        public Action? BeforeSaveFileDialogReturns { get; set; }

        public DialogChoice YesNoCancelChoice { get; set; } = DialogChoice.Yes;

        public List<string> InformationMessages { get; } = new();

        public Task<string?> ShowOpenFileDialogAsync(string title, string filter, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(OpenFilePath);
        }

        public Task<string?> ShowSaveFileDialogAsync(string title, string defaultFileName, string filter, CancellationToken cancellationToken = default)
        {
            BeforeSaveFileDialogReturns?.Invoke();
            return Task.FromResult(SaveFilePath);
        }

        public Task<DialogChoice> ShowYesNoCancelDialogAsync(string title, string message, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(YesNoCancelChoice);
        }

        public Task ShowInformationAsync(string title, string message, CancellationToken cancellationToken = default)
        {
            InformationMessages.Add($"{title}|{message}");
            return Task.CompletedTask;
        }
    }

    private sealed class TestOcrLanguagePackService : IOcrLanguagePackService
    {
        public Action? OnInstall { get; set; }
        public List<(string EngineId, string LanguageTag, OcrOrientationMode OrientationMode)> Checks { get; } = new();

        public List<(string EngineId, string LanguageTag, OcrOrientationMode OrientationMode)> Installs { get; } = new();

        public Task<OcrLanguagePackStatus> CheckAsync(
            string engineId,
            string languageTag,
            OcrOrientationMode orientationMode,
            CancellationToken cancellationToken = default)
        {
            Checks.Add((engineId, languageTag, orientationMode));
            return Task.FromResult(new OcrLanguagePackStatus(
                engineId,
                languageTag,
                orientationMode,
                IsReady: true,
                CanInstall: false,
                $"Ready: {engineId} OCR language '{languageTag}' for {orientationMode}."));
        }

        public Task<OcrLanguagePackInstallResult> InstallAsync(
            string engineId,
            string languageTag,
            OcrOrientationMode orientationMode,
            CancellationToken cancellationToken = default)
        {
            Installs.Add((engineId, languageTag, orientationMode));
            OnInstall?.Invoke();
            cancellationToken.ThrowIfCancellationRequested();
            return Task.FromResult(new OcrLanguagePackInstallResult(
                true,
                $"Installed: {engineId} OCR language '{languageTag}' for {orientationMode}."));
        }
    }

    private sealed class TestProfileExchangeGateway : IProfileExchangeGateway
    {
        public GameProfile? ImportedProfile { get; set; }

        public GameProfile? ExportedProfile { get; private set; }

        public string? ExportedPath { get; private set; }

        public Task ExportAsync(GameProfile profile, string filePath, CancellationToken cancellationToken = default)
        {
            ExportedProfile = profile;
            ExportedPath = filePath;
            return Task.CompletedTask;
        }

        public Task<GameProfile> ImportAsync(string filePath, CancellationToken cancellationToken = default)
        {
            return Task.FromResult(
                ImportedProfile ?? throw new InvalidOperationException("ImportedProfile was not configured."));
        }
    }

    private sealed class TestApplicationLogger : IApplicationLogger
    {
        public List<string> Errors { get; } = new();

        public System.Collections.Concurrent.ConcurrentQueue<string> InformationMessages { get; } = new();

        public void Error(Exception exception, string message)
        {
            Errors.Add(message);
        }

        public void Information(string message)
        {
            InformationMessages.Enqueue(message);
        }

        public void Warning(string message)
        {
        }
    }

    private sealed class TestCaptureFrameSource : ICaptureFrameSource
    {
        private static readonly DateTimeOffset FrameTime = new(2026, 6, 12, 12, 0, 1, TimeSpan.Zero);

        public List<CaptureRegion> CapturedRegions { get; } = new();

        public Exception? Failure { get; init; }

        public Action? OnCapture { get; init; }

        public Func<CaptureRegion, CancellationToken, Task<CapturedFrame>>? CaptureFactory { get; init; }

        public Task<CapturedFrame> CaptureAsync(CaptureRegion region, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            OnCapture?.Invoke();

            if (Failure is not null)
            {
                return Task.FromException<CapturedFrame>(Failure);
            }

            CapturedRegions.Add(region);

            if (CaptureFactory is not null)
            {
                return CaptureFactory(region, cancellationToken);
            }

            var stride = checked(region.Width * 4);
            var pixels = Enumerable.Repeat((byte)127, checked(stride * region.Height)).ToArray();

            return Task.FromResult(
                new CapturedFrame(
                    region,
                    region.Width,
                    region.Height,
                    stride,
                    "Bgra32",
                    pixels,
                    FrameTime));
        }
    }

    private sealed class TestOcrEngine : IOcrEngine
    {
        private static readonly DateTimeOffset RecognizedAt = new(2026, 6, 13, 12, 0, 2, TimeSpan.Zero);

        public string EngineId { get; init; } = OcrSettings.WindowsEngineId;

        public List<OcrRequest> Requests { get; } = new();

        public List<OcrResult> Results { get; } = new();

        public Exception? Failure { get; init; }

        public Func<OcrRequest, IReadOnlyList<OcrTextBlock>>? BlocksFactory { get; init; }

        public Func<OcrRequest, OcrResult>? ResultFactory { get; init; }

        public Task<OcrResult> RecognizeAsync(OcrRequest request, CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();

            if (Failure is not null)
            {
                return Task.FromException<OcrResult>(Failure);
            }

            Requests.Add(request);

            var result = ResultFactory?.Invoke(request)
                ?? new OcrResult(request, BlocksFactory?.Invoke(request) ?? Array.Empty<OcrTextBlock>(), RecognizedAt);
            Results.Add(result);

            return Task.FromResult(result);
        }
    }

    private sealed class TestTesseractOcrEngine : IOcrEngine
    {
        private readonly TestOcrEngine inner;

        public TestTesseractOcrEngine(TestOcrEngine inner)
        {
            this.inner = inner ?? throw new ArgumentNullException(nameof(inner));
        }

        public string EngineId => OcrSettings.TesseractEngineId;

        public Task<OcrResult> RecognizeAsync(OcrRequest request, CancellationToken cancellationToken = default)
        {
            return inner.RecognizeAsync(request, cancellationToken);
        }
    }

    private sealed class TestFullZoneCandidateDetector : ITextCandidateDetector
    {
        public Task<TextCandidateDetectionResult> DetectAsync(
            TextCandidateDetectionRequest request,
            CancellationToken cancellationToken = default)
        {
            ArgumentNullException.ThrowIfNull(request);
            cancellationToken.ThrowIfCancellationRequested();

            return Task.FromResult(TextCandidateDetectionResult.Available(
                "test-full-zone-candidate-detector",
                new[]
                {
                    new TextCandidate(
                        new BoundingBox(0, 0, request.Frame.Width, request.Frame.Height),
                        0.99d),
                }));
        }
    }

    private sealed class TestTranslatorProvider : ITranslatorProvider
    {
        private static readonly DateTimeOffset TranslatedAt = DateTimeOffset.UtcNow.AddMinutes(1);

        private readonly IReadOnlyList<string>? translatedTexts;
        private readonly Exception? failure;

        public TestTranslatorProvider(
            string providerId,
            IReadOnlyList<string>? translatedTexts = null,
            Exception? failure = null)
        {
            ProviderId = providerId;
            this.translatedTexts = translatedTexts;
            this.failure = failure;
        }

        public string ProviderId { get; }

        public TranslateRequest? Request { get; private set; }

        public List<TranslateRequest> Requests { get; } = new();

        public Task<TranslateResponse> TranslateAsync(
            TranslateRequest request,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            Request = request;
            Requests.Add(request);

            if (failure is not null)
            {
                return Task.FromException<TranslateResponse>(failure);
            }

            return Task.FromResult(
                new TranslateResponse(
                    translatedTexts ?? request.Texts.Select(text => $"Translated {text}"),
                    TranslatedAt,
                    ProviderId));
        }
    }

    [Fact]
    public void OverlayRecording_IsIdleOnlyAndRetainsActualStateAfterWindowsFailure()
    {
        var overlay = new TestOverlayService();
        var vm = CreateMainViewModel(new InMemoryProfileRepository(), new TestSettingsService(), overlayService: overlay);
        Assert.Equal(false, GetPropertyValue(vm, "OverlayRecordingAllowed"));
        SetPropertyValue(vm, "OverlayRecordingAllowed", true);
        Assert.True(overlay.IsRecordingAllowed);
        foreach (var state in new[] { "IsBusy", "IsLiveTranslationRunning" })
        {
            SetPropertyValue(vm, state, true);
            Assert.Equal(false, GetPropertyValue(vm, "CanChangeOverlayRecording"));
            SetPropertyValue(vm, "OverlayRecordingAllowed", false);
            Assert.True(overlay.IsRecordingAllowed);
            SetPropertyValue(vm, state, false);
        }
        overlay.FailCaptureChange = true;
        SetPropertyValue(vm, "OverlayRecordingAllowed", false);
        Assert.Equal(true, GetPropertyValue(vm, "OverlayRecordingAllowed"));
        Assert.Equal("Windows could not change overlay capture protection.", GetPropertyValue(vm, "StatusMessage"));
        overlay.FailCaptureChange = false;
        SetPropertyValue(vm, "OverlayRecordingAllowed", false);
        Assert.False(overlay.IsRecordingAllowed);
        Assert.True(overlay.IsExcludedFromCapture);
    }

    private sealed class TestOverlayService : IOverlayService, IOverlayCaptureControl
    {
        public bool IsRecordingAllowed { get; private set; }
        public bool FailCaptureChange { get; set; }
        public void SetRecordingAllowed(bool allowed)
        {
            if (FailCaptureChange) throw new System.ComponentModel.Win32Exception(5);
            IsRecordingAllowed = allowed;
            IsExcludedFromCapture = !allowed;
        }
        public bool IsVisible { get; private set; }

        public bool IsExcludedFromCapture { get; set; }

        public OverlaySnapshot? CurrentSnapshot { get; private set; }

        public List<string> Events { get; } = new();

        public void Show(OverlaySnapshot snapshot)
        {
            CurrentSnapshot = snapshot;
            IsVisible = true;
            Events.Add($"Show:{snapshot.TextItems.Count}");
        }

        public void Hide()
        {
            IsVisible = false;
            Events.Add("Hide");
        }
    }

    private sealed class TestTranslationCacheRepository : ITranslationCacheRepository
    {
        private readonly Dictionary<TranslationCacheKey, TranslationCacheEntry> entries = new();

        public IReadOnlyDictionary<TranslationCacheKey, TranslationCacheEntry> Entries => entries;

        public Exception? GetFailure { get; init; }

        public Task<TranslationCacheEntry?> GetAsync(
            TranslationCacheKey key,
            DateTimeOffset now,
            CancellationToken cancellationToken = default)
        {
            if (GetFailure is not null)
            {
                throw GetFailure;
            }

            entries.TryGetValue(key, out var entry);

            return Task.FromResult(entry?.IsExpired(now) == true ? null : entry);
        }

        public Task SaveAsync(
            TranslationCacheEntry entry,
            CancellationToken cancellationToken = default)
        {
            entries[entry.Key] = entry;
            return Task.CompletedTask;
        }

        public Task<int> DeleteAllAsync(CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            var count = entries.Count;
            entries.Clear();
            return Task.FromResult(count);
        }

        public Task<int> DeleteExpiredAsync(
            DateTimeOffset now,
            CancellationToken cancellationToken = default)
        {
            var expiredKeys = entries
                .Where(pair => pair.Value.IsExpired(now))
                .Select(pair => pair.Key)
                .ToArray();
            foreach (var key in expiredKeys)
            {
                entries.Remove(key);
            }

            return Task.FromResult(expiredKeys.Length);
        }
    }

    private sealed class TestApplicationUpdateProvider : IApplicationUpdateProvider
    {
        public ApplicationUpdateResult Result { get; set; } = ApplicationUpdateResult.NotInstalled();

        public List<ApplicationUpdateCheckMode> CheckModes { get; } = new();

        public Task<ApplicationUpdateResult> CheckForUpdatesAsync(
            ApplicationUpdateOptions options,
            ApplicationUpdateCheckMode checkMode,
            CancellationToken cancellationToken = default)
        {
            cancellationToken.ThrowIfCancellationRequested();
            CheckModes.Add(checkMode);

            return Task.FromResult(Result);
        }
    }

    private sealed class TestCredentialStorage : ICredentialStorage
    {
        private readonly Dictionary<string, TranslatorCredentialRecord> records = new(StringComparer.OrdinalIgnoreCase);

        public Task SaveAsync(
            TranslatorCredentialRecord credential,
            CancellationToken cancellationToken = default)
        {
            records[credential.Provider] = credential;

            return Task.CompletedTask;
        }

        public Task<TranslatorCredentialRecord?> ReadAsync(
            string provider,
            CancellationToken cancellationToken = default)
        {
            records.TryGetValue(provider, out var credential);

            return Task.FromResult(credential);
        }

        public Task DeleteAsync(string provider, CancellationToken cancellationToken = default)
        {
            records.Remove(provider);

            return Task.CompletedTask;
        }
    }

    private sealed class InMemoryProfileRepository : IProfileRepository
    {
        private readonly Dictionary<string, GameProfile> profiles = new(StringComparer.Ordinal);

        public Task<IReadOnlyList<GameProfile>> ListAsync(CancellationToken cancellationToken = default)
        {
            return Task.FromResult<IReadOnlyList<GameProfile>>(
                profiles.Values.OrderBy(profile => profile.Name, StringComparer.Ordinal).ToArray());
        }

        public Task<GameProfile?> GetByIdAsync(string id, CancellationToken cancellationToken = default)
        {
            profiles.TryGetValue(id, out var profile);
            return Task.FromResult(profile);
        }

        public Task SaveAsync(GameProfile profile, CancellationToken cancellationToken = default)
        {
            profiles[profile.Id] = profile;
            return Task.CompletedTask;
        }

        public Task DeleteAsync(string id, CancellationToken cancellationToken = default)
        {
            profiles.Remove(id);
            return Task.CompletedTask;
        }
    }

    private sealed class TestGlobalHotkeyRegistrar : IGlobalHotkeyRegistrar
    {
        public event EventHandler<GlobalHotkeyRegisteredEventArgs>? HotkeyPressed;

        public List<GlobalHotkeyRegistration> Registered { get; } = new();

        public GlobalHotkeyRegistrationResult Register(GlobalHotkeyRegistration registration)
        {
            Registered.Add(registration);
            return GlobalHotkeyRegistrationResult.Success();
        }

        public void Unregister(int id)
        {
            Registered.RemoveAll(registration => registration.Id == id);
        }

        public void UnregisterAll()
        {
            Registered.Clear();
        }

        public void RaisePressed(int id)
        {
            HotkeyPressed?.Invoke(this, new GlobalHotkeyRegisteredEventArgs(id));
        }
    }
    private sealed class TestDebugResourceMonitor : IDebugResourceMonitor
    {
        public DebugResourceSnapshot Sample()
        {
            return new DebugResourceSnapshot(12.5, 128 * 1024 * 1024);
        }
    }}
