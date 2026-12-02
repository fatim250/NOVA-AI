using System;
using System.Collections.Generic;
using System.Linq;

namespace WindowsNotch.Services;

public enum AlertAppKind
{
    System,
    WhatsApp,
    Reminder,
    Mail,
    Slack,
    Calendar,
    Power,
    Usb,
    Media,
}

public sealed class AlertEntry
{
    public string Id { get; set; } = Guid.NewGuid().ToString("N");
    public string Source { get; set; } = "Windows Notch";
    public string Title { get; set; } = string.Empty;
    public string Body { get; set; } = string.Empty;
    public string Timestamp { get; set; } = DateTime.Now.ToString("HH:mm");
    public DateTimeOffset CreatedAt { get; set; } = DateTimeOffset.Now;
    public bool Unread { get; set; } = true;
    public string? TodoId { get; set; }
    public AlertAppKind AppKind { get; set; } = AlertAppKind.System;

    public string RelativeTimeLabel
    {
        get
        {
            var delta = DateTimeOffset.Now - CreatedAt;
            if (delta.TotalSeconds < 60) return "now";
            if (delta.TotalMinutes < 60) return $"{(int)delta.TotalMinutes}m";
            return Timestamp;
        }
    }
}

/// <summary>
/// Manages frosted droplet notification banners, app-tinted alert grouping,
/// and the unfolding multi-notification stack ("View all · N" / "Clear" / "Show less").
/// </summary>
public sealed class NotificationService
{
    public List<AlertEntry> History { get; } = new();
    public bool IsStackExpanded { get; set; }

    public int TotalCount => History.Count;
    public int UnreadCount => History.Count(a => a.Unread);
    public AlertEntry? Latest => History.FirstOrDefault();

    public AlertEntry Enqueue(string title, string body, string source, string? todoId = null, AlertAppKind? kindOverride = null)
    {
        var kind = kindOverride ?? InferAppKind(source, todoId);
        var entry = new AlertEntry
        {
            Title = title,
            Body = body,
            Source = source,
            TodoId = todoId,
            AppKind = kind,
            CreatedAt = DateTimeOffset.Now,
            Timestamp = DateTime.Now.ToString("HH:mm"),
            Unread = true,
        };
        History.Insert(0, entry);
        if (History.Count > 30)
        {
            History.RemoveAt(History.Count - 1);
        }
        return entry;
    }

    public AlertEntry EnqueueDemoStack()
    {
        History.Clear();
        Enqueue("Stand-up in 10 min", "Room 4 · Google Meet", "CALENDAR", kindOverride: AlertAppKind.Calendar);
        Enqueue("#design", "Mia: new mockups for the island are up", "SLACK", kindOverride: AlertAppKind.Slack);
        Enqueue("Weekly report", "Your summary is ready", "MAIL", kindOverride: AlertAppKind.Mail);
        return Enqueue("Ana", "Are you coming tonight? We're at the usual place 🍕", "WHATSAPP", kindOverride: AlertAppKind.WhatsApp);
    }

    public void Dismiss(string id)
    {
        History.RemoveAll(a => a.Id == id);
        if (History.Count <= 1)
        {
            IsStackExpanded = false;
        }
    }

    public void ClearAll()
    {
        History.Clear();
        IsStackExpanded = false;
    }

    public static AlertAppKind InferAppKind(string? source, string? todoId)
    {
        if (!string.IsNullOrEmpty(todoId)) return AlertAppKind.Reminder;
        var s = (source ?? string.Empty).ToLowerInvariant();
        if (s.Contains("whatsapp") || s.Contains("chat") || s.Contains("telegram") || s.Contains("messenger"))
            return AlertAppKind.WhatsApp;
        if (s.Contains("remind") || s.Contains("to-do") || s.Contains("todo") || s.Contains("break"))
            return AlertAppKind.Reminder;
        if (s.Contains("mail") || s.Contains("outlook") || s.Contains("gmail"))
            return AlertAppKind.Mail;
        if (s.Contains("slack") || s.Contains("teams") || s.Contains("discord"))
            return AlertAppKind.Slack;
        if (s.Contains("calendar") || s.Contains("meet"))
            return AlertAppKind.Calendar;
        if (s.Contains("usb") || s.Contains("device"))
            return AlertAppKind.Usb;
        if (s.Contains("power") || s.Contains("battery") || s.Contains("charg"))
            return AlertAppKind.Power;
        if (s.Contains("media") || s.Contains("spotify") || s.Contains("music"))
            return AlertAppKind.Media;
        return AlertAppKind.System;
    }

    public static string GetIconGlyph(AlertAppKind kind) => kind switch
    {
        AlertAppKind.WhatsApp => "💬",
        AlertAppKind.Reminder => "🕒",
        AlertAppKind.Mail => "✉",
        AlertAppKind.Slack => "💭",
        AlertAppKind.Calendar => "📅",
        AlertAppKind.Usb => "🔌",
        AlertAppKind.Power => "⚡",
        AlertAppKind.Media => "♪",
        _ => "🔔",
    };
}
