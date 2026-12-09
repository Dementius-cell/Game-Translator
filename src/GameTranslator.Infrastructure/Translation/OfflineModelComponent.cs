using System.IO.Compression;
using GameTranslator.Application.Ocr;
using GameTranslator.Application.Translation;
using GameTranslator.Infrastructure.Ocr;

namespace GameTranslator.Infrastructure.Translation;

internal sealed class OfflineModelComponent(HttpClient client)
{
    private const string Revision = "02969629feae5b30a9c084179517a5de188f8862";
    private const string ModelUrl = "https://huggingface.co/tencent/Hy-MT3-1.8B-GGUF/resolve/" + Revision + "/";
    private static readonly PortableArtifact RuntimeArchive = new("runtime.zip", 38722530,
        "fa068c7ffe6c52a3f4b1ecc91e169078f4790a0b171666e8f9990bd6078386ee",
        [new("https://github.com/ggml-org/llama.cpp/releases/download/b13077/llama-b13077-bin-win-vulkan-x64.zip")]);
    private static readonly PortableArtifact[] Files =
    [
        RuntimeArchive,
        new("LICENSE-llama.cpp.txt", 1078, "94f29bbed6a22c35b992c5c6ebf0e7c92f13b836b90f36f461c9cf2f0f1d010d",
            [new("https://raw.githubusercontent.com/ggml-org/llama.cpp/b13077/LICENSE")]),
        new("vclibs.appx", 6764349, "b56a9101f706f9d95f815f5b7fa6efbac972e86573d378b96a07cff5540c5961",
            [new("https://download.microsoft.com/download/4/7/c/47c6134b-d61f-4024-83bd-b9c9ea951c25/Microsoft.VCLibs.x64.14.00.Desktop.appx")]),
    ];
    private static readonly PortableArtifact[] HyMtFiles =
    [
        new("LICENSE-Hy-MT3.txt", 9673, "974b62424d5627567283a4808181293e3ea53894cea7e75341d8e9f5f1b874cc", [new(ModelUrl + "LICENSE.txt")]),
        new("model.gguf", 1348432160, "bae6e591103654ff43ef0de7d1492f6e6df1f955505f6bb2cc52e86fc399a942",
            [new(ModelUrl + "Hy-MT3-1.8B-Q4_K_M.gguf")])
    ];
    private const string GemmaUrl = "https://huggingface.co/Menterium/translategemma-4b-it-GGUF/resolve/d1709f49e90452b9189e0144cc6826d199616921/";
    private static readonly PortableArtifact[] GemmaFiles =
    [
        new("GEMMA_TERMS_OF_USE.txt", 13425, "fec9c1d325e002a1baa5fb6c181ab32b06f956e21c7e260a8a46706c1ad4ca7d", [new(GemmaUrl + "GEMMA_TERMS_OF_USE.txt")]),
        new("NOTICE", 97, "66f856d7da72797f528fca46b7c80634ab481f917bfe020960e123d84b19f75f", [new(GemmaUrl + "NOTICE")]),
        new("README.md", 3328, "3553e80c477007efad4f1984070a2867789e5898a8a0b0b004b2a4b53908c86e", [new(GemmaUrl + "README.md")]),
        new("model.gguf", 2489909312L, "e7d9523174272fca61264b339f06d10c6115426267bb0f752b0124084e487b8e", [new(GemmaUrl + "translategemma-4b-it-Q4_K_M.gguf")])
    ];

    internal string Root { get; init; } = Path.Combine(AppContext.BaseDirectory, "components");
    private string Legacy => Path.Combine(Root, "hy-mt3-b13077-q4");
    internal string Runtime => File.Exists(Path.Combine(Legacy, "llama-server.exe")) ? Legacy : Path.Combine(Root, "llama-b13077-cpu");
    internal string Server => Path.Combine(Runtime, "llama-server.exe");
    private string ModelDirectory => Path.Combine(Root, IsGemma ? "translategemma-4b-q4" : "hy-mt3-q4");
    internal string Model => !IsGemma && File.Exists(Path.Combine(Legacy, "model.gguf"))
        ? Path.Combine(Legacy, "model.gguf") : Path.Combine(ModelDirectory, "model.gguf");
    internal bool IsGemma { get; init; }
    public string ProviderId => IsGemma ? "TranslateGemma 4B" : "Hy-MT3";
    private PortableArtifact[] Weights => IsGemma ? GemmaFiles : HyMtFiles;
    public bool IsInstalled => File.Exists(Server) && File.Exists(Model);
    public long DownloadBytes => (File.Exists(Model) ? 0 : Weights.Sum(file => file.Bytes))
        + (File.Exists(Server) ? 0 : Files.Sum(file => file.Bytes));

    internal bool HasGpuBackend => File.Exists(Path.Combine(Runtime, "ggml-vulkan.dll"));

    public async Task InstallGpuBackendAsync(IProgress<OcrComponentProgress> progress, CancellationToken token)
    {
        if (HasGpuBackend) return;
        if (!File.Exists(Server)) throw new InvalidOperationException("Install an offline model first.");
        var temp = Directory.CreateTempSubdirectory("gt-llm-");
        var plugin = Path.Combine(Runtime, $"ggml-vulkan.{Guid.NewGuid():N}.tmp");
        try
        {
            var archive = Path.Combine(temp.FullName, RuntimeArchive.File);
            await new PortableArtifactDownloader(client).DownloadAsync(RuntimeArchive, archive, token,
                bytes => progress.Report(new(RuntimeArchive.File, OcrComponentStage.Downloading, bytes, RuntimeArchive.Bytes)));
            using var zip = ZipFile.OpenRead(archive);
            var entry = zip.GetEntry("ggml-vulkan.dll") ?? throw new InvalidDataException("Missing Vulkan backend.");
            entry.ExtractToFile(plugin);
            token.ThrowIfCancellationRequested();
            File.Move(plugin, Path.Combine(Runtime, "ggml-vulkan.dll"), overwrite: true);
        }
        finally
        {
            File.Delete(plugin);
            temp.Delete(true);
        }
    }

    public async Task InstallAsync(IProgress<OcrComponentProgress> progress, CancellationToken token)
    {
        if (IsInstalled) return;
        Directory.CreateDirectory(Root);
        PortableArtifactDownloader.CheckFreeSpace(Root, DownloadBytes + 160_000_000);
        if (!File.Exists(Server)) await InstallFilesAsync(Runtime, Files, true, progress, token);
        if (!File.Exists(Model)) await InstallFilesAsync(ModelDirectory, Weights, false, progress, token);
    }

    private async Task InstallFilesAsync(string destination, PortableArtifact[] files, bool runtime,
        IProgress<OcrComponentProgress> progress, CancellationToken token)
    {
        var stage = destination + "." + Guid.NewGuid().ToString("N");
        Directory.CreateDirectory(stage);
        try
        {
            var downloader = new PortableArtifactDownloader(client);
            foreach (var file in files)
                await downloader.DownloadAsync(file, Path.Combine(stage, file.File), token,
                    bytes => progress.Report(new(file.File, OcrComponentStage.Downloading, bytes, file.Bytes)));
            if (runtime) ExtractRuntime(stage);
            token.ThrowIfCancellationRequested();
            Directory.Move(stage, destination);
        }
        finally
        {
            if (Directory.Exists(stage)) Directory.Delete(stage, true);
        }
    }

    private static void ExtractRuntime(string stage)
    {
        var archive = Path.Combine(stage, "runtime.zip");
        ZipFile.ExtractToDirectory(archive, stage);
        File.Delete(archive);
        var libraries = Path.Combine(stage, "vclibs.appx");
        using (var appx = ZipFile.OpenRead(libraries))
        {
            foreach (var name in new[] { "msvcp140.dll", "vcruntime140.dll", "vcruntime140_1.dll" })
            {
                var entry = appx.GetEntry(name) ?? throw new InvalidDataException($"Missing runtime library: {name}");
                entry.ExtractToFile(Path.Combine(stage, name));
            }
        }
        File.Delete(libraries);
    }

    public void Remove()
    {
        if (!IsGemma && File.Exists(Path.Combine(Legacy, "model.gguf")))
        {
            File.Delete(Path.Combine(Legacy, "model.gguf"));
            File.Delete(Path.Combine(Legacy, "LICENSE-Hy-MT3.txt"));
        }
        if (Directory.Exists(ModelDirectory)) Directory.Delete(ModelDirectory, true);
    }
}
