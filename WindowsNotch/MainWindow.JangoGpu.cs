using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;
using WindowsNotch.Services;

namespace WindowsNotch;

public enum JangoMood { Neutral, Happy, Sad, Sleepy, Surprised, Love, Angry }

/// <summary>
/// Release 1.20.1 GPU-Accelerated Jango Companion partial class.
/// Moves eye tracking, blinking, music dance, and mood animations onto hardware-cached
/// WPF BitmapCache + TranslateTransform / ScaleTransform layers to drastically cut CPU load.
/// </summary>
public partial class MainWindow
{
    private readonly DispatcherTimer _jangoBlinkTimer = new();
    private JangoMood _jangoMood = JangoMood.Neutral;
    private bool _jangoGpuInitialized;
    private double _targetGazeX;
    private double _targetGazeY;

    private void InitializeGpuJango()
    {
        if (_jangoGpuInitialized) return;
        _jangoGpuInitialized = true;

        // Attach to WPF GPU composition frame sync rather than software CPU redraw loops
        CompositionTarget.Rendering += OnGpuFrameTick;

        _jangoBlinkTimer.Interval = TimeSpan.FromMilliseconds(3400);
        _jangoBlinkTimer.Tick += (_, _) =>
        {
            JangoBodyScale.ScaleY = 0.92;
            var reopen = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            reopen.Tick += (_, _) =>
            {
                reopen.Stop();
                JangoBodyScale.ScaleY = _jangoMood == JangoMood.Sleepy ? 0.96 : 1.0;
            };
            reopen.Start();
        };
        _jangoBlinkTimer.Start();
    }

    public void SetJangoMood(JangoMood mood)
    {
        _jangoMood = mood;
        JangoBodyScale.ScaleY = mood switch
        {
            JangoMood.Sleepy => 0.96,
            JangoMood.Surprised => 1.06,
            _ => 1.0,
        };
    }

    private void OnGpuFrameTick(object? sender, EventArgs e)
    {
        if (_isSystemLocked || Visibility != Visibility.Visible) return;

        var cursor = Win32Native.GetCursorScreenPosition();
        double cx = Left + (Width / 2.0) - 160;
        double cy = Top + 28;
        double dx = cursor.X - cx;
        double dy = cursor.Y - cy;
        double dist = Math.Max(1.0, Math.Sqrt(dx * dx + dy * dy));
        double factor = Math.Min(1.0, dist / 280.0);

        _targetGazeX = (dx / dist) * factor * 2.6;
        _targetGazeY = (dy / dist) * factor * 1.9;

        // Smooth lerp directly on GPU Transform dependency properties (zero geometry rebuild)
        JangoIrisOffset.X += (_targetGazeX - JangoIrisOffset.X) * 0.18;
        JangoIrisOffset.Y += (_targetGazeY - JangoIrisOffset.Y) * 0.18;

        if (_mediaService.IsPlaying)
        {
            double t = Environment.TickCount64 / 195.0;
            JangoBodyOffset.Y = Math.Sin(t) * -1.8;
        }
        else
        {
            JangoBodyOffset.Y *= 0.85;
        }
    }
}
