using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;
using System.Windows;

namespace WindowsNotch.Services;

public sealed class ContactNicknameRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Nickname { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Platform { get; set; } = "WhatsApp"; // WhatsApp | Instagram | Telegram | SMS
    public string HandleOrPhone { get; set; } = string.Empty;
}

public sealed class PendingChatDraft
{
    public string ContactLabel { get; set; } = string.Empty;
    public string FullName { get; set; } = string.Empty;
    public string Platform { get; set; } = "WhatsApp";
    public string HandleOrPhone { get; set; } = string.Empty;
    public string ReplyKey { get; set; } = string.Empty;
    public string InstagramRecipientId { get; set; } = string.Empty;
    public string MessageText { get; set; } = string.Empty;
}

public sealed record InstagramDmMessage(
    string ConversationId,
    string SenderId,
    string SenderName,
    string Text,
    string Timestamp);

/// <summary>
/// Local contacts & nicknames store (%APPDATA%\WindowsNotch\contacts.json), strict read-back/confirmation chat drafts,
/// notification Reply + deep-link delivery (WhatsApp / Instagram / Telegram), and optional Instagram Business/Creator Graph API.
/// </summary>
public sealed class ContactsAndMessagingService
{
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(12) };
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    private readonly string _contactsPath;
    public List<ContactNicknameRecord> Contacts { get; private set; }
    public PendingChatDraft? ActiveDraft { get; private set; }

    public ContactsAndMessagingService(string dataDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
        _contactsPath = Path.Combine(dataDirectory, "contacts.json");
        Contacts = LoadContacts();
    }

    private List<ContactNicknameRecord> LoadContacts()
    {
        if (!File.Exists(_contactsPath)) return new List<ContactNicknameRecord>();
        try
        {
            return JsonSerializer.Deserialize<List<ContactNicknameRecord>>(
                File.ReadAllText(_contactsPath, Encoding.UTF8), JsonOpts) ?? new List<ContactNicknameRecord>();
        }
        catch
        {
            return new List<ContactNicknameRecord>();
        }
    }

    public void SaveContacts()
    {
        try
        {
            var tmp = _contactsPath + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(Contacts, JsonOpts), Encoding.UTF8);
            File.Move(tmp, _contactsPath, overwrite: true);
        }
        catch { }
    }

    public ContactNicknameRecord SaveNickname(string nickname, string fullName, string platform, string handleOrPhone)
    {
        var normNick = (nickname ?? string.Empty).Trim();
        var normFull = string.IsNullOrWhiteSpace(fullName) ? normNick : fullName.Trim();
        var normPlat = NormalizePlatform(platform);
        var normHandle = (handleOrPhone ?? string.Empty).Trim();

        var existing = Contacts.FirstOrDefault(c =>
            string.Equals(c.Nickname, normNick, StringComparison.OrdinalIgnoreCase) &&
            string.Equals(c.Platform, normPlat, StringComparison.OrdinalIgnoreCase));

        if (existing is not null)
        {
            existing.FullName = normFull;
            if (!string.IsNullOrWhiteSpace(normHandle)) existing.HandleOrPhone = normHandle;
            SaveContacts();
            return existing;
        }

        var record = new ContactNicknameRecord
        {
            Nickname = normNick,
            FullName = normFull,
            Platform = normPlat,
            HandleOrPhone = normHandle
        };
        Contacts.Add(record);
        SaveContacts();
        return record;
    }

    public ContactNicknameRecord? ResolveContact(string query, string? preferredPlatform = null)
    {
        var q = (query ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(q)) return null;

        IEnumerable<ContactNicknameRecord> pool = Contacts;
        if (!string.IsNullOrWhiteSpace(preferredPlatform))
        {
            var plat = NormalizePlatform(preferredPlatform);
            var filtered = Contacts.Where(c => string.Equals(c.Platform, plat, StringComparison.OrdinalIgnoreCase)).ToList();
            if (filtered.Count > 0) pool = filtered;
        }

        return pool.FirstOrDefault(c => string.Equals(c.Nickname, q, StringComparison.OrdinalIgnoreCase))
            ?? pool.FirstOrDefault(c => string.Equals(c.FullName, q, StringComparison.OrdinalIgnoreCase))
            ?? pool.FirstOrDefault(c => c.Nickname.Contains(q, StringComparison.OrdinalIgnoreCase) || c.FullName.Contains(q, StringComparison.OrdinalIgnoreCase))
            ?? pool.FirstOrDefault(c => !string.IsNullOrWhiteSpace(c.HandleOrPhone) && c.HandleOrPhone.Contains(q, StringComparison.OrdinalIgnoreCase));
    }

    public string StageDraft(
        string recipientQuery,
        string messageText,
        string? platformHint,
        string? matchingReplyKey = null,
        string? instagramRecipientId = null)
    {
        var contact = ResolveContact(recipientQuery, platformHint);
        var label = contact is not null && !string.IsNullOrWhiteSpace(contact.Nickname)
            ? contact.Nickname
            : recipientQuery.Trim();
        var fullName = contact?.FullName ?? recipientQuery.Trim();
        var platform = !string.IsNullOrWhiteSpace(platformHint)
            ? NormalizePlatform(platformHint)
            : (contact?.Platform ?? "WhatsApp");
        var handleOrPhone = contact?.HandleOrPhone ?? string.Empty;

        ActiveDraft = new PendingChatDraft
        {
            ContactLabel = label,
            FullName = fullName,
            Platform = platform,
            HandleOrPhone = handleOrPhone,
            ReplyKey = matchingReplyKey ?? string.Empty,
            InstagramRecipientId = instagramRecipientId ?? string.Empty,
            MessageText = (messageText ?? string.Empty).Trim()
        };

        return $"To {ActiveDraft.ContactLabel} on {ActiveDraft.Platform}: \"{ActiveDraft.MessageText}\" Send it?";
    }

    public string UpdateDraftText(string revisedMessageText)
    {
        if (ActiveDraft is null)
            return "There is no pending message draft right now.";

        ActiveDraft.MessageText = (revisedMessageText ?? string.Empty).Trim();
        return $"Updated draft — To {ActiveDraft.ContactLabel} on {ActiveDraft.Platform}: \"{ActiveDraft.MessageText}\" Send it?";
    }

    public void CancelDraft()
    {
        ActiveDraft = null;
    }

    public async Task<(bool Sent, string Outcome)> ConfirmAndSendActiveDraftAsync(
        PhoneLinkService phoneLink,
        string decryptedInstagramToken)
    {
        if (ActiveDraft is null)
            return (false, "There is no draft waiting to be sent.");

        var draft = ActiveDraft;
        ActiveDraft = null;

        // 1. Direct Reply via notification's own Reply action (WhatsApp / Instagram / Telegram)
        if (!string.IsNullOrWhiteSpace(draft.ReplyKey) && phoneLink.IsLinked)
        {
            var (ok, msg) = phoneLink.QueueNotificationReply(draft.ReplyKey, draft.MessageText);
            if (ok) return (true, $"Sent to {draft.ContactLabel} on {draft.Platform} via notification Reply.");
            _ = msg;
        }

        // 2. Instagram Business / Creator Official Graph API (when token is configured and recipient ID is known)
        if (string.Equals(draft.Platform, "Instagram", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(decryptedInstagramToken) &&
            !string.IsNullOrWhiteSpace(draft.InstagramRecipientId))
        {
            var (igOk, igMsg) = await SendInstagramGraphReplyAsync(
                decryptedInstagramToken, draft.InstagramRecipientId, draft.MessageText);
            if (igOk) return (true, igMsg);
        }

        // 3. Linked Android Phone WhatsApp relay
        if (string.Equals(draft.Platform, "WhatsApp", StringComparison.OrdinalIgnoreCase) &&
            phoneLink.IsLinked &&
            !string.IsNullOrWhiteSpace(draft.HandleOrPhone))
        {
            var (waOk, waMsg) = phoneLink.QueueWhatsAppSend(draft.FullName, draft.HandleOrPhone, draft.MessageText);
            if (waOk) return (true, waMsg);
        }

        // 4. Fallback: open chat directly — WhatsApp with message typed in, Instagram with message copied to clipboard
        if (string.Equals(draft.Platform, "WhatsApp", StringComparison.OrdinalIgnoreCase))
        {
            var digits = new string(draft.HandleOrPhone.Where(char.IsDigit).ToArray());
            var url = !string.IsNullOrWhiteSpace(digits)
                ? $"https://wa.me/{digits}?text={Uri.EscapeDataString(draft.MessageText)}"
                : $"https://wa.me/?text={Uri.EscapeDataString(draft.MessageText)}";
            TryOpenUrl(url);
            return (true, $"Opened WhatsApp for {draft.ContactLabel} with your message pre-filled — press Send.");
        }

        if (string.Equals(draft.Platform, "Instagram", StringComparison.OrdinalIgnoreCase))
        {
            try { Clipboard.SetText(draft.MessageText); } catch { }
            var handle = draft.HandleOrPhone.TrimStart('@');
            var url = !string.IsNullOrWhiteSpace(handle)
                ? $"https://www.instagram.com/{Uri.EscapeDataString(handle)}/"
                : "https://www.instagram.com/direct/inbox/";
            TryOpenUrl(url);
            return (true, $"Copied your message and opened Instagram for {draft.ContactLabel} — paste and press Send.");
        }

        try { Clipboard.SetText(draft.MessageText); } catch { }
        return (true, $"Copied your message for {draft.ContactLabel} ({draft.Platform}) to clipboard.");
    }

    public async Task<List<InstagramDmMessage>> PollInstagramBusinessDmsAsync(string accessToken)
    {
        var results = new List<InstagramDmMessage>();
        if (string.IsNullOrWhiteSpace(accessToken)) return results;

        try
        {
            const string url = "https://graph.instagram.com/v21.0/me/conversations?platform=instagram&fields=id,participants,messages.limit(5){message,from,created_time}";
            using var req = new HttpRequestMessage(HttpMethod.Get, url);
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken.Trim());
            using var resp = await Http.SendAsync(req);
            if (!resp.IsSuccessStatusCode) return results;

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            if (!doc.RootElement.TryGetProperty("data", out var data) || data.ValueKind != JsonValueKind.Array)
                return results;

            foreach (var conv in data.EnumerateArray())
            {
                string convId = conv.TryGetProperty("id", out var idEl) ? idEl.GetString() ?? "" : "";
                if (!conv.TryGetProperty("messages", out var msgsObj) ||
                    !msgsObj.TryGetProperty("data", out var msgsArr) ||
                    msgsArr.ValueKind != JsonValueKind.Array) continue;

                foreach (var m in msgsArr.EnumerateArray())
                {
                    string text = m.TryGetProperty("message", out var tEl) ? tEl.GetString() ?? "" : "";
                    if (string.IsNullOrWhiteSpace(text)) continue;
                    string senderId = "";
                    string senderName = "Instagram User";
                    if (m.TryGetProperty("from", out var fromEl))
                    {
                        senderId = fromEl.TryGetProperty("id", out var fid) ? fid.GetString() ?? "" : "";
                        senderName = fromEl.TryGetProperty("username", out var fun) ? fun.GetString() ?? senderName
                            : (fromEl.TryGetProperty("name", out var fn) ? fn.GetString() ?? senderName : senderName);
                    }
                    string rawCreated = m.TryGetProperty("created_time", out var ctEl) ? ctEl.GetString() ?? "" : "";
                    string ts = DateTimeOffset.TryParse(rawCreated, out var parsedTs)
                        ? parsedTs.ToLocalTime().ToString("yyyy-MM-dd HH:mm")
                        : "Unknown time";
                    results.Add(new InstagramDmMessage(convId, senderId, senderName, text, ts));
                }
            }
        }
        catch { }

        return results;
    }

    private static async Task<(bool Ok, string Message)> SendInstagramGraphReplyAsync(
        string accessToken, string recipientId, string text)
    {
        try
        {
            var payload = new JsonObject
            {
                ["recipient"] = new JsonObject { ["id"] = recipientId },
                ["message"] = new JsonObject { ["text"] = text }
            };
            const string url = "https://graph.instagram.com/v21.0/me/messages";
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(payload.ToJsonString(), Encoding.UTF8, "application/json")
            };
            req.Headers.Authorization = new System.Net.Http.Headers.AuthenticationHeaderValue("Bearer", accessToken.Trim());
            using var resp = await Http.SendAsync(req);
            if (resp.IsSuccessStatusCode)
            {
                return (true, "Sent directly through Instagram Business API.");
            }
            return (false, $"Instagram API returned {(int)resp.StatusCode}.");
        }
        catch (Exception ex)
        {
            return (false, $"Instagram API error: {ex.Message}");
        }
    }

    public static string NormalizePlatform(string? raw)
    {
        var lower = (raw ?? string.Empty).Trim().ToLowerInvariant();
        if (lower.Contains("insta") || lower == "ig") return "Instagram";
        if (lower.Contains("tele") || lower == "tg") return "Telegram";
        if (lower.Contains("slack")) return "Slack";
        if (lower.Contains("sms") || lower.Contains("text")) return "SMS";
        return "WhatsApp";
    }

    private static void TryOpenUrl(string url)
    {
        try
        {
            Process.Start(new ProcessStartInfo(url) { UseShellExecute = true });
        }
        catch { }
    }
}
