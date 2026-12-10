using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using System.Text.Json;

namespace WindowsNotch.Services;

public sealed class AuditRecord
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string TimestampUtc { get; set; } = DateTimeOffset.UtcNow.ToString("O");
    public string Category { get; set; } = "app_action"; // writing_fix | chat_draft | chat_sent | browser_launch | file_rename | app_action
    public string Summary { get; set; } = string.Empty;
    public bool Undoable { get; set; }
    public bool Undone { get; set; }
    public string? UndoKind { get; set; } // text_replace | file_rename
    public string? PreviousValue { get; set; }
    public string? NextValue { get; set; }
}

/// <summary>
/// Appends every Notch file, app, text-replacement, and chat-draft action to
/// %APPDATA%\WindowsNotch\audit.jsonl and supports one-click Undo for recent
/// text replacements and file renames.
/// </summary>
public sealed class AuditAndUndoService
{
    private static readonly JsonSerializerOptions JsonOpts = new()
    {
        WriteIndented = false,
    };

    private readonly object _sync = new();
    private readonly string _auditFilePath;
    private readonly List<AuditRecord> _recent = new();

    public string AuditFilePath => _auditFilePath;

    public AuditAndUndoService(string dataDirectory)
    {
        Directory.CreateDirectory(dataDirectory);
        _auditFilePath = Path.Combine(dataDirectory, "audit.jsonl");
        LoadRecentTail();
    }

    public AuditRecord Append(
        string category,
        string summary,
        bool undoable = false,
        string? undoKind = null,
        string? previousValue = null,
        string? nextValue = null)
    {
        var rec = new AuditRecord
        {
            Category = string.IsNullOrWhiteSpace(category) ? "app_action" : category.Trim(),
            Summary = NovaAuditRedactor.Redact((summary ?? string.Empty).Trim()),
            Undoable = undoable && !string.IsNullOrEmpty(undoKind),
            UndoKind = undoKind,
            PreviousValue = previousValue,
            NextValue = nextValue,
        };

        lock (_sync)
        {
            _recent.Insert(0, rec);
            if (_recent.Count > 100)
            {
                _recent.RemoveRange(100, _recent.Count - 100);
            }
            try
            {
                var line = JsonSerializer.Serialize(rec, JsonOpts) + Environment.NewLine;
                File.AppendAllText(_auditFilePath, line, Encoding.UTF8);
            }
            catch
            {
                // Keep in-memory audit resilient if disk is momentarily locked
            }
        }

        return rec;
    }

    public AuditRecord Record(string category, string summary) =>
        Append(category, summary, undoable: false);

    public IReadOnlyList<AuditRecord> GetRecent(int maxCount = 20)
    {
        lock (_sync)
        {
            return _recent.Take(Math.Clamp(maxCount, 1, 100)).ToList();
        }
    }

    public AuditRecord? PeekLatestUndoable()
    {
        lock (_sync)
        {
            return _recent.FirstOrDefault(r => r.Undoable && !r.Undone);
        }
    }

    public (bool Success, string Message, AuditRecord? RevertedRecord) TryUndoLatest()
    {
        AuditRecord? target;
        lock (_sync)
        {
            target = _recent.FirstOrDefault(r => r.Undoable && !r.Undone);
            if (target is null)
            {
                return (false, "No recent undoable action found.", null);
            }
        }

        if (string.Equals(target.UndoKind, "file_rename", StringComparison.OrdinalIgnoreCase))
        {
            if (string.IsNullOrWhiteSpace(target.NextValue) || string.IsNullOrWhiteSpace(target.PreviousValue))
            {
                return (false, "Cannot undo file rename: missing paths.", null);
            }
            try
            {
                if (File.Exists(target.NextValue) && !File.Exists(target.PreviousValue))
                {
                    File.Move(target.NextValue, target.PreviousValue);
                }
                else if (Directory.Exists(target.NextValue) && !Directory.Exists(target.PreviousValue))
                {
                    Directory.Move(target.NextValue, target.PreviousValue);
                }
                else
                {
                    return (false, "Cannot undo file rename because the file moved or already exists.", null);
                }
            }
            catch (Exception ex)
            {
                return (false, $"Undo failed: {ex.Message}", null);
            }
        }

        lock (_sync)
        {
            target.Undone = true;
        }
        Append("undo", $"Undid: {target.Summary}", undoable: false);
        return (true, $"Undid: {target.Summary}", target);
    }

    private void LoadRecentTail()
    {
        if (!File.Exists(_auditFilePath)) return;
        try
        {
            var lines = File.ReadLines(_auditFilePath, Encoding.UTF8).TakeLast(60).Reverse();
            foreach (var line in lines)
            {
                if (string.IsNullOrWhiteSpace(line)) continue;
                var rec = JsonSerializer.Deserialize<AuditRecord>(line, JsonOpts);
                if (rec is not null) _recent.Add(rec);
            }
        }
        catch
        {
            // Ignore malformed tail lines
        }
    }
}
