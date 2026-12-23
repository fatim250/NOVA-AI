using System;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;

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
/// Lightweight, hardware-friendly native WPF dual-eye indicator bound to real NOVA states.
/// Uses RenderTransform animations only, honors ReducedMotion, and performs zero camera/tracking access.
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

    public NovaEyesControl()
    {
        InitializeComponent();
        ApplyState(EyeState, ReducedMotion);
    }

    private static void OnVisualPropertyChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is NovaEyesControl control)
        {
            control.ApplyState(control.EyeState, control.ReducedMotion);
        }
    }

    private void ApplyState(NovaEyeVisualState state, bool reducedMotion)
    {
        // Stop any running transforms cleanly before switching state.
        LeftLidScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        RightLidScale.BeginAnimation(ScaleTransform.ScaleYProperty, null);
        LeftPupilOffset.BeginAnimation(TranslateTransform.XProperty, null);
        RightPupilOffset.BeginAnimation(TranslateTransform.XProperty, null);

        var (irisHex, rimHex, lidY, pupilX, pupilY, label) = state switch
        {
            NovaEyeVisualState.Listening => ("#FF38BDF8", "#8538BDF8", 1.06, 0.0, -1.0, "Listening"),
            NovaEyeVisualState.Thinking => ("#FFC4B5FD", "#7AC4B5FD", 0.78, 3.0, -1.0, "Thinking"),
            NovaEyeVisualState.Responding => ("#FF34D399", "#8034D399", 1.02, 0.0, 0.0, "Responding"),
            NovaEyeVisualState.Executing => ("#FF60A5FA", "#8860A5FA", 0.72, 0.0, 1.0, "Executing"),
            NovaEyeVisualState.Success => ("#FF34D399", "#8534D399", 0.90, 0.0, 0.0, "Verified"),
            NovaEyeVisualState.Warning => ("#FFFBBF24", "#8CFBBF24", 0.68, 0.0, 0.0, "Attention"),
            NovaEyeVisualState.Error => ("#FFFB7185", "#94FB7185", 0.56, 0.0, 0.0, "Error"),
            NovaEyeVisualState.Paused => ("#FF94A3B8", "#4794A3B8", 0.22, 0.0, 1.5, "Paused"),
            _ => ("#FF7DD3FC", "#477DD3FC", 1.0, 0.0, 0.0, "Ready"),
        };

        var irisBrush = CreateFrozenBrush(irisHex);
        var rimBrush = CreateFrozenBrush(rimHex);

        ApertureFrame.BorderBrush = rimBrush;
        LeftEyeShell.BorderBrush = irisBrush;
        RightEyeShell.BorderBrush = irisBrush;
        LeftPupil.Fill = irisBrush;
        RightPupil.Fill = irisBrush;
        ToolTip = $"NOVA · {label}";

        bool isSuccess = state == NovaEyeVisualState.Success;
        LeftPupil.Visibility = isSuccess ? Visibility.Collapsed : Visibility.Visible;
        RightPupil.Visibility = isSuccess ? Visibility.Collapsed : Visibility.Visible;
        LeftArc.Visibility = isSuccess ? Visibility.Visible : Visibility.Collapsed;
        RightArc.Visibility = isSuccess ? Visibility.Visible : Visibility.Collapsed;
        LeftEyeShell.BorderThickness = isSuccess ? new Thickness(0) : new Thickness(1.6);
        RightEyeShell.BorderThickness = isSuccess ? new Thickness(0) : new Thickness(1.6);

        LeftLidScale.ScaleY = lidY;
        RightLidScale.ScaleY = lidY;
        LeftPupilOffset.X = pupilX;
        RightPupilOffset.X = pupilX;
        LeftPupilOffset.Y = pupilY;
        RightPupilOffset.Y = pupilY;

        if (reducedMotion) return;

        if (state == NovaEyeVisualState.Thinking)
        {
            var scan = new DoubleAnimation(-3.0, 3.0, TimeSpan.FromMilliseconds(1200))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            };
            LeftPupilOffset.BeginAnimation(TranslateTransform.XProperty, scan);
            RightPupilOffset.BeginAnimation(TranslateTransform.XProperty, scan);
        }
        else if (state is NovaEyeVisualState.Listening or NovaEyeVisualState.Responding)
        {
            var pulse = new DoubleAnimation(lidY, lidY + 0.06, TimeSpan.FromMilliseconds(state == NovaEyeVisualState.Responding ? 440 : 800))
            {
                AutoReverse = true,
                RepeatBehavior = RepeatBehavior.Forever,
                EasingFunction = new SineEase { EasingMode = EasingMode.EaseInOut },
            };
            LeftLidScale.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
            RightLidScale.BeginAnimation(ScaleTransform.ScaleYProperty, pulse);
        }
    }

    private static SolidColorBrush CreateFrozenBrush(string hex)
    {
        var brush = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        brush.Freeze();
        return brush;
    }
}
