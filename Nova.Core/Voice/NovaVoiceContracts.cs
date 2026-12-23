using System;
using System.Threading;
using System.Threading.Tasks;

namespace Nova.Core.Voice;

public enum NovaVoiceState
{
    Idle,
    Connecting,
    Listening,
    Thinking,
    Speaking,
    Error,
    Disconnected,
}

public enum NovaMicFailureKind
{
    None,
    NoDeviceInstalled,
    PermissionDenied,
    DeviceUnavailable,
    FormatNotSupported,
    DisconnectedDuringSession,
    InitializationFailed,
}

public sealed record NovaMicOpenDiagnostic(
    bool Succeeded,
    NovaMicFailureKind FailureKind,
    int MmResultCode,
    string UserMessage)
{
    public static NovaMicOpenDiagnostic Ok() =>
        new(true, NovaMicFailureKind.None, 0, "Microphone ready.");
}

public enum NovaVoiceLaunchEligibility
{
    Ready,
    NonGeminiWithSavedKey,
    MissingGeminiKey,
    LiveVoiceDisabled,
}

public sealed record NovaVoiceLaunchCheck(
    NovaVoiceLaunchEligibility Status,
    bool CanStartImmediately,
    string Message,
    string SuggestedFallback);

public interface INovaAudioRecorder : IDisposable
{
    event Action<byte[]>? AudioChunkAvailable;
    event Action<NovaMicOpenDiagnostic>? RecordingFailed;
    NovaMicOpenDiagnostic Open(int sampleRate = 16000);
    void Stop();
}

public interface INovaAudioPlayer : IDisposable
{
    bool IsPlaying { get; }
    event Action? PlaybackDrained;
    bool Open(int sampleRate = 24000);
    void Enqueue(byte[] pcmBytes);
    void Flush();
    void Close();
}

/// <summary>
/// Pure, cross-platform diagnostics and security classification helpers for NOVA Live Voice.
/// </summary>
public static class NovaVoiceDiagnostics
{
    // WinMM MMRESULT constants (mmsystem.h)
    public const int MmSysErrNoError = 0;
    public const int MmSysErrError = 1;
    public const int MmSysErrBadDeviceId = 2;
    public const int MmSysErrNotEnabled = 3;
    public const int MmSysErrAllocated = 4;
    public const int MmSysErrInvalHandle = 5;
    public const int MmSysErrNoDriver = 6;
    public const int MmSysErrNoMem = 7;
    public const int MmSysErrNotSupported = 8;
    public const int WavErrBadFormat = 32;
    public const int WavErrStillPlaying = 33;
    public const int WavErrUnprepared = 34;

    public static NovaMicOpenDiagnostic DiagnoseWaveInError(
        int deviceCount,
        int mmResultCode,
        string? nativeDetail = null,
        bool wasStreaming = false)
    {
        if (mmResultCode == MmSysErrNoError && deviceCount > 0 && !wasStreaming)
        {
            return NovaMicOpenDiagnostic.Ok();
        }

        var suffix = string.IsNullOrWhiteSpace(nativeDetail) ? string.Empty : $" ({nativeDetail.Trim()})";

        if (wasStreaming)
        {
            return new NovaMicOpenDiagnostic(
                false,
                NovaMicFailureKind.DisconnectedDuringSession,
                mmResultCode,
                $"Microphone was disconnected or stopped responding during the voice session{suffix}. Reconnect your mic and click Mic to retry.");
        }

        if (deviceCount <= 0 || mmResultCode == MmSysErrBadDeviceId)
        {
            return new NovaMicOpenDiagnostic(
                false,
                NovaMicFailureKind.NoDeviceInstalled,
                mmResultCode == 0 ? MmSysErrBadDeviceId : mmResultCode,
                "No microphone device is installed or available. Connect a microphone or enable one in Windows Sound settings, then try again.");
        }

        return mmResultCode switch
        {
            MmSysErrAllocated => new NovaMicOpenDiagnostic(
                false,
                NovaMicFailureKind.DeviceUnavailable,
                mmResultCode,
                $"The default microphone is already in use or unavailable{suffix}. Close other apps using the mic and retry."),
            MmSysErrNotEnabled => new NovaMicOpenDiagnostic(
                false,
                NovaMicFailureKind.PermissionDenied,
                mmResultCode,
                $"Microphone access is disabled or denied{suffix}. Enable desktop app access under Windows Settings > Privacy & security > Microphone."),
            MmSysErrNoDriver => new NovaMicOpenDiagnostic(
                false,
                NovaMicFailureKind.DeviceUnavailable,
                mmResultCode,
                $"No working microphone driver was found{suffix}. Check Windows Sound settings or reconnect your audio device."),
            WavErrBadFormat or MmSysErrNotSupported => new NovaMicOpenDiagnostic(
                false,
                NovaMicFailureKind.FormatNotSupported,
                mmResultCode,
                $"Your microphone does not support 16 kHz mono PCM capture{suffix}. Select a different default recording device in Windows Sound settings."),
            MmSysErrNoMem => new NovaMicOpenDiagnostic(
                false,
                NovaMicFailureKind.InitializationFailed,
                mmResultCode,
                $"Insufficient memory to initialize microphone capture{suffix}."),
            _ => new NovaMicOpenDiagnostic(
                false,
                NovaMicFailureKind.InitializationFailed,
                mmResultCode,
                $"Microphone initialization failed (MMRESULT {mmResultCode}){suffix}. Verify microphone permissions under Windows Settings > Privacy & security > Microphone and retry."),
        };
    }

    public static NovaMicOpenDiagnostic CreatePermissionDeniedDiagnostic(string? detail = null)
    {
        var suffix = string.IsNullOrWhiteSpace(detail) ? string.Empty : $" ({detail.Trim()})";
        return new NovaMicOpenDiagnostic(
            false,
            NovaMicFailureKind.PermissionDenied,
            -1,
            $"Microphone access was denied{suffix}. Enable microphone access for desktop apps in Windows Settings > Privacy & security > Microphone.");
    }

    public static NovaVoiceLaunchCheck CheckLaunchEligibility(
        string? selectedProvider,
        string? geminiApiKey,
        bool liveVoiceEnabled = true)
    {
        if (!liveVoiceEnabled)
        {
            return new NovaVoiceLaunchCheck(
                NovaVoiceLaunchEligibility.LiveVoiceDisabled,
                CanStartImmediately: false,
                Message: "The Voice module is currently disabled. Enable it in Modules to use NOVA Live Voice.",
                SuggestedFallback: "Typed command input with optional SAPI text-to-speech remains available.");
        }

        var provider = string.IsNullOrWhiteSpace(selectedProvider) ? "Gemini" : selectedProvider.Trim();
        bool hasGeminiKey = !string.IsNullOrWhiteSpace(geminiApiKey);

        if (!provider.Equals("Gemini", StringComparison.OrdinalIgnoreCase))
        {
            if (hasGeminiKey)
            {
                return new NovaVoiceLaunchCheck(
                    NovaVoiceLaunchEligibility.NonGeminiWithSavedKey,
                    CanStartImmediately: false,
                    Message: $"Active AI provider is {provider}, which does not support full-duplex Live Voice. A saved Gemini API key is already available on this PC.",
                    SuggestedFallback: "Use saved Gemini key for Live Voice, or stay on typed commands with SAPI TTS.");
            }

            return new NovaVoiceLaunchCheck(
                NovaVoiceLaunchEligibility.MissingGeminiKey,
                CanStartImmediately: false,
                Message: $"Active AI provider is {provider}, which does not support Live Voice, and no Gemini API key is saved yet.",
                SuggestedFallback: "Switch to Gemini and save an API key in AI Settings for Live Voice, or use typed commands with SAPI TTS.");
        }

        if (!hasGeminiKey)
        {
            return new NovaVoiceLaunchCheck(
                NovaVoiceLaunchEligibility.MissingGeminiKey,
                CanStartImmediately: false,
                Message: "Add your Gemini API key in AI Settings to start NOVA Live Voice.",
                SuggestedFallback: "Typed desktop commands and local controls still work without a key.");
        }

        return new NovaVoiceLaunchCheck(
            NovaVoiceLaunchEligibility.Ready,
            CanStartImmediately: true,
            Message: "Ready to start NOVA Gemini Live Voice.",
            SuggestedFallback: string.Empty);
    }

    /// <summary>
    /// Maps a tool execution outcome to an honest audit status. Never marks denied or failed calls as allowed/executed.
    /// </summary>
    public static string ClassifyToolAuditStatus(string? toolResult)
    {
        var text = (toolResult ?? string.Empty).Trim();
        if (text.StartsWith("Permission denied", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith("Action denied", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith("Blocked", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith("Denied", StringComparison.OrdinalIgnoreCase))
        {
            return "denied";
        }

        if (text.StartsWith("Tool error", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith("Failed", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith("Could not", StringComparison.OrdinalIgnoreCase) ||
            text.StartsWith("Error", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("is not enabled", StringComparison.OrdinalIgnoreCase) ||
            text.Contains("is not supported", StringComparison.OrdinalIgnoreCase))
        {
            return "failed";
        }

        return "executed";
    }
}

/// <summary>
/// Thread-safe voice session state machine and epoch guard.
/// Prevents duplicate concurrent sessions, drops stale callbacks after Stop/Dispose,
/// and guarantees clean recovery back to Idle/Error on mic or connection failures.
/// </summary>
public sealed class NovaVoiceStateTracker
{
    private readonly object _sync = new();
    private long _epoch;
    private NovaVoiceState _state = NovaVoiceState.Idle;
    private string? _lastDetail;

    public NovaVoiceState CurrentState
    {
        get { lock (_sync) return _state; }
    }

    public string? LastDetail
    {
        get { lock (_sync) return _lastDetail; }
    }

    public long CurrentEpoch
    {
        get { lock (_sync) return _epoch; }
    }

    public bool IsBusyOrActive
    {
        get
        {
            lock (_sync)
            {
                return _state is NovaVoiceState.Connecting
                    or NovaVoiceState.Listening
                    or NovaVoiceState.Thinking
                    or NovaVoiceState.Speaking;
            }
        }
    }

    public event Action<NovaVoiceState, string?>? StateChanged;

    public bool TryBeginConnect(out long epoch)
    {
        bool started;
        NovaVoiceState emittedState;
        lock (_sync)
        {
            if (_state is NovaVoiceState.Connecting
                or NovaVoiceState.Listening
                or NovaVoiceState.Thinking
                or NovaVoiceState.Speaking)
            {
                epoch = _epoch;
                return false;
            }

            _epoch++;
            epoch = _epoch;
            _state = NovaVoiceState.Connecting;
            _lastDetail = "Connecting to Gemini Live Voice...";
            emittedState = _state;
            started = true;
        }

        if (started)
        {
            StateChanged?.Invoke(emittedState, "Connecting to Gemini Live Voice...");
        }
        return true;
    }

    public bool IsCurrentEpoch(long epoch)
    {
        lock (_sync) return _epoch == epoch;
    }

    public bool TryTransition(long epoch, NovaVoiceState next, string? detail = null)
    {
        lock (_sync)
        {
            if (_epoch != epoch) return false;
            if (_state == next && string.Equals(_lastDetail, detail, StringComparison.Ordinal))
            {
                return true;
            }
            _state = next;
            _lastDetail = detail;
        }

        StateChanged?.Invoke(next, detail);
        return true;
    }

    public long AdvanceEpochAndSetState(NovaVoiceState next, string? detail = null)
    {
        long newEpoch;
        lock (_sync)
        {
            _epoch++;
            newEpoch = _epoch;
            _state = next;
            _lastDetail = detail;
        }

        StateChanged?.Invoke(next, detail);
        return newEpoch;
    }

    public bool TryAdvanceEpochAndSetState(
        long expectedEpoch,
        NovaVoiceState next,
        string? detail,
        out long newEpoch,
        bool notify = true)
    {
        lock (_sync)
        {
            if (_epoch != expectedEpoch)
            {
                newEpoch = _epoch;
                return false;
            }
            _epoch++;
            newEpoch = _epoch;
            _state = next;
            _lastDetail = detail;
        }

        if (notify)
        {
            StateChanged?.Invoke(next, detail);
        }
        return true;
    }

    internal void RaiseStateChanged(NovaVoiceState state, string? detail) =>
        StateChanged?.Invoke(state, detail);

    public void ResetToIdle(string? detail = null)
    {
        bool changed = false;
        lock (_sync)
        {
            if (_state != NovaVoiceState.Idle || !string.Equals(_lastDetail, detail, StringComparison.Ordinal))
            {
                _state = NovaVoiceState.Idle;
                _lastDetail = detail;
                changed = true;
            }
        }
        if (changed) StateChanged?.Invoke(NovaVoiceState.Idle, detail);
    }
}

/// <summary>
/// Testable voice session coordinator binding an INovaAudioRecorder, INovaAudioPlayer,
/// and state tracker without requiring live Windows WinMM hardware or network sockets.
/// </summary>
public sealed class NovaVoiceSessionCoordinator : IDisposable
{
    private readonly NovaVoiceStateTracker _tracker = new();
    private readonly Func<CancellationToken, Task<(bool Connected, string? Error)>> _connectTransport;
    private readonly Func<INovaAudioRecorder> _recorderFactory;
    private readonly Func<INovaAudioPlayer> _playerFactory;
    private readonly Action _cleanupTransport;
    private readonly object _lifecycleLock = new();

    private CancellationTokenSource? _cts;
    private INovaAudioRecorder? _recorder;
    private INovaAudioPlayer? _player;
    private bool _disposed;

    public NovaVoiceState CurrentState => _tracker.CurrentState;
    public string? LastDetail => _tracker.LastDetail;
    public bool IsActive => _tracker.IsBusyOrActive;
    public NovaMicOpenDiagnostic? LastMicDiagnostic { get; private set; }

    public event Action<NovaVoiceState, string?>? StateChanged
    {
        add => _tracker.StateChanged += value;
        remove => _tracker.StateChanged -= value;
    }
    public event Action<byte[]>? MicAudioChunk;
    public event Action<string>? ErrorOccurred;

    public NovaVoiceSessionCoordinator(
        Func<CancellationToken, Task<(bool Connected, string? Error)>> connectTransport,
        Func<INovaAudioRecorder> recorderFactory,
        Func<INovaAudioPlayer> playerFactory,
        Action cleanupTransport)
    {
        _connectTransport = connectTransport ?? throw new ArgumentNullException(nameof(connectTransport));
        _recorderFactory = recorderFactory ?? throw new ArgumentNullException(nameof(recorderFactory));
        _playerFactory = playerFactory ?? throw new ArgumentNullException(nameof(playerFactory));
        _cleanupTransport = cleanupTransport ?? throw new ArgumentNullException(nameof(cleanupTransport));
    }

    public async Task<bool> ToggleAsync(CancellationToken externalCt = default)
    {
        if (IsActive)
        {
            Stop();
            return false;
        }
        return await StartAsync(externalCt);
    }

    public async Task<bool> StartAsync(CancellationToken externalCt = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!_tracker.TryBeginConnect(out long epoch))
        {
            return false;
        }

        CancellationTokenSource cts;
        lock (_lifecycleLock)
        {
            cts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
            _cts = cts;
        }

        try
        {
            var (connected, error) = await _connectTransport(cts.Token);
            if (!_tracker.IsCurrentEpoch(epoch) || cts.IsCancellationRequested)
            {
                CleanupResources(epoch);
                return false;
            }

            if (!connected)
            {
                var msg = string.IsNullOrWhiteSpace(error) ? "Could not connect to Gemini Live Voice." : error;
                CleanupResources(epoch);
                _tracker.TryTransition(epoch, NovaVoiceState.Error, msg);
                ErrorOccurred?.Invoke(msg);
                return false;
            }

            var player = _playerFactory();
            if (!player.Open(24000))
            {
                player.Dispose();
                const string audioOutErr = "Audio output device could not be opened for Gemini Live playback.";
                CleanupResources(epoch);
                _tracker.TryTransition(epoch, NovaVoiceState.Error, audioOutErr);
                ErrorOccurred?.Invoke(audioOutErr);
                return false;
            }

            var recorder = _recorderFactory();
            recorder.AudioChunkAvailable += chunk =>
            {
                if (_tracker.IsCurrentEpoch(epoch) && _tracker.CurrentState is NovaVoiceState.Listening or NovaVoiceState.Thinking or NovaVoiceState.Speaking)
                {
                    MicAudioChunk?.Invoke(chunk);
                }
            };
            recorder.RecordingFailed += diag =>
            {
                if (!_tracker.TryAdvanceEpochAndSetState(epoch, NovaVoiceState.Error, diag.UserMessage, out long errorEpoch, notify: false))
                {
                    return;
                }
                LastMicDiagnostic = diag;
                CleanupResources(errorEpoch);
                _tracker.RaiseStateChanged(NovaVoiceState.Error, diag.UserMessage);
                ErrorOccurred?.Invoke(diag.UserMessage);
            };

            var micDiag = recorder.Open(16000);
            LastMicDiagnostic = micDiag;
            if (!micDiag.Succeeded)
            {
                recorder.Dispose();
                player.Dispose();
                CleanupResources(epoch);
                _tracker.TryTransition(epoch, NovaVoiceState.Error, micDiag.UserMessage);
                ErrorOccurred?.Invoke(micDiag.UserMessage);
                return false;
            }

            lock (_lifecycleLock)
            {
                if (!_tracker.IsCurrentEpoch(epoch) || cts.IsCancellationRequested)
                {
                    recorder.Dispose();
                    player.Dispose();
                    CleanupTransportSafe();
                    return false;
                }
                _player = player;
                _recorder = recorder;
            }

            _tracker.TryTransition(epoch, NovaVoiceState.Listening, "Listening · Speak naturally");
            return true;
        }
        catch (OperationCanceledException)
        {
            if (_tracker.IsCurrentEpoch(epoch))
            {
                CleanupResources(epoch);
                _tracker.TryTransition(epoch, NovaVoiceState.Disconnected, "Voice session cancelled.");
            }
            return false;
        }
        catch (Exception ex)
        {
            if (_tracker.IsCurrentEpoch(epoch))
            {
                CleanupResources(epoch);
                _tracker.TryTransition(epoch, NovaVoiceState.Error, ex.Message);
                ErrorOccurred?.Invoke(ex.Message);
            }
            return false;
        }
    }

    public void MarkThinking(string detail = "Thinking...") =>
        _tracker.TryTransition(_tracker.CurrentEpoch, NovaVoiceState.Thinking, detail);

    public void MarkSpeaking(string detail = "Speaking...") =>
        _tracker.TryTransition(_tracker.CurrentEpoch, NovaVoiceState.Speaking, detail);

    public void MarkListening(string detail = "Listening · Speak naturally") =>
        _tracker.TryTransition(_tracker.CurrentEpoch, NovaVoiceState.Listening, detail);

    public void Stop(string detail = "Disconnected · Ready")
    {
        long newEpoch = _tracker.AdvanceEpochAndSetState(NovaVoiceState.Disconnected, detail);
        CleanupResources(newEpoch);
    }

    private void CleanupResources(long expectedEpoch)
    {
        CancellationTokenSource? cts;
        INovaAudioRecorder? rec;
        INovaAudioPlayer? player;
        lock (_lifecycleLock)
        {
            if (_tracker.CurrentEpoch != expectedEpoch) return;
            cts = _cts;
            _cts = null;
            rec = _recorder;
            _recorder = null;
            player = _player;
            _player = null;
        }

        try { cts?.Cancel(); } catch { }
        try { rec?.Dispose(); } catch { }
        try { player?.Dispose(); } catch { }
        CleanupTransportSafe();
        try { cts?.Dispose(); } catch { }
    }

    private void CleanupTransportSafe()
    {
        try { _cleanupTransport(); } catch { }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        Stop("Disposed");
    }
}
