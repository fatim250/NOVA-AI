using System;
using System.Windows;
using System.Windows.Automation;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Windows.Threading;

namespace WindowsNotchPro.Controls;

public enum NovaEyeVisualState
{
    Idle,
    Listening,
    Thinking,
    Responding,
    Executing,
    Success,
    Warning,
    Error,
    Paused,
}

/// <summary>
/// Lightweight, hardware-friendly native WPF dual-eye signature indicator bound to real NOVA states.
/// Uses RenderTransform animations only, honors ReducedMotion, supports periodic natural idle blinking,
/// and performs zero camera or eye-tracking access.
/// </summary>
public partial class NovaEyesControl : UserControl
{
    public static readonly DependencyProperty EyeStateProperty =
        DependencyProperty.Register(
            nameof(EyeState),
            typeof(NovaEyeVisualState),
            typeof(NovaEyesControl),
            new PropertyMetadata(NovaEyeVisualState.Idle, OnVisualPropertyChanged));

    public static readonly DependencyProperty ReducedMotionProperty =
        DependencyProperty.Register(
            nameof(ReducedMotion),
            typeof(bool),
            typeof(NovaEyesControl),
            new PropertyMetadata(false, OnVisualPropertyChanged));

    public static readonly DependencyProperty ShowFrameProperty =
        DependencyProperty.Register(
            nameof(ShowFrame),
            typeof(bool),
            typeof(NovaEyesControl),
            new PropertyMetadata(true, OnVisualPropertyChanged));

    private readonly DispatcherTimer _idleBlinkTimer;
    private bool _isLoaded;

    public NovaEyeVisualState EyeState
    {
        get => (NovaEyeVisualState)GetValue(EyeStateProperty);
        set => SetValue(EyeStateProperty, value);
    }

    public bool ReducedMotion
    {
        get => (bool)GetValue(ReducedMotionProperty);
        set => SetValue(ReducedMotionProperty, value);
    }

    public bool ShowFrame
    {
        get => (bool)GetValue(ShowFrameProperty);
        set => SetValue(ShowFrameProperty, value);
    }

    public NovaEyesControl()
    {
        InitializeComponent();

        _idleBlinkTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromSeconds(4.8),
        };
        _idleBlinkTimer.Tick += OnIdleBlinkTick;

        Loaded += (_, _) =>
        {
            _isLoaded = true;
            ApplyState(EyeState, ReducedMotion);
        };
        Unloaded += (_, _) =>
        {
            _isLoaded = false;
            StopAllAnimations();
        };

        ApplyState(EyeState, ReducedMotion);
    }

    private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is NovaEyesControl control)
        {
            control.ApplyState(control.EyeState, control.ReducedMotion);
        }
    }

    private void OnIdleBlinkTick(object? sender, EventArgs e)
    {
        if (!_isLoaded || ReducedMotion || EyeState != NovaEyeVisualState.Idle)
        {
            _idleBlinkTimer.Stop();
            return;
        }

        // Quick natural double-lidded blink using RenderTransform only.
        var blink = new DoubleAnimationUsingKeyFrames
        {
            Duration = TimeSpan.FromMilliseconds(220),
        };
        blink.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.Zero)));
        blink.KeyFrames.Add(new EasingDoubleKeyFrame(0.12, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(95)), new QuadraticEase { EasingMode = EasingMode.EaseIn }));
        blink.KeyFrames.Add(new EasingDoubleKeyFrame(1.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(220)), new QuadraticEase { EasingMode = EasingMode.EaseOut }));
        Timeline.SetDesiredFrameRate(blink, 30);

        LeftLidScale.BeginAnimation(ScaleTransform.ScaleYProperty, blink);
        RightLidScale.BeginAnimation(ScaleTransform.ScaleYProperty, blink);
    }

    private void StopAllAnimations()
    {
        _idleBlinkTimer.Stop();
        LeftLidScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        RightLidScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        LeftPupilOffset.BeginAnimation(TranslateTransform.XProperty, null);
        RightPupilOffset.BeginAnimation(TranslateTransform.XProperty, null);
        LeftPupilOffset.BeginAnimation(TranslateTransform.YProperty, null);
        RightPupilOffset.BeginAnimation(TranslateTransform.YProperty, null);
        FrameShiftTransform.BeginAnimation(TranslateTransform.XProperty, null);
    }

    private void ApplyState(NovaEyeVisualState state, bool reducedMotion)
    {
        StopAllAnimations();

        var (irisHex, rimHex, lidY, pupilX, pupilY, label) = state switch
        {
            NovaEyeVisualState.Listening => ("#FF38BDF8", "#9938BDF8", 1.06, 0.0, -1.5, "Listening"),
            NovaEyeVisualState.Thinking => ("#FFC4B5FD", "#8AC4B5FD", 0.84, 3.6, -1.0, "Thinking"),
            NovaEyeVisualState.Responding => ("#FF34D399", "#8E34D399", 1.02, 0.0, 0.0, "Responding"),
            NovaEyeVisualState.Executing => ("#FF60A5FA", "#9660A5FA", 0.80, 0.0, 1.8, "Executing"),
            NovaEyeVisualState.Success => ("#FF34D399", "#9034D399", 0.96, 0.0, 0.0, "Verified"),
            NovaEyeVisualState.Warning => ("#FFFBBF24", "#99FBBF24", 0.72, 0.0, 0.0, "Attention"),
            NovaEyeVisualState.Error => ("#FFFB7185", "#A0FB7185", 0.62, 0.0, 0.0, "Error"),
            NovaEyeVisualState.Paused => ("#FF94A3B8", "#5594A3B8", 0.28, 0.0, 2.0, "Paused"),
            _ => ("#FF7DD3FC", "#667DD3FC", 1.0, 0.0, 0.0, "Ready"),
        };

        var irisColor = (Color)ColorConverter.ConvertFromString(irisHex);
        var irisBrush = CreateFrozenBrush(irisColor);
        var rimBrush = CreateFrozenBrush((Color)ColorConverter.ConvertFromString(rimHex));

        ApertureFrame.Background = ShowFrame ? CreateFrozenBrush(Color.FromArgb(0xE6, 0x07, 0x0B, 0x12)) : Brushes.Transparent;
        ApertureFrame.BorderBrush = ShowFrame ? rimBrush : Brushes.Transparent;
        ApertureFrame.BorderThickness = ShowFrame ? new Thickness(1.2) : new Thickness(0);

        LeftEyeShell.BorderBrush = irisBrush;
        RightEyeShell.BorderBrush = irisBrush;
        LeftPupil.Fill = irisBrush;
        RightPupil.Fill = irisBrush;
        LeftGlowStop.Color = irisColor;
        RightGlowStop.Color = irisColor;

        ToolTip = $"NOVA · {label}";
        AutomationProperties.SetName(this, $"NOVA Assistant Eyes — {label}");

        bool isSuccess = state == NovaEyeVisualState.Success;
        LeftPupilGroup.Visibility = isSuccess ? Visibility.Collapsed : Visibility.Visible;
        RightPupilGroup.Visibility = isSuccess ? Visibility.Collapsed : Visibility.Visible;
        LeftIrisGlow.Visibility = isSuccess ? Visibility.Collapsed : Visibility.Visible;
        RightIrisGlow.Visibility = isSuccess ? Visibility.Collapsed : Visibility.Visible;
        LeftArc.Visibility = isSuccess ? Visibility.Visible : Visibility.Collapsed;
        RightArc.Visibility = isSuccess ? Visibility.Visible : Visibility.Collapsed;
        LeftEyeShell.BorderThickness = isSuccess ? new Thickness(0) : new Thickness(2);
        RightEyeShell.BorderThickness = isSuccess ? new Thickness(0) : new Thickness(2);
        LeftEyeShell.Background = isSuccess ? Brushes.Transparent : CreateFrozenBrush(Color.FromRgb(0x0D, 0x14, 0x20));
        RightEyeShell.Background = isSuccess ? Brushes.Transparent : CreateFrozenBrush(Color.FromRgb(0x0D, 0x14, 0x20));

        LeftLidScale.ScaleY = lidY;
        RightLidScale.ScaleY = lidY;
        LeftPupilOffset.X = pupilX;
        RightPupilOffset.X = pupilX;
        LeftPupilOffset.Y = pupilY;
        RightPupilOffset.Y = pupilY;
        FrameShiftTransform.X = 0;

        if (reducedMotion || !_isLoaded) return;

        switch (state)
        {
            case NovaEyeVisualState.Idle:
                _idleBlinkTimer.Start();
                break;

            case NovaEyeVisualState.Thinking:
                var scan = new DoubleAnimation(-4.2, 4.2, TimeSpan.FromMilliseconds(1250))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                };
                Timeline.SetDesiredFrameRate(scan, 30);
                LeftPupilOffset.BeginAnimation(TranslateTransform.XProperty, scan);
                RightPupilOffset.BeginAnimation(TranslateTransform.XProperty, scan);
                break;

            case NovaEyeVisualState.Listening:
            case NovaEyeVisualState.Responding:
                var pulse = new DoubleAnimation(lidY, lidY + 0.06, TimeSpan.FromMilliseconds(state == NovaEyeVisualState.Responding ? 460 : 820))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                };
                Timeline.SetDesiredFrameRate(pulse, 30);
                LeftLidScale.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
                RightLidScale.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
                break;

            case NovaEyeVisualState.Executing:
                var focusShift = new DoubleAnimation(0.5, 2.6, TimeSpan.FromMilliseconds(950))
                {
                    AutoReverse = true,
                    RepeatBehavior = RepeatBehavior.Forever,
                    EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
                };
                Timeline.SetDesiredFrameRate(focusShift, 30);
                LeftPupilOffset.BeginAnimation(TranslateTransform.YProperty, focusShift);
                RightPupilOffset.BeginAnimation(TranslateTransform.YProperty, focusShift);
                break;

            case NovaEyeVisualState.Error:
                var shake = new DoubleAnimationUsingKeyFrames
                {
                    Duration = TimeSpan.FromMilliseconds(280),
                };
                shake.KeyFrames.Add(new EasingDoubleKeyFrame(-3.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(50))));
                shake.KeyFrames.Add(new EasingDoubleKeyFrame(3.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(120))));
                shake.KeyFrames.Add(new EasingDoubleKeyFrame(-1.5, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(200))));
                shake.KeyFrames.Add(new EasingDoubleKeyFrame(0.0, KeyTime.FromTimeSpan(TimeSpan.FromMilliseconds(280))));
                Timeline.SetDesiredFrameRate(shake, 30);
                FrameShiftTransform.BeginAnimation(TranslateTransform.XProperty, shake);
                break;
        }
    }

    private static SolidColorBrush CreateFrozenBrush(Color color)
    {
        var brush = new SolidColorBrush(color);
        brush.Freeze();
        return brush;
    }
}
