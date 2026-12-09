using System.Diagnostics;
using System.Globalization;
using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text.Json;
using GameTranslator.Application.Ocr;
using GameTranslator.Application.Translation;

namespace GameTranslator.Infrastructure.Translation;

internal sealed class OfflineModelSession(OfflineComputeSettings? compute = null) : IDisposable
{
    private readonly SemaphoreSlim gate = new(1, 1);
    private readonly HttpClient client = new(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false });
    private readonly CancellationTokenSource lifetime = new();
    private int disposed;
    private Process? process;
    private Uri? endpoint;

    internal OfflineComputeSettings Compute { get; } = compute ?? new();
    private long nextGpuCheck;
    private OfflineComputeMode loadedMode;
    private string? loadedModel;

    internal void Remove(OfflineModelComponent component)
    {
        if (!gate.Wait(0)) throw new InvalidOperationException("Offline translator is busy.");
        try
        {
            if (loadedModel == component.Model) StopServer();
            component.Remove();
        }
        finally { gate.Release(); }
    }

    public async Task<TranslateResponse> TranslateAsync(OfflineModelComponent component, TranslateRequest request, CancellationToken cancellationToken = default)
    {
        using var linked = CancellationTokenSource.CreateLinkedTokenSource(lifetime.Token, cancellationToken);
        cancellationToken = linked.Token;
        await gate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var providerId = component.ProviderId;
            if (!component.IsInstalled)
                throw new TranslatorProviderException(providerId, TranslatorProviderFailureKind.Configuration,
                    $"Install the {providerId} offline translation component first.");
            if (component.IsGemma && request.SourceLanguage.Equals("auto", StringComparison.OrdinalIgnoreCase))
                throw new TranslatorProviderException(providerId, TranslatorProviderFailureKind.Configuration,
                    "OCR could not determine the source language. Select it manually for TranslateGemma.");
            await EnsureServerAsync(component, cancellationToken).ConfigureAwait(false);
            var target = CultureInfo.GetCultureInfo(request.TargetLanguage).EnglishName;
            var results = new List<string>();
            foreach (var text in request.Texts)
            {
                using var response = component.IsGemma
                    ? await RequestGemmaAsync(request.SourceLanguage, target, text, cancellationToken).ConfigureAwait(false)
                    : await client.PostAsJsonAsync(new Uri(endpoint!, "v1/chat/completions"), new
                    {
                        messages = new[] { new { role = "user", content = $"Translate the following segment into {target}, without additional explanation.\n\n{text}" } },
                        temperature = 0.0, max_tokens = 1024
                    }, cancellationToken).ConfigureAwait(false);
                response.EnsureSuccessStatusCode();
                using var json = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(cancellationToken).ConfigureAwait(false));
                var choice = component.IsGemma ? json.RootElement : json.RootElement.GetProperty("choices")[0];
                var result = (component.IsGemma ? choice : choice.GetProperty("message")).GetProperty("content").GetString()?.Trim();
                bool complete = component.IsGemma ? choice.GetProperty("stop_type").GetString() is "word" or "eos" : choice.GetProperty("finish_reason").GetString() == "stop";
                if (string.IsNullOrEmpty(result) || !complete)
                    throw new TranslatorProviderException(providerId, TranslatorProviderFailureKind.UnsupportedResponse,
                        $"{providerId} returned an incomplete translation.");
                results.Add(result);
            }
            return new(results, DateTimeOffset.UtcNow, providerId);
        }
        finally { gate.Release(); }
    }

    private Task<HttpResponseMessage> RequestGemmaAsync(string sourceCode, string target, string text, CancellationToken token)
    {
        var source = CultureInfo.GetCultureInfo(sourceCode).EnglishName;
        var prompt = $"<start_of_turn>user\nTranslate the following text from {source} into {target}. Reply with ONLY the translation.\n\nText:\n{text}<end_of_turn>\n<start_of_turn>model\n";
        return client.PostAsJsonAsync(new Uri(endpoint!, "completion"), new
        {
            prompt, temperature = 0.0, n_predict = 1024, stop = new[] { "<end_of_turn>" }
        }, token);
    }

    private async Task EnsureServerAsync(OfflineModelComponent component, CancellationToken token)
    {
        var mode = Compute.Mode;
        bool reuse = process is { HasExited: false } && loadedModel == component.Model && loadedMode == mode;
        if (reuse && (mode != OfflineComputeMode.Auto || Compute.Device != "CPU" || Environment.TickCount64 < nextGpuCheck)) return;
        // Release the previous model before measuring the budget for a new one.
        if (!reuse) StopServer();
        OfflineGpuDevice? gpu = null;
        if (mode != OfflineComputeMode.CPU)
        {
            try { gpu = await OfflineGpuDevice.FindAsync(component, token).ConfigureAwait(false); }
            catch (Exception ex) when (mode == OfflineComputeMode.Auto && ex is System.ComponentModel.Win32Exception or IOException or InvalidOperationException) { }
            if (gpu is null && mode == OfflineComputeMode.GPU)
                throw new TranslatorProviderException(component.ProviderId, TranslatorProviderFailureKind.Configuration,
                    "No compatible Vulkan GPU with enough free memory. Choose Auto or CPU, or install the GPU backend.");
        }

        nextGpuCheck = Environment.TickCount64 + 60_000;
        if (reuse && gpu is null) return;
        if (reuse) StopServer();
        try { await StartServerAsync(component, gpu, token).ConfigureAwait(false); }
        catch (Exception ex) when (mode == OfflineComputeMode.Auto && gpu is not null && !token.IsCancellationRequested
            && ex is InvalidOperationException or OperationCanceledException or System.ComponentModel.Win32Exception)
        {
            StopServer();
            gpu = null;
            await StartServerAsync(component, null, token).ConfigureAwait(false);
        }
        loadedMode = mode;
        Compute.Device = gpu is null ? "CPU" : $"GPU · {gpu.Name}";
    }

    private async Task StartServerAsync(OfflineModelComponent component, OfflineGpuDevice? gpu, CancellationToken token)
    {
        using var listener = new TcpListener(IPAddress.Loopback, 0);
        listener.Start();
        var port = ((IPEndPoint)listener.LocalEndpoint).Port;
        listener.Stop();

        var key = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", key);
        endpoint = new Uri($"http://127.0.0.1:{port}/");
        var start = new ProcessStartInfo(component.Server)
        {
            WorkingDirectory = component.Runtime, UseShellExecute = false, CreateNoWindow = true
        };
        foreach (var arg in new[] { "-m", component.Model, "--host", "127.0.0.1", "--port", port.ToString(CultureInfo.InvariantCulture),
                     "--device", gpu?.Id ?? "none", "-ngl", gpu is null ? "0" : "all", "--fit", "off",
                     "--offline", "--log-disable", "--api-key", key, "-c", "4096", "-np", "1" })
            start.ArgumentList.Add(arg);
        // Keep local storage and HTTP routing independent of the user's LLM configuration.
        foreach (var name in start.Environment.Keys.Where(k => k.StartsWith("LLAMA_ARG_", StringComparison.OrdinalIgnoreCase)).ToArray())
            start.Environment.Remove(name);
        process = Process.Start(start) ?? throw new InvalidOperationException("Cannot start local translator.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromMinutes(2));
        try
        {
            while (!process.HasExited)
            {
                try
                {
                    using var health = await client.GetAsync(new Uri(endpoint, "health"), deadline.Token).ConfigureAwait(false);
                    if (health.IsSuccessStatusCode && !process.HasExited)
                    {
                        loadedModel = component.Model;
                        return;
                    }
                }
                catch (HttpRequestException) { }
                await Task.Delay(150, deadline.Token).ConfigureAwait(false);
            }
            throw new InvalidOperationException($"{component.ProviderId} stopped during startup (exit {process.ExitCode}).");
        }
        catch
        {
            StopServer();
            throw;
        }
    }

    private void StopServer()
    {
        if (process is null) return;
        if (!process.HasExited)
        {
            process.Kill(entireProcessTree: true);
            process.WaitForExit();
        }
        process.Dispose();
        process = null;
        Compute.Device = string.Empty;
    }

    public void Dispose()
    {
        if (Interlocked.Exchange(ref disposed, 1) != 0) return;
        lifetime.Cancel();
        gate.Wait();
        try
        {
            StopServer();
            client.Dispose();
            lifetime.Dispose();
        }
        finally { gate.Release(); }
    }
}
