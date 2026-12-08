using System.Windows;
using System.IO;
using GameTranslator.Application.Debug;
using GameTranslator.Application.DependencyInjection;
using GameTranslator.Application.Ocr;
using GameTranslator.Application.Settings;
using GameTranslator.UI.DependencyInjection;
using GameTranslator.UI.Diagnostics;
using GameTranslator.UI.ViewModels;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Serilog;
using Serilog.Events;

namespace GameTranslator.UI;

/// <summary>
/// Interaction logic for App.xaml
/// </summary>
public partial class App : System.Windows.Application
{
    private readonly IHost host;
    private readonly BugReportService bugReports = new(
        AppContext.BaseDirectory,
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameTranslator", "Reports"));

    public App()
    {
        Localization.UiText.InitializeFromWindows();
        // Do not create automatic reports until the persisted preference is available.
        bugReports.SetCollectionEnabled(false);
        DispatcherUnhandledException += OnDispatcherUnhandledException;
        AppDomain.CurrentDomain.UnhandledException += OnUnhandledException;
        try
        {
            host = Host.CreateDefaultBuilder()
                .UseSerilog((context, services, loggerConfiguration) =>
                {
                    var preferences = services.GetRequiredService<LiveDiagnosticsPreferences>();
                    if (!PortableOcrSmokeRunner.TryGetReportPath(Environment.GetCommandLineArgs(), out _))
                    {
                        preferences.CollectionChanged += bugReports.SetCollectionEnabled;
                        bugReports.SetCollectionEnabled(preferences.Current.Enabled);
                    }
                    loggerConfiguration
                        .MinimumLevel.Debug()
                        .MinimumLevel.Override("Microsoft", LogEventLevel.Warning)
                        .Enrich.FromLogContext()
                        .WriteTo.Sink(new DiagnosticsLogSink(
                            preferences, "logs/game_translator_.txt"));
                })
                .ConfigureServices((context, services) =>
                {
                    services.AddApplicationServices();
                    services.AddSingleton<IBugReportService>(bugReports);
                    services.AddDefaultProfileStorageOptions();
                    services.AddDefaultSettingsStorageOptions();
                    services.AddDefaultTranslationCacheStorageOptions();
                    services.AddPresentationServices();
                    services.AddExternalServiceModules("GameTranslator.Infrastructure");
                })
                .Build();
        }
        catch (Exception exception)
        {
            bugReports.CaptureCrash(exception);
            throw;
        }
    }

    private void OnDispatcherUnhandledException(object sender, System.Windows.Threading.DispatcherUnhandledExceptionEventArgs e)
    {
        bugReports.CaptureCrash(e.Exception);
        // Preserve WPF's normal termination behavior; a report does not make the application safe to continue.
    }

    private void OnUnhandledException(object sender, UnhandledExceptionEventArgs e)
    {
        if (e.IsTerminating && e.ExceptionObject is Exception exception)
            bugReports.CaptureCrash(exception);
    }

    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);

        if (PortableOcrSmokeRunner.TryGetReportPath(e.Args, out var portableOcrSmokeReportPath))
        {
            ShutdownMode = ShutdownMode.OnExplicitShutdown;
            var exitCode = 1;
            try
            {
                host.StartAsync().GetAwaiter().GetResult();
                var ocrService = host.Services.GetRequiredService<OcrService>();
                var components = host.Services.GetService<IGpuComponentInstaller>();
                exitCode = PortableOcrSmokeRunner.Run(ocrService, portableOcrSmokeReportPath, components?.TessdataDirectory);
            }
            catch (Exception exception)
            {
                exitCode = PortableOcrSmokeRunner.WriteStartupFailure(portableOcrSmokeReportPath, exception);
            }

            Shutdown(exitCode);
            return;
        }

        host.StartAsync().GetAwaiter().GetResult();
        Log.Information("GameTranslator application started.");

        MainWindow = host.Services.GetRequiredService<MainWindow>();
        Log.Information("Main window resolved from dependency injection.");
        MainWindow.Show();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        try
        {
            try
            {
                Log.Information("GameTranslator application stopped.");
                if (MainWindow is not null)
                    host.Services.GetService<MainViewModel>()?.CancelPortableComponentInstall();
                host.Services.GetService<IDetectorRuntime>()?.StopAsync().GetAwaiter().GetResult();
                host.StopAsync(TimeSpan.FromSeconds(5)).GetAwaiter().GetResult();
            }
            finally
            {
                host.Dispose();
                Log.CloseAndFlush();
                base.OnExit(e);
            }
            bugReports.CompleteSession();
        }
        catch (Exception exception)
        {
            bugReports.CaptureCrash(exception);
            throw;
        }
        finally
        {
            bugReports.Dispose();
        }
    }
}

