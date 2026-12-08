using System.Security.Cryptography;
using System.Net;
using System.Net.Http;
using System.Text;
using System.IO;
using GameTranslator.Application.Ocr;
using GameTranslator.Domain.Profiles;
using GameTranslator.Infrastructure.Ocr;

namespace GameTranslator.Tests.Infrastructure;

public sealed class OcrLanguagePackServiceTests
{
    [Fact]
    public async Task MultilingualAuto_ChecksHorizontalAndVerticalModels()
    {
        using var workspace = new TemporaryDirectory();
        foreach (var code in new[] { "jpn", "kor", "chi_sim", "eng" })
            File.WriteAllText(Path.Combine(workspace.Path, code + ".traineddata"), "test");
        var service = new OcrLanguagePackService(new HttpClient(), workspace.Path);
        var status = await service.CheckAsync("Tesseract", OcrSettings.ExperimentalMultilingualLanguages, OcrOrientationMode.Auto);
        Assert.False(status.IsReady);
        Assert.Contains("jpn_vert.traineddata", status.Message);
        Assert.Contains("chi_sim_vert.traineddata", status.Message);
        foreach (var code in new[] { "jpn_vert", "chi_sim_vert" })
            File.WriteAllText(Path.Combine(workspace.Path, code + ".traineddata"), "test");
        Assert.True((await service.CheckAsync("Tesseract", OcrSettings.ExperimentalMultilingualLanguages, OcrOrientationMode.Auto)).IsReady);
    }
    [Fact]
    public async Task CheckAsync_WhenTesseractChineseVerticalDataMissing_ReportsRequiredVertModel()
    {
        using var workspace = new TemporaryDirectory();
        var service = new OcrLanguagePackService(
            new HttpClient(new StaticHttpMessageHandler(Array.Empty<byte>())),
            workspace.Path);

        var status = await service.CheckAsync(
            OcrSettings.TesseractEngineId,
            "zh-CN",
            OcrOrientationMode.Vertical);

        Assert.False(status.IsReady);
        Assert.True(status.CanInstall);
        Assert.Equal("Missing: Tesseract OCR zh-CN Vertical needs chi_sim_vert.traineddata.", status.Message);
    }

    [Fact]
    public async Task CheckAsync_WhenTesseractTraditionalChineseVerticalDataExists_ReportsReady()
    {
        using var workspace = new TemporaryDirectory();
        await File.WriteAllBytesAsync(Path.Combine(workspace.Path, "chi_tra_vert.traineddata"), Array.Empty<byte>());
        var service = new OcrLanguagePackService(
            new HttpClient(new StaticHttpMessageHandler(Array.Empty<byte>())),
            workspace.Path);

        var status = await service.CheckAsync(
            OcrSettings.TesseractEngineId,
            "zh-TW",
            OcrOrientationMode.Vertical);

        Assert.True(status.IsReady);
        Assert.False(status.CanInstall);
        Assert.Equal("Ready: Tesseract OCR zh-TW Vertical uses chi_tra_vert.traineddata.", status.Message);
    }

    [Fact]
    public async Task InstallAsync_WhenTesseractDataMissing_DownloadsTrainedData()
    {
        using var workspace = new TemporaryDirectory();
        var modelBytes = Encoding.UTF8.GetBytes("fake traineddata");
        var handler = new StaticHttpMessageHandler(modelBytes);
        var service = CreateInstallService(handler, workspace.Path, "jpn_vert", modelBytes);

        var result = await service.InstallAsync(
            OcrSettings.TesseractEngineId,
            "ja",
            OcrOrientationMode.Vertical);

        Assert.True(result.Succeeded);
        Assert.True(File.Exists(Path.Combine(workspace.Path, "jpn_vert.traineddata")));
        Assert.Equal(modelBytes, File.ReadAllBytes(Path.Combine(workspace.Path, "jpn_vert.traineddata")));
        Assert.Equal("Ready: Tesseract OCR ja Vertical uses jpn_vert.traineddata.", result.Message);
        var request = Assert.Single(handler.Requests);
        Assert.EndsWith("/jpn_vert.traineddata", request.RequestUri?.AbsoluteUri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InstallAsync_WhenThaiLanguageTagIsSelected_DownloadsThaiTrainedData()
    {
        using var workspace = new TemporaryDirectory();
        var modelBytes = Encoding.UTF8.GetBytes("fake Thai traineddata");
        var handler = new StaticHttpMessageHandler(modelBytes);
        var service = CreateInstallService(handler, workspace.Path, "tha", modelBytes);

        var result = await service.InstallAsync(
            OcrSettings.TesseractEngineId,
            "th",
            OcrOrientationMode.Horizontal);

        Assert.True(result.Succeeded);
        Assert.True(File.Exists(Path.Combine(workspace.Path, "tha.traineddata")));
        Assert.Equal(modelBytes, File.ReadAllBytes(Path.Combine(workspace.Path, "tha.traineddata")));
        Assert.Equal("Ready: Tesseract OCR th Horizontal uses tha.traineddata.", result.Message);
        var request = Assert.Single(handler.Requests);
        Assert.EndsWith("/tha.traineddata", request.RequestUri?.AbsoluteUri, StringComparison.Ordinal);
    }

    [Fact]
    public async Task InstallAsync_WhenTesseractCatalogCodeIsSelected_DownloadsThatTrainedData()
    {
        using var workspace = new TemporaryDirectory();
        var modelBytes = Encoding.UTF8.GetBytes("fake traineddata");
        var handler = new StaticHttpMessageHandler(modelBytes);
        var service = CreateInstallService(handler, workspace.Path, "aze_cyrl", modelBytes);

        var result = await service.InstallAsync(
            OcrSettings.TesseractEngineId,
            "aze_cyrl",
            OcrOrientationMode.Horizontal);

        Assert.True(result.Succeeded);
        Assert.True(File.Exists(Path.Combine(workspace.Path, "aze_cyrl.traineddata")));
        var request = Assert.Single(handler.Requests);
        Assert.EndsWith("/aze_cyrl.traineddata", request.RequestUri?.AbsoluteUri, StringComparison.Ordinal);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public async Task InstallAsync_WhenPrimaryIsCorrupt_TriesMirrorAndNeverInstallsUncheckedBytes(bool validMirror)
    {
        using var workspace = new TemporaryDirectory();
        var expected = Encoding.UTF8.GetBytes("good traineddata");
        var bad = Encoding.UTF8.GetBytes("fake traineddata");
        var handler = new StaticHttpMessageHandler(bad, validMirror ? expected : bad);
        var service = CreateInstallService(handler, workspace.Path, "eng", expected);

        var progress = new RecordedProgress();
        var result = await service.InstallAsync(OcrSettings.TesseractEngineId, "en", OcrOrientationMode.Horizontal, progress);

        Assert.Equal(validMirror, result.Succeeded);
        Assert.Equal(2, progress.Reports.Count(item => item.DownloadedBytes == 0));
        Assert.All(progress.Reports, item => Assert.Equal(expected.Length, item.TotalBytes));
        if (validMirror)
            Assert.Equal(OcrComponentStage.Installing, progress.Reports[^1].Stage);
        else
            Assert.All(progress.Reports, item => Assert.Equal(OcrComponentStage.Downloading, item.Stage));
        Assert.Equal(["primary.invalid", "mirror.invalid"], handler.Requests.Select(request => request.RequestUri!.Host));
        var target = Path.Combine(workspace.Path, "eng.traineddata");
        if (validMirror)
            Assert.Equal(expected, File.ReadAllBytes(target));
        else
            Assert.Empty(Directory.GetFiles(workspace.Path));
    }

    private static OcrLanguagePackService CreateInstallService(
        HttpMessageHandler handler, string directory, string code, byte[] modelBytes)
    {
        var file = code + ".traineddata";
        var artifact = new PortableArtifact(file, modelBytes.Length, Convert.ToHexString(SHA256.HashData(modelBytes)),
            [new Uri($"https://primary.invalid/{file}"), new Uri($"https://mirror.invalid/{file}")]);
        return new OcrLanguagePackService(new HttpClient(handler), directory,
            new Dictionary<string, PortableArtifact> { [code] = artifact });
    }

    private sealed class RecordedProgress : IProgress<OcrComponentProgress>
    {
        public List<OcrComponentProgress> Reports { get; } = new();
        public void Report(OcrComponentProgress item) => Reports.Add(item);
    }

    private sealed class StaticHttpMessageHandler : HttpMessageHandler
    {
        private readonly byte[] responseBody;
        private readonly byte[]? mirrorBody;

        public StaticHttpMessageHandler(byte[] responseBody, byte[]? mirrorBody = null)
        {
            this.responseBody = responseBody;
            this.mirrorBody = mirrorBody;
        }

        public List<HttpRequestMessage> Requests { get; } = new();

        protected override Task<HttpResponseMessage> SendAsync(
            HttpRequestMessage request,
            CancellationToken cancellationToken)
        {
            Requests.Add(request);

            return Task.FromResult(new HttpResponseMessage(HttpStatusCode.OK)
            {
                Content = new ByteArrayContent(Requests.Count == 1 ? responseBody : mirrorBody ?? responseBody),
                RequestMessage = request,
            });
        }
    }

    private sealed class TemporaryDirectory : IDisposable
    {
        public TemporaryDirectory()
        {
            Path = System.IO.Path.Combine(System.IO.Path.GetTempPath(), $"gt-ocr-{Guid.NewGuid():N}");
            Directory.CreateDirectory(Path);
        }

        public string Path { get; }

        public void Dispose()
        {
            if (Directory.Exists(Path))
            {
                Directory.Delete(Path, recursive: true);
            }
        }
    }
}
