using System;
using System.Collections.Generic;
using System.Windows.Threading;

namespace WindowsNotchPro.Services;

public sealed record NotchNotification(
    string Id,
    string Title,
    string Body,
    string Source,
    int DurationMs);

public sealed class NotificationService : IDisposable
{
    private const int DedupeWindowMs = 8000;
    private const int MaxQueueSize = 10;

    private readonly Dispatcher _dispatcher;
    private readonly DispatcherTimer _autoCollapseTimer;
    private readonly Queue<NotchNotification> _queue = new();
    private readonly Dictionary<string, DateTimeOffset> _recentKeys = new(StringComparer.OrdinalIgnoreCase);

    private bool _enabled;
    private NotchNotification? _active;

    public bool HasActive => _active is not null;
    public int QueuedCount => _queue.Count;
    public event Action<NotchNotification?, int>? ActiveChanged;

    public NotificationService(Dispatcher dispatcher, bool enabled = true)
    {
        _dispatcher = dispatcher;
        _enabled = enabled;
        _autoCollapseTimer = new DispatcherTimer(DispatcherPriority.Normal, dispatcher);
        _autoCollapseTimer.Tick += (_, _) => DismissCurrent();
    }

    public void SetEnabled(bool enabled)
    {
        RunOnUi(() =>
        {
            _enabled = enabled;
            if (!enabled)
            {
                _autoCollapseTimer.Stop();
                _queue.Clear();
                _active = null;
                ActiveChanged?.Invoke(null, 0);
            }
        });
    }

    public void Enqueue(string title, string body, string source = "NOVA", int durationMs = 5000)
    {
        RunOnUi(() =>
        {
            if (!_enabled) return;

            var cleanTitle = (title ?? string.Empty).Trim();
            var cleanBody = (body ?? string.Empty).Trim();
            if (string.IsNullOrEmpty(cleanTitle) && string.IsNullOrEmpty(cleanBody)) return;

            var now = DateTimeOffset.UtcNow;
            PruneDedupe(now);

            var key = $"{cleanTitle}|{cleanBody}";
            if (_recentKeys.TryGetValue(key, out var prev) && (now - prev).TotalMilliseconds < DedupeWindowMs)
            {
                return;
            }
            _recentKeys[key] = now;

            var item = new NotchNotification(
                Guid.NewGuid().ToString("N")[..8],
                cleanTitle.Length > 72 ? cleanTitle[..72] : cleanTitle,
                cleanBody.Length > 180 ? cleanBody[..180] : cleanBody,
                string.IsNullOrWhiteSpace(source) ? "NOVA" : source.Trim(),
                Math.Clamp(durationMs, 1500, 15000));

            if (_active is null)
            {
                Activate(item);
            }
            else
            {
                if (_queue.Count >= MaxQueueSize) _queue.Dequeue();
                _queue.Enqueue(item);
                ActiveChanged?.Invoke(_active, _queue.Count);
            }
        });
    }

    public void DismissCurrent()
    {
        RunOnUi(() =>
        {
            _autoCollapseTimer.Stop();
            if (_queue.Count > 0)
            {
                Activate(_queue.Dequeue());
            }
            else
            {
                _active = null;
                ActiveChanged?.Invoke(null, 0);
            }
        });
    }

    private void Activate(NotchNotification item)
    {
        _autoCollapseTimer.Stop();
        _active = item;
        _autoCollapseTimer.Interval = TimeSpan.FromMilliseconds(item.DurationMs);
        _autoCollapseTimer.Start();
        ActiveChanged?.Invoke(_active, _queue.Count);
    }

    private void PruneDedupe(DateTimeOffset now)
    {
        var expired = new List<string>();
        foreach (var kv in _recentKeys)
        {
            if ((now - kv.Value).TotalMilliseconds >= DedupeWindowMs)
            {
                expired.Add(kv.Key);
            }
        }
        foreach (var k in expired) _recentKeys.Remove(k);
    }

    private void RunOnUi(Action action)
    {
        if (_dispatcher.CheckAccess())
        {
            action();
        }
        else
        {
            _dispatcher.BeginInvoke(action);
        }
    }

    public void Dispose()
    {
        RunOnUi(() =>
        {
            _autoCollapseTimer.Stop();
            _queue.Clear();
            _active = null;
        });
    }
}
