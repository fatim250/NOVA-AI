using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;
using WindowsNotch.Services;

namespace WindowsNotch;

/// <summary>
/// Floating / Roaming 3D Robot Companion (96x96 frameless GPU-accelerated WPF window).
/// Supports 60fps autonomous gliding, magnetic taskbar perching, free DragMove(),
/// music dancing, speech bubbles, double-click docking, and fullscreen/lock pausing.
/// </summary>
public partial class CompanionWindow : Window
{
    private readonly DispatcherTimer _roamTimer = new();
    private readonly DispatcherTimer _blinkTimer = new();
    private readonly DispatcherTimer _blinkReopenTimer = new();
    private readonly DispatcherTimer _bubbleTimer = new();
    private long _lastFrameMs;

    private JangoMood _mood = JangoMood.Happy;
    private bool _isMusicDancing;
    private bool _isPaused;
    private bool _isDragging;
    private bool _isDocking;
    private bool _isPerchedOnTaskbar;

    public event Action? DockRequested;
    public event Action<double, double>? PositionChanged;
    public event Action? Poked;

    public bool IsRoamingActive { get; private set; }

    public CompanionWindow()
    {
        InitializeComponent();

        _roamTimer.Interval = TimeSpan.FromSeconds(7.5);
        _roamTimer.Tick += OnRoamTick;

        _blinkTimer.Interval = TimeSpan.FromMilliseconds(3400);
        _blinkTimer.Tick += OnBlinkTick;

        _blinkReopenTimer.Interval = TimeSpan.FromMilliseconds(120);
        _blinkReopenTimer.Tick += (_, _) =>
        {
            _blinkReopenTimer.Stop();
            double rest = _mood == JangoMood.Sleepy ? 5.2 : 0.0;
            BotLeftLid.Height = rest;
            BotRightLid.Height = rest;
        };

        _bubbleTimer.Interval = TimeSpan.FromSeconds(3.6);
        _bubbleTimer.Tick += (_, _) =>
        {
            _bubbleTimer.Stop();
            SpeechPopup.IsOpen = false;
        };

        Loaded += (_, _) =>
        {
            CompositionTarget.Rendering += OnCompanionFrameTick;
            _blinkTimer.Start();
        };

        Closed += (_, _) =>
        {
            CompositionTarget.Rendering -= OnCompanionFrameTick;
            _roamTimer.Stop();
            _blinkTimer.Stop();
            _blinkReopenTimer.Stop();
            _bubbleTimer.Stop();
        };
    }

    public void SetSantaHat(bool visible)
    {
        if (BotSantaHat is not null)
        {
            BotSantaHat.Visibility = visible ? Visibility.Visible : Visibility.Collapsed;
        }
    }

    public void RoamFromNotch(double startLeft, double startTop, double? savedLeft, double? savedTop)
    {
        _isDocking = false;
        _isPaused = false;
        IsRoamingActive = true;

        var area = SystemParameters.WorkArea;
        BeginAnimation(LeftProperty, null);
        BeginAnimation(TopProperty, null);

        Left = Math.Clamp(startLeft, area.Left + 8, area.Right - Width - 8);
        Top = Math.Clamp(startTop, area.Top + 4, area.Bottom - Height);

        if (!IsVisible) Show();
        Visibility = Visibility.Visible;

        // Pop-out spring scale
        var scaleIn = new DoubleAnimation(0.35, 1.0, TimeSpan.FromMilliseconds(320))
        {
            EasingFunction = new BackEase { EasingMode = EasingMode.EaseOut, Amplitude = 0.45 },
        };
        Timeline.SetDesiredFrameRate(scaleIn, 60);
        RobotScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleIn);
        RobotScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleIn);

        double targetLeft = savedLeft.HasValue
            ? Math.Clamp(savedLeft.Value, area.Left + 16, area.Right - Width - 16)
            : area.Right - Width - 42;
        double targetTop = savedTop.HasValue
            ? Math.Clamp(savedTop.Value, area.Top + 68, area.Bottom - Height)
            : area.Bottom - Height;

        _isPerchedOnTaskbar = Math.Abs(targetTop - (area.Bottom - Height)) <= 12;
        GlideTo(targetLeft, targetTop, 720);
        ShowBubble(_isPerchedOnTaskbar ? "Roaming! Perched by taskbar." : "Roaming! Ready to help!");

        _roamTimer.Start();
    }

    public void GlideBackAndDock(double notchCenterLeft, double notchTop, Action onDocked)
    {
        if (_isDocking) return;
        _isDocking = true;
        IsRoamingActive = false;
        _roamTimer.Stop();
        SpeechPopup.IsOpen = false;

        double targetLeft = notchCenterLeft - (Width / 2.0);
        double targetTop = notchTop;

        var dur = TimeSpan.FromMilliseconds(420);
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };

        var animX = new DoubleAnimation(Left, targetLeft, dur) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
        var animY = new DoubleAnimation(Top, targetTop, dur) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
        var scaleOut = new DoubleAnimation(1.0, 0.2, dur) { EasingFunction = ease };
        Timeline.SetDesiredFrameRate(animX, 60);
        Timeline.SetDesiredFrameRate(animY, 60);
        Timeline.SetDesiredFrameRate(scaleOut, 60);

        animY.Completed += (_, _) =>
        {
            BeginAnimation(LeftProperty, null);
            BeginAnimation(TopProperty, null);
            Left = targetLeft;
            Top = targetTop;
            RobotScale.BeginAnimation(ScaleTransform.ScaleXProperty, null);
            RobotScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
            RobotScale.ScaleX = 1.0;
            RobotScale.ScaleY = 1.0;
            Hide();
            _isDocking = false;
            onDocked();
        };

        BeginAnimation(LeftProperty, animX);
        BeginAnimation(TopProperty, animY);
        RobotScale.BeginAnimation(ScaleTransform.ScaleXProperty, scaleOut);
        RobotScale.BeginAnimation(ScaleTransform.ScaleYProperty, scaleOut);
    }

    public void PauseForLockOrFullscreen(bool paused)
    {
        _isPaused = paused;
        if (paused)
        {
            _roamTimer.Stop();
            SpeechPopup.IsOpen = false;
            if (IsVisible) Visibility = Visibility.Hidden;
        }
        else if (IsRoamingActive)
        {
            Visibility = Visibility.Visible;
            _roamTimer.Start();
        }
    }

    public void SetMusicDancing(bool isPlaying)
    {
        if (_isMusicDancing == isPlaying) return;
        _isMusicDancing = isPlaying;
        if (isPlaying && IsRoamingActive && !_isPaused)
        {
            ShowBubble("Vibing to the beat! ♪");
        }
    }

    public void SetMood(JangoMood mood)
    {
        _mood = mood;
        double lid = mood == JangoMood.Sleepy ? 5.2 : 0.0;
        BotLeftLid.Height = lid;
        BotRightLid.Height = lid;

        var irisBrush = mood switch
        {
            JangoMood.Love => new SolidColorBrush(Color.FromRgb(244, 114, 182)),
            JangoMood.Angry => new SolidColorBrush(Color.FromRgb(251, 113, 133)),
            JangoMood.Happy => new SolidColorBrush(Color.FromRgb(56, 189, 248)),
            _ => new SolidColorBrush(Color.FromRgb(14, 165, 233)),
        };
        BotLeftIris.Fill = irisBrush;
        BotRightIris.Fill = irisBrush;

        BotMouth.Data = mood switch
        {
            JangoMood.Angry => Geometry.Parse("M 18,25 Q 23,21 28,25"),
            JangoMood.Sad => Geometry.Parse("M 18,25 Q 23,22 28,25"),
            JangoMood.Surprised => Geometry.Parse("M 21,23 A 2.2,2.2 0 1 1 25,23 A 2.2,2.2 0 1 1 21,23"),
            JangoMood.Sleepy => Geometry.Parse("M 20,23.5 L 26,23.5"),
            JangoMood.Love => Geometry.Parse("M 17,21.5 Q 23,27 29,21.5"),
            _ => Geometry.Parse("M 18,22 Q 23,26 28,22"),
        };
    }

    public void ShowBubble(string message)
    {
        if (_isPaused || _isDocking || !IsVisible) return;
        SpeechText.Text = message;
        SpeechPopup.IsOpen = true;
        _bubbleTimer.Stop();
        _bubbleTimer.Start();
    }

    private void GlideTo(double targetLeft, double targetTop, double durationMs)
    {
        var area = SystemParameters.WorkArea;
        double clampedLeft = Math.Clamp(targetLeft, area.Left + 12, area.Right - Width - 12);
        double clampedTop = Math.Clamp(targetTop, area.Top + 66, area.Bottom - Height);

        var dur = TimeSpan.FromMilliseconds(durationMs);
        var ease = new CubicEase { EasingMode = EasingMode.EaseInOut };

        var animX = new DoubleAnimation(Left, clampedLeft, dur) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
        var animY = new DoubleAnimation(Top, clampedTop, dur) { EasingFunction = ease, FillBehavior = FillBehavior.Stop };
        Timeline.SetDesiredFrameRate(animX, 60);
        Timeline.SetDesiredFrameRate(animY, 60);

        animX.Completed += (_, _) =>
        {
            BeginAnimation(LeftProperty, null);
            Left = clampedLeft;
        };
        animY.Completed += (_, _) =>
        {
            BeginAnimation(TopProperty, null);
            Top = clampedTop;
            PositionChanged?.Invoke(Left, Top);
        };

        BeginAnimation(LeftProperty, animX);
        BeginAnimation(TopProperty, animY);
    }

    private void OnRoamTick(object? sender, EventArgs e)
    {
        if (!IsRoamingActive || _isPaused || _isDragging || _isDocking || !IsVisible) return;

        var area = SystemParameters.WorkArea;
        bool perchOnTaskbar = Random.Shared.NextDouble() < 0.65;
        double nextLeft = area.Left + 24 + Random.Shared.NextDouble() * Math.Max(40, area.Width - Width - 48);
        double nextTop = perchOnTaskbar
            ? area.Bottom - Height
            : area.Top + 88 + Random.Shared.NextDouble() * Math.Max(40, area.Height - Height - 140);

        _isPerchedOnTaskbar = perchOnTaskbar;
        GlideTo(nextLeft, nextTop, 1100);

        if (Random.Shared.NextDouble() < 0.25)
        {
            var quips = new[] { "Ready to help!", "Roaming!", "Keeping watch!", "Double-click to dock!" };
            ShowBubble(quips[Random.Shared.Next(quips.Length)]);
        }
    }

    private void OnBlinkTick(object? sender, EventArgs e)
    {
        if (_isPaused || !IsVisible) return;
        BotLeftLid.Height = 11.2;
        BotRightLid.Height = 11.2;
        _blinkReopenTimer.Stop();
        _blinkReopenTimer.Start();
    }

    private void OnCompanionFrameTick(object? sender, EventArgs e)
    {
        if (_isPaused || !IsVisible) return;

        long nowMs = Environment.TickCount64;
        if (nowMs - _lastFrameMs < 32) return;
        _lastFrameMs = nowMs;

        // Smooth cursor-tracking eyes
        var cursor = Win32Native.GetCursorScreenPosition();
        double cx = Left + Width / 2.0;
        double cy = Top + 34.0;
        double dx = cursor.X - cx;
        double dy = cursor.Y - cy;
        double dist = Math.Max(1.0, Math.Sqrt(dx * dx + dy * dy));
        double factor = Math.Min(1.0, dist / 260.0);

        double gx = (dx / dist) * factor * 2.2;
        double gy = (dy / dist) * factor * 1.8;
        BotIrisOffset.X += (gx - BotIrisOffset.X) * 0.22;
        BotIrisOffset.Y += (gy - BotIrisOffset.Y) * 0.22;

        double t = Environment.TickCount64 / 1000.0;
        if (_isMusicDancing)
        {
            RobotFloatOffset.Y = Math.Sin(t * 7.8) * -4.2;
            RobotRotate.Angle = Math.Sin(t * 3.9) * 7.5;
            LeftArmRotate.Angle = 16 + Math.Sin(t * 7.8) * 24;
            RightArmRotate.Angle = -16 - Math.Sin(t * 7.8) * 24;
        }
        else
        {
            RobotFloatOffset.Y = Math.Sin(t * 2.6) * -2.2;
            RobotRotate.Angle *= 0.88;
            LeftArmRotate.Angle = 12 + Math.Sin(t * 2.6) * 5;
            RightArmRotate.Angle = -12 - Math.Sin(t * 2.6) * 5;
        }
    }

    private void RobotRoot_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        if (e.ClickCount >= 2)
        {
            e.Handled = true;
            DockRequested?.Invoke();
            return;
        }

        // Stop any active glide animation so user can drag immediately
        double startX = Left;
        double startY = Top;
        BeginAnimation(LeftProperty, null);
        BeginAnimation(TopProperty, null);
        Left = startX;
        Top = startY;

        _isDragging = true;
        _roamTimer.Stop();
        SpeechPopup.IsOpen = false;
        try
        {
            DragMove();
        }
        catch { }
        finally
        {
            _isDragging = false;
        }

        double moved = Math.Abs(Left - startX) + Math.Abs(Top - startY);
        var area = SystemParameters.WorkArea;
        double taskbarTop = area.Bottom - Height;

        if (moved < 4.0)
        {
            // Treated as a friendly poke
            ShowBubble("Ready to help! Double-click to dock.");
            Poked?.Invoke();
        }
        else if (Math.Abs(Top - taskbarTop) <= 44.0)
        {
            // Magnetic taskbar perch
            _isPerchedOnTaskbar = true;
            GlideTo(Left, taskbarTop, 220);
            ShowBubble("Perched on taskbar!");
        }
        else
        {
            _isPerchedOnTaskbar = false;
            PositionChanged?.Invoke(Left, Top);
        }

        if (IsRoamingActive && !_isPaused)
        {
            _roamTimer.Start();
        }
    }
}
