using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Net.Http;
using System.Reflection;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Threading.Tasks;

namespace WindowsNotch.Services;

public sealed class UserProfileRecord
{
    public string UserName { get; set; } = string.Empty;
    public string AssistantName { get; set; } = "Notch";
    public List<string> Hobbies { get; set; } = new();
    public bool Introduced { get; set; } = false;
    public string ProactiveDate { get; set; } = string.Empty;
    public int ProactiveCountToday { get; set; } = 0;
}

public sealed class TalkExchangeRecord
{
    public string Timestamp { get; set; } = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm");
    public string Speaker { get; set; } = "user"; // "user" | "notch"
    public string Text { get; set; } = string.Empty;
}

public sealed class TalkLongTermNote
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Note { get; set; } = string.Empty;
    public string DueHint { get; set; } = string.Empty;
    public string CreatedAt { get; set; } = DateTimeOffset.Now.ToString("yyyy-MM-dd");
}

public enum StructuredMemoryCategory
{
    Preferences,
    Workflows,
    Projects,
    CompletedTasks,
    Reference,
    TempContext,
}

public sealed class StructuredMemoryEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public StructuredMemoryCategory Category { get; set; } = StructuredMemoryCategory.Preferences;
    public string Title { get; set; } = string.Empty;
    public string Content { get; set; } = string.Empty;
    public string Source { get; set; } = "user_explicit"; // user_explicit | autonomy_completed_task | screen_capture | private_dm | conversation_temp
    public bool ApprovedByUser { get; set; } = true;
    public DateTimeOffset CreatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset UpdatedAtUtc { get; set; } = DateTimeOffset.UtcNow;
    public DateTimeOffset? ExpiresAtUtc { get; set; }
    public double Confidence { get; set; } = 0.9;
    public int ReinforcementCount { get; set; } = 1;
}

/// <summary>
/// Local-only personal profile (%APPDATA%\WindowsNotch\profile.json), 300-exchange talk memory
/// (%APPDATA%\WindowsNotch\talk-memory.json), and long-term follow-up notes (%APPDATA%\WindowsNotch\talk-notes.json),
/// plus Google-Search-grounded (with safe fallback) proactive hobby / "this day in history" conversation starters.
/// </summary>
public sealed class ProfileAndMemoryService
{
    public const int MaxStoredExchanges = 300;
    public const int MaxProactivePerDay = 3;
    private static readonly HttpClient Http = new() { Timeout = TimeSpan.FromSeconds(15) };
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = true };

    private readonly string _profilePath;
    private readonly string _memoryPath;
    private readonly string _notesPath;
    private readonly string _structuredPath;
    public const int MaxStructuredEntries = 120;

    public UserProfileRecord Profile { get; private set; }
    public List<TalkExchangeRecord> Exchanges { get; private set; }
    public List<TalkLongTermNote> LongTermNotes { get; private set; }
    public List<StructuredMemoryEntry> StructuredMemories { get; private set; }
    public Nova.Core.Memory.NovaActivityHistoryStore VerifiedActivityStore { get; }

    public ProfileAndMemoryService(string dataDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
        _profilePath = Path.Combine(dataDirectory, "profile.json");
        _memoryPath = Path.Combine(dataDirectory, "talk-memory.json");
        _notesPath = Path.Combine(dataDirectory, "talk-notes.json");
        _structuredPath = Path.Combine(dataDirectory, "structured-memory.json");
        VerifiedActivityStore = new Nova.Core.Memory.NovaActivityHistoryStore(
            Path.Combine(dataDirectory, "verified-activity.jsonl"));

        Profile = LoadJson(_profilePath, new UserProfileRecord());
        if (string.IsNullOrWhiteSpace(Profile.AssistantName)) Profile.AssistantName = "Notch";
        Profile.Hobbies ??= new List<string>();
        Exchanges = LoadJson(_memoryPath, new List<TalkExchangeRecord>());
        LongTermNotes = LoadJson(_notesPath, new List<TalkLongTermNote>());
        StructuredMemories = LoadJson(_structuredPath, new List<StructuredMemoryEntry>());
        PruneExpiredStructuredMemories();
    }

    public void UpdateProfile(string? userName, string? assistantName, IEnumerable<string>? addHobbies)
    {
        if (!string.IsNullOrWhiteSpace(userName))
        {
            Profile.UserName = userName.Trim();
            Profile.Introduced = true;
        }
        if (!string.IsNullOrWhiteSpace(assistantName))
        {
            Profile.AssistantName = assistantName.Trim();
            Profile.Introduced = true;
        }
        if (addHobbies is not null)
        {
            foreach (var raw in addHobbies)
            {
                var h = raw?.Trim() ?? string.Empty;
                if (string.IsNullOrWhiteSpace(h)) continue;
                if (!Profile.Hobbies.Any(existing => string.Equals(existing, h, StringComparison.OrdinalIgnoreCase)))
                {
                    Profile.Hobbies.Add(h);
                }
            }
        }
        SaveJson(_profilePath, Profile);
    }

    private readonly object _memoryLock = new();
    private int _memorySavePending;

    public void RecordExchange(string speaker, string text)
    {
        var clean = (text ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(clean)) return;

        lock (_memoryLock)
        {
            // Merge incremental chunk if same speaker within the last entry
            if (Exchanges.Count > 0 && Exchanges[^1].Speaker == speaker &&
                Exchanges[^1].Timestamp == DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm") &&
                Exchanges[^1].Text.Length < 400)
            {
                if (clean.StartsWith(Exchanges[^1].Text, StringComparison.OrdinalIgnoreCase))
                {
                    Exchanges[^1].Text = clean;
                }
                else if (!Exchanges[^1].Text.EndsWith(clean, StringComparison.OrdinalIgnoreCase))
                {
                    Exchanges[^1].Text = $"{Exchanges[^1].Text} {clean}".Trim();
                }
            }
            else
            {
                Exchanges.Add(new TalkExchangeRecord
                {
                    Timestamp = DateTimeOffset.Now.ToString("yyyy-MM-dd HH:mm"),
                    Speaker = speaker,
                    Text = clean
                });
            }

            if (Exchanges.Count > MaxStoredExchanges)
            {
                Exchanges.RemoveRange(0, Exchanges.Count - MaxStoredExchanges);
            }
        }

        ScheduleMemorySave();
    }

    private void ScheduleMemorySave()
    {
        if (System.Threading.Interlocked.Exchange(ref _memorySavePending, 1) == 1) return;
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(750);
                List<TalkExchangeRecord> snapshot;
                lock (_memoryLock)
                {
                    snapshot = Exchanges.Select(e => new TalkExchangeRecord
                    {
                        Timestamp = e.Timestamp,
                        Speaker = e.Speaker,
                        Text = e.Text
                    }).ToList();
                }
                SaveJson(_memoryPath, snapshot);
            }
            catch { }
            finally
            {
                System.Threading.Interlocked.Exchange(ref _memorySavePending, 0);
            }
        });
    }

    public TalkLongTermNote AddLongTermNote(string noteText, string? dueHint = null)
    {
        var clean = (noteText ?? string.Empty).Trim();
        var existing = LongTermNotes.FirstOrDefault(n =>
            string.Equals(n.Note, clean, StringComparison.OrdinalIgnoreCase));
        if (existing is not null)
        {
            if (!string.IsNullOrWhiteSpace(dueHint)) existing.DueHint = dueHint.Trim();
            SaveJson(_notesPath, LongTermNotes);
            return existing;
        }

        var item = new TalkLongTermNote
        {
            Note = clean,
            DueHint = (dueHint ?? string.Empty).Trim(),
            CreatedAt = DateTimeOffset.Now.ToString("yyyy-MM-dd")
        };
        LongTermNotes.Add(item);
        SaveJson(_notesPath, LongTermNotes);
        return item;
    }

    public bool CompleteAndRemoveNote(string query)
    {
        var q = (query ?? string.Empty).Trim();
        if (string.IsNullOrWhiteSpace(q)) return false;
        var match = LongTermNotes.FirstOrDefault(n =>
            n.Note.Contains(q, StringComparison.OrdinalIgnoreCase) ||
            n.Id.Equals(q, StringComparison.OrdinalIgnoreCase));
        if (match is null) return false;

        LongTermNotes.Remove(match);
        SaveJson(_notesPath, LongTermNotes);
        return true;
    }

    public List<TalkExchangeRecord> SearchPastChats(string query, int maxResults = 8)
    {
        var terms = (query ?? string.Empty)
            .ToLowerInvariant()
            .Split(' ', StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length >= 2)
            .ToArray();
        if (terms.Length == 0) return Exchanges.TakeLast(maxResults).ToList();

        return Exchanges
            .Where(e => terms.Any(t => e.Text.Contains(t, StringComparison.OrdinalIgnoreCase)))
            .TakeLast(maxResults)
            .ToList();
    }

    public void ForgetAllConversations()
    {
        Exchanges.Clear();
        LongTermNotes.Clear();
        StructuredMemories.Clear();
        SaveJson(_memoryPath, Exchanges);
        SaveJson(_notesPath, LongTermNotes);
        SaveJson(_structuredPath, StructuredMemories);
    }

    public (bool Saved, string Reason, StructuredMemoryEntry? Entry) AddStructuredMemory(
        StructuredMemoryCategory category,
        string title,
        string content,
        string source = "user_explicit",
        bool approvedByUser = true,
        int retentionDays = 90,
        int tempTtlMinutes = 30)
    {
        bool sensitiveOrigin =
            source.Equals("screen_capture", StringComparison.OrdinalIgnoreCase) ||
            source.Equals("private_dm", StringComparison.OrdinalIgnoreCase);

        if (sensitiveOrigin && !approvedByUser)
        {
            return (false, "Private screen captures and DMs are never auto-saved without explicit user approval.", null);
        }

        var now = DateTimeOffset.UtcNow;
        var cleanTitle = NovaAuditRedactor.Redact((title ?? string.Empty).Trim());
        var cleanContent = NovaAuditRedactor.Redact((content ?? string.Empty).Trim());

        lock (_memoryLock)
        {
            var duplicate = StructuredMemories.FirstOrDefault(m =>
                m.Category == category &&
                (string.Equals(m.Title, cleanTitle, StringComparison.OrdinalIgnoreCase) ||
                 string.Equals(m.Content, cleanContent, StringComparison.OrdinalIgnoreCase)));
            if (duplicate is not null)
            {
                duplicate.Title = cleanTitle;
                duplicate.Content = cleanContent;
                duplicate.UpdatedAtUtc = now;
                duplicate.ReinforcementCount++;
                duplicate.Confidence = Math.Min(1.0, duplicate.Confidence + 0.05);
                duplicate.ApprovedByUser = duplicate.ApprovedByUser || approvedByUser;
                SaveJson(_structuredPath, StructuredMemories);
                return (true, "Updated existing duplicate memory entry.", duplicate);
            }

            var entry = new StructuredMemoryEntry
            {
                Category = category,
                Title = cleanTitle,
                Content = cleanContent,
                Source = source,
                ApprovedByUser = approvedByUser,
                Confidence = approvedByUser ? 0.95 : 0.7,
                ReinforcementCount = 1,
                CreatedAtUtc = now,
                UpdatedAtUtc = now,
                ExpiresAtUtc = category == StructuredMemoryCategory.TempContext
                    ? now.AddMinutes(Math.Clamp(tempTtlMinutes, 1, 240))
                    : now.AddDays(Math.Clamp(retentionDays, 1, 365)),
            };

            StructuredMemories.Insert(0, entry);
            if (StructuredMemories.Count > MaxStructuredEntries)
            {
                StructuredMemories.RemoveRange(MaxStructuredEntries, StructuredMemories.Count - MaxStructuredEntries);
            }
            SaveJson(_structuredPath, StructuredMemories);
            return (true, "Saved to structured memory.", entry);
        }
    }

    public static double ComputeFreshnessScore(StructuredMemoryEntry entry, DateTimeOffset? nowUtc = null)
    {
        var now = nowUtc ?? DateTimeOffset.UtcNow;
        var ageDays = Math.Max(0, (now - entry.UpdatedAtUtc).TotalDays);
        return Math.Round(Math.Exp(-ageDays / 45.0), 3);
    }

    public static string SanitizeUntrustedContext(string source, string rawText)
    {
        return Nova.Core.Security.NovaPromptInjectionShield.WrapUntrustedContext(source, rawText).WrappedPromptBlock;
    }

    public string ExportStructuredMemoriesJson()
    {
        PruneExpiredStructuredMemories();
        lock (_memoryLock)
        {
            var safeExport = StructuredMemories.Select(m => new StructuredMemoryEntry
            {
                Id = m.Id,
                Category = m.Category,
                Title = NovaAuditRedactor.Redact(m.Title),
                Content = NovaAuditRedactor.Redact(m.Content),
                Source = m.Source,
                ApprovedByUser = m.ApprovedByUser,
                Confidence = m.Confidence,
                ReinforcementCount = m.ReinforcementCount,
                CreatedAtUtc = m.CreatedAtUtc,
                UpdatedAtUtc = m.UpdatedAtUtc,
                ExpiresAtUtc = m.ExpiresAtUtc,
            }).ToList();
            return JsonSerializer.Serialize(safeExport, JsonOpts);
        }
    }

    public (int Imported, int Skipped) ImportStructuredMemoriesJson(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return (0, 0);
        List<StructuredMemoryEntry>? parsed;
        try
        {
            parsed = JsonSerializer.Deserialize<List<StructuredMemoryEntry>>(json, JsonOpts);
        }
        catch
        {
            return (0, 0);
        }
        if (parsed is null) return (0, 0);

        int imported = 0;
        int skipped = 0;
        foreach (var item in parsed.Take(MaxStructuredEntries))
        {
            if (string.IsNullOrWhiteSpace(item.Title) && string.IsNullOrWhiteSpace(item.Content))
            {
                skipped++;
                continue;
            }
            var (saved, _, _) = AddStructuredMemory(
                item.Category,
                item.Title,
                item.Content,
                source: string.IsNullOrWhiteSpace(item.Source) ? "imported_user_backup" : item.Source,
                approvedByUser: item.ApprovedByUser);
            if (saved) imported++;
            else skipped++;
        }
        return (imported, skipped);
    }

    public bool UpdateStructuredMemory(string id, string? newTitle, string? newContent)
    {
        lock (_memoryLock)
        {
            var found = StructuredMemories.FirstOrDefault(e => e.Id.Equals(id, StringComparison.OrdinalIgnoreCase));
            if (found is null) return false;
            if (!string.IsNullOrWhiteSpace(newTitle)) found.Title = NovaAuditRedactor.Redact(newTitle.Trim());
            if (!string.IsNullOrWhiteSpace(newContent)) found.Content = NovaAuditRedactor.Redact(newContent.Trim());
            found.UpdatedAtUtc = DateTimeOffset.UtcNow;
            found.ApprovedByUser = true;
            SaveJson(_structuredPath, StructuredMemories);
            return true;
        }
    }

    public bool DeleteStructuredMemory(string id)
    {
        lock (_memoryLock)
        {
            var removed = StructuredMemories.RemoveAll(e => e.Id.Equals(id, StringComparison.OrdinalIgnoreCase)) > 0;
            if (removed) SaveJson(_structuredPath, StructuredMemories);
            return removed;
        }
    }

    public int PruneExpiredStructuredMemories()
    {
        lock (_memoryLock)
        {
            var now = DateTimeOffset.UtcNow;
            int removed = StructuredMemories.RemoveAll(e => e.ExpiresAtUtc.HasValue && e.ExpiresAtUtc.Value <= now);
            if (removed > 0) SaveJson(_structuredPath, StructuredMemories);
            return removed;
        }
    }

    public List<StructuredMemoryEntry> SearchStructuredMemories(
        string? query,
        StructuredMemoryCategory? categoryFilter = null,
        int limit = 8)
    {
        PruneExpiredStructuredMemories();
        var terms = (query ?? string.Empty)
            .ToLowerInvariant()
            .Split(new[] { ' ', ',', '.', '/', '\\', '-', '_', ':' }, StringSplitOptions.RemoveEmptyEntries)
            .Where(t => t.Length >= 2)
            .Distinct()
            .Take(12)
            .ToArray();

        var now = DateTimeOffset.UtcNow;
        lock (_memoryLock)
        {
            var eligible = StructuredMemories
                .Where(e => (e.ApprovedByUser || e.Category == StructuredMemoryCategory.CompletedTasks)
                    && (categoryFilter is null || e.Category == categoryFilter.Value))
                .ToList();

            if (terms.Length == 0) return eligible.Take(Math.Clamp(limit, 1, 50)).ToList();

            return eligible
                .Select(e =>
                {
                    double kw = 0;
                    foreach (var t in terms)
                    {
                        if (e.Title.Contains(t, StringComparison.OrdinalIgnoreCase)) kw += 2.5;
                        else if (e.Content.Contains(t, StringComparison.OrdinalIgnoreCase)) kw += 1.25;
                    }
                    double freshness = ComputeFreshnessScore(e, now);
                    double score = kw > 0 ? (kw * e.Confidence * Math.Max(0.25, freshness)) + Math.Min(0.4, (e.ReinforcementCount - 1) * 0.1) : 0;
                    return (Entry: e, Score: score);
                })
                .Where(x => x.Score > 0)
                .OrderByDescending(x => x.Score)
                .ThenByDescending(x => x.Entry.UpdatedAtUtc)
                .Take(Math.Clamp(limit, 1, 50))
                .Select(x => x.Entry)
                .ToList();
        }
    }

    public List<StructuredMemoryEntry> RetrieveAuthorizedMemories(string query, int limit = 5)
    {
        var matches = SearchStructuredMemories(query, null, limit);
        if (matches.Count > 0) return matches;

        lock (_memoryLock)
        {
            return StructuredMemories
                .Where(e => e.ApprovedByUser || e.Category == StructuredMemoryCategory.CompletedTasks)
                .Take(Math.Min(2, limit))
                .ToList();
        }
    }

    public List<string> BuildAuthorizedMemoryHints(string query, int limit = 5)
    {
        return RetrieveAuthorizedMemories(query, limit)
            .Select(m => $"[{m.Category}] {m.Title}: {m.Content}")
            .ToList();
    }

    public string BuildPersonalizationContextBlock()
    {
        var sb = new StringBuilder();
        sb.AppendLine($"Assistant name: {Profile.AssistantName}.");
        if (!string.IsNullOrWhiteSpace(Profile.UserName))
        {
            sb.AppendLine($"User's name: {Profile.UserName}. Always address them naturally by name.");
        }
        else
        {
            sb.AppendLine("Onboarding: You don't know the user yet! In this first chat, introduce yourself warmly and naturally ask their name, what they'd like to call you, and what hobbies they enjoy, then save via update_user_profile.");
        }

        if (Profile.Hobbies.Count > 0)
        {
            sb.AppendLine($"User's hobbies/interests: {string.Join(", ", Profile.Hobbies)}.");
        }

        if (LongTermNotes.Count > 0)
        {
            sb.AppendLine("Long-term notes & goals to keep in mind and follow up on naturally (remove via complete_long_term_note once finished):");
            foreach (var note in LongTermNotes.TakeLast(15))
            {
                var due = string.IsNullOrWhiteSpace(note.DueHint) ? "" : $" [due/date: {note.DueHint}]";
                sb.AppendLine($"- {note.Note}{due}");
            }
        }

        if (Exchanges.Count > 0)
        {
            sb.AppendLine("Most recent conversation exchanges (for seamless continuity):");
            foreach (var ex in Exchanges.TakeLast(16))
            {
                sb.AppendLine($"[{ex.Timestamp}] {ex.Speaker}: {ex.Text}");
            }
        }

        return sb.ToString();
    }

    public bool CanSendProactiveChatNow(DateTime localNow, bool isLocked, bool isFullscreen, bool isPlayingMusic, bool isInLiveCall, bool isUserActive)
    {
        if (isLocked || isFullscreen || isPlayingMusic || isInLiveCall || !isUserActive) return false;
        if (localNow.Hour < 9 || localNow.Hour >= 21) return false;

        string today = localNow.ToString("yyyy-MM-dd");
        if (!string.Equals(Profile.ProactiveDate, today, StringComparison.Ordinal))
        {
            Profile.ProactiveDate = today;
            Profile.ProactiveCountToday = 0;
        }
        return Profile.ProactiveCountToday < MaxProactivePerDay;
    }

    public void MarkProactiveChatSent(DateTime localNow)
    {
        string today = localNow.ToString("yyyy-MM-dd");
        if (!string.Equals(Profile.ProactiveDate, today, StringComparison.Ordinal))
        {
            Profile.ProactiveDate = today;
            Profile.ProactiveCountToday = 0;
        }
        Profile.ProactiveCountToday++;
        SaveJson(_profilePath, Profile);
    }

    /// <summary>
    /// Generates a friendly proactive starter about one of the user's hobbies or a "this day in history" fact.
    /// Uses Google Search grounding when the user's Gemini API key plan allows it, and gracefully falls back otherwise.
    /// </summary>
    public async Task<string> BuildProactiveStarterAsync(string apiKey)
    {
        string greeting = string.IsNullOrWhiteSpace(Profile.UserName) ? "Hey there!" : $"Hey {Profile.UserName}!";
        string topic = Profile.Hobbies.Count > 0 && Random.Shared.Next(2) == 0
            ? $"a fresh, interesting tidbit or recent news about {Profile.Hobbies[Random.Shared.Next(Profile.Hobbies.Count)]}"
            : $"a fascinating 'this day in history' fact for {DateTime.Now:MMMM d}";

        if (string.IsNullOrWhiteSpace(apiKey))
        {
            return $"{greeting} Quick thought for {DateTime.Now:MMMM d} — want to chat for a minute?";
        }

        var prompt = $"Write a warm 1-to-2 sentence conversation starter as {Profile.AssistantName} greeting {(string.IsNullOrWhiteSpace(Profile.UserName) ? "the user" : Profile.UserName)} with {topic}, ending with a light question to keep chatting.";

        // Attempt 1: With Google Search grounding (for fresh news)
        var grounded = await CallGeminiTextAsync(apiKey, prompt, useGoogleSearch: true);
        if (!string.IsNullOrWhiteSpace(grounded)) return grounded;

        // Attempt 2: Fallback to Gemini knowledge without Google Search tool
        var fallback = await CallGeminiTextAsync(apiKey, prompt, useGoogleSearch: false);
        return string.IsNullOrWhiteSpace(fallback)
            ? $"{greeting} I was just thinking about {topic}. Want to talk for a minute?"
            : fallback;
    }

    private static async Task<string?> CallGeminiTextAsync(string apiKey, string prompt, bool useGoogleSearch)
    {
        try
        {
            var body = new JsonObject
            {
                ["contents"] = new JsonArray
                {
                    new JsonObject
                    {
                        ["parts"] = new JsonArray { new JsonObject { ["text"] = prompt } }
                    }
                }
            };
            if (useGoogleSearch)
            {
                body["tools"] = new JsonArray { new JsonObject { ["googleSearch"] = new JsonObject() } };
            }

            var url = "https://generativelanguage.googleapis.com/v1beta/models/gemini-4-hydrogen:generateContent";
            using var req = new HttpRequestMessage(HttpMethod.Post, url)
            {
                Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json")
            };
            req.Headers.TryAddWithoutValidation("x-goog-api-key", apiKey.Trim());
            using var resp = await Http.SendAsync(req);
            if (!resp.IsSuccessStatusCode) return null;

            using var doc = JsonDocument.Parse(await resp.Content.ReadAsStringAsync());
            return doc.RootElement
                .GetProperty("candidates")[0]
                .GetProperty("content")
                .GetProperty("parts")[0]
                .GetProperty("text")
                .GetString()?.Trim();
        }
        catch
        {
            return null;
        }
    }

    private static T LoadJson<T>(string path, T fallback)
    {
        if (!File.Exists(path)) return fallback;
        try
        {
            return JsonSerializer.Deserialize<T>(File.ReadAllText(path, Encoding.UTF8), JsonOpts) ?? fallback;
        }
        catch
        {
            return fallback;
        }
    }

    private static void SaveJson<T>(string path, T data)
    {
        try
        {
            var tmp = path + ".tmp";
            File.WriteAllText(tmp, JsonSerializer.Serialize(data, JsonOpts), Encoding.UTF8);
            File.Move(tmp, path, overwrite: true);
        }
        catch { }
    }
}

/// <summary>
/// Offline-only Windows wake-word listener ("Hey / Hi / Okay / Hello <AssistantName>" or "Hey Notch").
/// Uses Windows' built-in System.Speech.Recognition.SpeechRecognitionEngine with a tiny constrained phrase grammar
/// so NOTHING is ever recorded or sent over the network until the wake phrase is heard.
/// All COM/SAPI audio device operations run strictly off the WPF UI thread to prevent startup or close freezes.
/// </summary>
public sealed class OfflineWakeWordService : IDisposable
{
    private readonly System.Threading.SemaphoreSlim _opLock = new(1, 1);
    private object? _engine;
    private volatile bool _running;
    private volatile bool _enabledRequested;
    private volatile bool _pausedForLive;
    private volatile bool _disposed;
    private int _generation;
    private string _assistantName = "Notch";
    private DateTimeOffset _lastTriggeredUtc = DateTimeOffset.MinValue;

    public Func<bool>? IsSuppressed { get; set; }
    public event Action<string>? WakeWordDetected;

    public void StartOrUpdate(string assistantName, bool enabled, int initialDelayMs = 0)
    {
        if (_disposed) return;
        _assistantName = string.IsNullOrWhiteSpace(assistantName) ? "Notch" : assistantName.Trim();
        _enabledRequested = enabled;
        int gen = System.Threading.Interlocked.Increment(ref _generation);

        _ = Task.Run(async () =>
        {
            if (initialDelayMs > 0)
            {
                await Task.Delay(initialDelayMs);
            }
            if (_disposed || gen != System.Threading.Volatile.Read(ref _generation)) return;

            await _opLock.WaitAsync();
            try
            {
                StopEngineUnsafe();
                if (_disposed || !_enabledRequested || _pausedForLive || gen != System.Threading.Volatile.Read(ref _generation))
                    return;

                StartEngineUnsafe(_assistantName);
            }
            finally
            {
                _opLock.Release();
            }
        });
    }

    public void PauseForLiveSession()
    {
        if (_disposed) return;
        _pausedForLive = true;
        int gen = System.Threading.Interlocked.Increment(ref _generation);
        _ = Task.Run(async () =>
        {
            await _opLock.WaitAsync();
            try
            {
                if (gen == System.Threading.Volatile.Read(ref _generation) || _pausedForLive)
                {
                    StopEngineUnsafe();
                }
            }
            finally
            {
                _opLock.Release();
            }
        });
    }

    public void ResumeAfterLiveSession()
    {
        if (_disposed) return;
        _pausedForLive = false;
        if (_enabledRequested)
        {
            StartOrUpdate(_assistantName, true, initialDelayMs: 400);
        }
    }

    private void StartEngineUnsafe(string assistantName)
    {
        try
        {
            var speechAsm = Assembly.Load("System.Speech, Version=4.0.0.0, Culture=neutral, PublicKeyToken=31bf3856ad364e35");
            var engineType = speechAsm?.GetType("System.Speech.Recognition.SpeechRecognitionEngine");
            var choicesType = speechAsm?.GetType("System.Speech.Recognition.Choices");
            var gbType = speechAsm?.GetType("System.Speech.Recognition.GrammarBuilder");
            var grammarType = speechAsm?.GetType("System.Speech.Recognition.Grammar");
            var recognizeModeType = speechAsm?.GetType("System.Speech.Recognition.RecognizeMode");
            if (engineType is null || choicesType is null || gbType is null || grammarType is null || recognizeModeType is null)
                return;

            var phrases = new List<string>
            {
                "Hey Notch", "Hi Notch", "Okay Notch", "Hello Notch",
                $"Hey {assistantName}", $"Hi {assistantName}", $"Okay {assistantName}", $"Hello {assistantName}"
            };

            var engine = Activator.CreateInstance(engineType);
            if (engine is null) return;

            var choices = Activator.CreateInstance(choicesType, new object[] { phrases.Distinct(StringComparer.OrdinalIgnoreCase).ToArray() });
            var gb = Activator.CreateInstance(gbType, new object?[] { choices });
            var grammar = Activator.CreateInstance(grammarType, new object?[] { gb });

            engineType.GetMethod("LoadGrammar")?.Invoke(engine, new[] { grammar });
            engineType.GetMethod("SetInputToDefaultAudioDevice")?.Invoke(engine, null);

            var evt = engineType.GetEvent("SpeechRecognized");
            if (evt is not null)
            {
                var handlerMethod = typeof(OfflineWakeWordService).GetMethod(nameof(OnSpeechRecognized), BindingFlags.Instance | BindingFlags.NonPublic);
                if (handlerMethod is not null && evt.EventHandlerType is not null)
                {
                    var del = Delegate.CreateDelegate(evt.EventHandlerType, this, handlerMethod);
                    evt.AddEventHandler(engine, del);
                }
            }

            var multipleMode = Enum.Parse(recognizeModeType, "Multiple");
            engineType.GetMethod("RecognizeAsync", new[] { recognizeModeType })?.Invoke(engine, new[] { multipleMode });

            _engine = engine;
            _running = true;
        }
        catch
        {
            // Offline speech engine unavailable on this Windows build — degrade gracefully
            _running = false;
        }
    }

    private void OnSpeechRecognized(object? sender, EventArgs e)
    {
        if (!_running || _pausedForLive || IsSuppressed?.Invoke() == true) return;
        if ((DateTimeOffset.UtcNow - _lastTriggeredUtc).TotalSeconds < 3) return;

        try
        {
            var result = e.GetType().GetProperty("Result")?.GetValue(e);
            float conf = Convert.ToSingle(result?.GetType().GetProperty("Confidence")?.GetValue(result) ?? 0f);
            string text = result?.GetType().GetProperty("Text")?.GetValue(result)?.ToString() ?? string.Empty;
            if (conf >= 0.72f && !string.IsNullOrWhiteSpace(text))
            {
                _lastTriggeredUtc = DateTimeOffset.UtcNow;
                WakeWordDetected?.Invoke(text);
            }
        }
        catch { }
    }

    private void StopEngineUnsafe()
    {
        _running = false;
        var eng = _engine;
        _engine = null;
        if (eng is not null)
        {
            try { eng.GetType().GetMethod("RecognizeAsyncCancel")?.Invoke(eng, null); } catch { }
            try { (eng as IDisposable)?.Dispose(); } catch { }
        }
    }

    public void Stop()
    {
        _enabledRequested = false;
        _running = false;
        System.Threading.Interlocked.Increment(ref _generation);
        var eng = _engine;
        _engine = null;
        if (eng is not null)
        {
            _ = Task.Run(() =>
            {
                try { eng.GetType().GetMethod("RecognizeAsyncCancel")?.Invoke(eng, null); } catch { }
                try { (eng as IDisposable)?.Dispose(); } catch { }
            });
        }
    }

    public void Dispose()
    {
        _disposed = true;
        Stop();
    }
}
