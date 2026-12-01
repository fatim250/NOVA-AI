using System;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace WindowsNotch;

public enum JangoMood { Neutral, Happy, Sad, Sleepy, Surprised, Love, Angry }

/// <summary>
/// Release 1.20.1 GPU-Accelerated Jango Companion partial class.
/// Moves eye tracking, blinking, music dance, and mood animations onto hardware-cached
/// WPF BitmapCache + TranslateTransform / ScaleTransform layers to drastically cut CPU load.
/// </summary>
public partial class MainWindow
{
    private readonly TranslateTransform _jangoIrisTransform = new();
    private readonly ScaleTransform _jangoLidScale = new(1, 1);
    private readonly TranslateTransform _jangoDanceTransform = new();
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
            _jangoLidScale.ScaleY = 0.08;
            var reopen = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(120) };
            reopen.Tick += (_, _) =>
            {
                reopen.Stop();
                _jangoLidScale.ScaleY = _jangoMood == JangoMood.Sleepy ? 0.44 : 1.0;
            };
            reopen.Start();
        };
        _jangoBlinkTimer.Start();
    }

    public void SetJangoMood(JangoMood mood)
    {
        _jangoMood = mood;
        _jangoLidScale.ScaleY = mood switch
        {
            JangoMood.Sleepy => 0.44,
            JangoMood.Surprised => 1.14,
            _ => 1.0,
        };
    }

    private void OnGpuFrameTick(object? sender, EventArgs e)
    {
        if (_isSystemLocked || Visibility != Visibility.Visible) return;

        var cursor = Win32Native.GetCursorScreenPosition();
        double cx = Left + 28;
        double cy = Top + 24;
        double dx = cursor.X - cx;
        double dy = cursor.Y - cy;
        double dist = Math.Max(1.0, Math.Sqrt(dx * dx + dy * dy));
        double factor = Math.Min(1.0, dist / 280.0);

        _targetGazeX = (dx / dist) * factor * 3.0;
        _targetGazeY = (dy / dist) * factor * 2.2;

        // Smooth lerp directly on GPU Transform dependency properties (zero geometry rebuild)
        _jangoIrisTransform.X += (_targetGazeX - _jangoIrisTransform.X) * 0.18;
        _jangoIrisTransform.Y += (_targetGazeY - _jangoIrisTransform.Y) * 0.18;

        if (_mediaService.IsPlaying)
        {
            double t = Environment.TickCount64 / 195.0;
            _jangoDanceTransform.Y = Math.Sin(t) * -1.8;
        }
        else
        {
            _jangoDanceTransform.Y *= 0.85;
        }
    }
}
