using System;
using System.Diagnostics;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WindowsNotch.Services;

namespace WindowsNotch;

public enum JangoMood { Neutral, Happy, Sad, Sleepy, Surprised, Love, Angry }

/// <summary>
/// Release 1.20.1 GPU-Accelerated Jango Companion partial class.
/// Drives cursor-tracking eyes, natural eyelid blinks, 7 facial expressions,
/// equalizer bars, music dance bounce, and SAPI speech without heavy CPU redraws.
/// </summary>
public partial class MainWindow
{
    private readonly DispatcherTimer _jangoBlinkTimer = new();
    private JangoMood _jangoMood = JangoMood.Happy;
    private bool _jangoGpuInitialized;
    private double _targetGazeX;
    private double _targetGazeY;

    private void InitializeGpuJango()
    {
        if (_jangoGpuInitialized) return;
        _jangoGpuInitialized = true;

        CompositionTarget.Rendering += OnGpuFrameTick;

        _jangoBlinkTimer.Interval = TimeSpan.FromMilliseconds(3200);
        _jangoBlinkTimer.Tick += (_, _) =>
        {
            JangoLeftLid.Height = 7.0;
            JangoRightLid.Height = 7.0;
            var reopen = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(125) };
            reopen.Tick += (_, _) =>
            {
                reopen.Stop();
                double restLid = _jangoMood == JangoMood.Sleepy ? 3.5 : 0.0;
                JangoLeftLid.Height = restLid;
                JangoRightLid.Height = restLid;
            };
            reopen.Start();
        };
        _jangoBlinkTimer.Start();

        SetJangoMood(JangoMood.Happy);
    }

    public void SetJangoMood(JangoMood mood)
    {
        _jangoMood = mood;

        // Eyelids & body squash
        double lid = mood == JangoMood.Sleepy ? 3.5 : 0.0;
        JangoLeftLid.Height = lid;
        JangoRightLid.Height = lid;
        JangoBodyScale.ScaleY = mood switch
        {
            JangoMood.Sleepy => 0.94,
            JangoMood.Surprised => 1.07,
            _ => 1.0,
        };

        // Eyebrow angles
        switch (mood)
        {
            case JangoMood.Angry:
                JangoLeftBrow.Y1 = 8; JangoLeftBrow.Y2 = 10.5;
                JangoRightBrow.Y1 = 10.5; JangoRightBrow.Y2 = 8;
                JangoMouth.Data = Geometry.Parse("M 12,24 Q 16,21 20,24");
                break;
            case JangoMood.Sad:
                JangoLeftBrow.Y1 = 10.5; JangoLeftBrow.Y2 = 8.5;
                JangoRightBrow.Y1 = 8.5; JangoRightBrow.Y2 = 10.5;
                JangoMouth.Data = Geometry.Parse("M 12,24 Q 16,21.5 20,24");
                break;
            case JangoMood.Surprised:
                JangoLeftBrow.Y1 = 7; JangoLeftBrow.Y2 = 7;
                JangoRightBrow.Y1 = 7; JangoRightBrow.Y2 = 7;
                JangoMouth.Data = Geometry.Parse("M 14.5,22 A 1.8,2.2 0 1 1 17.5,22 A 1.8,2.2 0 1 1 14.5,22");
                break;
            case JangoMood.Love:
                JangoLeftBrow.Y1 = 8; JangoLeftBrow.Y2 = 7.5;
                JangoRightBrow.Y1 = 7.5; JangoRightBrow.Y2 = 8;
                JangoMouth.Data = Geometry.Parse("M 11.5,21.5 Q 16,26.5 20.5,21.5");
                break;
            case JangoMood.Sleepy:
                JangoLeftBrow.Y1 = 9.5; JangoLeftBrow.Y2 = 9.5;
                JangoRightBrow.Y1 = 9.5; JangoRightBrow.Y2 = 9.5;
                JangoMouth.Data = Geometry.Parse("M 13.5,23 L 18.5,23");
                break;
            case JangoMood.Happy:
                JangoLeftBrow.Y1 = 8.2; JangoLeftBrow.Y2 = 8.2;
                JangoRightBrow.Y1 = 8.2; JangoRightBrow.Y2 = 8.2;
                JangoMouth.Data = Geometry.Parse("M 11.5,21.5 Q 16,25.5 20.5,21.5");
                break;
            default:
                JangoLeftBrow.Y1 = 9; JangoLeftBrow.Y2 = 9;
                JangoRightBrow.Y1 = 9; JangoRightBrow.Y2 = 9;
                JangoMouth.Data = Geometry.Parse("M 12.5,22.5 Q 16,24 19.5,22.5");
                break;
        }
    }

    private void JangoHost_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (e.ClickCount >= 2)
        {
            ShowSpeechBubble("Aww, appreciate you! Let's have a great session.", JangoMood.Love, speak: true);
        }
        else
        {
            var quips = new[]
            {
                "Hey! That tickles.",
                "All GPU transforms humming smoothly.",
                "Need a reminder, music, or a quick break?",
            };
            ShowSpeechBubble(quips[Random.Shared.Next(quips.Length)], JangoMood.Surprised, speak: true);
        }
    }

    private void OnGpuFrameTick(object? sender, EventArgs e)
    {
        if (_isSystemLocked || Visibility != Visibility.Visible) return;

        var cursor = Win32Native.GetCursorScreenPosition();
        double cx = Left + (Width / 2.0) - (NotchShell.ActualWidth / 2.0) + 30;
        double cy = Top + 30;
        double dx = cursor.X - cx;
        double dy = cursor.Y - cy;
        double dist = Math.Max(1.0, Math.Sqrt(dx * dx + dy * dy));
        double factor = Math.Min(1.0, dist / 280.0);

        _targetGazeX = (dx / dist) * factor * 2.1;
        _targetGazeY = (dy / dist) * factor * 1.6;

        JangoIrisOffset.X += (_targetGazeX - JangoIrisOffset.X) * 0.2;
        JangoIrisOffset.Y += (_targetGazeY - JangoIrisOffset.Y) * 0.2;

        if (_mediaService.IsPlaying)
        {
            double t = Environment.TickCount64 / 170.0;
            JangoBodyOffset.Y = Math.Sin(t) * -1.8;
            MediaEqPanel.Visibility = Visibility.Visible;
            EqBar1.Height = 5 + Math.Abs(Math.Sin(t * 1.1)) * 9;
            EqBar2.Height = 6 + Math.Abs(Math.Cos(t * 1.4)) * 10;
            EqBar3.Height = 5 + Math.Abs(Math.Sin(t * 0.9 + 1.1)) * 9;
        }
        else
        {
            JangoBodyOffset.Y *= 0.85;
            MediaEqPanel.Visibility = Visibility.Collapsed;
        }
    }

    private static void SpeakTextAsync(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        try
        {
            var safe = text.Replace("'", "''").Replace("\r", " ").Replace("\n", " ");
            var psi = new ProcessStartInfo
            {
                FileName = "powershell.exe",
                Arguments = $"-NoProfile -WindowStyle Hidden -Command \"Add-Type -AssemblyName System.Speech; (New-Object System.Speech.Synthesis.SpeechSynthesizer).Speak('{safe}')\"",
                CreateNoWindow = true,
                UseShellExecute = false,
            };
            Process.Start(psi);
        }
        catch
        {
            // Silent fallback if SAPI unavailable
        }
    }
}
