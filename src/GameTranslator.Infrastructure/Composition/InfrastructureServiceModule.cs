using GameTranslator.Application.Abstractions;
using GameTranslator.Application.Cache;
using GameTranslator.Application.Capture;
using GameTranslator.Application.Composition;
using GameTranslator.Application.Credentials;
using GameTranslator.Application.Ocr;
using GameTranslator.Application.Profiles;
using GameTranslator.Application.Settings;
using GameTranslator.Application.Translation;
using GameTranslator.Application.Updates;
using GameTranslator.Infrastructure.Capture;
using GameTranslator.Infrastructure.Cache;
using GameTranslator.Infrastructure.Credentials;
using GameTranslator.Infrastructure.Ocr;
using GameTranslator.Infrastructure.Profiles;
using GameTranslator.Infrastructure.Settings;
using GameTranslator.Infrastructure.Translation;
using GameTranslator.Infrastructure.Updates;
using Microsoft.Extensions.DependencyInjection;

namespace GameTranslator.Infrastructure.Composition;

public sealed class InfrastructureServiceModule : IApplicationServiceModule
{
    public void RegisterServices(IServiceCollection services)
    {
        ArgumentNullException.ThrowIfNull(services);

        services.AddSingleton<IProfileRepository>(provider =>
        {
            var options = provider.GetRequiredService<ProfileStorageOptions>();

            return new JsonProfileRepository(options.ProfilesDirectory);
        });
        services.AddSingleton<IProfileExchangeGateway, JsonProfileExchangeGateway>();
        services.AddSingleton<ITranslationCacheRepository, SqliteTranslationCacheRepository>();
        services.AddSingleton<ICaptureFrameSource, WindowsGraphicsCaptureFrameSource>();
        services.AddSingleton<IInputActivityClock, WindowsInputActivityClock>();
        services.AddSingleton<OcrInputDiagnosticRecorder>();
        services.AddSingleton<WindowsOcrEngine>();
        services.AddSingleton<InstalledOcrComponents>();
        services.AddSingleton(provider => new TesseractOcrEngine(
            provider.GetRequiredService<InstalledOcrComponents>().TessdataDirectory));
        services.AddSingleton<IOcrEngine>(p => new DiagnosticOcrEngine(p.GetRequiredService<WindowsOcrEngine>(),
            p.GetRequiredService<OcrInputDiagnosticRecorder>(), p.GetRequiredService<LiveDiagnosticsPreferences>()));
        services.AddSingleton<IOcrEngine>(p => new DiagnosticOcrEngine(p.GetRequiredService<TesseractOcrEngine>(),
            p.GetRequiredService<OcrInputDiagnosticRecorder>(), p.GetRequiredService<LiveDiagnosticsPreferences>()));
        services.AddSingleton<GpuComponentInstaller>();
        services.AddSingleton<IGpuComponentInstaller>(provider => provider.GetRequiredService<GpuComponentInstaller>());
        services.AddSingleton(provider => new PaddleOcrTextCandidateDetectorOptions
        {
            ResolveWorkerPaths = File.Exists(Path.Combine(AppContext.BaseDirectory, "portable-components.enabled"))
                ? () => provider.GetRequiredService<GpuComponentInstaller>().ResolveWorkerPaths()
                : null,
        });
        services.AddSingleton<PaddleOcrTextCandidateDetector>();
        services.AddSingleton<ITextCandidateDetector>(provider => provider.GetRequiredService<PaddleOcrTextCandidateDetector>());
        services.AddSingleton<IDetectorRuntime>(provider => provider.GetRequiredService<PaddleOcrTextCandidateDetector>());
        services.AddSingleton<IOcrLanguagePackService>(provider => new OcrLanguagePackService(
            provider.GetRequiredService<HttpClient>(), provider.GetRequiredService<InstalledOcrComponents>().TessdataDirectory));
        services.AddSingleton<HttpClient>();
        services.AddSingleton<IVisualCppRuntime, VisualCppRuntime>();
        services.AddKeyedSingleton<HttpClient>("BingWeb", (_, _) => new HttpClient(
            new SocketsHttpHandler { ConnectTimeout = TimeSpan.FromSeconds(5), ConnectCallback = MultiAddressConnector.ConnectAsync })
        {
            Timeout = System.Threading.Timeout.InfiniteTimeSpan,
        });
        services.AddSingleton<OfflineComputeSettings>();
        services.AddSingleton<OfflineModelSession>();
        foreach (bool isGemma in new[] { false, true })
        {
            var key = isGemma ? "TranslateGemma 4B" : "Hy-MT3";
            services.AddKeyedSingleton<OfflineModelTranslator>(key, (p, _) => new OfflineModelTranslator(
                new OfflineModelComponent(p.GetRequiredService<HttpClient>()) { IsGemma = isGemma },
                p.GetRequiredService<OfflineModelSession>()));
            services.AddSingleton<ITranslatorProvider>(p => p.GetRequiredKeyedService<OfflineModelTranslator>(key));
            services.AddSingleton<IOfflineTranslationComponent>(p => p.GetRequiredKeyedService<OfflineModelTranslator>(key));
        }
        services.AddSingleton<ICredentialStorage, WindowsCredentialStorage>();
        services.AddSingleton<ITranslatorProvider, GoogleTranslatorProvider>();
        services.AddSingleton<ITranslatorProvider, AzureTranslatorProvider>();
        services.AddSingleton<ITranslatorProvider, YandexTranslatorProvider>();
        if (Environment.GetEnvironmentVariable("GAME_TRANSLATOR_TEST_FAULT") is "timeout" or "429" or "captcha")
        {
        services.AddSingleton<ITranslatorProvider>(provider => DiagnosticWebTranslatorProvider.Wrap(ActivatorUtilities.CreateInstance<GoogleWebTranslatorProvider>(provider)));
        services.AddSingleton<ITranslatorProvider>(provider => DiagnosticWebTranslatorProvider.Wrap(new BingWebTranslatorProvider(provider.GetRequiredKeyedService<HttpClient>("BingWeb"))));
        services.AddSingleton<ITranslatorProvider>(provider => DiagnosticWebTranslatorProvider.Wrap(ActivatorUtilities.CreateInstance<YandexWebTranslatorProvider>(provider)));
        }
        else
        {
            services.AddSingleton<ITranslatorProvider, GoogleWebTranslatorProvider>();
            services.AddSingleton<ITranslatorProvider>(provider => new BingWebTranslatorProvider(provider.GetRequiredKeyedService<HttpClient>("BingWeb")));
            services.AddSingleton<ITranslatorProvider, YandexWebTranslatorProvider>();
        }
        services.AddSingleton<IApplicationUpdateProvider, SquirrelApplicationUpdateProvider>();
        services.AddSingleton<ISettingsService>(provider =>
        {
            var options = provider.GetRequiredService<SettingsStorageOptions>();

            return new JsonSettingsService(options.SettingsFilePath);
        });
    }
}
