using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text.Json;
using System.Text.RegularExpressions;
using System.Threading.Tasks;
using System.Windows.Media.Imaging;
using Windows.Media.Control;

namespace WindowsNotch.Services;

public sealed class MediaSessionSnapshot
{
    public bool HasSession { get; set; }
    public bool IsPlaying { get; set; }
    public string Title { get; set; } = "No media playing";
    public string Artist { get; set; } = "Start Spotify, YouTube, or Search tab";
    public string SourceApp { get; set; } = "Windows Media";
    public double PositionSeconds { get; set; }
    public double DurationSeconds { get; set; } = 180;
    public BitmapImage? AlbumArt { get; set; }
}

/// <summary>
/// Live Windows System Media Transport Controls (SMTC) controller with album-art
/// extraction, smooth timeline interpolation, and graceful fallback when unavailable.
/// </summary>
public sealed class MediaController
{
    private GlobalSystemMediaTransportControlsSessionManager? _manager;
    private string _cachedArtKey = string.Empty;
    private BitmapImage? _cachedAlbumArt;

    public bool IsPlaying { get; set; }
    public MediaSessionSnapshot Latest { get; private set; } = new();

    public async Task<MediaSessionSnapshot> PollAsync()
    {
        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = _manager?.GetCurrentSession();
            if (session is null)
            {
                IsPlaying = false;
                _cachedArtKey = string.Empty;
                _cachedAlbumArt = null;
                Latest = new MediaSessionSnapshot();
                return Latest;
            }

            var props = await session.TryGetMediaPropertiesAsync();
            var playback = session.GetPlaybackInfo();
            var timeline = session.GetTimelineProperties();

            bool playing = playback?.PlaybackStatus == GlobalSystemMediaTransportControlsSessionPlaybackStatus.Playing;
            IsPlaying = playing;

            double duration = Math.Max(30, timeline.EndTime.TotalSeconds - timeline.StartTime.TotalSeconds);
            double rawPos = timeline.Position.TotalSeconds - timeline.StartTime.TotalSeconds;
            if (playing && timeline.LastUpdatedTime > DateTimeOffset.MinValue)
            {
                var elapsed = (DateTimeOffset.UtcNow - timeline.LastUpdatedTime).TotalSeconds;
                if (elapsed > 0 && elapsed < duration)
                {
                    rawPos += elapsed;
                }
            }
            double pos = Math.Clamp(rawPos, 0, duration);

            var title = string.IsNullOrWhiteSpace(props?.Title) ? "Playing Media" : props.Title;
            var artist = string.IsNullOrWhiteSpace(props?.Artist) ? "Unknown Artist" : props.Artist;
            var artKey = $"{title}|{artist}";

            if (!string.Equals(artKey, _cachedArtKey, StringComparison.OrdinalIgnoreCase))
            {
                _cachedArtKey = artKey;
                _cachedAlbumArt = await TryLoadThumbnailAsync(props?.Thumbnail);
            }

            Latest = new MediaSessionSnapshot
            {
                HasSession = true,
                IsPlaying = playing,
                Title = title,
                Artist = artist,
                SourceApp = FormatSourceApp(session.SourceAppUserModelId),
                PositionSeconds = pos,
                DurationSeconds = duration,
                AlbumArt = _cachedAlbumArt,
            };
            return Latest;
        }
        catch
        {
            return Latest;
        }
    }

    private static async Task<BitmapImage?> TryLoadThumbnailAsync(Windows.Storage.Streams.IRandomAccessStreamReference? thumbRef)
    {
        if (thumbRef is null) return null;
        try
        {
            using var winrtStream = await thumbRef.OpenReadAsync();
            using var netStream = winrtStream.AsStreamForRead();
            using var ms = new MemoryStream();
            await netStream.CopyToAsync(ms);
            if (ms.Length == 0) return null;

            ms.Position = 0;
            var bmp = new BitmapImage();
            bmp.BeginInit();
            bmp.CacheOption = BitmapCacheOption.OnLoad;
            bmp.DecodePixelWidth = 96;
            bmp.StreamSource = ms;
            bmp.EndInit();
            bmp.Freeze();
            return bmp;
        }
        catch
        {
            return null;
        }
    }

    public async Task SeekAsync(double positionSeconds)
    {
        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = _manager?.GetCurrentSession();
            if (session is not null)
            {
                var timeline = session.GetTimelineProperties();
                var target = timeline.StartTime + TimeSpan.FromSeconds(Math.Max(0, positionSeconds));
                await session.TryChangePlaybackPositionAsync(target.Ticks);
            }
        }
        catch { }
    }

    public async Task TogglePlayPauseAsync()
    {
        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = _manager?.GetCurrentSession();
            if (session is not null)
            {
                await session.TryTogglePlayPauseAsync();
                return;
            }
        }
        catch { }
        Win32Native.SendVirtualKey(Win32Native.VkMediaPlayPause);
    }

    public async Task NextAsync()
    {
        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = _manager?.GetCurrentSession();
            if (session is not null) { await session.TrySkipNextAsync(); return; }
        }
        catch { }
        Win32Native.SendVirtualKey(Win32Native.VkMediaNextTrack);
    }

    public async Task PreviousAsync()
    {
        try
        {
            _manager ??= await GlobalSystemMediaTransportControlsSessionManager.RequestAsync();
            var session = _manager?.GetCurrentSession();
            if (session is not null) { await session.TrySkipPreviousAsync(); return; }
        }
        catch { }
        Win32Native.SendVirtualKey(Win32Native.VkMediaPrevTrack);
    }

    private static string FormatSourceApp(string? aumid)
    {
        if (string.IsNullOrWhiteSpace(aumid)) return "System Audio";
        var lower = aumid.ToLowerInvariant();
        if (lower.Contains("spotify")) return "Spotify";
        if (lower.Contains("chrome")) return "Google Chrome";
        if (lower.Contains("edge")) return "Microsoft Edge";
        if (lower.Contains("firefox")) return "Firefox";
        if (lower.Contains("vlc")) return "VLC";
        return aumid.Split('!').FirstOrDefault()?.Split('.').LastOrDefault() ?? "Media";
    }
}

public sealed record LyricLine(double TimeSec, string Text);

/// <summary>
/// Automatically fetches real synchronized LRC karaoke lyrics (LRCLIB) for the active
/// Windows SMTC track and computes smooth karaoke highlight progress for the compact pill.
/// </summary>
public sealed class LyricsService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(8) };
    private static readonly Regex LrcTagRegex = new(@"\[(\d{1,2}):(\d{2})(?:\.(\d{1,3}))?\]", RegexOptions.Compiled);
    private static readonly Regex NoiseRegex = new(
        @"\s*[\(\[](?:official\s*(?:music\s*)?video|official\s*audio|lyric\s*video|lyrics?|audio|hd|4k|visualizer|live|remastered|feat\.?[^\)\]]*)[\)\]]",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private string _loadedKey = string.Empty;
    private readonly List<LyricLine> _lines = new();

    public string CurrentLine { get; set; } = string.Empty;
    public bool IsLoading { get; private set; }
    public bool HasSyncedLyrics { get; private set; }
    public string StatusNote { get; private set; } = "Auto Captions ON · Ready";
    public IReadOnlyList<LyricLine> Lines => _lines;

    public event Action? LyricsUpdated;

    public async Task EnsureLoadedAsync(string rawTitle, string rawArtist, double durationSeconds)
    {
        var key = $"{rawTitle?.Trim()}|{rawArtist?.Trim()}";
        if (string.IsNullOrWhiteSpace(rawTitle) || string.Equals(key, _loadedKey, StringComparison.OrdinalIgnoreCase))
            return;

        _loadedKey = key;
        IsLoading = true;
        HasSyncedLyrics = false;
        _lines.Clear();
        StatusNote = "Syncing live lyrics...";
        LyricsUpdated?.Invoke();

        try
        {
            var (artist, track) = ParseArtistAndTrack(rawTitle ?? string.Empty, rawArtist ?? string.Empty);
            var query = string.IsNullOrWhiteSpace(artist) ? track : $"{artist} {track}";

            using var req = new HttpRequestMessage(
                HttpMethod.Get,
                $"https://lrclib.net/api/search?q={Uri.EscapeDataString(query)}");
            req.Headers.UserAgent.ParseAdd("WindowsNotch/3.6.0");

            using var resp = await Http.SendAsync(req);
            if (!string.Equals(_loadedKey, key, StringComparison.OrdinalIgnoreCase)) return;

            if (resp.IsSuccessStatusCode)
            {
                using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
                if (doc.RootElement.ValueKind == JsonValueKind.Array)
                {
                    string? bestSynced = null;
                    string? bestPlain = null;
                    foreach (var item in doc.RootElement.EnumerateArray())
                    {
                        var synced = item.TryGetProperty("syncedLyrics", out var s) && s.ValueKind == JsonValueKind.String
                            ? s.GetString()
                            : null;
                        var plain = item.TryGetProperty("plainLyrics", out var p) && p.ValueKind == JsonValueKind.String
                            ? p.GetString()
                            : null;

                        if (!string.IsNullOrWhiteSpace(synced))
                        {
                            bestSynced = synced;
                            break;
                        }
                        if (bestPlain is null && !string.IsNullOrWhiteSpace(plain))
                        {
                            bestPlain = plain;
                        }
                    }

                    if (!string.IsNullOrWhiteSpace(bestSynced))
                    {
                        ParseSyncedLrc(bestSynced);
                        HasSyncedLyrics = _lines.Count > 0;
                        StatusNote = HasSyncedLyrics ? "Karaoke Sync Active · Auto ON" : "Auto Captions Active";
                    }
                    else if (!string.IsNullOrWhiteSpace(bestPlain))
                    {
                        DistributePlainLyrics(bestPlain, Math.Max(60, durationSeconds));
                        HasSyncedLyrics = _lines.Count > 0;
                        StatusNote = HasSyncedLyrics ? "Timed Lyrics · Auto ON" : "Auto Captions Active";
                    }
                    else
                    {
                        StatusNote = "Live Captions Active (No LRC found)";
                    }
                }
            }
            else
            {
                StatusNote = "Live Captions Active";
            }
        }
        catch
        {
            StatusNote = "Live Captions Active (Offline)";
        }
        finally
        {
            if (string.Equals(_loadedKey, key, StringComparison.OrdinalIgnoreCase))
            {
                IsLoading = false;
                LyricsUpdated?.Invoke();
            }
        }
    }

    public (string PrevLine, string CurrentLine, string NextLine, double LineProgress) GetKaraokeAt(double positionSec)
    {
        if (_lines.Count == 0)
        {
            CurrentLine = string.Empty;
            return (string.Empty, string.Empty, string.Empty, 0.0);
        }

        int activeIdx = 0;
        for (int i = 0; i < _lines.Count; i++)
        {
            if (positionSec >= _lines[i].TimeSec)
            {
                activeIdx = i;
            }
            else
            {
                break;
            }
        }

        string prev = activeIdx > 0 ? _lines[activeIdx - 1].Text : string.Empty;
        string curr = _lines[activeIdx].Text;
        string next = activeIdx + 1 < _lines.Count ? _lines[activeIdx + 1].Text : string.Empty;

        double lineStart = _lines[activeIdx].TimeSec;
        double lineEnd = activeIdx + 1 < _lines.Count ? _lines[activeIdx + 1].TimeSec : lineStart + 4.5;
        double span = Math.Max(1.2, lineEnd - lineStart);
        double progress = Math.Clamp((positionSec - lineStart) / span, 0.08, 1.0);

        CurrentLine = curr;
        return (prev, curr, next, progress);
    }

    private void ParseSyncedLrc(string lrc)
    {
        _lines.Clear();
        foreach (var rawLine in lrc.Split('\n'))
        {
            var matches = LrcTagRegex.Matches(rawLine);
            if (matches.Count == 0) continue;
            var lyricText = LrcTagRegex.Replace(rawLine, string.Empty).Trim();
            if (string.IsNullOrWhiteSpace(lyricText)) continue;

            foreach (Match m in matches)
            {
                int min = int.Parse(m.Groups[1].Value);
                int sec = int.Parse(m.Groups[2].Value);
                double frac = 0;
                if (m.Groups[3].Success)
                {
                    var f = m.Groups[3].Value;
                    frac = double.Parse(f) / Math.Pow(10, f.Length);
                }
                _lines.Add(new LyricLine(min * 60 + sec + frac, lyricText));
            }
        }
        _lines.Sort((a, b) => a.TimeSec.CompareTo(b.TimeSec));
    }

    private void DistributePlainLyrics(string plain, double durationSec)
    {
        _lines.Clear();
        var raw = plain.Split('\n')
            .Select(l => l.Trim())
            .Where(l => !string.IsNullOrWhiteSpace(l))
            .ToList();
        if (raw.Count == 0) return;

        double step = Math.Max(2.5, (durationSec * 0.92) / raw.Count);
        for (int i = 0; i < raw.Count; i++)
        {
            _lines.Add(new LyricLine(i * step, raw[i]));
        }
    }

    private static (string Artist, string Track) ParseArtistAndTrack(string rawTitle, string rawArtist)
    {
        var title = NoiseRegex.Replace(rawTitle ?? string.Empty, string.Empty).Trim();
        int pipeIdx = title.IndexOf('|');
        if (pipeIdx > 2) title = title[..pipeIdx].Trim();

        var artist = (rawArtist ?? string.Empty).Trim();
        if (artist.EndsWith("VEVO", StringComparison.OrdinalIgnoreCase))
            artist = artist[..^4].Trim();
        if (artist.EndsWith(" - Topic", StringComparison.OrdinalIgnoreCase))
            artist = artist[..^8].Trim();

        var dashIdx = title.IndexOf(" - ", StringComparison.Ordinal);
        if (dashIdx > 1 && dashIdx < title.Length - 3)
        {
            var left = title[..dashIdx].Trim();
            var right = title[(dashIdx + 3)..].Trim();
            if (!string.IsNullOrWhiteSpace(left) && !string.IsNullOrWhiteSpace(right))
            {
                return (left, right);
            }
        }

        if (string.Equals(artist, "Unknown Artist", StringComparison.OrdinalIgnoreCase))
            artist = string.Empty;

        return (artist, title);
    }
}
