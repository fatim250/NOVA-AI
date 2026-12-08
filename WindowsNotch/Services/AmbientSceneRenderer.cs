using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Media;
using System.Windows.Threading;

namespace WindowsNotch.Services;

/// <summary>
/// GPU-composited 30fps WPF ambient weather & December Christmas backdrop rendered big
/// behind the Privacy Screen, Standby Clock, and Healthy Break overlays.
/// Draws: arcing Sun (turning orange at sunrise/sunset), real-phase Moon + twinkling stars,
/// drifting clouds, rain + splashes, 3-depth snow, wind streaks, fog banks, thunderstorms
/// with lightning, plus December twinkling top string lights, decorated tree, star, presents & snowbank.
/// </summary>
public sealed class AmbientWeatherChristmasView : FrameworkElement
{
    private sealed class CloudParticle
    {
        public double X;
        public double Y;
        public double Scale;
        public double Speed;
        public double Opacity;
    }

    private sealed class RainParticle
    {
        public double X;
        public double Y;
        public double Len;
        public double Speed;
        public byte Alpha;
    }

    private sealed class SplashParticle
    {
        public double X;
        public double Y;
        public double Radius;
        public double MaxRadius;
        public double Alpha;
    }

    private sealed class SnowParticle
    {
        public double X;
        public double Y;
        public double Radius;
        public double SpeedY;
        public double DriftPhase;
        public double DriftAmp;
        public int Depth;
        public byte Alpha;
    }

    private sealed class WindParticle
    {
        public double X;
        public double Y;
        public double Len;
        public double Speed;
        public double Curve;
        public byte Alpha;
    }

    private readonly DispatcherTimer _timer;
    private readonly Random _rng = new();
    private readonly List<CloudParticle> _clouds = new();
    private readonly List<RainParticle> _rain = new();
    private readonly List<SplashParticle> _splashes = new();
    private readonly List<SnowParticle> _snow = new();
    private readonly List<WindParticle> _wind = new();
    private readonly List<(Point A, Point B, double Width)> _lightningSegments = new();

    private WeatherSnapshot _weather;
    private bool _weatherEnabled;
    private bool _christmasEnabled;
    private double _elapsedSec;
    private long _lastTickMs;
    private double _lightningAlpha;
    private double _flashAlpha;
    private double _nextLightningSec = 2.8;
    private bool _particlesSeeded;

    public AmbientWeatherChristmasView(
        WeatherSnapshot weather,
        bool weatherEnabled,
        bool christmasEnabled)
    {
        _weather = weather;
        _weatherEnabled = weatherEnabled;
        _christmasEnabled = christmasEnabled;
        IsHitTestVisible = false;

        _timer = new DispatcherTimer(DispatcherPriority.Render)
        {
            Interval = TimeSpan.FromMilliseconds(33), // smooth 30fps GPU render without hogging CPU
        };
        _timer.Tick += OnFrameTick;

        Loaded += (_, _) =>
        {
            _lastTickMs = Environment.TickCount64;
            _timer.Start();
        };
        Unloaded += (_, _) => _timer.Stop();
    }

    public void UpdateState(WeatherSnapshot weather, bool weatherEnabled, bool christmasEnabled)
    {
        _weather = weather;
        _weatherEnabled = weatherEnabled;
        _christmasEnabled = christmasEnabled;
        InvalidateVisual();
    }

    public void Stop() => _timer.Stop();

    private void SeedParticles(double w, double h)
    {
        if (_particlesSeeded || w < 10 || h < 10) return;
        _particlesSeeded = true;

        for (int i = 0; i < 9; i++)
        {
            _clouds.Add(new CloudParticle
            {
                X = (i / 9.0) * 1.25 - 0.1,
                Y = 0.10 + (i % 4) * 0.095,
                Scale = 0.78 + (i % 3) * 0.34,
                Speed = 0.007 + (i % 3) * 0.004,
                Opacity = 0.28 + (i % 3) * 0.15,
            });
        }

        for (int i = 0; i < 150; i++)
        {
            _rain.Add(new RainParticle
            {
                X = _rng.NextDouble() * w,
                Y = _rng.NextDouble() * h,
                Len = 14 + _rng.NextDouble() * 18,
                Speed = 620 + _rng.NextDouble() * 320,
                Alpha = (byte)(65 + _rng.Next(95)),
            });
        }

        for (int i = 0; i < 120; i++)
        {
            int depth = i % 3;
            _snow.Add(new SnowParticle
            {
                X = _rng.NextDouble() * w,
                Y = _rng.NextDouble() * h,
                Radius = depth == 0 ? 1.5 + _rng.NextDouble() : depth == 1 ? 2.8 + _rng.NextDouble() * 1.5 : 4.5 + _rng.NextDouble() * 2.5,
                SpeedY = depth == 0 ? 22 + _rng.NextDouble() * 14 : depth == 1 ? 45 + _rng.NextDouble() * 22 : 74 + _rng.NextDouble() * 28,
                DriftPhase = _rng.NextDouble() * Math.PI * 2,
                DriftAmp = depth == 0 ? 14 : depth == 1 ? 26 : 40,
                Depth = depth,
                Alpha = depth == 0 ? (byte)105 : depth == 1 ? (byte)175 : (byte)230,
            });
        }

        for (int i = 0; i < 20; i++)
        {
            _wind.Add(new WindParticle
            {
                X = _rng.NextDouble() * w,
                Y = h * (0.14 + _rng.NextDouble() * 0.68),
                Len = 110 + _rng.NextDouble() * 180,
                Speed = 380 + _rng.NextDouble() * 320,
                Curve = (_rng.NextDouble() - 0.5) * 28,
                Alpha = (byte)(40 + _rng.Next(55)),
            });
        }
    }

    private void OnFrameTick(object? sender, EventArgs e)
    {
        long nowMs = Environment.TickCount64;
        double dt = Math.Clamp((nowMs - _lastTickMs) / 1000.0, 0.005, 0.05);
        _lastTickMs = nowMs;
        _elapsedSec += dt;

        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 10 || h < 10) return;
        SeedParticles(w, h);

        if (_weatherEnabled)
        {
            double windMult = Math.Max(0.6, _weather.WindSpeedKmh / 12.0);
            foreach (var c in _clouds)
            {
                c.X += c.Speed * windMult * dt;
                if (c.X > 1.24) c.X = -0.24;
            }

            bool isStorm = _weather.Kind == WeatherSceneKind.Thunderstorm;
            bool isRain = _weather.Kind == WeatherSceneKind.Rain || isStorm;
            bool isSnow = _weather.Kind == WeatherSceneKind.Snow;
            bool isWind = _weather.Kind == WeatherSceneKind.Wind || _weather.WindSpeedKmh >= 26;
            bool showChristmas = _christmasEnabled && WeatherService.IsDecember(DateTime.Now);

            if (isRain)
            {
                double slant = isStorm ? -130 : -70;
                double floorY = h - (showChristmas ? Math.Max(46, h * 0.08) : 14);
                foreach (var drop in _rain)
                {
                    drop.Y += drop.Speed * dt;
                    drop.X += slant * dt;
                    if (drop.Y >= floorY)
                    {
                        if (_splashes.Count < 42 && _rng.NextDouble() < 0.45)
                        {
                            _splashes.Add(new SplashParticle
                            {
                                X = drop.X,
                                Y = floorY + (_rng.NextDouble() - 0.5) * 10,
                                Radius = 2,
                                MaxRadius = 11 + _rng.NextDouble() * 11,
                                Alpha = 0.65,
                            });
                        }
                        drop.Y = -20 - _rng.NextDouble() * 80;
                        drop.X = _rng.NextDouble() * (w + 180);
                    }
                }

                for (int i = _splashes.Count - 1; i >= 0; i--)
                {
                    var sp = _splashes[i];
                    sp.Radius += 34 * dt;
                    sp.Alpha -= 1.65 * dt;
                    if (sp.Alpha <= 0 || sp.Radius >= sp.MaxRadius)
                        _splashes.RemoveAt(i);
                }
            }

            if (isSnow)
            {
                foreach (var flake in _snow)
                {
                    flake.Y += flake.SpeedY * dt;
                    double sway = Math.Sin(_elapsedSec * (0.9 + flake.Depth * 0.35) + flake.DriftPhase) * flake.DriftAmp * dt;
                    flake.X += sway + (_weather.WindSpeedKmh * 0.7) * dt;
                    if (flake.Y > h + 10)
                    {
                        flake.Y = -10;
                        flake.X = _rng.NextDouble() * w;
                    }
                    if (flake.X > w + 12) flake.X = -12;
                    if (flake.X < -12) flake.X = w + 12;
                }
            }

            if (isWind)
            {
                foreach (var ws in _wind)
                {
                    ws.X += ws.Speed * dt;
                    if (ws.X - ws.Len > w + 40)
                    {
                        ws.X = -ws.Len - _rng.NextDouble() * 140;
                        ws.Y = h * (0.14 + _rng.NextDouble() * 0.68);
                    }
                }
            }

            if (isStorm)
            {
                _nextLightningSec -= dt;
                if (_nextLightningSec <= 0)
                {
                    SpawnLightning(w, h);
                    _nextLightningSec = 3.2 + _rng.NextDouble() * 4.4;
                }
                if (_flashAlpha > 0) _flashAlpha = Math.Max(0, _flashAlpha - dt * 1.8);
                if (_lightningAlpha > 0) _lightningAlpha = Math.Max(0, _lightningAlpha - dt * 3.4);
            }
        }

        InvalidateVisual();
    }

    private void SpawnLightning(double w, double h)
    {
        _lightningSegments.Clear();
        double cx = w * (0.18 + _rng.NextDouble() * 0.64);
        double cy = h * 0.08;
        const int steps = 10;
        for (int i = 0; i < steps; i++)
        {
            double nx = cx + (_rng.NextDouble() - 0.5) * 66;
            double ny = cy + (h * 0.66) / steps;
            _lightningSegments.Add((new Point(cx, cy), new Point(nx, ny), Math.Max(1.3, 4.0 - i * 0.25)));
            if (i > 1 && i < steps - 2 && _rng.NextDouble() < 0.42)
            {
                double bx = nx + (_rng.NextDouble() < 0.5 ? -1 : 1) * (32 + _rng.NextDouble() * 52);
                double by = ny + 36 + _rng.NextDouble() * 54;
                _lightningSegments.Add((new Point(nx, ny), new Point(bx, by), 1.5));
            }
            cx = nx;
            cy = ny;
        }
        _lightningAlpha = 1.0;
        _flashAlpha = 0.34;
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth;
        double h = ActualHeight;
        if (w < 10 || h < 10) return;
        SeedParticles(w, h);

        var now = DateTime.Now;
        bool showChristmas = _christmasEnabled && WeatherService.IsDecember(now);

        if (!_weatherEnabled)
        {
            var darkSky = new LinearGradientBrush(
                Color.FromRgb(5, 7, 13),
                Color.FromRgb(11, 16, 29),
                90);
            dc.DrawRectangle(darkSky, null, new Rect(0, 0, w, h));
        }
        else
        {
            var sun = WeatherService.ComputeSunPosition(now, _weather.SunriseLocal, _weather.SunsetLocal);
            var moon = WeatherService.ComputeMoonPhase(now);
            bool isNight = sun.IsNight;
            var kind = _weather.Kind;
            bool isStorm = kind == WeatherSceneKind.Thunderstorm;
            bool isRain = kind == WeatherSceneKind.Rain || isStorm;
            bool isSnow = kind == WeatherSceneKind.Snow;
            bool isFog = kind == WeatherSceneKind.Fog;
            bool isWind = kind == WeatherSceneKind.Wind || _weather.WindSpeedKmh >= 26;
            double overcast = isStorm ? 0.90 : (isRain || isFog) ? 0.72 : kind == WeatherSceneKind.Cloudy ? 0.60 : isSnow ? 0.48 : kind == WeatherSceneKind.PartlyCloudy ? 0.22 : 0.0;

            // 1. Sky Gradient
            Color topCol, midCol, botCol;
            if (isNight)
            {
                topCol = Color.FromRgb(5, 10, 26);
                midCol = Color.FromRgb(12, 22, 48);
                botCol = LerpColor(Color.FromRgb(22, 36, 68), Color.FromRgb(86, 46, 54), sun.GoldenFactor);
            }
            else
            {
                topCol = LerpColor(Color.FromRgb(19, 64, 134), Color.FromRgb(36, 42, 86), sun.GoldenFactor);
                midCol = LerpColor(Color.FromRgb(54, 126, 198), Color.FromRgb(184, 84, 58), sun.GoldenFactor);
                botCol = LerpColor(Color.FromRgb(132, 185, 228), Color.FromRgb(245, 148, 72), sun.GoldenFactor);
            }

            if (overcast > 0)
            {
                topCol = LerpColor(topCol, isStorm ? Color.FromRgb(12, 15, 24) : isNight ? Color.FromRgb(10, 14, 24) : Color.FromRgb(48, 60, 78), overcast);
                midCol = LerpColor(midCol, isStorm ? Color.FromRgb(24, 30, 44) : isNight ? Color.FromRgb(18, 24, 38) : Color.FromRgb(76, 90, 108), overcast);
                botCol = LerpColor(botCol, isStorm ? Color.FromRgb(34, 42, 58) : isNight ? Color.FromRgb(26, 34, 50) : Color.FromRgb(112, 124, 140), overcast);
            }

            var skyBrush = new LinearGradientBrush
            {
                StartPoint = new Point(0, 0),
                EndPoint = new Point(0, 1),
            };
            skyBrush.GradientStops.Add(new GradientStop(topCol, 0.0));
            skyBrush.GradientStops.Add(new GradientStop(midCol, 0.55));
            skyBrush.GradientStops.Add(new GradientStop(botCol, 1.0));
            dc.DrawRectangle(skyBrush, null, new Rect(0, 0, w, h));

            // 2. Twinkling Starfield at Night
            if (isNight && overcast < 0.85)
            {
                double vis = 1.0 - overcast * 0.9;
                for (int i = 0; i < 110; i++)
                {
                    double sx = (((i * 73.137) % 100.0) / 100.0) * w;
                    double sy = ((((i * 31.791) % 68.0) / 100.0) + 0.03) * h;
                    double r = 0.75 + ((i * 19) % 10) * 0.16;
                    double tw = 0.45 + 0.55 * Math.Sin(_elapsedSec * (0.8 + ((i * 7) % 10) * 0.18) + i * 1.37);
                    byte a = (byte)Math.Clamp(220 * tw * vis, 0, 255);
                    dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(a, 236, 245, 255)), null, new Point(sx, sy), r, r);
                }
            }

            // 3. Realistic Arcing Sun OR Real-Phase Moon
            if (!isNight)
            {
                DrawSun(dc, sun.ScreenX * w, sun.ScreenY * h, Math.Min(w, h) * 0.072, sun.GoldenFactor, overcast);
            }
            else
            {
                DrawRealPhaseMoon(dc, sun.ScreenX * w, sun.ScreenY * h, Math.Min(w, h) * 0.062, moon.Phase, overcast);
            }

            // 4. Drifting Clouds
            int cloudCount = kind == WeatherSceneKind.Clear ? 2 : (kind == WeatherSceneKind.PartlyCloudy || kind == WeatherSceneKind.Wind) ? 5 : _clouds.Count;
            Color cloudBase = isStorm
                ? Color.FromRgb(28, 35, 50)
                : isNight
                ? Color.FromRgb(56, 72, 104)
                : sun.GoldenFactor > 0.35
                ? Color.FromRgb(255, 198, 162)
                : Color.FromRgb(232, 242, 255);

            for (int i = 0; i < Math.Min(cloudCount, _clouds.Count); i++)
            {
                var c = _clouds[i];
                byte a = (byte)Math.Clamp(255 * c.Opacity * (0.52 + overcast * 0.48), 25, 210);
                var brush = new SolidColorBrush(Color.FromArgb(a, cloudBase.R, cloudBase.G, cloudBase.B));
                DrawCloud(dc, c.X * w, c.Y * h, c.Scale * (w / 1150.0 + 0.55), brush);
            }

            // 5. Wind Streaks
            if (isWind)
            {
                foreach (var ws in _wind)
                {
                    var pen = new Pen(new SolidColorBrush(Color.FromArgb(ws.Alpha, 225, 242, 255)), 2.0)
                    {
                        StartLineCap = PenLineCap.Round,
                        EndLineCap = PenLineCap.Round,
                    };
                    var fig = new PathFigure { StartPoint = new Point(ws.X - ws.Len, ws.Y), IsClosed = false };
                    fig.Segments.Add(new QuadraticBezierSegment(
                        new Point(ws.X - ws.Len * 0.5, ws.Y + ws.Curve),
                        new Point(ws.X, ws.Y),
                        true));
                    var geo = new PathGeometry();
                    geo.Figures.Add(fig);
                    dc.DrawGeometry(null, pen, geo);
                }
            }

            // 6. Rain + Expanding Surface Splashes
            if (isRain)
            {
                double slant = isStorm ? -130 : -70;
                double thickness = isStorm ? 1.5 : 1.15;
                foreach (var drop in _rain)
                {
                    var pen = new Pen(new SolidColorBrush(Color.FromArgb(drop.Alpha, 196, 224, 255)), thickness);
                    dc.DrawLine(pen, new Point(drop.X, drop.Y), new Point(drop.X + slant * 0.025, drop.Y + drop.Len));
                }
                foreach (var sp in _splashes)
                {
                    byte a = (byte)Math.Clamp(sp.Alpha * 255, 0, 255);
                    var pen = new Pen(new SolidColorBrush(Color.FromArgb(a, 215, 235, 255)), 1.2);
                    dc.DrawEllipse(null, pen, new Point(sp.X, sp.Y), sp.Radius, sp.Radius * 0.34);
                }
            }

            // 7. Multi-Depth Snowflakes
            if (isSnow)
            {
                foreach (var flake in _snow)
                {
                    var brush = new SolidColorBrush(Color.FromArgb(flake.Alpha, 244, 250, 255));
                    dc.DrawEllipse(brush, null, new Point(flake.X, flake.Y), flake.Radius, flake.Radius);
                }
            }

            // 8. Drifting Fog Bands
            if (isFog)
            {
                for (int i = 0; i < 4; i++)
                {
                    double bandY = h * (0.34 + i * 0.16);
                    double driftX = Math.Sin(_elapsedSec * (0.22 + i * 0.08) + i * 1.9) * w * 0.12;
                    byte midAlpha = (byte)(52 + i * 11);
                    var fogBrush = new LinearGradientBrush
                    {
                        StartPoint = new Point(0, 0),
                        EndPoint = new Point(0, 1),
                    };
                    fogBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 216, 226, 238), 0));
                    fogBrush.GradientStops.Add(new GradientStop(Color.FromArgb(midAlpha, 216, 226, 238), 0.5));
                    fogBrush.GradientStops.Add(new GradientStop(Color.FromArgb(0, 216, 226, 238), 1));
                    dc.DrawRectangle(fogBrush, null, new Rect(driftX - w * 0.2, bandY - 90, w * 1.4, 190));
                }
            }

            // 9. Thunderstorm Lightning & Sky Flash
            if (isStorm)
            {
                if (_flashAlpha > 0.01)
                {
                    dc.DrawRectangle(
                        new SolidColorBrush(Color.FromArgb((byte)Math.Clamp(_flashAlpha * 255, 0, 255), 210, 230, 255)),
                        null,
                        new Rect(0, 0, w, h));
                }
                if (_lightningAlpha > 0.02)
                {
                    byte boltA = (byte)Math.Clamp(_lightningAlpha * 255, 0, 255);
                    byte glowA = (byte)Math.Clamp(_lightningAlpha * 115, 0, 255);
                    foreach (var seg in _lightningSegments)
                    {
                        dc.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(glowA, 140, 200, 255)), seg.Width * 3.2), seg.A, seg.B);
                        dc.DrawLine(new Pen(new SolidColorBrush(Color.FromArgb(boltA, 245, 252, 255)), seg.Width), seg.A, seg.B);
                    }
                }
            }
        }

        // 10. December Christmas Scene (Snowbank + Decorated Tree + Top Twinkling String Lights)
        if (showChristmas)
        {
            DrawSnowbankAndTree(dc, w, h);
            DrawChristmasLightsTop(dc, w);
        }

        // Center readability radial tint so clock / countdown remains ultra-legible
        var vignette = new RadialGradientBrush(
            Color.FromArgb(62, 4, 7, 16),
            Color.FromArgb(26, 4, 7, 16));
        dc.DrawRectangle(vignette, null, new Rect(0, 0, w, h));
    }

    private static void DrawSun(DrawingContext dc, double x, double y, double r, double golden, double overcast)
    {
        double intensity = 1.0 - overcast * 0.55;
        Color core = LerpColor(Color.FromRgb(255, 250, 220), Color.FromRgb(255, 166, 78), golden);
        Color edge = LerpColor(Color.FromRgb(255, 214, 112), Color.FromRgb(255, 92, 36), golden);
        Color glow = LerpColor(Color.FromRgb(255, 200, 110), Color.FromRgb(255, 102, 42), golden);

        var halo = new RadialGradientBrush();
        halo.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(150 * intensity), edge.R, edge.G, edge.B), 0.0));
        halo.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(64 * intensity), glow.R, glow.G, glow.B), 0.35));
        halo.GradientStops.Add(new GradientStop(Color.FromArgb(0, glow.R, glow.G, glow.B), 1.0));
        dc.DrawEllipse(halo, null, new Point(x, y), r * 4.5, r * 4.5);

        var disc = new RadialGradientBrush();
        disc.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(250 * intensity), core.R, core.G, core.B), 0.0));
        disc.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(240 * intensity), edge.R, edge.G, edge.B), 0.8));
        disc.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(40 * intensity), edge.R, edge.G, edge.B), 1.0));
        dc.DrawEllipse(disc, null, new Point(x, y), r, r);
    }

    private static void DrawRealPhaseMoon(DrawingContext dc, double x, double y, double r, double phase, double overcast)
    {
        double alpha = 1.0 - overcast * 0.52;

        // Soft lunar aura
        var halo = new RadialGradientBrush();
        halo.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(86 * alpha), 218, 234, 255), 0.0));
        halo.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(30 * alpha), 165, 198, 255), 0.48));
        halo.GradientStops.Add(new GradientStop(Color.FromArgb(0, 140, 180, 255), 1.0));
        dc.DrawEllipse(halo, null, new Point(x, y), r * 3.5, r * 3.5);

        // Subtle earthshine dark disc
        dc.DrawEllipse(
            new SolidColorBrush(Color.FromArgb((byte)(38 * alpha), 180, 200, 232)),
            null,
            new Point(x, y),
            r,
            r);

        // Exact illuminated phase crescent / quarter / gibbous / full path
        bool waxing = phase < 0.5;
        double k = Math.Cos(phase * Math.PI * 2.0); // +1 New, 0 Quarter, -1 Full
        double termRx = Math.Max(0.4, Math.Abs(k) * r);

        var top = new Point(x, y - r);
        var bot = new Point(x, y + r);
        var fig = new PathFigure { StartPoint = top, IsClosed = true, IsFilled = true };

        if (waxing)
        {
            fig.Segments.Add(new ArcSegment(bot, new Size(r, r), 0, false, SweepDirection.Clockwise, true));
            fig.Segments.Add(new ArcSegment(top, new Size(termRx, r), 0, false, k < 0 ? SweepDirection.Clockwise : SweepDirection.Counterclockwise, true));
        }
        else
        {
            fig.Segments.Add(new ArcSegment(bot, new Size(r, r), 0, false, SweepDirection.Counterclockwise, true));
            fig.Segments.Add(new ArcSegment(top, new Size(termRx, r), 0, false, k < 0 ? SweepDirection.Counterclockwise : SweepDirection.Clockwise, true));
        }

        var moonGeo = new PathGeometry();
        moonGeo.Figures.Add(fig);

        var moonFill = new RadialGradientBrush(
            Color.FromArgb((byte)(252 * alpha), 255, 253, 246),
            Color.FromArgb((byte)(240 * alpha), 192, 206, 230));
        dc.DrawGeometry(moonFill, null, moonGeo);

        // Subtle craters clipped inside lit moon phase
        dc.PushClip(moonGeo);
        var craterBrush = new SolidColorBrush(Color.FromArgb((byte)(48 * alpha), 125, 145, 175));
        dc.DrawEllipse(craterBrush, null, new Point(x - r * 0.28, y - r * 0.18), r * 0.16, r * 0.16);
        dc.DrawEllipse(craterBrush, null, new Point(x + r * 0.24, y - r * 0.26), r * 0.12, r * 0.12);
        dc.DrawEllipse(craterBrush, null, new Point(x + r * 0.14, y + r * 0.20), r * 0.19, r * 0.19);
        dc.DrawEllipse(craterBrush, null, new Point(x - r * 0.14, y + r * 0.34), r * 0.10, r * 0.10);
        dc.Pop();
    }

    private static void DrawCloud(DrawingContext dc, double cx, double cy, double s, Brush fill)
    {
        dc.DrawEllipse(fill, null, new Point(cx - 56 * s, cy + 12 * s), 34 * s, 28 * s);
        dc.DrawEllipse(fill, null, new Point(cx - 18 * s, cy - 4 * s), 48 * s, 38 * s);
        dc.DrawEllipse(fill, null, new Point(cx + 32 * s, cy + 0 * s), 42 * s, 34 * s);
        dc.DrawEllipse(fill, null, new Point(cx + 70 * s, cy + 16 * s), 30 * s, 24 * s);
        dc.DrawEllipse(fill, null, new Point(cx + 6 * s, cy + 20 * s), 36 * s, 26 * s);
    }

    private void DrawChristmasLightsTop(DrawingContext dc, double w)
    {
        int bulbCount = Math.Clamp((int)(w / 48), 16, 34);
        Color[] palette =
        {
            Color.FromRgb(255, 77, 94),
            Color.FromRgb(255, 209, 82),
            Color.FromRgb(52, 211, 153),
            Color.FromRgb(56, 189, 248),
            Color.FromRgb(251, 146, 60),
        };

        // Draped cord across top
        const int swags = 4;
        double swagW = w / swags;
        var cordFig = new PathFigure { StartPoint = new Point(0, 6), IsClosed = false };
        for (int s = 0; s < swags; s++)
        {
            double sx = s * swagW;
            double ex = (s + 1) * swagW;
            cordFig.Segments.Add(new QuadraticBezierSegment(new Point(sx + swagW * 0.5, 42), new Point(ex, 6), true));
        }
        var cordGeo = new PathGeometry();
        cordGeo.Figures.Add(cordFig);
        dc.DrawGeometry(null, new Pen(new SolidColorBrush(Color.FromArgb(230, 22, 48, 34)), 2.6), cordGeo);

        var socketBrush = new SolidColorBrush(Color.FromRgb(31, 41, 55));
        for (int i = 0; i <= bulbCount; i++)
        {
            double u = (double)i / bulbCount;
            double bx = u * w;
            double localSwag = (u * swags) % 1.0;
            double sag = 4.0 * localSwag * (1.0 - localSwag);
            double by = 6.0 + sag * 18.0;
            var col = palette[i % palette.Length];
            double twinkle = 0.52 + 0.48 * Math.Sin(_elapsedSec * 2.8 + i * 1.15);

            dc.DrawRectangle(socketBrush, null, new Rect(bx - 2.2, by - 1, 4.4, 5));

            double glowR = 16 + twinkle * 11;
            var glow = new RadialGradientBrush(
                Color.FromArgb((byte)(165 * twinkle), col.R, col.G, col.B),
                Color.FromArgb(0, col.R, col.G, col.B));
            dc.DrawEllipse(glow, null, new Point(bx, by + 9), glowR, glowR);

            dc.DrawEllipse(new SolidColorBrush(col), null, new Point(bx, by + 8.5), 4.2, 6.2);
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(215, 255, 255, 255)), null, new Point(bx - 1.2, by + 6.5), 1.3, 1.3);
        }
    }

    private void DrawSnowbankAndTree(DrawingContext dc, double w, double h)
    {
        double bankH = Math.Clamp(h * 0.11, 54, 96);

        // Back snow hill
        var backFig = new PathFigure { StartPoint = new Point(0, h), IsClosed = true, IsFilled = true };
        backFig.Segments.Add(new LineSegment(new Point(0, h - bankH * 0.72), true));
        backFig.Segments.Add(new BezierSegment(
            new Point(w * 0.25, h - bankH * 1.25),
            new Point(w * 0.55, h - bankH * 0.42),
            new Point(w, h - bankH * 0.92),
            true));
        backFig.Segments.Add(new LineSegment(new Point(w, h), true));
        var backGeo = new PathGeometry();
        backGeo.Figures.Add(backFig);
        dc.DrawGeometry(
            new LinearGradientBrush(Color.FromArgb(216, 214, 232, 252), Color.FromArgb(240, 182, 208, 238), 90),
            null,
            backGeo);

        // Decorated Christmas Tree on lower-right
        double treeH = Math.Clamp(h * 0.36, 190, 310);
        double treeW = treeH * 0.62;
        double tx = w - Math.Max(110, treeW * 0.78);
        double baseY = h - bankH * 0.48;

        dc.DrawRectangle(new SolidColorBrush(Color.FromRgb(74, 46, 27)), null,
            new Rect(tx - treeW * 0.08, baseY - treeH * 0.14, treeW * 0.16, treeH * 0.16));

        (double topRatio, double botRatio, double hwRatio)[] tiers =
        {
            (0.56, 0.11, 0.50),
            (0.74, 0.32, 0.41),
            (0.89, 0.53, 0.31),
            (1.00, 0.71, 0.20),
        };

        var snowPen = new Pen(new SolidColorBrush(Color.FromArgb(135, 235, 246, 255)), 3.0);
        foreach (var tier in tiers)
        {
            double topY = baseY - treeH * tier.topRatio;
            double botY = baseY - treeH * tier.botRatio;
            double hw = treeW * tier.hwRatio;

            var boughFig = new PathFigure { StartPoint = new Point(tx, topY), IsClosed = true, IsFilled = true };
            boughFig.Segments.Add(new QuadraticBezierSegment(new Point(tx + hw * 0.55, (topY + botY) * 0.54), new Point(tx + hw, botY), true));
            boughFig.Segments.Add(new QuadraticBezierSegment(new Point(tx, botY + 12), new Point(tx - hw, botY), true));
            boughFig.Segments.Add(new QuadraticBezierSegment(new Point(tx - hw * 0.55, (topY + botY) * 0.54), new Point(tx, topY), true));
            var boughGeo = new PathGeometry();
            boughGeo.Figures.Add(boughFig);

            dc.DrawGeometry(
                new LinearGradientBrush(Color.FromRgb(30, 107, 69), Color.FromRgb(9, 45, 29), 55),
                null,
                boughGeo);

            var frostFig = new PathFigure { StartPoint = new Point(tx - hw * 0.86, botY - 1), IsClosed = false };
            frostFig.Segments.Add(new QuadraticBezierSegment(new Point(tx, botY + 9), new Point(tx + hw * 0.86, botY - 1), true));
            var frostGeo = new PathGeometry();
            frostGeo.Figures.Add(frostFig);
            dc.DrawGeometry(null, snowPen, frostGeo);
        }

        // Golden garlands
        var garlandPen = new Pen(new SolidColorBrush(Color.FromArgb(185, 255, 218, 117)), 2.0);
        (double hwR, double yR)[] garlands = { (0.18, 0.76), (0.29, 0.56), (0.39, 0.36) };
        foreach (var g in garlands)
        {
            double gy = baseY - treeH * g.yR;
            double ghw = treeW * g.hwR;
            var gFig = new PathFigure { StartPoint = new Point(tx - ghw, gy - 4), IsClosed = false };
            gFig.Segments.Add(new QuadraticBezierSegment(new Point(tx, gy + 16), new Point(tx + ghw, gy - 6), true));
            var gGeo = new PathGeometry();
            gGeo.Figures.Add(gFig);
            dc.DrawGeometry(null, garlandPen, gGeo);
        }

        // Shimmering ornaments & tree lights
        (double ox, double oy, Color col, double r)[] ornaments =
        {
            (-0.08, 0.82, Color.FromRgb(239, 68, 68), 4.6),
            (0.09, 0.76, Color.FromRgb(251, 191, 36), 4.5),
            (-0.17, 0.65, Color.FromRgb(56, 189, 248), 5.0),
            (0.04, 0.61, Color.FromRgb(239, 68, 68), 5.2),
            (0.20, 0.58, Color.FromRgb(244, 114, 182), 4.8),
            (-0.25, 0.45, Color.FromRgb(251, 191, 36), 5.4),
            (-0.05, 0.43, Color.FromRgb(52, 211, 153), 5.2),
            (0.14, 0.41, Color.FromRgb(239, 68, 68), 5.4),
            (0.28, 0.37, Color.FromRgb(56, 189, 248), 5.0),
            (-0.31, 0.25, Color.FromRgb(239, 68, 68), 5.6),
            (-0.11, 0.24, Color.FromRgb(251, 191, 36), 5.6),
            (0.10, 0.22, Color.FromRgb(56, 189, 248), 5.4),
            (0.32, 0.23, Color.FromRgb(244, 114, 182), 5.5),
        };

        for (int idx = 0; idx < ornaments.Length; idx++)
        {
            var o = ornaments[idx];
            double px = tx + o.ox * treeW;
            double py = baseY - o.oy * treeH;
            double tw = 0.55 + 0.45 * Math.Sin(_elapsedSec * 3.4 + idx * 1.4);

            var glow = new RadialGradientBrush(
                Color.FromArgb((byte)(90 * tw), o.col.R, o.col.G, o.col.B),
                Color.FromArgb(0, o.col.R, o.col.G, o.col.B));
            dc.DrawEllipse(glow, null, new Point(px, py), o.r * 3.2, o.r * 3.2);
            dc.DrawEllipse(new SolidColorBrush(o.col), null, new Point(px, py), o.r, o.r);
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb(190, 255, 255, 255)), null, new Point(px - o.r * 0.3, py - o.r * 0.3), o.r * 0.28, o.r * 0.28);
        }

        // Glowing 5-point Star Topper
        double starY = baseY - treeH * 1.02;
        double starPulse = 0.82 + 0.18 * Math.Sin(_elapsedSec * 3.1);
        var starGlow = new RadialGradientBrush(
            Color.FromArgb(235, 255, 240, 150),
            Color.FromArgb(0, 255, 198, 66));
        dc.DrawEllipse(starGlow, null, new Point(tx, starY), 34 * starPulse, 34 * starPulse);

        var starFig = new PathFigure { IsClosed = true, IsFilled = true };
        for (int p = 0; p < 10; p++)
        {
            double ang = (p * Math.PI) / 5.0 - Math.PI / 2.0;
            double rad = p % 2 == 0 ? 13 : 5.5;
            var pt = new Point(tx + Math.Cos(ang) * rad, starY + Math.Sin(ang) * rad);
            if (p == 0) starFig.StartPoint = pt;
            else starFig.Segments.Add(new LineSegment(pt, true));
        }
        var starGeo = new PathGeometry();
        starGeo.Figures.Add(starFig);
        dc.DrawGeometry(new SolidColorBrush(Color.FromRgb(255, 230, 115)), null, starGeo);

        // Wrapped Presents under the tree
        (double dx, double gw, double gh, Color box, Color ribbon)[] gifts =
        {
            (-treeW * 0.42, 30, 24, Color.FromRgb(220, 38, 38), Color.FromRgb(253, 224, 71)),
            (-treeW * 0.14, 26, 30, Color.FromRgb(37, 99, 235), Color.FromRgb(248, 250, 252)),
            (treeW * 0.14, 32, 22, Color.FromRgb(5, 150, 105), Color.FromRgb(248, 113, 113)),
            (treeW * 0.38, 22, 20, Color.FromRgb(217, 119, 6), Color.FromRgb(254, 240, 138)),
        };

        foreach (var g in gifts)
        {
            double gx = tx + g.dx - g.gw / 2.0;
            double gy = baseY - g.gh + 6;
            dc.DrawRectangle(new SolidColorBrush(g.box), null, new Rect(gx, gy, g.gw, g.gh));
            dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(42, 255, 255, 255)), null, new Rect(gx - 1.5, gy, g.gw + 3, 5));
            var ribBrush = new SolidColorBrush(g.ribbon);
            dc.DrawRectangle(ribBrush, null, new Rect(gx + g.gw / 2.0 - 2.5, gy, 5, g.gh));
            dc.DrawRectangle(ribBrush, null, new Rect(gx, gy + g.gh / 2.0 - 2, g.gw, 4));
            dc.DrawEllipse(ribBrush, null, new Point(gx + g.gw / 2.0 - 4, gy - 2), 4.2, 2.5);
            dc.DrawEllipse(ribBrush, null, new Point(gx + g.gw / 2.0 + 4, gy - 2), 4.2, 2.5);
        }

        // Foreground Snowbank
        var frontFig = new PathFigure { StartPoint = new Point(0, h), IsClosed = true, IsFilled = true };
        frontFig.Segments.Add(new LineSegment(new Point(0, h - bankH * 0.48), true));
        frontFig.Segments.Add(new BezierSegment(
            new Point(w * 0.22, h - bankH * 0.85),
            new Point(w * 0.62, h - bankH * 0.20),
            new Point(w, h - bankH * 0.60),
            true));
        frontFig.Segments.Add(new LineSegment(new Point(w, h), true));
        var frontGeo = new PathGeometry();
        frontGeo.Figures.Add(frontFig);
        dc.DrawGeometry(
            new LinearGradientBrush(Color.FromArgb(245, 241, 248, 255), Color.FromArgb(250, 208, 226, 248), 90),
            null,
            frontGeo);

        // Sparkling ice crystals on snowbank
        for (int i = 0; i < 22; i++)
        {
            double sx = (((i * 97.3) % 100.0) / 100.0) * w;
            double sy = h - 8 - ((i * 29) % Math.Max(12, (int)(bankH * 0.42)));
            double glint = 0.25 + 0.75 * Math.Max(0, Math.Sin(_elapsedSec * 2.6 + i * 2.1));
            dc.DrawEllipse(new SolidColorBrush(Color.FromArgb((byte)(glint * 230), 255, 255, 255)), null, new Point(sx, sy), 1.4, 1.4);
        }
    }

    private static Color LerpColor(Color a, Color b, double t)
    {
        t = Math.Clamp(t, 0.0, 1.0);
        return Color.FromRgb(
            (byte)Math.Round(a.R + (b.R - a.R) * t),
            (byte)Math.Round(a.G + (b.G - a.G) * t),
            (byte)Math.Round(a.B + (b.B - a.B) * t));
    }
}
