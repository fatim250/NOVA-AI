using System;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading;
using System.Threading.Tasks;

namespace WindowsNotch.Services;

public sealed record PhoneNotificationPayload(
    string AppName,
    string Sender,
    string Message,
    string ReplyKey,
    string Timestamp);

public sealed record PhoneQueuedCommand(
    string Id,
    string Type, // "ring_phone" | "reply_notification" | "send_whatsapp" | "open_link" | "download_file"
    JsonObject Payload);

/// <summary>
/// Private LAN-only Phone Link service for Notch Island (Android) over the same Wi-Fi network.
/// - Zero internet relay: binds strictly to local private LAN subnets with a per-pairing 256-bit secret key.
/// - Supports 6-digit pairing code, UDP LAN discovery ("Find my PC"), battery heads-up, notification/chat mirror + Reply,
///   30s loud "Find my phone" ring, PC->Phone file/link transfer (Download/Notch), and Phone->PC transfer (Downloads\From phone).
/// </summary>
public sealed class PhoneLinkService : IDisposable
{
    public const int DiscoveryUdpPort = 47621;
    public const int LocalHttpPort = 47622;

    private readonly ConcurrentQueue<PhoneQueuedCommand> _commandQueue = new();
    private readonly ConcurrentDictionary<string, string> _stagedOutboundFiles = new(StringComparer.OrdinalIgnoreCase);

    private CancellationTokenSource? _cts;
    private UdpClient? _udpListener;
    private HttpListener? _httpListener;

    private string _pairingCode = string.Empty;
    private string _pairedKey = string.Empty;
    private bool _lowBatteryNotified;
    private bool _fullBatteryNotified;

    public bool IsLinked { get; private set; }
    public string PairedDeviceName { get; private set; } = string.Empty;
    public int? PhoneBatteryPercent { get; private set; }
    public bool PhoneCharging { get; private set; }
    public string PairingCode => _pairingCode;
    public string LocalLanAddress { get; private set; } = "127.0.0.1";
    public bool IsServerListening { get; private set; }

    public event Action<string, string>? PairedWithKey; // (deviceName, sharedKey)
    public event Action<int, bool, string?>? BatteryUpdated; // (pct, charging, headsUpMessageOrNull)
    public event Action<PhoneNotificationPayload>? NotificationReceived;
    public event Action<string, string>? FileReceivedFromPhone; // (fileName, savedPath)
    public event Action? LanInfoUpdated;

    public PhoneLinkService()
    {
        RegeneratePairingCode();
        LocalLanAddress = "127.0.0.1";
    }

    public void LoadSavedPairing(string deviceName, string decryptedKey)
    {
        if (!string.IsNullOrWhiteSpace(decryptedKey))
        {
            _pairedKey = decryptedKey.Trim();
            PairedDeviceName = string.IsNullOrWhiteSpace(deviceName) ? "Android Phone" : deviceName.Trim();
            IsLinked = true;
        }
    }

    public string RegeneratePairingCode()
    {
        int code = RandomNumberGenerator.GetInt32(100000, 1000000);
        _pairingCode = code.ToString();
        return _pairingCode;
    }

    public void Unlink()
    {
        IsLinked = false;
        _pairedKey = string.Empty;
        PairedDeviceName = string.Empty;
        PhoneBatteryPercent = null;
        PhoneCharging = false;
        RegeneratePairingCode();
    }

    public void Start()
    {
        if (_cts is not null) return;
        _cts = new CancellationTokenSource();
        var token = _cts.Token;

        _ = Task.Run(() =>
        {
            try
            {
                LocalLanAddress = DetectPrivateLanIpv4();
                LanInfoUpdated?.Invoke();
            }
            catch { }

            if (token.IsCancellationRequested) return;
            _ = Task.Run(() => RunUdpDiscoveryLoopAsync(token), token);
            _ = Task.Run(() => RunHttpServerLoopAsync(token), token);
        }, token);
    }

    public (bool Queued, string Message) FindMyPhone(int durationSeconds = 30)
    {
        if (!IsLinked)
        {
            return (false, "No phone linked yet. Open Control → Phone to pair with the 6-digit code.");
        }
        int sec = Math.Clamp(durationSeconds, 10, 60);
        EnqueueCommand("ring_phone", new JsonObject
        {
            ["durationSeconds"] = sec,
            ["overrideSilent"] = true,
            ["vibrate"] = true
        });
        return (true, $"Ringing {PairedDeviceName} loudly (even on silent) with vibration for {sec} seconds.");
    }

    public (bool Queued, string Message) QueueNotificationReply(string replyKey, string messageText)
    {
        if (!IsLinked)
            return (false, "Phone is not linked on Wi-Fi.");
        if (string.IsNullOrWhiteSpace(replyKey))
            return (false, "No notification Reply action is available for this thread.");

        EnqueueCommand("reply_notification", new JsonObject
        {
            ["replyKey"] = replyKey,
            ["text"] = messageText
        });
        return (true, $"Sent reply through {PairedDeviceName}'s notification Reply.");
    }

    public (bool Queued, string Message) QueueWhatsAppSend(string contactName, string phoneOrHandle, string messageText)
    {
        if (!IsLinked)
            return (false, "Phone is not linked on Wi-Fi.");

        EnqueueCommand("send_whatsapp", new JsonObject
        {
            ["contact"] = contactName,
            ["phone"] = phoneOrHandle,
            ["text"] = messageText
        });
        return (true, $"Queued WhatsApp message to {contactName} via {PairedDeviceName}.");
    }

    public (bool Queued, string Message) SendFileOrLinkToPhone(string pathOrUrl)
    {
        if (!IsLinked)
        {
            return (false, "Pair your phone first in Control → Phone (same Wi-Fi).");
        }
        var trimmed = (pathOrUrl ?? string.Empty).Trim().Trim('"');
        if (string.IsNullOrWhiteSpace(trimmed))
        {
            return (false, "Specify a file path or link to send to your phone.");
        }

        if (Uri.TryCreate(trimmed, UriKind.Absolute, out var uri) &&
            (uri.Scheme == Uri.UriSchemeHttp || uri.Scheme == Uri.UriSchemeHttps))
        {
            EnqueueCommand("open_link", new JsonObject
            {
                ["url"] = uri.ToString()
            });
            return (true, $"Sent link to {PairedDeviceName}.");
        }

        if (!File.Exists(trimmed))
        {
            return (false, $"File not found: {trimmed}");
        }

        var fileId = Guid.NewGuid().ToString("N");
        _stagedOutboundFiles[fileId] = trimmed;
        var fileName = Path.GetFileName(trimmed);
        EnqueueCommand("download_file", new JsonObject
        {
            ["id"] = fileId,
            ["fileName"] = fileName,
            ["targetFolder"] = "Download/Notch",
            ["downloadUrl"] = $"http://{LocalLanAddress}:{LocalHttpPort}/download-file?id={fileId}"
        });
        return (true, $"Sending '{fileName}' to {PairedDeviceName} (saves to Download/Notch).");
    }

    private void EnqueueCommand(string type, JsonObject payload)
    {
        _commandQueue.Enqueue(new PhoneQueuedCommand(Guid.NewGuid().ToString("N"), type, payload));
    }

    public static bool IsPrivateLanAddress(IPAddress? ip)
    {
        if (ip is null) return false;
        if (IPAddress.IsLoopback(ip)) return true;
        if (ip.IsIPv4MappedToIPv6) ip = ip.MapToIPv4();

        var bytes = ip.GetAddressBytes();
        if (bytes.Length == 4)
        {
            if (bytes[0] == 10) return true;
            if (bytes[0] == 172 && bytes[1] >= 16 && bytes[1] <= 31) return true;
            if (bytes[0] == 192 && bytes[1] == 168) return true;
            if (bytes[0] == 169 && bytes[1] == 254) return true;
            return false;
        }
        // IPv6 link-local (fe80::/10) or unique local (fc00::/7)
        if (bytes.Length == 16)
        {
            return (bytes[0] & 0xFE) == 0xFC || (bytes[0] == 0xFE && (bytes[1] & 0xC0) == 0x80);
        }
        return false;
    }

    private static string DetectPrivateLanIpv4()
    {
        try
        {
            foreach (var ni in NetworkInterface.GetAllNetworkInterfaces())
            {
                if (ni.OperationalStatus != OperationalStatus.Up) continue;
                if (ni.NetworkInterfaceType is NetworkInterfaceType.Loopback or NetworkInterfaceType.Tunnel) continue;
                foreach (var ua in ni.GetIPProperties().UnicastAddresses)
                {
                    if (ua.Address.AddressFamily == AddressFamily.InterNetwork && IsPrivateLanAddress(ua.Address))
                    {
                        return ua.Address.ToString();
                    }
                }
            }
        }
        catch { }
        return "127.0.0.1";
    }

    private async Task RunUdpDiscoveryLoopAsync(CancellationToken ct)
    {
        try
        {
            _udpListener = new UdpClient(DiscoveryUdpPort) { EnableBroadcast = true };
            while (!ct.IsCancellationRequested)
            {
                var res = await _udpListener.ReceiveAsync(ct);
                if (!IsPrivateLanAddress(res.RemoteEndPoint.Address)) continue;

                var msg = Encoding.UTF8.GetString(res.Buffer).Trim();
                if (!msg.StartsWith("NOTCH_FIND_PC", StringComparison.OrdinalIgnoreCase)) continue;

                var reply = new JsonObject
                {
                    ["pcName"] = Environment.MachineName,
                    ["ip"] = DetectPrivateLanIpv4(),
                    ["port"] = LocalHttpPort,
                    ["protocol"] = "windows-notch-lan-v1"
                };
                var bytes = Encoding.UTF8.GetBytes(reply.ToJsonString());
                await _udpListener.SendAsync(bytes, bytes.Length, res.RemoteEndPoint);
            }
        }
        catch (OperationCanceledException) { }
        catch { /* Port already bound or blocked by firewall — degrade gracefully */ }
    }

    private async Task RunHttpServerLoopAsync(CancellationToken ct)
    {
        _httpListener = new HttpListener();
        try
        {
            _httpListener.Prefixes.Add($"http://+:{LocalHttpPort}/");
            _httpListener.Start();
            IsServerListening = true;
        }
        catch
        {
            try
            {
                _httpListener = new HttpListener();
                _httpListener.Prefixes.Add($"http://127.0.0.1:{LocalHttpPort}/");
                _httpListener.Prefixes.Add($"http://localhost:{LocalHttpPort}/");
                _httpListener.Start();
                IsServerListening = true;
            }
            catch
            {
                IsServerListening = false;
                return;
            }
        }

        try
        {
            while (!ct.IsCancellationRequested && _httpListener.IsListening)
            {
                var ctx = await _httpListener.GetContextAsync();
                _ = Task.Run(() => HandleHttpContextAsync(ctx), ct);
            }
        }
        catch { }
    }

    private async Task HandleHttpContextAsync(HttpListenerContext ctx)
    {
        try
        {
            var remoteIp = ctx.Request.RemoteEndPoint?.Address;
            if (!IsPrivateLanAddress(remoteIp))
            {
                await WriteJsonResponseAsync(ctx.Response, 403, new JsonObject { ["error"] = "Local network only." });
                return;
            }

            var path = (ctx.Request.Url?.AbsolutePath ?? "/").TrimEnd('/').ToLowerInvariant();
            if (path == "/pair" && ctx.Request.HttpMethod == "POST")
            {
                using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                var body = JsonNode.Parse(await reader.ReadToEndAsync());
                var code = body?["code"]?.GetValue<string>()?.Trim() ?? string.Empty;
                var deviceName = body?["deviceName"]?.GetValue<string>()?.Trim() ?? "Android Phone";

                if (!FixedTimeEquals(code, _pairingCode))
                {
                    await WriteJsonResponseAsync(ctx.Response, 401, new JsonObject { ["error"] = "Invalid 6-digit pairing code." });
                    return;
                }

                var keyBytes = RandomNumberGenerator.GetBytes(32);
                _pairedKey = Convert.ToBase64String(keyBytes);
                PairedDeviceName = deviceName;
                IsLinked = true;
                RegeneratePairingCode();
                PairedWithKey?.Invoke(PairedDeviceName, _pairedKey);

                await WriteJsonResponseAsync(ctx.Response, 200, new JsonObject
                {
                    ["paired"] = true,
                    ["pcName"] = Environment.MachineName,
                    ["pairKey"] = _pairedKey
                });
                return;
            }

            // All other endpoints strictly require the paired LAN key
            var providedKey = ctx.Request.Headers["X-Notch-Pair-Key"] ?? string.Empty;
            if (!IsLinked || !FixedTimeEquals(providedKey, _pairedKey))
            {
                await WriteJsonResponseAsync(ctx.Response, 401, new JsonObject { ["error"] = "Unauthorized pairing key." });
                return;
            }

            if (path == "/battery" && ctx.Request.HttpMethod == "POST")
            {
                using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                var body = JsonNode.Parse(await reader.ReadToEndAsync());
                int pct = Math.Clamp(body?["percent"]?.GetValue<int>() ?? 50, 0, 100);
                bool charging = body?["charging"]?.GetValue<bool>() ?? false;
                PhoneBatteryPercent = pct;
                PhoneCharging = charging;

                string? headsUp = null;
                if (!charging && pct <= 15 && !_lowBatteryNotified)
                {
                    _lowBatteryNotified = true;
                    _fullBatteryNotified = false;
                    headsUp = $"{PairedDeviceName} battery is low ({pct}%).";
                }
                else if (charging && pct >= 98 && !_fullBatteryNotified)
                {
                    _fullBatteryNotified = true;
                    _lowBatteryNotified = false;
                    headsUp = $"{PairedDeviceName} is fully charged ({pct}%).";
                }
                else if (pct > 20 && pct < 95)
                {
                    _lowBatteryNotified = false;
                    _fullBatteryNotified = false;
                }

                BatteryUpdated?.Invoke(pct, charging, headsUp);
                await WriteJsonResponseAsync(ctx.Response, 200, new JsonObject { ["ok"] = true });
                return;
            }

            if (path == "/notification" && ctx.Request.HttpMethod == "POST")
            {
                using var reader = new StreamReader(ctx.Request.InputStream, Encoding.UTF8);
                var body = JsonNode.Parse(await reader.ReadToEndAsync());
                var payload = new PhoneNotificationPayload(
                    AppName: body?["app"]?.GetValue<string>() ?? "Phone",
                    Sender: body?["sender"]?.GetValue<string>() ?? "Notification",
                    Message: body?["message"]?.GetValue<string>() ?? string.Empty,
                    ReplyKey: body?["replyKey"]?.GetValue<string>() ?? string.Empty,
                    Timestamp: DateTime.Now.ToString("HH:mm"));
                NotificationReceived?.Invoke(payload);
                await WriteJsonResponseAsync(ctx.Response, 200, new JsonObject { ["ok"] = true });
                return;
            }

            if (path == "/poll-commands" && ctx.Request.HttpMethod == "GET")
            {
                var arr = new JsonArray();
                while (_commandQueue.TryDequeue(out var cmd))
                {
                    arr.Add(new JsonObject
                    {
                        ["id"] = cmd.Id,
                        ["type"] = cmd.Type,
                        ["payload"] = cmd.Payload
                    });
                }
                await WriteJsonResponseAsync(ctx.Response, 200, new JsonObject { ["commands"] = arr });
                return;
            }

            if (path == "/upload-file" && ctx.Request.HttpMethod == "POST")
            {
                var rawName = ctx.Request.Headers["X-File-Name"] ?? $"phone-file-{DateTime.Now:HHmmss}.bin";
                var safeName = SanitizeFileName(rawName);
                var destDir = Path.Combine(
                    Environment.GetFolderPath(Environment.SpecialFolder.UserProfile),
                    "Downloads",
                    "From phone");
                Directory.CreateDirectory(destDir);
                var destPath = DocumentWriterService.GetNonOverwritingPath(Path.Combine(destDir, safeName));
                using (var fs = File.Create(destPath))
                {
                    await ctx.Request.InputStream.CopyToAsync(fs);
                }
                FileReceivedFromPhone?.Invoke(Path.GetFileName(destPath), destPath);
                await WriteJsonResponseAsync(ctx.Response, 200, new JsonObject { ["savedPath"] = destPath });
                return;
            }

            if (path == "/download-file" && ctx.Request.HttpMethod == "GET")
            {
                var id = ctx.Request.QueryString["id"] ?? string.Empty;
                if (_stagedOutboundFiles.TryGetValue(id, out var filePath) && File.Exists(filePath))
                {
                    ctx.Response.StatusCode = 200;
                    ctx.Response.ContentType = "application/octet-stream";
                    ctx.Response.Headers["Content-Disposition"] = $"attachment; filename=\"{SanitizeFileName(Path.GetFileName(filePath))}\"";
                    using var fs = File.OpenRead(filePath);
                    await fs.CopyToAsync(ctx.Response.OutputStream);
                    ctx.Response.Close();
                    return;
                }
                await WriteJsonResponseAsync(ctx.Response, 404, new JsonObject { ["error"] = "File not found." });
                return;
            }

            await WriteJsonResponseAsync(ctx.Response, 404, new JsonObject { ["error"] = "Not found." });
        }
        catch
        {
            try { ctx.Response.Close(); } catch { }
        }
    }

    private static async Task WriteJsonResponseAsync(HttpListenerResponse resp, int status, JsonObject obj)
    {
        var bytes = Encoding.UTF8.GetBytes(obj.ToJsonString());
        resp.StatusCode = status;
        resp.ContentType = "application/json; charset=utf-8";
        resp.ContentLength64 = bytes.Length;
        await resp.OutputStream.WriteAsync(bytes);
        resp.Close();
    }

    private static bool FixedTimeEquals(string a, string b)
    {
        if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
        var ba = Encoding.UTF8.GetBytes(a);
        var bb = Encoding.UTF8.GetBytes(b);
        return ba.Length == bb.Length && CryptographicOperations.FixedTimeEquals(ba, bb);
    }

    private static string SanitizeFileName(string name)
    {
        var clean = Path.GetFileName(name ?? "file.dat");
        foreach (char c in Path.GetInvalidFileNameChars())
        {
            clean = clean.Replace(c, '_');
        }
        return string.IsNullOrWhiteSpace(clean) ? "file.dat" : clean;
    }

    public void Dispose()
    {
        var cts = _cts;
        var udp = _udpListener;
        var http = _httpListener;
        _cts = null;
        _udpListener = null;
        _httpListener = null;
        IsServerListening = false;

        try { cts?.Cancel(); } catch { }
        _ = Task.Run(() =>
        {
            try { udp?.Close(); } catch { }
            try { udp?.Dispose(); } catch { }
            try { http?.Stop(); } catch { }
            try { http?.Close(); } catch { }
            try { cts?.Dispose(); } catch { }
        });
    }
}
