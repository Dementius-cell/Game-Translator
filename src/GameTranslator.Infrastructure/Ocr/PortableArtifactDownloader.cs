using System.Buffers;
using System.Security.Cryptography;

namespace GameTranslator.Infrastructure.Ocr;

internal sealed record PortableArtifact(string File, long Bytes, string Sha256, Uri[] Urls);

internal sealed class PortableArtifactDownloader(HttpClient httpClient)
{
    public async Task DownloadAsync(
        PortableArtifact artifact, string destination, CancellationToken cancellationToken,
        Action<long>? progress = null)
    {
        var failures = new List<string>();
        foreach (var url in artifact.Urls)
        {
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Invoke(0);
            try
            {
                await DownloadFromAsync(artifact, url, destination, cancellationToken, progress);
                return;
            }
            catch (HttpRequestException exception)
            {
                failures.Add(exception.StatusCode is { } status
                    ? $"{url.Host} (HTTP {(int)status})" : $"{url.Host} (network unavailable)");
            }
            catch (InvalidDataException exception)
            {
                failures.Add($"{url.Host} ({exception.Message})");
            }
            catch (OperationCanceledException) when (!cancellationToken.IsCancellationRequested)
            {
                failures.Add($"{url.Host} (connection timed out)");
            }

            File.Delete(destination);
        }

        throw new InvalidOperationException($"Could not download {artifact.File}. {string.Join(", ", failures)}. Check the connection and try again.");
    }

    private async Task DownloadFromAsync(
        PortableArtifact artifact, Uri url, string destination, CancellationToken cancellationToken,
        Action<long>? progress)
    {
        using var response = await httpClient.GetAsync(url, HttpCompletionOption.ResponseHeadersRead, cancellationToken);
        response.EnsureSuccessStatusCode();
        if (response.Content.Headers.ContentLength is long length && length != artifact.Bytes)
            throw new InvalidDataException("unexpected download size");

        await using var source = await response.Content.ReadAsStreamAsync(cancellationToken);
        await using var output = new FileStream(destination, FileMode.CreateNew, FileAccess.Write, FileShare.None, 65536, useAsync: true);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = ArrayPool<byte>.Shared.Rent(65536);
        try
        {
            long downloaded = 0;
            while (true)
            {
                var count = await ReadChunkAsync(source, buffer, cancellationToken);
                if (count == 0)
                    break;
                downloaded += count;
                if (downloaded > artifact.Bytes)
                    throw new InvalidDataException("unexpected download size");
                hash.AppendData(buffer, 0, count);
                await output.WriteAsync(buffer.AsMemory(0, count), cancellationToken);
                progress?.Invoke(downloaded);
            }

            if (downloaded != artifact.Bytes)
                throw new InvalidDataException("incomplete download");
            if (!Convert.ToHexString(hash.GetHashAndReset()).Equals(artifact.Sha256, StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("SHA-256 verification failed");
        }
        finally
        {
            ArrayPool<byte>.Shared.Return(buffer);
        }
    }

    private static async Task<int> ReadChunkAsync(Stream source, byte[] buffer, CancellationToken cancellationToken)
    {
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
        timeout.CancelAfter(TimeSpan.FromSeconds(30));
        try
        {
            return await source.ReadAsync(buffer, timeout.Token);
        }
        catch (IOException exception)
        {
            throw new HttpRequestException("The connection was interrupted.", exception);
        }
    }

    public static void CheckFreeSpace(string directory, long requiredBytes)
    {
        var volume = Path.GetPathRoot(Path.GetFullPath(directory))!;
        var available = new DriveInfo(volume).AvailableFreeSpace;
        if (available < requiredBytes)
            throw new IOException($"Drive {volume} needs {FormatSize(requiredBytes)} free; {FormatSize(available)} is available. Free space or choose another drive.");
    }

    internal static string FormatSize(long bytes) => bytes >= 1024L * 1024 * 1024
        ? $"{bytes / (1024d * 1024 * 1024):N2} GiB"
        : $"{bytes / (1024d * 1024):N1} MiB";
}
