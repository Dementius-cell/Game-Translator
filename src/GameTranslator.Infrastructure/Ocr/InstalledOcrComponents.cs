using System.Diagnostics;
using System.Security.Cryptography;

namespace GameTranslator.Infrastructure.Ocr;

internal sealed class InstalledOcrComponents
{
    private static readonly string AppDirectory = AppContext.BaseDirectory;
    private static readonly string Worker = Path.Combine(AppDirectory, "candidate-detector", "paddle_text_detector_worker.py");
    private readonly (string Python, string Worker, string? ModelCache)? existingWorker;

    public InstalledOcrComponents()
    {
        var local = Path.Combine(AppDirectory, "tessdata");
        TessdataDirectory = local;
        if (!File.Exists(Path.Combine(AppDirectory, "portable-components.enabled")))
            return;

        var applications = Candidates().Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
        existingWorker = FindExistingWorker(applications);
        TessdataDirectory = FindTessdata(local, applications) ?? local;
    }

    internal string? RuntimeDirectory => existingWorker is { } worker ? Path.GetDirectoryName(worker.Python) : null;
    internal string TessdataDirectory { get; }
    internal (string Python, string Worker, string? ModelCache)? ExistingWorker => existingWorker;

    private static (string Python, string Worker, string? ModelCache)? FindExistingWorker(string[] applications)
    {
        var catalog = PortableComponentCatalog.Read<PortableComponentCatalog.GpuCatalog>("portable-gpu-artifacts.json");
        var configuredCache = AbsoluteDirectory(Environment.GetEnvironmentVariable("PADDLE_PDX_CACHE_HOME"));
        var runtimes = applications.Select(app => Path.Combine(app, "candidate-detector"))
            .Concat(ExternalPythonDirectories()).Distinct(StringComparer.OrdinalIgnoreCase);

        foreach (var runtime in runtimes)
        {
            try
            {
                var executable = Path.Combine(runtime, "python.exe");
                if (!File.Exists(executable))
                    executable = Path.Combine(runtime, "Scripts", "python.exe");
                if (!File.Exists(executable) || !HasCompatiblePythonAndPackages(runtime, executable))
                    continue;

                var cache = new[] { Path.Combine(runtime, "paddlex-cache"), configuredCache,
                    Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".paddlex") }
                    .FirstOrDefault(candidate => candidate is not null && ModelMatches(candidate, catalog));
                if (cache is not null)
                    return (executable, Worker, cache);
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Inaccessible installations are not available for reuse.
            }
        }

        return null;
    }

    private static IEnumerable<string> ExternalPythonDirectories()
    {
        foreach (var name in new[] { "GAME_TRANSLATOR_GPU_RUNTIME", "VIRTUAL_ENV", "CONDA_PREFIX" })
            if (AbsoluteDirectory(Environment.GetEnvironmentVariable(name)) is { } directory)
                yield return directory;

        foreach (var path in PathDirectories())
        {
            yield return path;
            if (string.Equals(Path.GetFileName(path), "Scripts", StringComparison.OrdinalIgnoreCase)
                && Path.GetDirectoryName(path) is { } parent && File.Exists(Path.Combine(parent, "pyvenv.cfg")))
                yield return parent;
        }
    }

    private static IEnumerable<string> PathDirectories() =>
        (Environment.GetEnvironmentVariable("PATH") ?? string.Empty)
            .Split(Path.PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(AbsoluteDirectory).OfType<string>();

    private static string? AbsoluteDirectory(string? value)
    {
        var path = value?.Trim().Trim('"');
        return !string.IsNullOrEmpty(path) && Path.IsPathFullyQualified(path) && Directory.Exists(path)
            ? Path.GetFullPath(path) : null;
    }

    private static bool HasCompatiblePythonAndPackages(string runtime, string python)
    {
        var version = FileVersionInfo.GetVersionInfo(python).ProductVersion?.Split(' ').FirstOrDefault();
        if (!Version.TryParse(version, out var pythonVersion) || pythonVersion.Major != 3 || pythonVersion.Minor != 12)
            return false;

        var packages = Path.Combine(runtime, "Lib", "site-packages");
        return File.Exists(Path.Combine(packages, "paddlepaddle_gpu-3.2.1.dist-info", "METADATA"))
            && File.Exists(Path.Combine(packages, "paddleocr-3.7.0.dist-info", "METADATA"))
            && File.Exists(Path.Combine(packages, "paddlex-3.7.2.dist-info", "METADATA"));
    }

    private static bool ModelMatches(string cache, PortableComponentCatalog.GpuCatalog catalog)
    {
        var model = Path.Combine(cache, "official_models", "PP-OCRv6_medium_det");
        return catalog.Model.All(artifact => Matches(Path.Combine(model, artifact.File), artifact));
    }

    private static string? FindTessdata(string local, string[] applications)
    {
        var programFiles = Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);
        var configured = AbsoluteDirectory(Environment.GetEnvironmentVariable("TESSDATA_PREFIX"));
        var directories = new[] { local, configured, configured is null ? null : Path.Combine(configured, "tessdata") }
            .Concat(applications.Select(app => Path.Combine(app, "tessdata")))
            .Append(Path.Combine(programFiles, "Tesseract-OCR", "tessdata"))
            .Concat(PathDirectories().Where(path => File.Exists(Path.Combine(path, "tesseract.exe")))
                .Select(path => Path.Combine(path, "tessdata")))
            .OfType<string>().Distinct(StringComparer.OrdinalIgnoreCase);
        var models = PortableComponentCatalog.Read<PortableArtifact[]>("portable-tesseract-artifacts.json");

        foreach (var directory in directories.Where(Directory.Exists))
        {
            try
            {
                if (HasUsableTessdata(directory, models))
                    return directory;
            }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
            {
                // Keep looking if the data directory cannot be read.
            }
        }

        return null;
    }

    private static bool HasUsableTessdata(string directory, PortableArtifact[] models)
    {
        foreach (var model in models.OrderByDescending(item => item.File == "eng.traineddata"))
        {
            var path = Path.Combine(directory, model.File);
            if (!File.Exists(path))
                continue;
            if (Matches(path, model))
                return true;

            // Standalone Tesseract can use compatible tessdata_best or other model builds.
            try
            {
                using var engine = new TesseractOCR.Engine(directory, Path.GetFileNameWithoutExtension(model.File),
                    TesseractOCR.Enums.EngineMode.Default);
                return true;
            }
            catch (Exception exception) when (exception is TesseractOCR.Exceptions.TesseractException
                or DllNotFoundException or BadImageFormatException or TypeInitializationException)
            {
                // This model cannot be used by our native recognizer.
            }
        }

        return false;
    }

    private static bool Matches(string path, PortableArtifact artifact)
    {
        var file = new FileInfo(path);
        if (!file.Exists || file.Length != artifact.Bytes)
            return false;
        using var stream = file.OpenRead();
        return Convert.ToHexString(SHA256.HashData(stream)).Equals(artifact.Sha256, StringComparison.OrdinalIgnoreCase);
    }

    private static IEnumerable<string> Candidates()
    {
        foreach (var process in Process.GetProcessesByName("GameTranslator.UI"))
        {
            using (process)
            {
                string? directory = null;
                try { directory = Path.GetDirectoryName(process.MainModule?.FileName); }
                catch (Exception exception) when (exception is System.ComponentModel.Win32Exception or InvalidOperationException) { }
                if (directory is not null)
                    yield return directory;
            }
        }

        var local = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "GameTranslator");
        if (Directory.Exists(local))
        {
            string[] installed;
            try { installed = Directory.GetDirectories(local, "app-*"); }
            catch (Exception exception) when (exception is IOException or UnauthorizedAccessException) { installed = []; }
            foreach (var directory in installed.OrderByDescending(Path.GetFileName))
                yield return directory;
        }

        yield return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "GameTranslator");
        for (var ancestor = new DirectoryInfo(AppDirectory); ancestor is not null; ancestor = ancestor.Parent)
        {
            if (string.Equals(ancestor.Name, "artifacts", StringComparison.OrdinalIgnoreCase))
            {
                yield return Path.Combine(ancestor.FullName, "releases", "current", "app");
                break;
            }
        }
    }
}
