using System.IO;
using System.Net.Http;
using System.Net;
using GameTranslator.Application.Ocr;
using GameTranslator.Application.Translation;
using GameTranslator.Infrastructure.Translation;

namespace GameTranslator.Tests.Infrastructure;

public sealed class HyMtTranslationTests
{
    [Theory]
    [InlineData(1023, null)]
    [InlineData(3071, null)]
    [InlineData(3072, "Vulkan1")]
    public void AutoUsesFreeVramOnOneDeviceWithRoomForBuffers(int freeMiB, string? expected)
    {
        var devices = $"Vulkan0: Small GPU (16384 MiB, 1000 MiB free)\nVulkan1: Discrete GPU (8192 MiB, {freeMiB} MiB free)\nVulkan2: llvmpipe (16384 MiB, 12000 MiB free)";
        Assert.Equal(expected, OfflineGpuDevice.Select(devices, 2L << 30)?.Id);
    }

    [Fact]
    public void OfflineComputeDefaultsToAutoAndPersistsExplicitCpu()
    {
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var settings = new GameTranslator.Infrastructure.Settings.JsonSettingsService(Path.Combine(root.FullName, "settings.json"));
            var preference = new OfflineComputeSettings(settings);
            Assert.Equal(OfflineComputeMode.Auto, preference.Mode);
            preference.Mode = OfflineComputeMode.CPU;
            Assert.Equal(OfflineComputeMode.CPU, new OfflineComputeSettings(settings).Mode);
        }
        finally { root.Delete(true); }
    }

    [Fact]
    public async Task MissingComponentDoesNotDownloadOrSendText()
    {
        using var http = new HttpClient(new UnexpectedDownload());
        var component = new OfflineModelComponent(http) { Root = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N")) };
        using var session = new OfflineModelSession();
        var provider = new OfflineModelTranslator(component, session);
        var request = new TranslateRequest(["Open the gate"], "en", "ru", new TranslatorCredentials("local", "local"));
        var error = await Assert.ThrowsAsync<TranslatorProviderException>(() => provider.TranslateAsync(request));
        Assert.Equal(TranslatorProviderFailureKind.Configuration, error.FailureKind);
    }

    [Fact]
    public async Task IncompleteDownloadLeavesNoActiveOrStagedComponent()
    {
        using var http = new HttpClient(new IncompleteDownload());
        var parent = Directory.CreateTempSubdirectory();
        try
        {
            var component = new OfflineModelComponent(http) { Root = Path.Combine(parent.FullName, "component") };
            await Assert.ThrowsAsync<InvalidOperationException>(() =>
                component.InstallAsync(new Progress<OcrComponentProgress>(), default));
            Assert.False(component.IsInstalled);
            Assert.Empty(Directory.GetFileSystemEntries(component.Root));
        }
        finally { parent.Delete(true); }
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void RemovingOneModelPreservesOtherWeightsAndLegacyRuntime(bool removeGemma)
    {
        using var http = new HttpClient(new UnexpectedDownload());
        var root = Directory.CreateTempSubdirectory();
        try
        {
            var legacy = root.CreateSubdirectory("hy-mt3-b13077-q4");
            var gemmaDir = root.CreateSubdirectory("translategemma-4b-q4");
            File.WriteAllText(Path.Combine(legacy.FullName, "llama-server.exe"), "runtime");
            foreach (var directory in new[] { legacy, gemmaDir })
                File.WriteAllText(Path.Combine(directory.FullName, "model.gguf"), "weights");
            var hy = new OfflineModelComponent(http) { Root = root.FullName };
            var gemma = new OfflineModelComponent(http) { Root = root.FullName, IsGemma = true };
            Assert.Equal(hy.Server, gemma.Server);
            (removeGemma ? gemma : hy).Remove();
            Assert.True((removeGemma ? hy : gemma).IsInstalled);
            Assert.False((removeGemma ? gemma : hy).IsInstalled);
        }
        finally { root.Delete(true); }
    }

    private sealed class UnexpectedDownload : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            throw new InvalidOperationException("Unexpected network access");
    }

    private sealed class IncompleteDownload : HttpMessageHandler
    {
        protected override Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken token) =>
            Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent([1]) });
    }
}
