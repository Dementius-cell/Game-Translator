using GameTranslator.Application.Capture;
using GameTranslator.Application.Ocr;
using GameTranslator.Application.Pipeline;
using GameTranslator.Application.Translation;
using GameTranslator.Domain.Profiles;

namespace GameTranslator.Tests.Application;

public sealed partial class TranslationPipelineServiceTests
{
    [Theory]
    [InlineData("Mode 10", 0)]
    [InlineData("Mode 18", 0)]
    [InlineData("Mode 10.", 0)]
    [InlineData("Mode 10", 2500)]
    public async Task LiveMenu_OcrRecoveryPublishesOnlyFreshConfirmedText(string nextText, int gapMs)
    {
        var clock = new ManualTimeProvider(FrameTime);
        var text = "Mode 10";
        var failOcr = false;
        var engine = new FakeOcrEngine
        {
            EngineId = OcrSettings.TesseractEngineId,
            FailureFactory = _ => failOcr ? new OcrEngineException("Synthetic OCR failure") : null,
            BlocksFactory = _ => [new OcrTextBlock(text, new(4, 4, 65, 15))],
        };
        var capture = new FakeCaptureFrameSource();
        var overlay = new FakeOverlayService { IsExcludedFromCapture = true };
        var translator = new FakeTranslatorProvider("Google");
        using var session = CreateMenuRecoverySession(capture, engine, translator, overlay, clock, 1);

        Task<LiveTranslationPipelineUpdate> Step() => AdvanceMenuFrameAsync(session, capture, clock);

        for (var i = 0; i < 5; i++) await Step();
        Assert.Equal("Translated Mode 10", Assert.Single(overlay.CurrentSnapshot!.TextItems).Text);

        failOcr = true;
        var failure = await Step();
        Assert.Equal(TranslationPipelineStage.Ocr, Assert.Single(failure.BatchResult.ZoneFailures).Stage);
        Assert.Empty(overlay.CurrentSnapshot.TextItems);
        var firstRecoverySnapshot = overlay.Snapshots.Count;

        failOcr = false;
        // Replaying the same source cannot clear the recognition error.
        await session.RefreshAsync();
        var duplicate = await session.PublishCompletedWorkAsync();
        Assert.Equal(TranslationPipelineStage.Ocr, Assert.Single(duplicate.BatchResult.ZoneFailures).Stage);
        Assert.Empty(overlay.CurrentSnapshot.TextItems);

        text = nextText;
        clock.Advance(TimeSpan.FromMilliseconds(gapMs));
        var first = await Step();
        Assert.Empty(first.BatchResult.ZoneFailures);
        if (nextText != "Mode 10" || gapMs > 0) Assert.Empty(overlay.CurrentSnapshot.TextItems);

        await Step();
        Assert.Equal("Translated " + nextText, Assert.Single(overlay.CurrentSnapshot.TextItems).Text);
        Assert.All(overlay.Snapshots.Skip(firstRecoverySnapshot).SelectMany(s => s.TextItems),
            item => Assert.Equal("Translated " + nextText, item.Text));
        Assert.Equal(nextText == "Mode 10" ? 1 : 2, translator.CallCount);
    }

    [Theory]
    [InlineData(TranslatorProviderFailureKind.Throttled)]
    [InlineData(TranslatorProviderFailureKind.Unknown)]
    public async Task LiveMenu_OcrRecoveryPreservesProviderRetryPolicy(TranslatorProviderFailureKind kind)
    {
        var clock = new ManualTimeProvider(FrameTime);
        var failOcr = false;
        var engine = new FakeOcrEngine
        {
            EngineId = OcrSettings.TesseractEngineId,
            FailureFactory = _ => failOcr ? new OcrEngineException("Synthetic OCR failure") : null,
            BlocksFactory = _ => [new OcrTextBlock("Mode 10", new(4, 4, 65, 15))],
        };
        var capture = new FakeCaptureFrameSource();
        var overlay = new FakeOverlayService { IsExcludedFromCapture = true };
        var failTranslation = true;
        var retryAt = FrameTime.AddSeconds(12);
        var translator = new FakeTranslatorProvider("Google", translateAsync: (request, _) => failTranslation
            ? Task.FromException<TranslateResponse>(new TranslatorProviderException("Google", kind,
                "Synthetic provider failure", nextRetryAt: retryAt))
            : Task.FromResult(new TranslateResponse(request.Texts.Select(t => "Translated " + t), TranslatedAt, "Google")));
        using var session = CreateMenuRecoverySession(capture, engine, translator, overlay, clock, 1);

        Task<LiveTranslationPipelineUpdate> Step() => AdvanceMenuFrameAsync(session, capture, clock);

        for (var i = 0; i < 5; i++) await Step();
        Assert.Equal(1, translator.CallCount);
        failTranslation = false;
        failOcr = true;
        Assert.Equal(TranslationPipelineStage.Ocr, Assert.Single((await Step()).BatchResult.ZoneFailures).Stage);
        failOcr = false;
        while (clock.GetUtcNow().AddMilliseconds(500) < retryAt)
        {
            Assert.Equal(TranslationPipelineStage.Translation, Assert.Single((await Step()).BatchResult.ZoneFailures).Stage);
            Assert.Equal(1, translator.CallCount);
        }
        await Step();
        Assert.Equal(kind == TranslatorProviderFailureKind.Throttled ? 2 : 1, translator.CallCount);
        Assert.Equal(kind == TranslatorProviderFailureKind.Throttled, overlay.CurrentSnapshot?.TextItems.Count == 1);
    }

    [Theory]
    [InlineData(true, false)]
    [InlineData(false, false)]
    [InlineData(true, true)]
    [InlineData(false, true)]
    public async Task LiveMenu_CaptureLossWhileNextZoneIsPending(bool protectedOverlay, bool stop)
    {
        var clock = new ManualTimeProvider(FrameTime);
        var loseFirst = false;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var secondStarted = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);
        var capture = new FakeCaptureFrameSource
        {
            FailureFactory = (region, _) => loseFirst && region.X == 0 ? new CaptureFrameSourceException("Synthetic loss") : null,
            CaptureGateForRegion = region =>
            {
                if (!loseFirst || region.X == 0) return null;
                secondStarted.TrySetResult();
                return gate.Task;
            },
        };
        var engine = new FakeOcrEngine
        {
            EngineId = OcrSettings.TesseractEngineId,
            BlocksFactory = r => [new OcrTextBlock(r.Frame.Region.X < 400 ? "First" : "Second", new(4, 4, 65, 15))],
        };
        var overlay = new FakeOverlayService { IsExcludedFromCapture = protectedOverlay };
        using var session = CreateMenuRecoverySession(capture, engine, new FakeTranslatorProvider("Google"), overlay, clock, 2);
        for (var i = 0; i < 5; i++)
        {
            clock.Advance(TimeSpan.FromMilliseconds(500));
            await session.RefreshAsync();
            await session.PublishCompletedWorkAsync();
        }
        Assert.Equal(2, overlay.CurrentSnapshot!.TextItems.Count);
        loseFirst = true;
        var refresh = session.RefreshAsync();
        try
        {
            await secondStarted.Task.WaitAsync(TimeSpan.FromSeconds(2));
            Assert.Equal(protectedOverlay, overlay.IsVisible);
            if (protectedOverlay) Assert.Equal("Translated Second", Assert.Single(overlay.CurrentSnapshot.TextItems).Text);
            if (stop) session.Dispose();
        }
        finally
        {
            gate.TrySetResult();
        }

        if (stop)
        {
            await Assert.ThrowsAnyAsync<OperationCanceledException>(() => refresh);
            Assert.Equal(protectedOverlay, overlay.IsVisible);
            if (!protectedOverlay) return;
        }
        else
        {
            var update = await refresh;
            Assert.Contains(update.CandidateLifecycleEvents, e => e.Kind == LiveCandidateLifecycleEventKind.CaptureFailed);
            Assert.True(overlay.IsVisible);
        }
        Assert.Equal("Translated Second", Assert.Single(overlay.CurrentSnapshot.TextItems).Text);
    }

    private static async Task<LiveTranslationPipelineUpdate> AdvanceMenuFrameAsync(
        TranslationPipelineService.LiveTranslationSession session, FakeCaptureFrameSource capture, ManualTimeProvider clock)
    {
        clock.Advance(TimeSpan.FromMilliseconds(500));
        capture.SourceTimestampOverride = TimeSpan.FromTicks(clock.GetTimestamp());
        await session.RefreshAsync();
        return await session.PublishCompletedWorkAsync();
    }

    private static TranslationPipelineService.LiveTranslationSession CreateMenuRecoverySession(
        FakeCaptureFrameSource capture, FakeOcrEngine engine, FakeTranslatorProvider translator,
        FakeOverlayService overlay, ManualTimeProvider clock, int zoneCount)
    {
        var zones = Enumerable.Range(0, zoneCount).Select(i =>
            CreateZone($"zone-{i}", $"Menu {i}", new(i * 400, 0, 300, 120)) with { ContentLayoutMode = ContentLayoutMode.StaticMenu }).ToArray();
        var detector = new FakeCandidateDetector(_ => TextCandidateDetectionResult.Available("test",
            [new TextCandidate(new(40, 40, 110, 24), .99)]));
        var service = CreateService(capture, engine, translator, overlay, candidateDetector: detector, timeProvider: clock);
        var profile = CreateProfile(zones) with { OcrSettings = new OcrSettings { OrientationMode = OcrOrientationMode.Horizontal } };
        return service.CreateLiveSession(profile, new TranslationPipelineRunOptions(restorePreviousOverlayAfterCapture: true));
    }
}
