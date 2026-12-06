using System;
using System.Windows;
using System.Windows.Media;

namespace Sahran.Controls;

/// <summary>
/// Night air drifting behind the glass: slow banks of mist, thin wind streaks and floating specks.
/// It takes on the lamp's warmth while awake. Only animates while <see cref="IsRunning"/> is set,
/// so a hidden or minimized window costs nothing.
/// </summary>
internal sealed class AirLayer : FrameworkElement
{
    public static readonly DependencyProperty WarmthProperty = DependencyProperty.Register(
        nameof(Warmth), typeof(double), typeof(AirLayer),
        new FrameworkPropertyMetadata(0.0, FrameworkPropertyMetadataOptions.AffectsRender));

    /// <summary>0 = cool night air, 1 = air lit by the lamp (warmer and a little faster).</summary>
    public double Warmth
    {
        get => (double)GetValue(WarmthProperty);
        set => SetValue(WarmthProperty, value);
    }

    private const double FrameInterval = 1.0 / 30; // drifting air doesn't need more
    private const double EdgeFade = 70;

    private struct Mist { public double X, Y, Radius, AmpX, AmpY, FreqX, FreqY, Phase; }
    private struct Streak { public double X, Y, Speed, Phase, Opacity, Length; public Geometry Shape; }
    private struct Mote { public double X, Y, Size, Speed, Phase, Opacity; }

    private readonly Random _random = new(1407);
    private readonly Mist[] _mists = new Mist[3];
    private readonly Streak[] _streaks = new Streak[7];
    private readonly Mote[] _motes = new Mote[36];

    private readonly Brush _coolMist = MistBrush(Color.FromArgb(0x40, 0x46, 0x5C, 0xC0));
    private readonly Brush _warmMist = MistBrush(Color.FromArgb(0x2C, 0xFF, 0x9A, 0x3D));
    private readonly Pen _coolStreak = StreakPen(Color.FromArgb(0x48, 0xD6, 0xDA, 0xFF));
    private readonly Pen _warmStreak = StreakPen(Color.FromArgb(0x58, 0xFF, 0xD9, 0xA0));
    private readonly Brush _coolMote = Freeze(new SolidColorBrush(Color.FromArgb(0x80, 0xC9, 0xCC, 0xF5)));
    private readonly Brush _warmMote = Freeze(new SolidColorBrush(Color.FromArgb(0xA0, 0xFF, 0xC8, 0x70)));

    private double _time;
    private TimeSpan _lastFrame;
    private bool _running;
    private Size _seededFor;

    public AirLayer()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
    }

    public bool IsRunning
    {
        get => _running;
        set
        {
            if (value == _running) return;
            _running = value;
            if (value)
            {
                _lastFrame = TimeSpan.Zero;
                CompositionTarget.Rendering += OnRendering;
            }
            else
            {
                CompositionTarget.Rendering -= OnRendering;
            }
        }
    }

    protected override void OnRenderSizeChanged(SizeChangedInfo info)
    {
        base.OnRenderSizeChanged(info);
        Seed(info.NewSize);
    }

    private void OnRendering(object? sender, EventArgs e)
    {
        var now = ((RenderingEventArgs)e).RenderingTime;
        if (_lastFrame == TimeSpan.Zero)
        {
            _lastFrame = now;
            return;
        }

        double dt = (now - _lastFrame).TotalSeconds;
        if (dt < FrameInterval) return;
        _lastFrame = now;

        Step(Math.Min(dt, 0.1));
        InvalidateVisual();
    }

    private void Step(double dt)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;

        double warmth = Math.Clamp(Warmth, 0, 1);
        double wind = 1 + 0.7 * warmth;
        _time += dt;

        for (int i = 0; i < _streaks.Length; i++)
        {
            ref var s = ref _streaks[i];
            s.X -= s.Speed * wind * dt;
            if (s.X + s.Length < 0) s = NewStreak(w, h, w + _random.NextDouble() * 140);
        }

        for (int i = 0; i < _motes.Length; i++)
        {
            ref var m = ref _motes[i];
            m.X -= m.Speed * wind * dt;
            m.Y -= 5 * warmth * dt; // warm air rises
            if (m.X < -6 || m.Y < -6) m = NewMote(w, h, w + _random.NextDouble() * 40);
        }
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;
        if (_seededFor != RenderSize) Seed(RenderSize);

        double warmth = Math.Clamp(Warmth, 0, 1);

        foreach (var mist in _mists)
        {
            var center = new Point(
                mist.X + mist.AmpX * Math.Sin(_time * mist.FreqX + mist.Phase),
                mist.Y + mist.AmpY * Math.Cos(_time * mist.FreqY + mist.Phase));
            DrawBoth(dc, warmth, 1, cool => dc.DrawEllipse(cool ? _coolMist : _warmMist, null, center, mist.Radius, mist.Radius));
        }

        foreach (var s in _streaks)
        {
            double y = s.Y + 7 * Math.Sin(_time * 0.6 + s.Phase);
            double fade = s.Opacity * Fade(s.X + s.Length / 2, w);
            if (fade <= 0.01) continue;
            dc.PushTransform(new TranslateTransform(s.X, y));
            DrawBoth(dc, warmth, fade, cool => dc.DrawGeometry(null, cool ? _coolStreak : _warmStreak, s.Shape));
            dc.Pop();
        }

        foreach (var m in _motes)
        {
            double twinkle = 0.45 + 0.55 * (0.5 + 0.5 * Math.Sin(_time * 1.3 + m.Phase));
            double fade = m.Opacity * twinkle * Fade(m.X, w);
            if (fade <= 0.01) continue;
            var center = new Point(m.X, m.Y + 9 * Math.Sin(_time * 0.5 + m.Phase));
            DrawBoth(dc, warmth, fade, cool => dc.DrawEllipse(cool ? _coolMote : _warmMote, null, center, m.Size, m.Size));
        }
    }

    /// <summary>Cross-fades between the cool and warm version of the same shape.</summary>
    private static void DrawBoth(DrawingContext dc, double warmth, double opacity, Action<bool> draw)
    {
        double cool = opacity * (1 - warmth), warm = opacity * warmth;
        if (cool > 0.01)
        {
            dc.PushOpacity(cool);
            draw(true);
            dc.Pop();
        }
        if (warm > 0.01)
        {
            dc.PushOpacity(warm);
            draw(false);
            dc.Pop();
        }
    }

    private static double Fade(double x, double width) =>
        Math.Clamp(Math.Min(x, width - x) / EdgeFade, 0, 1);

    private void Seed(Size size)
    {
        double w = size.Width, h = size.Height;
        if (w <= 0 || h <= 0) return;
        _seededFor = size;

        for (int i = 0; i < _mists.Length; i++)
        {
            _mists[i] = new Mist
            {
                X = w * (0.2 + 0.3 * i) + Range(-30, 30),
                Y = h * (0.18 + 0.3 * i) + Range(-40, 40),
                Radius = Range(170, 250),
                AmpX = Range(60, 100),
                AmpY = Range(40, 80),
                FreqX = Range(0.09, 0.15),
                FreqY = Range(0.07, 0.12),
                Phase = Range(0, Math.PI * 2),
            };
        }
        for (int i = 0; i < _streaks.Length; i++) _streaks[i] = NewStreak(w, h, Range(0, w));
        for (int i = 0; i < _motes.Length; i++) _motes[i] = NewMote(w, h, Range(0, w));
    }

    private Streak NewStreak(double w, double h, double x)
    {
        double length = Range(90, 170);
        return new Streak
        {
            X = x,
            Y = Range(h * 0.06, h * 0.94),
            Speed = Range(22, 40),
            Phase = Range(0, Math.PI * 2),
            Opacity = Range(0.5, 1),
            Length = length,
            Shape = WaveGeometry(length, Range(2.5, 5.5), Range(1.2, 2.2)),
        };
    }

    private Mote NewMote(double w, double h, double x) => new()
    {
        X = x,
        Y = Range(0, h),
        Size = Range(0.7, 1.9),
        Speed = Range(6, 16),
        Phase = Range(0, Math.PI * 2),
        Opacity = Range(0.35, 1),
    };

    /// <summary>A short sine-shaped gust, drawn once and reused.</summary>
    private static Geometry WaveGeometry(double length, double amplitude, double cycles)
    {
        const int steps = 24;
        var geometry = new StreamGeometry();
        using (var ctx = geometry.Open())
        {
            ctx.BeginFigure(new Point(0, 0), false, false);
            for (int i = 1; i <= steps; i++)
            {
                double t = (double)i / steps;
                ctx.LineTo(new Point(t * length, amplitude * Math.Sin(t * cycles * Math.PI * 2)), true, true);
            }
        }
        geometry.Freeze();
        return geometry;
    }

    private static Brush MistBrush(Color color)
    {
        var brush = new RadialGradientBrush();
        brush.GradientStops.Add(new GradientStop(color, 0));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb((byte)(color.A / 3), color.R, color.G, color.B), 0.55));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1));
        return Freeze(brush);
    }

    private static Pen StreakPen(Color color)
    {
        var brush = new LinearGradientBrush { StartPoint = new Point(0, 0.5), EndPoint = new Point(1, 0.5) };
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 0));
        brush.GradientStops.Add(new GradientStop(color, 0.45));
        brush.GradientStops.Add(new GradientStop(Color.FromArgb(0, color.R, color.G, color.B), 1));
        var pen = new Pen(brush, 1.2) { StartLineCap = PenLineCap.Round, EndLineCap = PenLineCap.Round };
        pen.Freeze();
        return pen;
    }

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    private double Range(double min, double max) => min + _random.NextDouble() * (max - min);
}
