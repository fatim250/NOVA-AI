using System;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;

namespace WindowsNotchPro.Services;

public sealed record MediaSessionState(
    bool HasSession,
    string Title,
    string Artist,
    bool IsPlaying);

public sealed class MediaController : IDisposable
{
    private readonly AuditLogger _audit;
    private readonly CancellationTokenSource _cts = new();
    private MediaSessionState _current = new(false, string.Empty, string.Empty, false);
    private bool _disposed;

    public MediaSessionState Current => _current;
    public event Action<MediaSessionState>? SessionChanged;

    public MediaController(AuditLogger audit)
    {
        _audit = audit;
    }

    public void Start()
    {
        _ = Task.Run(() => PollSmtcLoopAsync(_cts.Token));
    }

    private async Task PollSmtcLoopAsync(CancellationToken ct)
    {
        // Safely probes Windows GlobalSystemMediaTransportControlsSessionManager via reflection
        // so zero WinRT NuGet SDK projections are required and builds stay 100% offline-safe.
        var managerType = Type.GetType(
            "Windows.Media.Control.GlobalSystemMediaTransportControlsSessionManager, Windows, ContentType=WindowsRuntime",
            throwOnError: false);

        if (managerType is null)
        {
            return;
        }

        while (!ct.IsCancellationRequested)
        {
            try
            {
                var next = TryReadCurrentSession(managerType);
                if (next != _current)
                {
                    _current = next;
                    SessionChanged?.Invoke(next);
                }
            }
            catch
            {
                // Never crash on transient SMTC session transitions or closed media apps
            }

            try
            {
                await Task.Delay(TimeSpan.FromSeconds(2), ct);
            }
            catch (TaskCanceledException)
            {
                break;
            }
        }
    }

    private static MediaSessionState TryReadCurrentSession(Type managerType)
    {
        var reqMethod = managerType.GetMethod("RequestAsync", BindingFlags.Public | BindingFlags.Static);
        var asyncOp = reqMethod?.Invoke(null, null);
        var manager = AwaitWinRtOperation(asyncOp);
        if (manager is null) return new MediaSessionState(false, string.Empty, string.Empty, false);

        var session = manager.GetType().GetMethod("GetCurrentSession")?.Invoke(manager, null);
        if (session is null) return new MediaSessionState(false, string.Empty, string.Empty, false);

        string title = string.Empty;
        string artist = string.Empty;
        bool isPlaying = false;

        var propsOp = session.GetType().GetMethod("TryGetMediaPropertiesAsync")?.Invoke(session, null);
        var props = AwaitWinRtOperation(propsOp);
        if (props is not null)
        {
            title = props.GetType().GetProperty("Title")?.GetValue(props)?.ToString() ?? string.Empty;
            artist = props.GetType().GetProperty("Artist")?.GetValue(props)?.ToString() ?? string.Empty;
        }

        var playbackInfo = session.GetType().GetMethod("GetPlaybackInfo")?.Invoke(session, null);
        var statusObj = playbackInfo?.GetType().GetProperty("PlaybackStatus")?.GetValue(playbackInfo);
        if (statusObj is not null)
        {
            isPlaying = string.Equals(statusObj.ToString(), "Playing", StringComparison.OrdinalIgnoreCase);
        }

        if (string.IsNullOrWhiteSpace(title))
        {
            return new MediaSessionState(false, string.Empty, string.Empty, false);
        }

        return new MediaSessionState(true, title.Trim(), artist.Trim(), isPlaying);
    }

    private static object? AwaitWinRtOperation(object? asyncOp)
    {
        if (asyncOp is null) return null;
        var opType = asyncOp.GetType();
        var statusProp = opType.GetProperty("Status");
        var getResults = opType.GetMethod("GetResults");
        if (statusProp is null || getResults is null) return null;

        using var waitEvt = new ManualResetEventSlim(false);
        for (int i = 0; i < 40; i++)
        {
            var status = statusProp.GetValue(asyncOp)?.ToString();
            if (string.Equals(status, "Completed", StringComparison.OrdinalIgnoreCase))
            {
                return getResults.Invoke(asyncOp, null);
            }
            if (string.Equals(status, "Error", StringComparison.OrdinalIgnoreCase) ||
                string.Equals(status, "Canceled", StringComparison.OrdinalIgnoreCase))
            {
                return null;
            }
            waitEvt.Wait(25);
        }
        return null;
    }

    public Task<bool> PlayPauseAsync()
    {
        bool ok = NativeInterop.SendMediaKey(NativeInterop.VkMediaPlayPause);
        _audit.Log("media", "media_play_pause", ok ? "allowed" : "warning", "VK_MEDIA_PLAY_PAUSE dispatched");
        return Task.FromResult(ok);
    }

    public Task<bool> NextAsync()
    {
        bool ok = NativeInterop.SendMediaKey(NativeInterop.VkMediaNextTrack);
        _audit.Log("media", "media_next", ok ? "allowed" : "warning", "VK_MEDIA_NEXT_TRACK dispatched");
        return Task.FromResult(ok);
    }

    public Task<bool> PreviousAsync()
    {
        bool ok = NativeInterop.SendMediaKey(NativeInterop.VkMediaPrevTrack);
        _audit.Log("media", "media_prev", ok ? "allowed" : "warning", "VK_MEDIA_PREV_TRACK dispatched");
        return Task.FromResult(ok);
    }

    public Task<bool> StopAsync()
    {
        bool ok = NativeInterop.SendMediaKey(NativeInterop.VkMediaStop);
        _audit.Log("media", "media_stop", ok ? "allowed" : "warning", "VK_MEDIA_STOP dispatched");
        return Task.FromResult(ok);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        _cts.Cancel();
        _cts.Dispose();
    }
}
