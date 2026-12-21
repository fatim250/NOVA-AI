using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Threading;
using System.Threading.Channels;
using System.Threading.Tasks;
using Nova.Core.Voice;

namespace WindowsNotchPro.Services;

/// <summary>
/// Native C# Gemini Multimodal Live Voice client over BidiGenerateContent WebSocket.
/// Streams 16kHz PCM mic audio to Gemini via a bounded ordered channel and plays Gemini's
/// natural voice (Kore, Zephyr, Puck, etc.) at 24kHz PCM directly through WinMM — zero SAPI overlap.
/// Uses x-goog-api-key header authentication (never puts API keys in URLs), enforces strict
/// microphone initialization checks, prevents duplicate/stale sessions via epoch guards,
/// and reports honest tool-call audit statuses.
/// </summary>
public sealed class GeminiLiveVoiceService : IDisposable
{
    public static readonly string[] AvailableVoices =
    {
        "Kore", "Zephyr", "Puck", "Charon", "Fenrir", "Aoede"
    };

    private static readonly Uri BidiEndpoint =
        new("wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent");

    private readonly SettingsService _settings;
    private readonly SemaphoreSlim _sendLock = new(1, 1);
    private readonly NovaVoiceStateTracker _tracker = new();
    private readonly object _lifecycleLock = new();

    private ClientWebSocket? _ws;
    private CancellationTokenSource? _cts;
    private Channel<byte[]>? _micChannel;
    private Task? _sendLoopTask;
    private Task? _receiveLoopTask;
    private PcmAudioRecorder? _recorder;
    private PcmAudioPlayer? _player;
    private volatile bool _setupCompleted;
    private bool _disposed;

    public bool IsActive => _tracker.IsBusyOrActive;
    public bool IsConnected => _ws is { State: WebSocketState.Open } && _setupCompleted;
    public NovaVoiceState CurrentState => _tracker.CurrentState;
    public string ActiveVoice => string.IsNullOrWhiteSpace(_settings.Current.GeminiVoice) ? "Kore" : _settings.Current.GeminiVoice;
    public NovaMicOpenDiagnostic? LastMicDiagnostic { get; private set; }

    public event Action<string>? StatusChanged;        // "connecting" | "listening" | "live" | "thinking" | "speaking" | "error" | "disconnected"
    public event Action<NovaVoiceState, string?>? VoiceStateChanged;
    public event Action<string>? InputTranscriptDelta;
    public event Action<string>? OutputTranscriptDelta;
    public event Action<double>? AudioLevelChanged;    // 0.0 - 1.0 real-time voice amplitude
    public event Action? TurnCompleted;
    public event Action<string>? ErrorOccurred;

    /// <summary>
    /// Host-side secure tool executor (must route through NovaToolActionGate and Level-3 confirmation).
    /// </summary>
    public Func<string, JsonElement, Task<string>>? ToolExecutor { get; set; }

    public GeminiLiveVoiceService(SettingsService settings)
    {
        _settings = settings ?? throw new ArgumentNullException(nameof(settings));
        _tracker.StateChanged += (state, detail) =>
        {
            VoiceStateChanged?.Invoke(state, detail);
            StatusChanged?.Invoke(state switch
            {
                NovaVoiceState.Connecting => "connecting",
                NovaVoiceState.Listening => "listening",
                NovaVoiceState.Thinking => "thinking",
                NovaVoiceState.Speaking => "speaking",
                NovaVoiceState.Error => "error",
                NovaVoiceState.Idle => "disconnected",
                _ => "disconnected",
            });
        };
    }

    public async Task<bool> StartLiveAsync(CancellationToken externalCt = default)
    {
        if (_disposed) return false;

        // Always reuse stored encrypted Gemini API key even if another chat provider is selected
        var apiKey = _settings.GetApiKeyForProvider("Gemini");
        if (string.IsNullOrWhiteSpace(apiKey))
        {
            const string missingMsg = "Add your Gemini API key in AI Settings to use NOVA Live Voice.";
            _tracker.AdvanceEpochAndSetState(NovaVoiceState.Error, missingMsg);
            ErrorOccurred?.Invoke(missingMsg);
            return false;
        }

        if (!_tracker.TryBeginConnect(out long epoch))
        {
            return IsConnected;
        }

        CancellationTokenSource cts;
        lock (_lifecycleLock)
        {
            cts = CancellationTokenSource.CreateLinkedTokenSource(externalCt);
            _cts = cts;
            _setupCompleted = false;
        }

        var primaryModel = Nova.Core.Providers.NovaProviderRegistry.NormalizeGeminiModel(
            _settings.Current.GeminiLiveModel,
            live: true);

        var modelsToTry = new List<string> { primaryModel };
        const string fallbackLiveModel = "gemini-2.5-flash-native-audio-preview-12-2025";
        if (!modelsToTry.Contains(fallbackLiveModel, StringComparer.OrdinalIgnoreCase))
        {
            modelsToTry.Add(fallbackLiveModel);
        }

        Exception? lastError = null;
        string? lastFatalUserMsg = null;

        foreach (var model in modelsToTry)
        {
            if (!_tracker.IsCurrentEpoch(epoch) || cts.IsCancellationRequested)
            {
                CleanupResources(epoch);
                return false;
            }

            try
            {
                var (connected, micFailure) = await ConnectWithModelAsync(apiKey, model, epoch, cts.Token);
                if (connected) return true;

                if (micFailure is not null)
                {
                    // Microphone error is local hardware/permission — do not retry other AI models
                    CleanupResources(epoch);
                    AuditLogger.Instance.Log("voice", "gemini_live_mic_failed", "warning", micFailure.UserMessage);
                    _tracker.TryTransition(epoch, NovaVoiceState.Error, micFailure.UserMessage);
                    ErrorOccurred?.Invoke(micFailure.UserMessage);
                    return false;
                }
            }
            catch (OperationCanceledException) when (cts.IsCancellationRequested)
            {
                CleanupResources(epoch);
                _tracker.TryTransition(epoch, NovaVoiceState.Disconnected, "Voice connection cancelled.");
                return false;
            }
            catch (Exception ex)
            {
                lastError = ex;
                var redacted = RedactLiveError(ex.Message, apiKey);
                if (redacted.Contains("401", StringComparison.OrdinalIgnoreCase) ||
                    redacted.Contains("403", StringComparison.OrdinalIgnoreCase) ||
                    redacted.Contains("API_KEY", StringComparison.OrdinalIgnoreCase) ||
                    redacted.Contains("PERMISSION_DENIED", StringComparison.OrdinalIgnoreCase))
                {
                    lastFatalUserMsg = "Gemini rejected the stored API key. Re-save a valid key in AI Settings.";
                    CleanupConnectionOnly(epoch);
                    break;
                }
                CleanupConnectionOnly(epoch);
            }
        }

        var msg = lastFatalUserMsg ?? BuildFriendlyConnectionError(lastError, apiKey);
        AuditLogger.Instance.Log("voice", "gemini_live_failed", "warning", msg);
        CleanupResources(epoch);
        _tracker.TryTransition(epoch, NovaVoiceState.Error, msg);
        ErrorOccurred?.Invoke(msg);
        return false;
    }

    private async Task<(bool Connected, NovaMicOpenDiagnostic? MicFailure)> ConnectWithModelAsync(
        string apiKey,
        string model,
        long epoch,
        CancellationToken ct)
    {
        var ws = new ClientWebSocket();
        // Send API key in header instead of URL query string so keys never appear in logs or URIs
        ws.Options.SetRequestHeader("x-goog-api-key", apiKey.Trim());
        ws.Options.KeepAliveInterval = TimeSpan.FromSeconds(20);

        lock (_lifecycleLock)
        {
            if (!_tracker.IsCurrentEpoch(epoch) || ct.IsCancellationRequested)
            {
                ws.Dispose();
                return (false, null);
            }
            _ws = ws;
        }

        using (var connectTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            connectTimeout.CancelAfter(TimeSpan.FromSeconds(12));
            await ws.ConnectAsync(BidiEndpoint, connectTimeout.Token);
        }

        var voiceName = ActiveVoice;
        var modelPath = model.StartsWith("models/", StringComparison.OrdinalIgnoreCase) ? model : $"models/{model}";

        var setupPayload = new
        {
            setup = new
            {
                model = modelPath,
                generationConfig = new
                {
                    responseModalities = new[] { "AUDIO" },
                    speechConfig = new
                    {
                        voiceConfig = new
                        {
                            prebuiltVoiceConfig = new { voiceName }
                        }
                    }
                },
                inputAudioTranscription = new { },
                outputAudioTranscription = new { },
                tools = SystemControlService.BuildGeminiToolDeclarations(),
                systemInstruction = new
                {
                    parts = new[]
                    {
                        new
                        {
                            text = $"You are {_settings.Current.AssistantName}, a real-time Windows OS voice assistant with secure tool control. Respond naturally and concisely in 1 to 2 spoken sentences. When the user asks to open apps, control media, adjust volume or brightness, take screenshots, manage files, or check system stats, call the matching tool immediately. Never claim an action succeeded if a tool reports permission denied or failure."
                        }
                    }
                }
            }
        };

        await SendJsonAsync(ws, setupPayload, ct);

        using (var setupTimeout = CancellationTokenSource.CreateLinkedTokenSource(ct))
        {
            setupTimeout.CancelAfter(TimeSpan.FromSeconds(8));
            var firstMsg = await ReceiveSingleMessageAsync(ws, setupTimeout.Token);
            if (firstMsg is null)
            {
                throw new InvalidOperationException($"Gemini Live closed during setup for model '{model}'.");
            }

            using var doc = JsonDocument.Parse(firstMsg);
            if (doc.RootElement.TryGetProperty("error", out var err))
            {
                throw new InvalidOperationException(RedactLiveError(err.ToString(), apiKey));
            }
        }

        if (!_tracker.IsCurrentEpoch(epoch) || ct.IsCancellationRequested)
        {
            CleanupConnectionOnly(epoch);
            return (false, null);
        }

        // Open 24kHz PCM playback BEFORE reporting connected
        var player = new PcmAudioPlayer();
        if (!player.Open(24000))
        {
            player.Dispose();
            var outFail = new NovaMicOpenDiagnostic(
                false,
                NovaMicFailureKind.InitializationFailed,
                1,
                "Windows audio output device could not be opened for Gemini Live voice playback.");
            return (false, outFail);
        }
        player.PlaybackDrained += () =>
        {
            if (_tracker.IsCurrentEpoch(epoch) && _setupCompleted)
            {
                _tracker.TryTransition(epoch, NovaVoiceState.Listening, "Listening · Speak naturally");
            }
        };

        // Open and strictly verify 16kHz PCM microphone capture BEFORE reporting connected
        var recorder = new PcmAudioRecorder();
        var micChannel = Channel.CreateBounded<byte[]>(new BoundedChannelOptions(20)
        {
            SingleReader = true,
            SingleWriter = false,
            FullMode = BoundedChannelFullMode.DropOldest,
        });

        recorder.AudioChunkAvailable += chunk =>
        {
            if (!_tracker.IsCurrentEpoch(epoch) || !_setupCompleted || ct.IsCancellationRequested) return;
            AudioLevelChanged?.Invoke(ComputePcm16Level(chunk));
            micChannel.Writer.TryWrite(chunk);
        };
        recorder.RecordingFailed += diag =>
        {
            if (!_tracker.IsCurrentEpoch(epoch)) return;
            LastMicDiagnostic = diag;
            AuditLogger.Instance.Log("voice", "gemini_live_mic_disconnected", "warning", diag.UserMessage);
            CleanupResources(epoch);
            _tracker.TryTransition(epoch, NovaVoiceState.Error, diag.UserMessage);
            ErrorOccurred?.Invoke(diag.UserMessage);
        };

        var micDiag = recorder.Open(16000);
        LastMicDiagnostic = micDiag;
        if (!micDiag.Succeeded)
        {
            recorder.Dispose();
            player.Dispose();
            micChannel.Writer.TryComplete();
            CleanupConnectionOnly(epoch);
            return (false, micDiag);
        }

        lock (_lifecycleLock)
        {
            if (!_tracker.IsCurrentEpoch(epoch) || ct.IsCancellationRequested)
            {
                recorder.Dispose();
                player.Dispose();
                micChannel.Writer.TryComplete();
                CleanupConnectionOnly(epoch);
                return (false, null);
            }

            _player = player;
            _recorder = recorder;
            _micChannel = micChannel;
            _setupCompleted = true;
            _sendLoopTask = Task.Run(() => MicSendLoopAsync(ws, micChannel.Reader, epoch, ct));
            _receiveLoopTask = Task.Run(() => ReceiveLoopAsync(ws, epoch, ct));
        }

        _tracker.TryTransition(epoch, NovaVoiceState.Listening, $"Listening · Gemini Live ({voiceName})");
        AuditLogger.Instance.Log("voice", "gemini_live_connected", "allowed", $"Model={model}, Voice={voiceName}");
        return (true, null);
    }

    public async Task SendTextMessageAsync(string text)
    {
        if (!IsConnected || string.IsNullOrWhiteSpace(text)) return;
        ClientWebSocket? ws;
        CancellationTokenSource? cts;
        long epoch = _tracker.CurrentEpoch;
        lock (_lifecycleLock)
        {
            ws = _ws;
            cts = _cts;
        }
        if (ws is null || cts is null || cts.IsCancellationRequested) return;

        var payload = new
        {
            clientContent = new
            {
                turns = new[]
                {
                    new
                    {
                        role = "user",
                        parts = new[] { new { text = text.Trim() } }
                    }
                },
                turnComplete = true
            }
        };

        try
        {
            _tracker.TryTransition(epoch, NovaVoiceState.Thinking, "Thinking · Gemini Live...");
            await SendJsonAsync(ws, payload, cts.Token);
        }
        catch (Exception ex)
        {
            if (_tracker.IsCurrentEpoch(epoch))
            {
                ErrorOccurred?.Invoke($"Failed to send live message: {RedactLiveError(ex.Message, _settings.GetApiKeyForProvider("Gemini"))}");
            }
        }
    }

    private async Task MicSendLoopAsync(
        ClientWebSocket ws,
        ChannelReader<byte[]> reader,
        long epoch,
        CancellationToken ct)
    {
        try
        {
            await foreach (var pcm16k in reader.ReadAllAsync(ct))
            {
                if (!_tracker.IsCurrentEpoch(epoch) || !_setupCompleted || ws.State != WebSocketState.Open) break;

                var payload = new
                {
                    realtimeInput = new
                    {
                        audio = new
                        {
                            mimeType = "audio/pcm;rate=16000",
                            data = Convert.ToBase64String(pcm16k)
                        }
                    }
                };
                await SendJsonAsync(ws, payload, ct);
            }
        }
        catch (OperationCanceledException)
        {
            // Normal shutdown
        }
        catch (Exception ex)
        {
            if (_tracker.IsCurrentEpoch(epoch) && !ct.IsCancellationRequested)
            {
                var msg = $"Audio stream interrupted: {RedactLiveError(ex.Message, _settings.GetApiKeyForProvider("Gemini"))}";
                AuditLogger.Instance.Log("voice", "gemini_live_stream_error", "warning", msg);
                CleanupResources(epoch);
                _tracker.TryTransition(epoch, NovaVoiceState.Error, msg);
                ErrorOccurred?.Invoke(msg);
            }
        }
    }

    private async Task ReceiveLoopAsync(ClientWebSocket ws, long epoch, CancellationToken ct)
    {
        try
        {
            while (ws.State == WebSocketState.Open && !ct.IsCancellationRequested && _tracker.IsCurrentEpoch(epoch))
            {
                var raw = await ReceiveSingleMessageAsync(ws, ct);
                if (raw is null) break;

                HandleServerJson(raw, epoch);
            }

            if (_tracker.IsCurrentEpoch(epoch) && !ct.IsCancellationRequested)
            {
                CleanupResources(epoch);
                _tracker.TryTransition(epoch, NovaVoiceState.Disconnected, "Gemini Live session ended.");
            }
        }
        catch (OperationCanceledException)
        {
            // Normal stop
        }
        catch (Exception ex)
        {
            if (_tracker.IsCurrentEpoch(epoch) && !ct.IsCancellationRequested)
            {
                var msg = $"Gemini Live disconnected: {RedactLiveError(ex.Message, _settings.GetApiKeyForProvider("Gemini"))}";
                AuditLogger.Instance.Log("voice", "gemini_live_disconnected_error", "warning", msg);
                CleanupResources(epoch);
                _tracker.TryTransition(epoch, NovaVoiceState.Error, msg);
                ErrorOccurred?.Invoke(msg);
            }
        }
    }

    private void HandleServerJson(string rawJson, long epoch)
    {
        if (!_tracker.IsCurrentEpoch(epoch)) return;
        try
        {
            using var doc = JsonDocument.Parse(rawJson);
            var root = doc.RootElement;

            if (root.TryGetProperty("toolCall", out var toolCall) &&
                toolCall.TryGetProperty("functionCalls", out var fnCalls) &&
                fnCalls.ValueKind == JsonValueKind.Array)
            {
                var callsCopy = fnCalls.Clone();
                _tracker.TryTransition(epoch, NovaVoiceState.Thinking, "Thinking · Checking permissions & running tool...");
                _ = Task.Run(() => ExecuteLiveToolCallsAsync(callsCopy, epoch));
                return;
            }

            if (!root.TryGetProperty("serverContent", out var content)) return;

            if (content.TryGetProperty("interrupted", out var interrupted) && interrupted.ValueKind == JsonValueKind.True)
            {
                _player?.Flush();
                _tracker.TryTransition(epoch, NovaVoiceState.Listening, "Listening · Speak naturally");
            }

            if (content.TryGetProperty("inputTranscription", out var inTr) &&
                inTr.TryGetProperty("text", out var inText))
            {
                var delta = inText.GetString();
                if (!string.IsNullOrEmpty(delta))
                {
                    InputTranscriptDelta?.Invoke(delta);
                }
            }

            if (content.TryGetProperty("outputTranscription", out var outTr) &&
                outTr.TryGetProperty("text", out var outText))
            {
                var delta = outText.GetString();
                if (!string.IsNullOrEmpty(delta))
                {
                    OutputTranscriptDelta?.Invoke(delta);
                }
            }

            if (content.TryGetProperty("modelTurn", out var modelTurn) &&
                modelTurn.TryGetProperty("parts", out var parts) &&
                parts.ValueKind == JsonValueKind.Array)
            {
                foreach (var part in parts.EnumerateArray())
                {
                    if (part.TryGetProperty("inlineData", out var inlineData) &&
                        inlineData.TryGetProperty("data", out var dataProp))
                    {
                        var b64 = dataProp.GetString();
                        if (!string.IsNullOrEmpty(b64))
                        {
                            var pcmBytes = Convert.FromBase64String(b64);
                            _tracker.TryTransition(epoch, NovaVoiceState.Speaking, $"Speaking · Gemini Live ({ActiveVoice})");
                            AudioLevelChanged?.Invoke(ComputePcm16Level(pcmBytes));
                            _player?.Enqueue(pcmBytes);
                        }
                    }
                }
            }

            if (content.TryGetProperty("turnComplete", out var tc) && tc.ValueKind == JsonValueKind.True)
            {
                TurnCompleted?.Invoke();
                if (_player is not { IsPlaying: true })
                {
                    _tracker.TryTransition(epoch, NovaVoiceState.Listening, "Listening · Speak naturally");
                }
            }
        }
        catch
        {
            // Ignore malformed frames
        }
    }

    private async Task ExecuteLiveToolCallsAsync(JsonElement fnCalls, long epoch)
    {
        ClientWebSocket? ws;
        CancellationTokenSource? cts;
        lock (_lifecycleLock)
        {
            ws = _ws;
            cts = _cts;
        }
        if (ws is null || cts is null || !_tracker.IsCurrentEpoch(epoch) || cts.IsCancellationRequested) return;

        var apiKey = _settings.GetApiKeyForProvider("Gemini");
        var responses = new List<object>();

        foreach (var call in fnCalls.EnumerateArray())
        {
            if (!_tracker.IsCurrentEpoch(epoch) || cts.IsCancellationRequested) return;

            var id = call.TryGetProperty("id", out var idProp) ? idProp.GetString() ?? Guid.NewGuid().ToString("N") : Guid.NewGuid().ToString("N");
            var name = call.TryGetProperty("name", out var nameProp) ? nameProp.GetString() ?? string.Empty : string.Empty;
            JsonElement args;
            if (call.TryGetProperty("args", out var argsProp))
            {
                args = argsProp.Clone();
            }
            else
            {
                using var emptyDoc = JsonDocument.Parse("{}");
                args = emptyDoc.RootElement.Clone();
            }

            string result;
            if (ToolExecutor is null)
            {
                result = "Permission denied: voice tool executor is not connected.";
            }
            else
            {
                try
                {
                    result = await ToolExecutor(name, args);
                }
                catch (Exception ex)
                {
                    result = $"Tool error: {RedactLiveError(ex.Message, apiKey)}";
                }
            }

            // Record honest audit status — NEVER blindly mark denied or errored tool calls as "allowed"
            var auditStatus = NovaVoiceDiagnostics.ClassifyToolAuditStatus(result);
            AuditLogger.Instance.Log("voice_tool", name, auditStatus, RedactLiveError(result, apiKey), actor: "voice_live");

            responses.Add(new
            {
                id,
                name,
                response = new { result }
            });
        }

        if (responses.Count > 0 && _tracker.IsCurrentEpoch(epoch) && !cts.IsCancellationRequested)
        {
            try
            {
                await SendJsonAsync(ws, new { toolResponse = new { functionResponses = responses } }, cts.Token);
            }
            catch { }
        }
    }

    private async Task SendJsonAsync(ClientWebSocket ws, object obj, CancellationToken ct)
    {
        if (ws.State != WebSocketState.Open) return;
        var bytes = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(obj));
        await _sendLock.WaitAsync(ct);
        try
        {
            if (ws.State == WebSocketState.Open)
            {
                await ws.SendAsync(bytes, WebSocketMessageType.Text, endOfMessage: true, ct);
            }
        }
        finally
        {
            _sendLock.Release();
        }
    }

    private static async Task<string?> ReceiveSingleMessageAsync(ClientWebSocket ws, CancellationToken ct)
    {
        var buffer = new byte[16384];
        using var ms = new MemoryStream();
        while (true)
        {
            var res = await ws.ReceiveAsync(buffer, ct);
            if (res.MessageType == WebSocketMessageType.Close)
            {
                return null;
            }
            ms.Write(buffer, 0, res.Count);
            if (res.EndOfMessage)
            {
                return Encoding.UTF8.GetString(ms.ToArray());
            }
        }
    }

    private static string BuildFriendlyConnectionError(Exception? lastError, string? apiKey)
    {
        if (lastError is TaskCanceledException or TimeoutException)
        {
            return "Timed out connecting to Gemini Live Voice. Check your internet connection and retry.";
        }
        var raw = RedactLiveError(lastError?.Message ?? "Could not connect to Gemini Live Voice.", apiKey);
        if (raw.Contains("not found", StringComparison.OrdinalIgnoreCase) ||
            raw.Contains("unsupported", StringComparison.OrdinalIgnoreCase) ||
            raw.Contains("404", StringComparison.OrdinalIgnoreCase))
        {
            return "The configured Gemini Live model is invalid or unsupported. Refresh AI models in Settings and retry.";
        }
        return raw;
    }

    private static string RedactLiveError(string? message, string? apiKey)
    {
        var safe = Nova.Core.Security.NovaSecretRedactor.Redact(NovaAuditRedactor.Redact(message ?? string.Empty));
        if (!string.IsNullOrWhiteSpace(apiKey))
        {
            safe = safe.Replace(apiKey, "[REDACTED]", StringComparison.Ordinal);
            safe = safe.Replace(Uri.EscapeDataString(apiKey), "[REDACTED]", StringComparison.OrdinalIgnoreCase);
        }
        return safe;
    }

    private static double ComputePcm16Level(byte[] pcm)
    {
        if (pcm.Length < 4) return 0;
        double sumSq = 0;
        int samples = pcm.Length / 2;
        int step = Math.Max(1, samples / 120);
        int count = 0;
        for (int i = 0; i < samples; i += step)
        {
            short s = BitConverter.ToInt16(pcm, i * 2);
            double norm = s / 32768.0;
            sumSq += norm * norm;
            count++;
        }
        if (count == 0) return 0;
        return Math.Clamp(Math.Sqrt(sumSq / count) * 4.5, 0.0, 1.0);
    }

    private void CleanupConnectionOnly(long epoch)
    {
        ClientWebSocket? ws;
        lock (_lifecycleLock)
        {
            if (!_tracker.IsCurrentEpoch(epoch)) return;
            ws = _ws;
            _ws = null;
        }
        if (ws is not null)
        {
            try { ws.Abort(); } catch { }
            try { ws.Dispose(); } catch { }
        }
    }

    private void CleanupResources(long expectedEpoch)
    {
        CancellationTokenSource? cts;
        Channel<byte[]>? channel;
        PcmAudioRecorder? rec;
        PcmAudioPlayer? player;
        ClientWebSocket? ws;
        lock (_lifecycleLock)
        {
            if (!_tracker.IsCurrentEpoch(expectedEpoch)) return;
            _setupCompleted = false;
            cts = _cts;
            _cts = null;
            channel = _micChannel;
            _micChannel = null;
            rec = _recorder;
            _recorder = null;
            player = _player;
            _player = null;
            ws = _ws;
            _ws = null;
            _sendLoopTask = null;
            _receiveLoopTask = null;
        }

        try { channel?.Writer.TryComplete(); } catch { }
        try { cts?.Cancel(); } catch { }
        try { rec?.Dispose(); } catch { }
        try { player?.Dispose(); } catch { }
        if (ws is not null)
        {
            try { ws.Abort(); } catch { }
            try { ws.Dispose(); } catch { }
        }
        try { cts?.Dispose(); } catch { }
    }

    public void Stop()
    {
        if (_disposed) return;
        long newEpoch = _tracker.AdvanceEpochAndSetState(NovaVoiceState.Disconnected, "Disconnected · Ready");
        CleanupResources(newEpoch);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        long newEpoch = _tracker.AdvanceEpochAndSetState(NovaVoiceState.Disconnected, "Disposed");
        CleanupResources(newEpoch);
        _sendLock.Dispose();
    }
}
