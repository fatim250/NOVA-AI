using System;
using System.Windows;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Threading;
using WindowsNotch.Services;

namespace WindowsNotch;

public enum JangoMood { Neutral, Happy, Sad, Sleepy, Surprised, Love, Angry }

/// <summary>
/// 60fps GPU-Accelerated Expressive Eyes & 5-Bar Equalizer controller for the Dynamic Island pill.
/// Drives smooth cursor-tracking irises, natural blinking, curved happy lower lids, love hearts,
/// sleepy droopy lids, sparkle glints, and rhythmic equalizer bars while syncing with CompanionWindow.
/// </summary>
public partial class MainWindow
{
    private readonly DispatcherTimer _jangoBlinkTimer = new();
    private readonly DispatcherTimer _jangoBlinkReopenTimer = new();
    private JangoMood _jangoMood = JangoMood.Happy;
    private bool _jangoGpuInitialized;
    private double _targetGazeX;
    private double _targetGazeY;
    private long _lastGpuFrameMs;

    private void InitializeGpuJango()
    {
        if (_jangoGpuInitialized) return;
        _jangoGpuInitialized = true;

        CompositionTarget.Rendering += OnGpuFrameTick;

        _jangoBlinkReopenTimer.Interval = TimeSpan.FromMilliseconds(125);
        _jangoBlinkReopenTimer.Tick += (_, _) =>
        {
            _jangoBlinkReopenTimer.Stop();
            double restLid = _jangoMood == JangoMood.Sleepy ? 6.2 : 0.0;
            JangoLeftLid.Height = restLid;
            JangoRightLid.Height = restLid;
        };

        _jangoBlinkTimer.Interval = TimeSpan.FromMilliseconds(3400);
        _jangoBlinkTimer.Tick += (_, _) =>
        {
            if (_isSystemLocked || Visibility != Visibility.Visible) return;
            JangoLeftLid.Height = 13.8;
            JangoRightLid.Height = 13.8;
            _jangoBlinkReopenTimer.Stop();
            _jangoBlinkReopenTimer.Start();
        };
        _jangoBlinkTimer.Start();

        SetJangoMood(JangoMood.Happy);
        UpdateSeasonalDecorations();
    }

    public void UpdateSeasonalDecorations()
    {
        bool showSantaHat = _settingsStore.Current.ChristmasSceneEnabled && WeatherService.IsDecember(DateTime.Now);
        if (JangoSantaHat is not null)
        {
            JangoSantaHat.Visibility = showSantaHat ? Visibility.Visible : Visibility.Collapsed;
        }
        _companionWindow?.SetSantaHat(showSantaHat);
    }

    private void ShutdownGpuJango()
    {
        if (!_jangoGpuInitialized) return;
        _jangoGpuInitialized = false;
        CompositionTarget.Rendering -= OnGpuFrameTick;
        _jangoBlinkTimer.Stop();
        _jangoBlinkReopenTimer.Stop();
    }

    public void SetJangoMood(JangoMood mood)
    {
        _jangoMood = mood;
        _companionWindow?.SetMood(mood);

        double upperLid = mood == JangoMood.Sleepy ? 6.2 : 0.0;
        JangoLeftLid.Height = upperLid;
        JangoRightLid.Height = upperLid;

        bool isHappy = mood == JangoMood.Happy;
        bool isLove = mood == JangoMood.Love;

        // Happy curved smiling lower eyelids (matches 1b-eyes-happy.png)
        LeftSmileLid.Visibility = isHappy ? Visibility.Visible : Visibility.Collapsed;
        RightSmileLid.Visibility = isHappy ? Visibility.Visible : Visibility.Collapsed;

        // Love heart pupils (matches 1i-eyes-love.png)
        LeftHeartPupil.Visibility = isLove ? Visibility.Visible : Visibility.Collapsed;
        RightHeartPupil.Visibility = isLove ? Visibility.Visible : Visibility.Collapsed;
        LeftEyeIris.Visibility = isLove ? Visibility.Collapsed : Visibility.Visible;
        RightEyeIris.Visibility = isLove ? Visibility.Collapsed : Visibility.Visible;
        LeftEyePupil.Visibility = isLove ? Visibility.Collapsed : Visibility.Visible;
        RightEyePupil.Visibility = isLove ? Visibility.Collapsed : Visibility.Visible;

        // Sparkle glint beside right brow in Happy / Love
        EyeSparkle.Visibility = (isHappy || isLove) ? Visibility.Visible : Visibility.Collapsed;

        // Subtle squash & stretch
        JangoBodyScale.ScaleY = mood switch
        {
            JangoMood.Sleepy => 0.92,
            JangoMood.Surprised => 1.08,
            _ => 1.0,
        };

        // Expressive curved eyebrows
        switch (mood)
        {
            case JangoMood.Angry:
                JangoLeftBrow.Data = Geometry.Parse("M 6,3.5 Q 12,6 18,7");
                JangoRightBrow.Data = Geometry.Parse("M 24,7 Q 30,6 36,3.5");
                break;
            case JangoMood.Sad:
                JangoLeftBrow.Data = Geometry.Parse("M 6,7 Q 12,4.5 18,3.5");
                JangoRightBrow.Data = Geometry.Parse("M 24,3.5 Q 30,4.5 36,7");
                break;
            case JangoMood.Surprised:
                JangoLeftBrow.Data = Geometry.Parse("M 6,4 Q 12,0.5 18,4");
                JangoRightBrow.Data = Geometry.Parse("M 24,4 Q 30,0.5 36,4");
                break;
            case JangoMood.Sleepy:
                JangoLeftBrow.Data = Geometry.Parse("M 6,6.5 Q 12,6 18,6.5");
                JangoRightBrow.Data = Geometry.Parse("M 24,6.5 Q 30,6 36,6.5");
                break;
            case JangoMood.Love:
                JangoLeftBrow.Data = Geometry.Parse("M 6,5.5 Q 12,2 18,5");
                JangoRightBrow.Data = Geometry.Parse("M 24,5 Q 30,2 36,5.5");
                break;
            case JangoMood.Happy:
                JangoLeftBrow.Data = Geometry.Parse("M 6,5.8 Q 12,2.2 18,5.2");
                JangoRightBrow.Data = Geometry.Parse("M 24,5.2 Q 30,2.2 36,5.8");
                break;
            default:
                JangoLeftBrow.Data = Geometry.Parse("M 6,5.8 Q 12,4.2 18,5.8");
                JangoRightBrow.Data = Geometry.Parse("M 24,5.8 Q 30,4.2 36,5.8");
                break;
        }
    }

    private void JangoHost_MouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        e.Handled = true;
        if (e.ClickCount >= 2)
        {
            // Double-click pops out (or docks) the floating/roaming 3D Robot Companion!
            ToggleCompanionRoaming();
        }
        else
        {
            var moods = new[] { JangoMood.Happy, JangoMood.Love, JangoMood.Surprised };
            var next = moods[Random.Shared.Next(moods.Length)];
            var quips = new[]
            {
                "Hey! Double-click my eyes to let my 3D robot roam your desktop.",
                "All 60fps GPU transforms humming smoothly!",
                "Ready to help — music, reminders, or quick controls?",
            };
            ShowSpeechBubble(quips[Random.Shared.Next(quips.Length)], next, speak: true, userInitiated: true);
        }
    }

    private void OnGpuFrameTick(object? sender, EventArgs e)
    {
        if (_isSystemLocked || Visibility != Visibility.Visible || _state == NotchViewState.Hidden) return;

        bool isSpeaking = _geminiLiveService.IsSpeaking || _voiceService.IsSpeakingNow || _interactionState == NovaInteractionState.Speaking;
        bool isListening = _voiceService.IsSessionActive || _geminiLiveService.IsActive || _interactionState == NovaInteractionState.Listening;
        bool isThinking = _interactionState == NovaInteractionState.Thinking;
        bool isMediaPlaying = _mediaController.IsPlaying;
        bool activeVisuals = isSpeaking || isListening || isThinking || isMediaPlaying || _state != NotchViewState.Collapsed;

        // Low-overhead eco throttling on Intel i5-6200U when collapsed & idle or in Focus/Private mode
        var mode = _coreOrchestrator?.CurrentRecommendation.Mode ?? AdaptiveWorkspaceMode.Productivity;
        int minFrameGapMs = !activeVisuals || mode is AdaptiveWorkspaceMode.Focus or AdaptiveWorkspaceMode.PrivacyLockdown
            ? 160
            : 33;

        long nowMs = Environment.TickCount64;
        if (nowMs - _lastGpuFrameMs < minFrameGapMs) return;
        _lastGpuFrameMs = nowMs;

        var cursor = Win32Native.GetCursorScreenPosition();
        double cx = Left + (Width / 2.0);
        double cy = Top + 26.0;
        double dx = cursor.X - cx;
        double dy = cursor.Y - cy;
        double dist = Math.Max(1.0, Math.Sqrt(dx * dx + dy * dy));
        double factor = Math.Min(1.0, dist / 280.0);

        _targetGazeX = (dx / dist) * factor * 2.4;
        _targetGazeY = (dy / dist) * factor * 1.9;

        JangoIrisOffset.X += (_targetGazeX - JangoIrisOffset.X) * 0.28;
        JangoIrisOffset.Y += (_targetGazeY - JangoIrisOffset.Y) * 0.28;

        if (isSpeaking || isListening)
        {
            double t = nowMs / (isSpeaking ? 115.0 : 165.0);
            JangoBodyOffset.Y = Math.Sin(t * 1.9) * (isSpeaking ? -2.0 : -1.1);
            if (MediaEqPanel.Visibility != Visibility.Visible) MediaEqPanel.Visibility = Visibility.Visible;
            EqScale1.ScaleY = 0.32 + Math.Abs(Math.Sin(t * 1.6)) * 0.68;
            EqScale2.ScaleY = 0.42 + Math.Abs(Math.Cos(t * 1.9)) * 0.58;
            EqScale3.ScaleY = 0.48 + Math.Abs(Math.Sin(t * 1.5 + 0.6)) * 0.52;
            EqScale4.ScaleY = 0.36 + Math.Abs(Math.Cos(t * 1.7 + 1.2)) * 0.64;
            EqScale5.ScaleY = 0.28 + Math.Abs(Math.Sin(t * 1.4 + 2.0)) * 0.68;
        }
        else if (isMediaPlaying)
        {
            double t = nowMs / 150.0;
            JangoBodyOffset.Y = Math.Sin(t * 1.1) * -1.3;
            if (MediaEqPanel.Visibility != Visibility.Visible) MediaEqPanel.Visibility = Visibility.Visible;
            EqScale1.ScaleY = 0.30 + Math.Abs(Math.Sin(t * 1.15)) * 0.65;
            EqScale2.ScaleY = 0.38 + Math.Abs(Math.Cos(t * 1.45)) * 0.62;
            EqScale3.ScaleY = 0.44 + Math.Abs(Math.Sin(t * 1.25 + 0.7)) * 0.56;
            EqScale4.ScaleY = 0.34 + Math.Abs(Math.Cos(t * 1.05 + 1.5)) * 0.62;
            EqScale5.ScaleY = 0.26 + Math.Abs(Math.Sin(t * 1.35 + 2.2)) * 0.60;
        }
        else
        {
            if (Math.Abs(JangoBodyOffset.Y) > 0.02) JangoBodyOffset.Y *= 0.85;
            else if (JangoBodyOffset.Y != 0) JangoBodyOffset.Y = 0;
            if (MediaEqPanel.Visibility != Visibility.Collapsed) MediaEqPanel.Visibility = Visibility.Collapsed;
        }
    }

    private void SpeakTextAsync(string text)
    {
        if (string.IsNullOrWhiteSpace(text)) return;
        _voiceService.Speak(text);
    }
}
