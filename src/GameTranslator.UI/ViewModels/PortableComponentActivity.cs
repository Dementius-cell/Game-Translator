using System.Diagnostics;
using System.Windows.Threading;
using GameTranslator.Application.Ocr;
using GameTranslator.UI.Localization;

namespace GameTranslator.UI.ViewModels;

public sealed class PortableComponentActivity : ObservableObject, IProgress<OcrComponentProgress>
{
    private readonly DispatcherTimer timer = new() { Interval = TimeSpan.FromMilliseconds(250) };
    private readonly Stopwatch elapsed = new();
    private readonly PortableTransferEstimate estimate = new();
    private OcrComponentProgress? latest;
    private bool active;
    private bool cancelling;
    private bool indeterminate = true;
    private double percent;
    private string stage = string.Empty;
    private string details = string.Empty;

    public PortableComponentActivity() => timer.Tick += (_, _) => Refresh();

    public bool Active { get => active; private set => SetProperty(ref active, value); }
    public bool Indeterminate { get => indeterminate; private set => SetProperty(ref indeterminate, value); }
    public double Percent { get => percent; private set => SetProperty(ref percent, value); }
    public string Stage { get => stage; private set => SetProperty(ref stage, value); }
    public string Details { get => details; private set => SetProperty(ref details, value); }

    internal void Start()
    {
        Volatile.Write(ref latest, null);
        estimate.Reset();
        cancelling = false;
        elapsed.Restart();
        Active = true;
        Refresh();
        timer.Start();
    }

    internal void RequestCancellation()
    {
        cancelling = true;
        Refresh();
    }

    internal void Stop()
    {
        timer.Stop();
        elapsed.Stop();
        Active = false;
    }

    void IProgress<OcrComponentProgress>.Report(OcrComponentProgress value) =>
        Volatile.Write(ref latest, value);

    private void Refresh()
    {
        var item = Volatile.Read(ref latest);
        var now = elapsed.Elapsed;
        var time = string.Format(UiText.Get("PortableProgressElapsed"), FormatTime(now));
        Indeterminate = cancelling || item is not { Stage: OcrComponentStage.Downloading, TotalBytes: > 0 };
        Percent = item is { TotalBytes: > 0 }
            ? Math.Clamp(100d * item.DownloadedBytes / item.TotalBytes, 0, 100)
            : 0;

        if (cancelling || item is null)
        {
            Stage = UiText.Get(cancelling ? "PortableProgressCancelling" : "PortableProgressPreparing");
            Details = time;
            return;
        }

        estimate.Observe(now, item);
        Stage = item.Stage switch
        {
            OcrComponentStage.Downloading => string.Format(UiText.Get("PortableProgressDownloadFile"), item.File),
            OcrComponentStage.Verifying => string.Format(UiText.Get("PortableProgressVerifyFile"), item.File),
            OcrComponentStage.Installing => string.Format(UiText.Get("PortableProgressInstallFile"), item.File),
            OcrComponentStage.LoadingLibraries => UiText.Get("PortableProgressLibraries"),
            OcrComponentStage.LoadingModel => UiText.Get("PortableProgressModel"),
            _ => UiText.Get("PortableCheckingRuntime"),
        };

        if (Indeterminate)
        {
            Details = time;
            return;
        }

        var speed = estimate.BytesPerSecond(now);
        var timing = speed is not double bytesPerSecond
            ? UiText.Get(estimate.IsWaiting(now) ? "PortableProgressWaiting" : "PortableProgressEstimating")
            : bytesPerSecond < 1024 * 1024
                ? string.Format(UiText.Get("PortableProgressSpeedKiB"), (bytesPerSecond / 1024).ToString("N1"))
                : string.Format(UiText.Get("PortableProgressSpeed"), (bytesPerSecond / (1024d * 1024)).ToString("N1"));
        if (speed is > 0 && item.DownloadedBytes < item.TotalBytes)
        {
            var seconds = (item.TotalBytes - item.DownloadedBytes) / speed.Value;
            if (seconds <= TimeSpan.FromDays(7).TotalSeconds)
                timing += " · " + string.Format(UiText.Get("PortableProgressRemaining"), FormatTime(TimeSpan.FromSeconds(Math.Ceiling(seconds))));
        }

        var volume = string.Format(UiText.Get("PortableProgressVolume"), FormatSize(item.DownloadedBytes), FormatSize(item.TotalBytes));
        Details = string.Join(" · ", volume, timing, time);
    }

    internal static string FormatSize(long bytes) => bytes >= 1024L * 1024 * 1024
        ? $"{bytes / (1024d * 1024 * 1024):N2} {UiText.Get("PortableGiB")}"
        : $"{bytes / (1024d * 1024):N1} {UiText.Get("PortableMiB")}";

    private static string FormatTime(TimeSpan time) =>
        $"{(int)time.TotalHours:00}:{time.Minutes:00}:{time.Seconds:00}";
}

internal sealed class PortableTransferEstimate
{
    private static readonly TimeSpan IdleThreshold = TimeSpan.FromSeconds(4);
    private string? file;
    private long bytes;
    private TimeSpan lastSample;
    private double? rate;

    internal void Reset()
    {
        file = null;
        rate = null;
    }

    internal void Observe(TimeSpan now, OcrComponentProgress progress)
    {
        if (progress.Stage != OcrComponentStage.Downloading)
        {
            Reset();
            return;
        }

        if (file != progress.File || progress.DownloadedBytes < bytes)
        {
            file = progress.File;
            bytes = progress.DownloadedBytes;
            lastSample = now;
            rate = null;
            return;
        }

        if (progress.DownloadedBytes == bytes || now <= lastSample)
            return;

        var sample = (progress.DownloadedBytes - bytes) / (now - lastSample).TotalSeconds;
        rate = rate is { } previous && !IsWaiting(now) ? previous * .65 + sample * .35 : sample;
        bytes = progress.DownloadedBytes;
        lastSample = now;
    }

    internal bool IsWaiting(TimeSpan now) => file is not null && now - lastSample >= IdleThreshold;
    internal double? BytesPerSecond(TimeSpan now) => IsWaiting(now) ? null : rate;
}
