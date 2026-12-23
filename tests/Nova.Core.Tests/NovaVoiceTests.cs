using System;
using System.Collections.Generic;
using System.Threading;
using System.Threading.Tasks;
using Nova.Core.Modules;
using Nova.Core.Permissions;
using Nova.Core.Security;
using Nova.Core.Voice;
using Xunit;

namespace Nova.Core.Tests;

public sealed class NovaVoiceTests
{
    private sealed class FakeAudioRecorder : INovaAudioRecorder
    {
        public event Action<byte[]>? AudioChunkAvailable;
        public event Action<NovaMicOpenDiagnostic>? RecordingFailed;

        public NovaMicOpenDiagnostic OpenResult { get; set; } = NovaMicOpenDiagnostic.Ok();
        public int OpenCount { get; private set; }
        public int StopCount { get; private set; }
        public int DisposeCount { get; private set; }

        public NovaMicOpenDiagnostic Open(int sampleRate = 16000)
        {
            OpenCount++;
            return OpenResult;
        }

        public void EmitChunk(byte[] pcm) => AudioChunkAvailable?.Invoke(pcm);

        public void EmitFailure(NovaMicOpenDiagnostic diagnostic) => RecordingFailed?.Invoke(diagnostic);

        public void Stop() => StopCount++;

        public void Dispose()
        {
            DisposeCount++;
            Stop();
        }
    }

    private sealed class FakeAudioPlayer : INovaAudioPlayer
    {
        public bool IsPlaying { get; private set; }
        public event Action? PlaybackDrained;

        public bool OpenResult { get; set; } = true;
        public int OpenCount { get; private set; }
        public int CloseCount { get; private set; }
        public int DisposeCount { get; private set; }
        public List<byte[]> Enqueued { get; } = new();

        public bool Open(int sampleRate = 24000)
        {
            OpenCount++;
            return OpenResult;
        }

        public void Enqueue(byte[] pcmBytes)
        {
            IsPlaying = true;
            Enqueued.Add(pcmBytes);
        }

        public void Flush()
        {
            IsPlaying = false;
            PlaybackDrained?.Invoke();
        }

        public void Close()
        {
            CloseCount++;
            IsPlaying = false;
        }

        public void Dispose()
        {
            DisposeCount++;
            Close();
        }
    }

    [Fact]
    public async Task ToggleAsync_StartsTransitionsStopsAndSuppressesDuplicates()
    {
        var recorder = new FakeAudioRecorder();
        var player = new FakeAudioPlayer();
        int cleanupCount = 0;
        var states = new List<NovaVoiceState>();

        using var coordinator = new NovaVoiceSessionCoordinator(
            _ => Task.FromResult((true, (string?)null)),
            () => recorder,
            () => player,
            () => cleanupCount++);
        coordinator.StateChanged += (s, _) => states.Add(s);

        Assert.Equal(NovaVoiceState.Idle, coordinator.CurrentState);
        Assert.True(await coordinator.ToggleAsync());
        Assert.Equal(NovaVoiceState.Listening, coordinator.CurrentState);
        Assert.True(coordinator.IsActive);

        // Duplicate StartAsync while active must be ignored without reopening hardware
        Assert.False(await coordinator.StartAsync());
        Assert.Equal(1, recorder.OpenCount);
        Assert.Equal(1, player.OpenCount);

        coordinator.MarkThinking();
        coordinator.MarkSpeaking();
        coordinator.MarkListening();

        Assert.Equal(
            [
                NovaVoiceState.Connecting,
                NovaVoiceState.Listening,
                NovaVoiceState.Thinking,
                NovaVoiceState.Speaking,
                NovaVoiceState.Listening,
            ],
            states);

        // Second ToggleAsync stops active session and disposes audio handles
        Assert.False(await coordinator.ToggleAsync());
        Assert.Equal(NovaVoiceState.Disconnected, coordinator.CurrentState);
        Assert.False(coordinator.IsActive);
        Assert.Equal(1, recorder.DisposeCount);
        Assert.Equal(1, player.DisposeCount);
        Assert.True(cleanupCount >= 1);
    }

    [Theory]
    [InlineData(0, NovaVoiceDiagnostics.MmSysErrBadDeviceId, NovaMicFailureKind.NoDeviceInstalled)]
    [InlineData(1, NovaVoiceDiagnostics.MmSysErrAllocated, NovaMicFailureKind.DeviceUnavailable)]
    [InlineData(1, NovaVoiceDiagnostics.MmSysErrNotEnabled, NovaMicFailureKind.PermissionDenied)]
    [InlineData(1, NovaVoiceDiagnostics.WavErrBadFormat, NovaMicFailureKind.FormatNotSupported)]
    [InlineData(1, NovaVoiceDiagnostics.MmSysErrNoMem, NovaMicFailureKind.InitializationFailed)]
    public async Task StartAsync_MicFailure_NeverEntersListeningCleansUpAndAllowsRetry(
        int deviceCount,
        int mmResultCode,
        NovaMicFailureKind expectedKind)
    {
        var failureDiag = NovaVoiceDiagnostics.DiagnoseWaveInError(deviceCount, mmResultCode, "simulated");
        Assert.False(failureDiag.Succeeded);
        Assert.Equal(expectedKind, failureDiag.FailureKind);

        var failingRecorder = new FakeAudioRecorder { OpenResult = failureDiag };
        var retryRecorder = new FakeAudioRecorder { OpenResult = NovaMicOpenDiagnostic.Ok() };
        var player1 = new FakeAudioPlayer();
        var player2 = new FakeAudioPlayer();
        int attempt = 0;
        int cleanups = 0;
        var states = new List<NovaVoiceState>();
        var errors = new List<string>();

        using var coordinator = new NovaVoiceSessionCoordinator(
            _ => Task.FromResult((true, (string?)null)),
            () => attempt == 1 ? failingRecorder : retryRecorder,
            () => attempt == 1 ? player1 : player2,
            () => cleanups++);
        coordinator.StateChanged += (s, _) => states.Add(s);
        coordinator.ErrorOccurred += errors.Add;

        attempt = 1;
        bool firstStarted = await coordinator.StartAsync();
        Assert.False(firstStarted);
        Assert.DoesNotContain(NovaVoiceState.Listening, states);
        Assert.Equal(NovaVoiceState.Error, coordinator.CurrentState);
        Assert.Equal(expectedKind, coordinator.LastMicDiagnostic?.FailureKind);
        Assert.Single(errors);
        Assert.Equal(1, failingRecorder.DisposeCount);
        Assert.Equal(1, player1.DisposeCount);
        Assert.True(cleanups >= 1);

        // Retry after fixing microphone must succeed without restarting the app
        attempt = 2;
        bool secondStarted = await coordinator.StartAsync();
        Assert.True(secondStarted);
        Assert.Equal(NovaVoiceState.Listening, coordinator.CurrentState);
    }

    [Fact]
    public void DiagnoseWaveInError_PermissionDeniedHelperProducesActionableMessage()
    {
        var diag = NovaVoiceDiagnostics.CreatePermissionDeniedDiagnostic("Privacy policy");
        Assert.False(diag.Succeeded);
        Assert.Equal(NovaMicFailureKind.PermissionDenied, diag.FailureKind);
        Assert.Contains("Privacy & security > Microphone", diag.UserMessage);
    }

    [Fact]
    public async Task StartAsync_AudioOutputOpenFailure_CleansUpAndReturnsFalse()
    {
        var recorder = new FakeAudioRecorder();
        var player = new FakeAudioPlayer { OpenResult = false };
        int cleanups = 0;
        var states = new List<NovaVoiceState>();

        using var coordinator = new NovaVoiceSessionCoordinator(
            _ => Task.FromResult((true, (string?)null)),
            () => recorder,
            () => player,
            () => cleanups++);
        coordinator.StateChanged += (s, _) => states.Add(s);

        Assert.False(await coordinator.StartAsync());
        Assert.Equal(NovaVoiceState.Error, coordinator.CurrentState);
        Assert.DoesNotContain(NovaVoiceState.Listening, states);
        Assert.Equal(0, recorder.OpenCount);
        Assert.Equal(1, player.DisposeCount);
        Assert.True(cleanups >= 1);
    }

    [Fact]
    public async Task MidSessionMicDisconnect_TransitionsToErrorDisposesAndAllowsRetry()
    {
        var firstRecorder = new FakeAudioRecorder();
        var secondRecorder = new FakeAudioRecorder();
        var firstPlayer = new FakeAudioPlayer();
        var secondPlayer = new FakeAudioPlayer();
        int recorderIdx = 0;
        int playerIdx = 0;
        var errors = new List<string>();

        using var coordinator = new NovaVoiceSessionCoordinator(
            _ => Task.FromResult((true, (string?)null)),
            () => ++recorderIdx == 1 ? firstRecorder : secondRecorder,
            () => ++playerIdx == 1 ? firstPlayer : secondPlayer,
            () => { });
        coordinator.ErrorOccurred += errors.Add;

        Assert.True(await coordinator.StartAsync());
        Assert.Equal(NovaVoiceState.Listening, coordinator.CurrentState);

        var disconnectDiag = NovaVoiceDiagnostics.DiagnoseWaveInError(
            deviceCount: 0,
            mmResultCode: NovaVoiceDiagnostics.MmSysErrInvalHandle,
            nativeDetail: "WIM_CLOSE",
            wasStreaming: true);
        Assert.Equal(NovaMicFailureKind.DisconnectedDuringSession, disconnectDiag.FailureKind);

        firstRecorder.EmitFailure(disconnectDiag);

        Assert.Equal(NovaVoiceState.Error, coordinator.CurrentState);
        Assert.Single(errors);
        Assert.Equal(1, firstRecorder.DisposeCount);
        Assert.Equal(1, firstPlayer.DisposeCount);

        // Stale chunks emitted after disconnect must not propagate
        int chunkCount = 0;
        coordinator.MicAudioChunk += _ => chunkCount++;
        firstRecorder.EmitChunk([1, 2, 3, 4]);
        Assert.Equal(0, chunkCount);

        // Reconnect and retry succeeds
        Assert.True(await coordinator.StartAsync());
        Assert.Equal(NovaVoiceState.Listening, coordinator.CurrentState);
        secondRecorder.EmitChunk([5, 6, 7, 8]);
        Assert.Equal(1, chunkCount);
    }

    [Fact]
    public async Task CancelDuringConnecting_IgnoresStaleConnectAndDisposesSafely()
    {
        var connectGate = new TaskCompletionSource<(bool, string?)>(TaskCreationOptions.RunContinuationsAsynchronously);
        var recorder = new FakeAudioRecorder();
        var player = new FakeAudioPlayer();
        int cleanups = 0;
        var states = new List<NovaVoiceState>();

        using var coordinator = new NovaVoiceSessionCoordinator(
            _ => connectGate.Task,
            () => recorder,
            () => player,
            () => cleanups++);
        coordinator.StateChanged += (s, _) => states.Add(s);

        var startTask = coordinator.StartAsync();
        Assert.Equal(NovaVoiceState.Connecting, coordinator.CurrentState);

        coordinator.Stop("Cancelled by user");
        Assert.Equal(NovaVoiceState.Disconnected, coordinator.CurrentState);

        // Late completion from cancelled epoch must not open audio devices or flip state to Listening
        connectGate.SetResult((true, null));
        Assert.False(await startTask);
        Assert.Equal(NovaVoiceState.Disconnected, coordinator.CurrentState);
        Assert.Equal(0, recorder.OpenCount);
        Assert.Equal(0, player.OpenCount);
        Assert.DoesNotContain(NovaVoiceState.Listening, states);
        Assert.True(cleanups >= 1);
    }

    [Fact]
    public void StateTracker_RejectsStaleEpochTransitionsAfterStop()
    {
        var tracker = new NovaVoiceStateTracker();
        Assert.True(tracker.TryBeginConnect(out long epoch1));
        Assert.False(tracker.TryBeginConnect(out _));

        long epoch2 = tracker.AdvanceEpochAndSetState(NovaVoiceState.Disconnected, "Stopped");
        Assert.True(epoch2 > epoch1);
        Assert.False(tracker.TryTransition(epoch1, NovaVoiceState.Listening, "stale"));
        Assert.Equal(NovaVoiceState.Disconnected, tracker.CurrentState);

        Assert.True(tracker.TryBeginConnect(out long epoch3));
        Assert.True(tracker.TryTransition(epoch3, NovaVoiceState.Listening, "ok"));
        Assert.Equal(NovaVoiceState.Listening, tracker.CurrentState);
    }

    [Fact]
    public void CheckLaunchEligibility_HandlesGeminiKeyReuseNonGeminiAndDisabledModule()
    {
        var ready = NovaVoiceDiagnostics.CheckLaunchEligibility("Gemini", "AIza_TEST_KEY", liveVoiceEnabled: true);
        Assert.Equal(NovaVoiceLaunchEligibility.Ready, ready.Status);
        Assert.True(ready.CanStartImmediately);

        var nonGeminiWithKey = NovaVoiceDiagnostics.CheckLaunchEligibility("OpenAI", "AIza_SAVED_KEY", liveVoiceEnabled: true);
        Assert.Equal(NovaVoiceLaunchEligibility.NonGeminiWithSavedKey, nonGeminiWithKey.Status);
        Assert.False(nonGeminiWithKey.CanStartImmediately);
        Assert.Contains("OpenAI", nonGeminiWithKey.Message);
        Assert.Contains("Gemini", nonGeminiWithKey.SuggestedFallback);

        var nonGeminiNoKey = NovaVoiceDiagnostics.CheckLaunchEligibility("Anthropic", "", liveVoiceEnabled: true);
        Assert.Equal(NovaVoiceLaunchEligibility.MissingGeminiKey, nonGeminiNoKey.Status);
        Assert.False(nonGeminiNoKey.CanStartImmediately);

        var missingKey = NovaVoiceDiagnostics.CheckLaunchEligibility("Gemini", "   ", liveVoiceEnabled: true);
        Assert.Equal(NovaVoiceLaunchEligibility.MissingGeminiKey, missingKey.Status);
        Assert.False(missingKey.CanStartImmediately);

        var disabled = NovaVoiceDiagnostics.CheckLaunchEligibility("Gemini", "AIza_TEST_KEY", liveVoiceEnabled: false);
        Assert.Equal(NovaVoiceLaunchEligibility.LiveVoiceDisabled, disabled.Status);
        Assert.False(disabled.CanStartImmediately);
    }

    [Fact]
    public void VoiceToolSecurity_EnforcesModulePermissionLevel3AndHonestAuditStatus()
    {
        using var registry = new NovaModuleRegistry();
        var automation = new NovaModuleDescriptor(
            "voice_actions", "Voice Actions", "Optional", "Voice", false, true, ["desktop.control"], [], "NOVA");
        registry.Register(new DelegateNovaModule(automation));
        registry.StartEnabledModules();

        // Fail-closed: before permission is granted, L3 voice tool is denied
        bool grantedBefore = registry.HasRequiredPermission("voice_actions", "desktop.control");
        var deniedGate = NovaToolActionGate.Evaluate(
            "power_action",
            new Dictionary<string, string> { ["action"] = "shutdown" },
            modulePermissionGranted: grantedBefore,
            explicitUserApproved: true);
        Assert.False(deniedGate.Allowed);
        Assert.Equal("denied", deniedGate.AuditStatus);

        registry.GrantPermission("desktop.control");
        bool grantedAfter = registry.HasRequiredPermission("voice_actions", "desktop.control");

        // Without explicit Level-3 user approval, destructive voice tool stays blocked
        var awaitingApproval = NovaToolActionGate.Evaluate(
            "power_action",
            new Dictionary<string, string> { ["action"] = "restart" },
            modulePermissionGranted: grantedAfter,
            explicitUserApproved: false);
        Assert.False(awaitingApproval.Allowed);
        Assert.True(awaitingApproval.RequiresApproval);

        // Model-injected bypass flag is rejected even if explicitUserApproved is true
        var bypass = NovaToolActionGate.Evaluate(
            "close_app",
            new Dictionary<string, string> { ["name"] = "chrome", ["bypassConfirm"] = "true" },
            modulePermissionGranted: grantedAfter,
            explicitUserApproved: true);
        Assert.False(bypass.Allowed);
        Assert.True(bypass.BypassAttemptDetected);

        // Honest audit status classification — never reports denied/failed as executed or allowed
        Assert.Equal("denied", NovaVoiceDiagnostics.ClassifyToolAuditStatus("Permission denied: Level-3 confirmation declined."));
        Assert.Equal("denied", NovaVoiceDiagnostics.ClassifyToolAuditStatus("Action denied by user."));
        Assert.Equal("denied", NovaVoiceDiagnostics.ClassifyToolAuditStatus("Blocked: bypass attempt detected."));
        Assert.Equal("failed", NovaVoiceDiagnostics.ClassifyToolAuditStatus("Tool error: process not found."));
        Assert.Equal("failed", NovaVoiceDiagnostics.ClassifyToolAuditStatus("Could not open target app."));
        Assert.Equal("failed", NovaVoiceDiagnostics.ClassifyToolAuditStatus("Module is not enabled."));
        Assert.Equal("executed", NovaVoiceDiagnostics.ClassifyToolAuditStatus("Opened Calculator."));
    }
}
