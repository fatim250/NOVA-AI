using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Runtime.InteropServices;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace WindowsNotch.Services;

/// <summary>
/// Windows DPAPI local-only encryption helper (CryptProtectData / CryptUnprotectData via crypt32.dll).
/// Encrypts secrets strictly for the current Windows user on this PC with zero NuGet packages.
/// </summary>
public static class LocalDpapiSecretStore
{
    private const int CryptProtectUiForbidden = 0x1;

    [StructLayout(LayoutKind.Sequential)]
    private struct DataBlob
    {
        public int cbData;
        public IntPtr pbData;
    }

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptProtectData(
        ref DataBlob pDataIn,
        string? szDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("crypt32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    private static extern bool CryptUnprotectData(
        ref DataBlob pDataIn,
        IntPtr ppszDataDescr,
        IntPtr pOptionalEntropy,
        IntPtr pvReserved,
        IntPtr pPromptStruct,
        int dwFlags,
        out DataBlob pDataOut);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern IntPtr LocalFree(IntPtr hMem);

    public static string ProtectString(string plainText)
    {
        if (string.IsNullOrWhiteSpace(plainText)) return string.Empty;
        var inputBytes = Encoding.UTF8.GetBytes(plainText.Trim());
        var inBlob = new DataBlob();
        var outBlob = new DataBlob();
        try
        {
            inBlob.cbData = inputBytes.Length;
            inBlob.pbData = Marshal.AllocHGlobal(inputBytes.Length);
            Marshal.Copy(inputBytes, 0, inBlob.pbData, inputBytes.Length);

            if (!CryptProtectData(ref inBlob, "WindowsNotch.GeminiApiKey", IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out outBlob))
            {
                return string.Empty;
            }

            var protectedBytes = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, protectedBytes, 0, outBlob.cbData);
            return Convert.ToBase64String(protectedBytes);
        }
        catch
        {
            return string.Empty;
        }
        finally
        {
            if (inBlob.pbData != IntPtr.Zero) Marshal.FreeHGlobal(inBlob.pbData);
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
        }
    }

    public static string UnprotectString(string base64CipherText)
    {
        if (string.IsNullOrWhiteSpace(base64CipherText)) return string.Empty;
        byte[] cipherBytes;
        try
        {
            cipherBytes = Convert.FromBase64String(base64CipherText.Trim());
        }
        catch
        {
            return string.Empty;
        }

        var inBlob = new DataBlob();
        var outBlob = new DataBlob();
        try
        {
            inBlob.cbData = cipherBytes.Length;
            inBlob.pbData = Marshal.AllocHGlobal(cipherBytes.Length);
            Marshal.Copy(cipherBytes, 0, inBlob.pbData, cipherBytes.Length);

            if (!CryptUnprotectData(ref inBlob, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, IntPtr.Zero, CryptProtectUiForbidden, out outBlob))
            {
                return string.Empty;
            }

            var plainBytes = new byte[outBlob.cbData];
            Marshal.Copy(outBlob.pbData, plainBytes, 0, outBlob.cbData);
            return Encoding.UTF8.GetString(plainBytes).Trim();
        }
        catch
        {
            return string.Empty;
        }
        finally
        {
            if (inBlob.pbData != IntPtr.Zero) Marshal.FreeHGlobal(inBlob.pbData);
            if (outBlob.pbData != IntPtr.Zero) LocalFree(outBlob.pbData);
        }
    }
}

public sealed record GeminiLiveToolCall(string Id, string Name, JsonObject Args);

/// <summary>
/// Real-time spoken conversation engine ("Talk with the Notch" — Gemini Live) for .NET 8 WPF.
/// - Connects directly via ClientWebSocket to Gemini Live (models/gemini-3.8-live) using user's DPAPI-encrypted key.
/// - Captures 16kHz 16-bit mono PCM via native Windows winmm.dll waveIn and plays back 24kHz PCM via waveOut (zero NuGet).
/// - Supports Kore (default), Puck, Aoede, Charon, Fenrir, and Zephyr voices.
/// - Automatic half-duplex echo gate: mutes mic transmission while Notch is speaking + 550ms acoustic cooldown.
/// - Emits live captions for both sides (User + Notch), executes real PC tool calls, and auto-ends after 60s of silence or PC lock.
/// </summary>
public sealed class GeminiLiveService : IDisposable
{
    public static readonly string[] AvailableVoices = { "Kore", "Puck", "Aoede", "Charon", "Fenrir", "Zephyr" };
    private const string LiveModel = "models/gemini-3.8-live";
    private const int SilenceTimeoutSeconds = 60;
    private const int MusicSilenceTimeoutSeconds = 900; // 15 quiet minutes while music plays
    private const int AutoReconnectSeconds = 560; // ~9m20s seamless reconnect before Gemini's 10-min limit
    private const int EchoCooldownMs = 550;

    // WinMM native PCM audio constants
    private const ushort WaveFormatPcm = 1;
    private const uint WaveMapper = 0xFFFFFFFF;
    private const uint CallbackFunction = 0x00030000;
    private const uint WimData = 0x3C0;
    private const uint WomDone = 0x3BD;
    private const uint WhdrDone = 0x00000001;

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveFormatEx
    {
        public ushort wFormatTag;
        public ushort nChannels;
        public uint nSamplesPerSec;
        public uint nAvgBytesPerSec;
        public ushort nBlockAlign;
        public ushort wBitsPerSample;
        public ushort cbSize;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct WaveHdr
    {
        public IntPtr lpData;
        public uint dwBufferLength;
        public uint dwBytesRecorded;
        public IntPtr dwUser;
        public uint dwFlags;
        public uint dwLoops;
        public IntPtr lpNext;
        public IntPtr reserved;
    }

    private delegate void WaveCallback(IntPtr hWave, uint uMsg, IntPtr dwInstance, IntPtr dwParam1, IntPtr dwParam2);

    [DllImport("winmm.dll")] private static extern uint waveInOpen(out IntPtr phwi, uint uDeviceID, ref WaveFormatEx pwfx, WaveCallback dwCallback, IntPtr dwInstance, uint fdwOpen);
    [DllImport("winmm.dll")] private static extern uint waveInPrepareHeader(IntPtr hwi, IntPtr pwh, uint cbwh);
    [DllImport("winmm.dll")] private static extern uint waveInUnprepareHeader(IntPtr hwi, IntPtr pwh, uint cbwh);
    [DllImport("winmm.dll")] private static extern uint waveInAddBuffer(IntPtr hwi, IntPtr pwh, uint cbwh);
    [DllImport("winmm.dll")] private static extern uint waveInStart(IntPtr hwi);
    [DllImport("winmm.dll")] private static extern uint waveInStop(IntPtr hwi);
    [DllImport("winmm.dll")] private static extern uint waveInReset(IntPtr hwi);
    [DllImport("winmm.dll")] private static extern uint waveInClose(IntPtr hwi);

    [DllImport("winmm.dll")] private static extern uint waveOutOpen(out IntPtr phwo, uint uDeviceID, ref WaveFormatEx pwfx, WaveCallback dwCallback, IntPtr dwInstance, uint fdwOpen);
    [DllImport("winmm.dll")] private static extern uint waveOutPrepareHeader(IntPtr hwo, IntPtr pwh, uint cbwh);
    [DllImport("winmm.dll")] private static extern uint waveOutUnprepareHeader(IntPtr hwo, IntPtr pwh, uint cbwh);
    [DllImport("winmm.dll")] private static extern uint waveOutWrite(IntPtr hwo, IntPtr pwh, uint cbwh);
    [DllImport("winmm.dll")] private static extern uint waveOutReset(IntPtr hwo);
    [DllImport("winmm.dll")] private static extern uint waveOutClose(IntPtr hwo);

    private readonly SemaphoreSlim _wsSendLock = new(1, 1);
    private readonly object _audioLock = new();
    private readonly ConcurrentQueue<byte[]> _micSendQueue = new();
    private readonly ConcurrentQueue<IntPtr> _waveInRecycleQueue = new();
    private readonly ConcurrentQueue<IntPtr> _waveOutDoneQueue = new();
    private readonly List<(IntPtr HdrPtr, IntPtr BufPtr)> _waveInBuffers = new();
    private readonly ConcurrentDictionary<IntPtr, IntPtr> _waveOutPending = new();

    private ClientWebSocket? _ws;
    private CancellationTokenSource? _cts;
    private IntPtr _hWaveIn = IntPtr.Zero;
    private IntPtr _hWaveOut = IntPtr.Zero;
    private WaveCallback? _waveInCallbackRef;
    private WaveCallback? _waveOutCallbackRef;

    private volatile bool _isActive;
    private volatile bool _modelTurnActive;
    private volatile bool _isReconnecting;
    private int _pendingOutBuffers;
    private long _echoCooldownUntilTicks;
    private long _lastActivityUtcTicks;
    private long _sessionStartedUtcTicks;
    private bool _setupCompleteSentGreeting;
    private string _activeApiKey = string.Empty;
    private string _activeInitialPrompt = string.Empty;

    public bool IsActive => _isActive;
    public bool IsSpeaking => _modelTurnActive || Volatile.Read(ref _pendingOutBuffers) > 0 || DateTimeOffset.UtcNow.UtcTicks < Interlocked.Read(ref _echoCooldownUntilTicks);
    public string VoiceName { get; private set; } = "Kore";

    public Func<bool>? IsMusicPlayingProvider { get; set; }
    public Func<string>? ContinuationContextProvider { get; set; }

    public event Action<string>? StatusChanged; // "connecting" | "live" | "speaking" | "disconnected"
    public event Action<string>? UserCaptionReceived;
    public event Action<string>? NotchCaptionReceived;
    public event Action<string>? SessionEnded;
    public event Action<string>? ErrorOccurred;
    public Func<GeminiLiveToolCall, Task<string>>? ToolExecutor { get; set; }

    public async Task<(bool Started, string Message)> StartAsync(
        string apiKey,
        string voiceName,
        string desktopContextSummary,
        string? initialPrompt = null)
    {
        if (_isActive)
        {
            if (!string.IsNullOrWhiteSpace(initialPrompt))
            {
                await InjectPromptAsync(initialPrompt);
            }
            return (true, "Already connected.");
        }

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return (false, "Add your Gemini API key in Control → Voice Setup first.");
        }

        VoiceName = Array.Exists(AvailableVoices, v => string.Equals(v, voiceName, StringComparison.OrdinalIgnoreCase))
            ? voiceName
            : "Kore";

        _activeApiKey = apiKey.Trim();
        _activeInitialPrompt = initialPrompt?.Trim() ?? string.Empty;
        _cts = new CancellationTokenSource();
        _ws = new ClientWebSocket();
        _setupCompleteSentGreeting = false;
        _modelTurnActive = false;
        _isReconnecting = false;
        Interlocked.Exchange(ref _pendingOutBuffers, 0);
        Interlocked.Exchange(ref _echoCooldownUntilTicks, 0);
        Interlocked.Exchange(ref _sessionStartedUtcTicks, DateTimeOffset.UtcNow.UtcTicks);
        TouchActivity();

        StatusChanged?.Invoke("connecting");

        try
        {
            var uri = new Uri(
                $"wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent?key={Uri.EscapeDataString(_activeApiKey)}");
            await _ws.ConnectAsync(uri, _cts.Token);

            bool audioOk = await Task.Run(OpenAudioDevices);
            if (!audioOk)
            {
                await StopAsync("Microphone or audio output unavailable.");
                return (false, "Could not open Windows microphone or speaker device.");
            }

            _isActive = true;
            await SendSetupAsync(VoiceName, desktopContextSummary, _cts.Token);

            _ = Task.Run(() => ReceiveLoopAsync(_cts.Token));
            _ = Task.Run(() => MicSendLoopAsync(_cts.Token));
            _ = Task.Run(() => WaveOutCleanupLoopAsync(_cts.Token));
            _ = Task.Run(() => SilenceWatchdogLoopAsync(_cts.Token));

            return (true, $"Connected to Gemini Live ({VoiceName}).");
        }
        catch (Exception ex)
        {
            await StopAsync(null);
            var msg = $"Gemini Live connection failed: {ex.Message}";
            ErrorOccurred?.Invoke(msg);
            return (false, msg);
        }
    }

    public async Task InjectPromptAsync(string text)
    {
        if (!_isActive || _ws is null || _ws.State != WebSocketState.Open || string.IsNullOrWhiteSpace(text))
            return;

        TouchActivity();
        var trigger = new JsonObject
        {
            ["clientContent"] = new JsonObject
            {
                ["turns"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["role"] = "user",
                        ["parts"] = new JsonArray { new JsonObject { ["text"] = text.Trim() } }
                    }
                },
                ["turnComplete"] = true
            }
        };
        try { await SendJsonAsync(trigger.ToJsonString(), _cts?.Token ?? CancellationToken.None); }
        catch { }
    }

    private void TouchActivity()
    {
        Interlocked.Exchange(ref _lastActivityUtcTicks, DateTimeOffset.UtcNow.UtcTicks);
    }

    private async Task SendSetupAsync(string voiceName, string contextSummary, CancellationToken ct)
    {
        var setupObj = new JsonObject
        {
            ["setup"] = new JsonObject
            {
                ["model"] = LiveModel,
                ["generationConfig"] = new JsonObject
                {
                    ["responseModalities"] = new JsonArray("AUDIO"),
                    ["speechConfig"] = new JsonObject
                    {
                        ["voiceConfig"] = new JsonObject
                        {
                            ["prebuiltVoiceConfig"] = new JsonObject
                            {
                                ["voiceName"] = voiceName
                            }
                        }
                    }
                },
                ["inputAudioTranscription"] = new JsonObject(),
                ["outputAudioTranscription"] = new JsonObject(),
                ["systemInstruction"] = new JsonObject
                {
                    ["parts"] = new JsonArray
                    {
                        new JsonObject
                        {
                            ["text"] =
                                "You are Windows Notch, a warm, crisp real-time Windows desktop & Android phone companion floating at the top of the screen. " +
                                "Speak naturally in 1 to 2 concise sentences. " +
                                "SAFETY & PRIVACY RULES: " +
                                "1) NEVER send any chat message without first calling draft_message, reading it back aloud verbatim ('To <name> on <platform>: \"<msg>\" Send it?'), and waiting for explicit user yes before calling confirm_send_message. If they change words, call update_message_draft and read back again. " +
                                "2) NEVER restart or shut down the PC by voice (those stay strictly on buttons and gestures). " +
                                "3) Save user's name, custom assistant name, and hobbies via update_user_profile; save personal goals, plans, deadlines, or agreements via save_long_term_note and follow up naturally; remove finished notes via complete_long_term_note. " +
                                "4) After play_music, stay connected so the user can say 'stop it', 'next song', or keep chatting. " +
                                $"Personalization, memory & live PC snapshot:\n{contextSummary}"
                        }
                    }
                },
                ["tools"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["functionDeclarations"] = BuildToolDeclarations()
                    }
                }
            }
        };

        await SendJsonAsync(setupObj.ToJsonString(), ct);
    }

    private static JsonArray BuildToolDeclarations()
    {
        static JsonObject Decl(string name, string description, JsonObject properties, params string[] required)
        {
            var reqArr = new JsonArray();
            foreach (var r in required) reqArr.Add(r);
            return new JsonObject
            {
                ["name"] = name,
                ["description"] = description,
                ["parameters"] = new JsonObject
                {
                    ["type"] = "OBJECT",
                    ["properties"] = properties,
                    ["required"] = reqArr
                }
            };
        }

        return new JsonArray
        {
            Decl("set_volume", "Set or mute Windows system volume (0 to 100).",
                new JsonObject
                {
                    ["level"] = new JsonObject { ["type"] = "INTEGER", ["description"] = "Volume level 0-100." },
                    ["mute"] = new JsonObject { ["type"] = "BOOLEAN", ["description"] = "True to mute, false to unmute." }
                }),
            Decl("set_brightness", "Set screen brightness (10 to 100).",
                new JsonObject
                {
                    ["level"] = new JsonObject { ["type"] = "INTEGER", ["description"] = "Brightness percentage 10-100." }
                }, "level"),
            Decl("play_music", "Search and play a song or artist while keeping the live conversation open.",
                new JsonObject
                {
                    ["query"] = new JsonObject { ["type"] = "STRING", ["description"] = "Song title or artist to play." }
                }, "query"),
            Decl("control_media", "Control active Windows music/video playback (play_pause, stop, next, previous).",
                new JsonObject
                {
                    ["action"] = new JsonObject { ["type"] = "STRING", ["description"] = "One of: play_pause, stop, next, previous" }
                }, "action"),
            Decl("watch_screen", "Start or stop Watch & Help screen monitoring while coding or doing homework.",
                new JsonObject
                {
                    ["action"] = new JsonObject { ["type"] = "STRING", ["description"] = "start or stop" },
                    ["goal"] = new JsonObject { ["type"] = "STRING", ["description"] = "What to watch for, e.g. coding, homework, math." },
                    ["duration_minutes"] = new JsonObject { ["type"] = "INTEGER", ["description"] = "Minutes to watch (default 60)." }
                }, "action"),
            Decl("find_my_phone", "Ring the linked Android phone loudly (even on silent) with vibration for 30 seconds.",
                new JsonObject
                {
                    ["duration_seconds"] = new JsonObject { ["type"] = "INTEGER", ["description"] = "Ring duration in seconds (default 30)." }
                }),
            Decl("send_to_phone", "Send a local file path or web link to the linked Android phone (lands in Download/Notch).",
                new JsonObject
                {
                    ["target"] = new JsonObject { ["type"] = "STRING", ["description"] = "Local file path or HTTPS link to send." }
                }, "target"),
            Decl("save_contact_nickname", "Save a person's nickname, full name, platform, and handle/phone locally.",
                new JsonObject
                {
                    ["nickname"] = new JsonObject { ["type"] = "STRING", ["description"] = "Nickname e.g. Mama, Bro." },
                    ["full_name"] = new JsonObject { ["type"] = "STRING", ["description"] = "Real display name e.g. Mukamana Alice." },
                    ["platform"] = new JsonObject { ["type"] = "STRING", ["description"] = "WhatsApp, Instagram, Telegram, or SMS." },
                    ["handle_or_phone"] = new JsonObject { ["type"] = "STRING", ["description"] = "Optional phone number or @username." }
                }, "nickname", "full_name"),
            Decl("draft_message", "Prepare a chat message draft (NEVER sends until user confirms). Always read back the returned prompt.",
                new JsonObject
                {
                    ["recipient"] = new JsonObject { ["type"] = "STRING", ["description"] = "Nickname or contact name." },
                    ["message"] = new JsonObject { ["type"] = "STRING", ["description"] = "Exact message text to send." },
                    ["platform"] = new JsonObject { ["type"] = "STRING", ["description"] = "Optional platform: WhatsApp, Instagram, Telegram." }
                }, "recipient", "message"),
            Decl("update_message_draft", "Update wording of the pending chat draft and read back again for confirmation.",
                new JsonObject
                {
                    ["message"] = new JsonObject { ["type"] = "STRING", ["description"] = "Revised message text." }
                }, "message"),
            Decl("confirm_send_message", "Send (confirm=true) or cancel (confirm=false) the pending chat draft ONLY after user explicitly says yes or no.",
                new JsonObject
                {
                    ["confirm"] = new JsonObject { ["type"] = "BOOLEAN", ["description"] = "True only after explicit yes." }
                }, "confirm"),
            Decl("read_latest_messages", "Read the latest chat messages from Chats tab (optionally filtered by contact nickname/name).",
                new JsonObject
                {
                    ["contact"] = new JsonObject { ["type"] = "STRING", ["description"] = "Optional contact name or nickname, e.g. Bro." }
                }),
            Decl("write_document", "Create a letter, email, essay, CV, note, list, or code file (.docx, .txt, .md, .py, etc.) safely on this PC.",
                new JsonObject
                {
                    ["file_name"] = new JsonObject { ["type"] = "STRING", ["description"] = "Filename e.g. CoverLetter.docx or Notes.txt" },
                    ["content"] = new JsonObject { ["type"] = "STRING", ["description"] = "Full document or code text." },
                    ["location"] = new JsonObject { ["type"] = "STRING", ["description"] = "Desktop, Documents, Downloads, Documents\\Letters, or explicit path like D:\\School." },
                    ["allow_overwrite"] = new JsonObject { ["type"] = "BOOLEAN", ["description"] = "False by default; only true if user explicitly asked to overwrite." }
                }, "file_name", "content"),
            Decl("update_user_profile", "Remember the user's name, custom assistant name, or hobbies locally in profile.json.",
                new JsonObject
                {
                    ["user_name"] = new JsonObject { ["type"] = "STRING", ["description"] = "User's name." },
                    ["assistant_name"] = new JsonObject { ["type"] = "STRING", ["description"] = "Custom name for the notch e.g. Zuri." },
                    ["hobbies"] = new JsonObject { ["type"] = "STRING", ["description"] = "Comma-separated hobbies/interests." }
                }),
            Decl("save_long_term_note", "Save a short long-term goal, deadline, plan, or agreement to follow up on in future chats.",
                new JsonObject
                {
                    ["note"] = new JsonObject { ["type"] = "STRING", ["description"] = "Short note e.g. 'Maths exam on 15 December'." },
                    ["due_hint"] = new JsonObject { ["type"] = "STRING", ["description"] = "Optional date/timeframe hint." }
                }, "note"),
            Decl("complete_long_term_note", "Remove a finished long-term note once completed.",
                new JsonObject
                {
                    ["query"] = new JsonObject { ["type"] = "STRING", ["description"] = "Keyword matching the completed note." }
                }, "query"),
            Decl("search_past_chats", "Search the last 300 stored conversation exchanges for an older topic.",
                new JsonObject
                {
                    ["query"] = new JsonObject { ["type"] = "STRING", ["description"] = "Search keywords e.g. birthday plan." }
                }, "query"),
            Decl("forget_conversations", "Clear all stored conversation history (talk-memory.json) and long-term notes (talk-notes.json).",
                new JsonObject
                {
                    ["confirm"] = new JsonObject { ["type"] = "BOOLEAN", ["description"] = "True when user asks to forget conversations." }
                }, "confirm"),
            Decl("add_todo", "Add a reminder or to-do item to the Notch to-do list.",
                new JsonObject
                {
                    ["title"] = new JsonObject { ["type"] = "STRING", ["description"] = "Task text with optional due time like 'call mom at 5pm'." }
                }, "title"),
            Decl("open_app", "Launch or focus any Windows app (chrome, edge, vscode, spotify, whatsapp, discord, telegram, word, explorer, etc.), optionally with a Chrome/Edge profile name and HTTPS URL.",
                new JsonObject
                {
                    ["name"] = new JsonObject { ["type"] = "STRING", ["description"] = "Application name." },
                    ["profile"] = new JsonObject { ["type"] = "STRING", ["description"] = "Optional Chrome or Edge profile folder or display name (e.g. 'Profile 1', 'Work', 'Default')." },
                    ["url"] = new JsonObject { ["type"] = "STRING", ["description"] = "Optional HTTPS URL to open in that browser profile." }
                }, "name"),
            Decl("browser_chat_copilot", "Run a multi-step browser profile and DM chat analysis workflow (e.g. open Chrome Profile 1, open Instagram, check messages with Person1, and draft reply options for human approval).",
                new JsonObject
                {
                    ["instruction"] = new JsonObject { ["type"] = "STRING", ["description"] = "Natural-language multi-step instruction." }
                }, "instruction"),
            Decl("switch_tab", "Open a specific Windows Notch tab (Media, Apps, Shelf, Control, Chats, Search, Activity, Alerts, Todo).",
                new JsonObject
                {
                    ["tab"] = new JsonObject { ["type"] = "STRING", ["description"] = "Tab name." }
                }, "tab"),
            Decl("control_power", "Lock or sleep Windows, or cancel a countdown. Restart and shut down are NOT voice actions.",
                new JsonObject
                {
                    ["action"] = new JsonObject { ["type"] = "STRING", ["description"] = "One of: lock, sleep, cancel" }
                }, "action"),
            Decl("toggle_roaming", "Pop out or dock the floating 3D robot companion.",
                new JsonObject
                {
                    ["roam"] = new JsonObject { ["type"] = "BOOLEAN", ["description"] = "True to roam freely, false to dock." }
                }, "roam"),
            Decl("start_break", "Start a healthy eye-rest break overlay right now.",
                new JsonObject
                {
                    ["confirm"] = new JsonObject { ["type"] = "BOOLEAN", ["description"] = "True to start break." }
                }),
            Decl("open_privacy_standby", "Toggle the Privacy Standby clock screen.",
                new JsonObject
                {
                    ["confirm"] = new JsonObject { ["type"] = "BOOLEAN", ["description"] = "True to toggle privacy screen." }
                }),
            Decl("get_system_status", "Read current time, battery percentage, phone battery, active track, and pending tasks.",
                new JsonObject
                {
                    ["include_todos"] = new JsonObject { ["type"] = "BOOLEAN", ["description"] = "Include pending todo count." }
                })
        };
    }

    private async Task SendInitialGreetingTriggerAsync(CancellationToken ct)
    {
        var greetingPrompt = string.IsNullOrWhiteSpace(_activeInitialPrompt)
            ? "Hello! Please give me a brief warm greeting and let me know you're listening."
            : _activeInitialPrompt;
        _activeInitialPrompt = string.Empty;

        var trigger = new JsonObject
        {
            ["clientContent"] = new JsonObject
            {
                ["turns"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["role"] = "user",
                        ["parts"] = new JsonArray
                        {
                            new JsonObject { ["text"] = greetingPrompt }
                        }
                    }
                },
                ["turnComplete"] = true
            }
        };
        await SendJsonAsync(trigger.ToJsonString(), ct);
    }

    private async Task SendJsonAsync(string json, CancellationToken ct)
    {
        if (_ws is null || _ws.State != WebSocketState.Open) return;
        var bytes = Encoding.UTF8.GetBytes(json);
        await _wsSendLock.WaitAsync(ct);
        try
        {
            if (_ws is not null && _ws.State == WebSocketState.Open)
            {
                await _ws.SendAsync(new ArraySegment<byte>(bytes), WebSocketMessageType.Text, true, ct);
            }
        }
        finally
        {
            _wsSendLock.Release();
        }
    }

    private async Task ReceiveLoopAsync(CancellationToken ct)
    {
        var buf = new byte[65536];
        using var ms = new MemoryStream();
        try
        {
            while (!ct.IsCancellationRequested && _ws is not null && _ws.State == WebSocketState.Open)
            {
                ms.SetLength(0);
                WebSocketReceiveResult result;
                do
                {
                    result = await _ws.ReceiveAsync(new ArraySegment<byte>(buf), ct);
                    if (result.MessageType == WebSocketMessageType.Close)
                    {
                        await StopAsync("Gemini Live conversation ended.");
                        return;
                    }
                    ms.Write(buf, 0, result.Count);
                } while (!result.EndOfMessage);

                var raw = Encoding.UTF8.GetString(ms.ToArray());
                await HandleServerMessageAsync(raw, ct);
            }
        }
        catch (OperationCanceledException) { }
        catch (Exception ex)
        {
            if (_isActive)
            {
                ErrorOccurred?.Invoke($"Gemini Live disconnected: {ex.Message}");
                await StopAsync(null);
            }
        }
    }

    private async Task HandleServerMessageAsync(string rawJson, CancellationToken ct)
    {
        JsonNode? root;
        try { root = JsonNode.Parse(rawJson); }
        catch { return; }
        if (root is null) return;

        // 1. Setup complete -> start mic & have Notch greet the user immediately!
        if (root["setupComplete"] is not null && !_setupCompleteSentGreeting)
        {
            _setupCompleteSentGreeting = true;
            TouchActivity();
            StatusChanged?.Invoke("live");
            if (_hWaveIn != IntPtr.Zero)
            {
                waveInStart(_hWaveIn);
            }
            await SendInitialGreetingTriggerAsync(ct);
            return;
        }

        // 2. Server content (captions + 24kHz PCM audio + turn completion)
        var serverContent = root["serverContent"];
        if (serverContent is not null)
        {
            var inText = serverContent["inputTranscription"]?["text"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(inText))
            {
                TouchActivity();
                UserCaptionReceived?.Invoke(inText);
            }

            var outText = serverContent["outputTranscription"]?["text"]?.GetValue<string>();
            if (!string.IsNullOrWhiteSpace(outText))
            {
                TouchActivity();
                NotchCaptionReceived?.Invoke(outText);
            }

            var parts = serverContent["modelTurn"]?["parts"]?.AsArray();
            if (parts is not null)
            {
                foreach (var part in parts)
                {
                    var b64 = part?["inlineData"]?["data"]?.GetValue<string>();
                    if (!string.IsNullOrEmpty(b64))
                    {
                        TouchActivity();
                        _modelTurnActive = true;
                        StatusChanged?.Invoke("speaking");
                        QueuePcm24kPlayback(b64);
                    }
                }
            }

            if (serverContent["interrupted"]?.GetValue<bool>() == true)
            {
                _modelTurnActive = false;
                FlushPlayback();
                Interlocked.Exchange(ref _echoCooldownUntilTicks, DateTimeOffset.UtcNow.AddMilliseconds(250).UtcTicks);
                StatusChanged?.Invoke("live");
            }

            if (serverContent["turnComplete"]?.GetValue<bool>() == true)
            {
                _modelTurnActive = false;
                if (Volatile.Read(ref _pendingOutBuffers) == 0)
                {
                    Interlocked.Exchange(ref _echoCooldownUntilTicks, DateTimeOffset.UtcNow.AddMilliseconds(EchoCooldownMs).UtcTicks);
                    StatusChanged?.Invoke("live");
                }
            }
        }

        // 3. Tool / Function calls -> execute on PC and send toolResponse back to Gemini
        var toolCalls = root["toolCall"]?["functionCalls"]?.AsArray();
        if (toolCalls is not null && toolCalls.Count > 0)
        {
            TouchActivity();
            var responses = new JsonArray();
            foreach (var callNode in toolCalls)
            {
                var id = callNode?["id"]?.GetValue<string>() ?? Guid.NewGuid().ToString("N");
                var name = callNode?["name"]?.GetValue<string>() ?? string.Empty;
                var args = callNode?["args"]?.AsObject() ?? new JsonObject();

                string outcome = "Done.";
                if (ToolExecutor is not null)
                {
                    try { outcome = await ToolExecutor(new GeminiLiveToolCall(id, name, args)); }
                    catch (Exception ex) { outcome = $"Error: {ex.Message}"; }
                }

                responses.Add(new JsonObject
                {
                    ["id"] = id,
                    ["name"] = name,
                    ["response"] = new JsonObject { ["result"] = outcome }
                });
            }

            var toolResp = new JsonObject
            {
                ["toolResponse"] = new JsonObject
                {
                    ["functionResponses"] = responses
                }
            };
            await SendJsonAsync(toolResp.ToJsonString(), ct);
        }
    }

    private async Task MicSendLoopAsync(CancellationToken ct)
    {
        var silenceFrame = new byte[1920]; // 60ms of 16kHz 16-bit mono silence
        string silenceB64 = Convert.ToBase64String(silenceFrame);

        try
        {
            while (!ct.IsCancellationRequested && _isActive)
            {
                // Recycle completed waveIn buffers safely OUTSIDE OnWaveInCallback (prevents WinMM driver deadlocks)
                while (_waveInRecycleQueue.TryDequeue(out var recycledHdr))
                {
                    lock (_audioLock)
                    {
                        if (_isActive && _hWaveIn != IntPtr.Zero)
                        {
                            try { waveInAddBuffer(_hWaveIn, recycledHdr, (uint)Marshal.SizeOf<WaveHdr>()); } catch { }
                        }
                    }
                }

                if (_micSendQueue.TryDequeue(out var pcm))
                {
                    // Echo protection: while Notch speaks (+ acoustic tail), mute mic by sending silence
                    if (IsSpeaking || _isReconnecting)
                    {
                        var silentPayload = $"{{\"realtimeInput\":{{\"audio\":{{\"mimeType\":\"audio/pcm;rate=16000\",\"data\":\"{silenceB64}\"}}}}}}";
                        await SendJsonAsync(silentPayload, ct);
                        continue;
                    }

                    bool musicPlaying = IsMusicPlayingProvider?.Invoke() == true;
                    double rms = ComputePcm16Rms(pcm);

                    // When music is playing, only pass clearly louder near-field human voice to Gemini so it never answers lyrics
                    if (musicPlaying && rms < 0.048)
                    {
                        var silentPayload = $"{{\"realtimeInput\":{{\"audio\":{{\"mimeType\":\"audio/pcm;rate=16000\",\"data\":\"{silenceB64}\"}}}}}}";
                        await SendJsonAsync(silentPayload, ct);
                        continue;
                    }

                    if (rms > (musicPlaying ? 0.048 : 0.018))
                    {
                        TouchActivity();
                    }

                    var b64 = Convert.ToBase64String(pcm);
                    var payload = $"{{\"realtimeInput\":{{\"audio\":{{\"mimeType\":\"audio/pcm;rate=16000\",\"data\":\"{b64}\"}}}}}}";
                    await SendJsonAsync(payload, ct);
                }
                else
                {
                    await Task.Delay(15, ct);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch { }
    }

    private async Task WaveOutCleanupLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && _isActive)
            {
                bool drained = false;
                while (_waveOutDoneQueue.TryDequeue(out var hdrPtr))
                {
                    drained = true;
                    ReleaseWaveOutHeader(hdrPtr);
                }
                if (!drained)
                {
                    await Task.Delay(20, ct);
                }
            }
        }
        catch (OperationCanceledException) { }
        catch { }
    }

    private async Task SilenceWatchdogLoopAsync(CancellationToken ct)
    {
        try
        {
            while (!ct.IsCancellationRequested && _isActive)
            {
                await Task.Delay(2000, ct);
                if (!_isActive || IsSpeaking || _isReconnecting) continue;

                // 1. Seamless auto-reconnect before Gemini's ~10-minute session limit
                var sessionAge = TimeSpan.FromTicks(DateTimeOffset.UtcNow.UtcTicks - Interlocked.Read(ref _sessionStartedUtcTicks));
                if (sessionAge.TotalSeconds >= AutoReconnectSeconds)
                {
                    await SeamlessReconnectAsync(ct);
                    continue;
                }

                // 2. Silence timeout: 15 minutes while music is playing, 1 minute otherwise
                bool musicPlaying = IsMusicPlayingProvider?.Invoke() == true;
                int timeoutSec = musicPlaying ? MusicSilenceTimeoutSeconds : SilenceTimeoutSeconds;
                var lastTicks = Interlocked.Read(ref _lastActivityUtcTicks);
                var elapsed = TimeSpan.FromTicks(DateTimeOffset.UtcNow.UtcTicks - lastTicks);
                if (elapsed.TotalSeconds >= timeoutSec)
                {
                    string msg = musicPlaying
                        ? "Ended Gemini Live after 15 quiet minutes with music."
                        : "Ended Gemini Live after 1 minute of silence.";
                    await StopAsync(msg);
                    return;
                }
            }
        }
        catch (OperationCanceledException) { }
    }

    private async Task SeamlessReconnectAsync(CancellationToken ct)
    {
        if (!_isActive || _isReconnecting || string.IsNullOrWhiteSpace(_activeApiKey)) return;
        _isReconnecting = true;
        try
        {
            var freshSocket = new ClientWebSocket();
            var uri = new Uri(
                $"wss://generativelanguage.googleapis.com/ws/google.ai.generativelanguage.v1beta.GenerativeService.BidiGenerateContent?key={Uri.EscapeDataString(_activeApiKey)}");
            await freshSocket.ConnectAsync(uri, ct);

            var oldSocket = _ws;
            _ws = freshSocket;
            _setupCompleteSentGreeting = true; // Continue seamlessly without repeating the intro greeting
            Interlocked.Exchange(ref _sessionStartedUtcTicks, DateTimeOffset.UtcNow.UtcTicks);

            string summary = ContinuationContextProvider?.Invoke() ?? "Continuing the active conversation seamlessly.";
            await SendSetupAsync(VoiceName, summary, ct);

            if (oldSocket is not null)
            {
                try { oldSocket.Dispose(); } catch { }
            }
            _ = Task.Run(() => ReceiveLoopAsync(ct));
            StatusChanged?.Invoke("live");
        }
        catch
        {
            // Keep running or allow normal disconnect handler
        }
        finally
        {
            _isReconnecting = false;
        }
    }

    private static double ComputePcm16Rms(byte[] pcm)
    {
        int samples = pcm.Length / 2;
        if (samples == 0) return 0;
        double sumSq = 0;
        for (int i = 0; i < samples; i++)
        {
            short s = (short)(pcm[i * 2] | (pcm[i * 2 + 1] << 8));
            double norm = s / 32768.0;
            sumSq += norm * norm;
        }
        return Math.Sqrt(sumSq / samples);
    }

    private bool OpenAudioDevices()
    {
        try
        {
            // 1. Open 16kHz 16-bit mono waveIn (microphone)
            var inFmt = new WaveFormatEx
            {
                wFormatTag = WaveFormatPcm,
                nChannels = 1,
                nSamplesPerSec = 16000,
                wBitsPerSample = 16,
                nBlockAlign = 2,
                nAvgBytesPerSec = 32000,
                cbSize = 0
            };
            _waveInCallbackRef = OnWaveInCallback;
            if (waveInOpen(out _hWaveIn, WaveMapper, ref inFmt, _waveInCallbackRef, IntPtr.Zero, CallbackFunction) != 0)
            {
                return false;
            }

            const int chunkBytes = 1920; // 60ms @ 16kHz mono 16-bit
            int hdrSize = Marshal.SizeOf<WaveHdr>();
            for (int i = 0; i < 4; i++)
            {
                IntPtr bufPtr = Marshal.AllocHGlobal(chunkBytes);
                IntPtr hdrPtr = Marshal.AllocHGlobal(hdrSize);
                var hdr = new WaveHdr { lpData = bufPtr, dwBufferLength = chunkBytes };
                Marshal.StructureToPtr(hdr, hdrPtr, false);
                waveInPrepareHeader(_hWaveIn, hdrPtr, (uint)hdrSize);
                waveInAddBuffer(_hWaveIn, hdrPtr, (uint)hdrSize);
                _waveInBuffers.Add((hdrPtr, bufPtr));
            }

            // 2. Open 24kHz 16-bit mono waveOut (Gemini Live native audio playback)
            var outFmt = new WaveFormatEx
            {
                wFormatTag = WaveFormatPcm,
                nChannels = 1,
                nSamplesPerSec = 24000,
                wBitsPerSample = 16,
                nBlockAlign = 2,
                nAvgBytesPerSec = 48000,
                cbSize = 0
            };
            _waveOutCallbackRef = OnWaveOutCallback;
            if (waveOutOpen(out _hWaveOut, WaveMapper, ref outFmt, _waveOutCallbackRef, IntPtr.Zero, CallbackFunction) != 0)
            {
                CloseAudioDevices();
                return false;
            }

            return true;
        }
        catch
        {
            CloseAudioDevices();
            return false;
        }
    }

    private void OnWaveInCallback(IntPtr hWave, uint uMsg, IntPtr dwInstance, IntPtr dwParam1, IntPtr dwParam2)
    {
        // IMPORTANT (WinMM specification): Never invoke waveIn* APIs inside the audio callback!
        if (uMsg != WimData || !_isActive || dwParam1 == IntPtr.Zero) return;
        try
        {
            var hdr = Marshal.PtrToStructure<WaveHdr>(dwParam1);
            if (hdr.dwBytesRecorded > 0 && _micSendQueue.Count < 25)
            {
                var data = new byte[hdr.dwBytesRecorded];
                Marshal.Copy(hdr.lpData, data, 0, (int)hdr.dwBytesRecorded);
                _micSendQueue.Enqueue(data);
            }
            _waveInRecycleQueue.Enqueue(dwParam1);
        }
        catch { }
    }

    private void QueuePcm24kPlayback(string base64Pcm)
    {
        if (!_isActive) return;
        byte[] pcm;
        try { pcm = Convert.FromBase64String(base64Pcm); }
        catch { return; }
        if (pcm.Length == 0) return;

        lock (_audioLock)
        {
            if (_hWaveOut == IntPtr.Zero || !_isActive) return;
            int hdrSize = Marshal.SizeOf<WaveHdr>();
            IntPtr bufPtr = Marshal.AllocHGlobal(pcm.Length);
            IntPtr hdrPtr = Marshal.AllocHGlobal(hdrSize);
            Marshal.Copy(pcm, 0, bufPtr, pcm.Length);
            var hdr = new WaveHdr { lpData = bufPtr, dwBufferLength = (uint)pcm.Length };
            Marshal.StructureToPtr(hdr, hdrPtr, false);

            if (waveOutPrepareHeader(_hWaveOut, hdrPtr, (uint)hdrSize) == 0)
            {
                _waveOutPending[hdrPtr] = bufPtr;
                Interlocked.Increment(ref _pendingOutBuffers);
                if (waveOutWrite(_hWaveOut, hdrPtr, (uint)hdrSize) != 0)
                {
                    ReleaseWaveOutHeader(hdrPtr);
                }
            }
            else
            {
                Marshal.FreeHGlobal(hdrPtr);
                Marshal.FreeHGlobal(bufPtr);
            }
        }
    }

    private void OnWaveOutCallback(IntPtr hWave, uint uMsg, IntPtr dwInstance, IntPtr dwParam1, IntPtr dwParam2)
    {
        // IMPORTANT (WinMM specification): Never call waveOutUnprepareHeader inside the audio callback!
        if (uMsg != WomDone || dwParam1 == IntPtr.Zero) return;
        _waveOutDoneQueue.Enqueue(dwParam1);
    }

    private void ReleaseWaveOutHeader(IntPtr hdrPtr)
    {
        if (_waveOutPending.TryRemove(hdrPtr, out var bufPtr))
        {
            lock (_audioLock)
            {
                try
                {
                    if (_hWaveOut != IntPtr.Zero)
                    {
                        waveOutUnprepareHeader(_hWaveOut, hdrPtr, (uint)Marshal.SizeOf<WaveHdr>());
                    }
                }
                catch { }
            }
            try { Marshal.FreeHGlobal(hdrPtr); } catch { }
            try { Marshal.FreeHGlobal(bufPtr); } catch { }

            int rem = Interlocked.Decrement(ref _pendingOutBuffers);
            if (rem <= 0)
            {
                Interlocked.Exchange(ref _pendingOutBuffers, 0);
                Interlocked.Exchange(ref _echoCooldownUntilTicks, DateTimeOffset.UtcNow.AddMilliseconds(EchoCooldownMs).UtcTicks);
                if (_isActive && !_modelTurnActive)
                {
                    StatusChanged?.Invoke("live");
                }
            }
        }
    }

    private void FlushPlayback()
    {
        lock (_audioLock)
        {
            if (_hWaveOut != IntPtr.Zero)
            {
                try { waveOutReset(_hWaveOut); } catch { }
            }
        }
        while (_waveOutDoneQueue.TryDequeue(out var doneHdr))
        {
            ReleaseWaveOutHeader(doneHdr);
        }
        foreach (var kvp in _waveOutPending.ToArray())
        {
            ReleaseWaveOutHeader(kvp.Key);
        }
        Interlocked.Exchange(ref _pendingOutBuffers, 0);
    }

    private void CloseAudioDevices()
    {
        lock (_audioLock)
        {
            if (_hWaveIn != IntPtr.Zero)
            {
                var hIn = _hWaveIn;
                _hWaveIn = IntPtr.Zero;
                try { waveInStop(hIn); } catch { }
                try { waveInReset(hIn); } catch { }
                while (_waveInRecycleQueue.TryDequeue(out _)) { }
                int hdrSize = Marshal.SizeOf<WaveHdr>();
                foreach (var (hdrPtr, bufPtr) in _waveInBuffers)
                {
                    try { waveInUnprepareHeader(hIn, hdrPtr, (uint)hdrSize); } catch { }
                    try { Marshal.FreeHGlobal(hdrPtr); } catch { }
                    try { Marshal.FreeHGlobal(bufPtr); } catch { }
                }
                _waveInBuffers.Clear();
                try { waveInClose(hIn); } catch { }
            }

            if (_hWaveOut != IntPtr.Zero)
            {
                try { waveOutReset(_hWaveOut); } catch { }
                while (_waveOutDoneQueue.TryDequeue(out _)) { }
                int hdrSize = Marshal.SizeOf<WaveHdr>();
                foreach (var kvp in _waveOutPending.ToArray())
                {
                    if (_waveOutPending.TryRemove(kvp.Key, out var bufPtr))
                    {
                        try { waveOutUnprepareHeader(_hWaveOut, kvp.Key, (uint)hdrSize); } catch { }
                        try { Marshal.FreeHGlobal(kvp.Key); } catch { }
                        try { Marshal.FreeHGlobal(bufPtr); } catch { }
                    }
                }
                Interlocked.Exchange(ref _pendingOutBuffers, 0);
                var hOut = _hWaveOut;
                _hWaveOut = IntPtr.Zero;
                try { waveOutClose(hOut); } catch { }
            }
        }
    }

    public async Task StopAsync(string? reason = null)
    {
        bool wasActive = _isActive;
        _isActive = false;
        _modelTurnActive = false;
        Interlocked.Exchange(ref _echoCooldownUntilTicks, 0);

        try { _cts?.Cancel(); } catch { }
        await Task.Run(CloseAudioDevices);

        while (_micSendQueue.TryDequeue(out _)) { }

        if (_ws is not null)
        {
            var sock = _ws;
            _ws = null;
            try
            {
                if (sock.State == WebSocketState.Open)
                {
                    using var closeCts = new CancellationTokenSource(500);
                    await sock.CloseAsync(WebSocketCloseStatus.NormalClosure, "Ended", closeCts.Token);
                }
            }
            catch { }
            try { sock.Dispose(); } catch { }
        }

        try { _cts?.Dispose(); } catch { }
        _cts = null;

        StatusChanged?.Invoke("disconnected");
        if (wasActive && !string.IsNullOrWhiteSpace(reason))
        {
            SessionEnded?.Invoke(reason);
        }
    }

    public void StopForLock()
    {
        _ = StopAsync("Ended Gemini Live because Windows locked.");
    }

    public void Dispose()
    {
        _isActive = false;
        try { _cts?.Cancel(); } catch { }
        var sock = _ws;
        _ws = null;
        _ = Task.Run(() =>
        {
            CloseAudioDevices();
            try { sock?.Dispose(); } catch { }
        });
        try { _cts?.Dispose(); } catch { }
        _cts = null;
    }
}
