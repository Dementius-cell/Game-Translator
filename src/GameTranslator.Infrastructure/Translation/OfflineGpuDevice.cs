using System.Diagnostics;
using System.Globalization;
using System.Text.RegularExpressions;

namespace GameTranslator.Infrastructure.Translation;

internal sealed partial record OfflineGpuDevice(string Id, string Name, long FreeMiB)
{
    // At 4096 tokens reserve space for KV, compute buffers, and concurrent game allocations.
    internal static long RequiredMiB(long weightBytes) => (weightBytes + 1048575) / 1048576 + 1024;

    [GeneratedRegex(@"^\s*(Vulkan\d+): (.+?) \((\d+) MiB, (\d+) MiB free\)\s*$", RegexOptions.Multiline)]
    private static partial Regex DeviceLine();

    internal static OfflineGpuDevice? Select(string listing, long weightBytes) =>
        DeviceLine().Matches(listing).Select(m => new OfflineGpuDevice(m.Groups[1].Value, m.Groups[2].Value,
            long.Parse(m.Groups[4].Value, CultureInfo.InvariantCulture)))
        .Where(d => d.FreeMiB >= RequiredMiB(weightBytes) && !d.Name.Contains("llvmpipe", StringComparison.OrdinalIgnoreCase)
            && !d.Name.Contains("SwiftShader", StringComparison.OrdinalIgnoreCase))
        .OrderByDescending(d => d.FreeMiB).FirstOrDefault();

    internal static async Task<OfflineGpuDevice?> FindAsync(OfflineModelComponent model, CancellationToken token)
    {
        if (!model.HasGpuBackend) return null;
        var start = new ProcessStartInfo(model.Server, "--list-devices")
        {
            WorkingDirectory = model.Runtime, UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true
        };
        using var probe = Process.Start(start) ?? throw new InvalidOperationException("Cannot query Vulkan devices.");
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(token);
        deadline.CancelAfter(TimeSpan.FromSeconds(10));
        try
        {
            var stdout = probe.StandardOutput.ReadToEndAsync(deadline.Token);
            var stderr = probe.StandardError.ReadToEndAsync(deadline.Token);
            await probe.WaitForExitAsync(deadline.Token).ConfigureAwait(false);
            var output = await Task.WhenAll(stdout, stderr).ConfigureAwait(false);
            return probe.ExitCode == 0 ? Select(string.Join("\n", output), new FileInfo(model.Model).Length) : null;
        }
        catch (OperationCanceledException) when (!token.IsCancellationRequested) { return null; }
        finally
        {
            if (!probe.HasExited) probe.Kill(entireProcessTree: true);
        }
    }
}
