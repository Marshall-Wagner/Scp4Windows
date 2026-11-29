using System.Diagnostics;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows;
using System.Windows.Interop;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using Scp4Windows.Core;

namespace Scp4Windows.UI.Modern;

/// <summary>
/// The modern window's optional moving background: PS3-style see-through sheets, a PSP-style soft wave, ribbons
/// of fine lines, a glossy silk wave, aurora curtains or drifting lights over a gradient in one colour. Everything
/// is built from a few sine waves. It moves while its window is visible, and holds still whenever nobody can see it
/// (see <see cref="SetWindowActive"/>).
/// </summary>
public sealed class AnimatedBackground : FrameworkElement
{
    private const double Tau = Math.PI * 2;
    private const double StillMoment = 37; // seconds into the animation shown when it is switched off

    /// <summary>
    /// One shape of a ribbon of lines: its centre line and how far apart its lines are, as sums of sine waves.
    /// SpreadBase 0 lets the spread go negative, so the band twists over and its lines cross; above 0 the band
    /// only narrows and widens. LineStep is how far out of step neighbouring lines wobble.
    /// </summary>
    private readonly record struct Wave(
        double Y, double A1, double F1, double S1, double A2, double F2, double S2,
        double Spread, double SpreadF, double SpreadS, double SpreadBase, double Phase, double LineStep, double Wobble);

    /// <summary>
    /// A ribbon with two shapes. It starts in the warm-up shape, where the ribbons run against each other and the
    /// lines twist through one another, then after a few seconds settles into a calm shape where everything flows
    /// the same way, like an orchestra warming up and then playing together.
    /// </summary>
    private readonly record struct Ribbon(Wave Warmup, Wave Settled, int Lines);

    private const double WarmupSpeed = 1.8;   // the warm-up moves faster and more restlessly
    private const double WarmupHold = 1.5;    // seconds of pure warm-up
    private const double WarmupSettle = 4.5;  // seconds to settle after that

    /// <summary>A filled band: top edge and thickness as sine waves (also used for aurora curtains).</summary>
    private readonly record struct Band(
        double Y, double A1, double F1, double S1, double A2, double F2, double S2,
        double Thick, double ThickA, double ThickF, double ThickS, double Phase);

    private readonly record struct Light(double U, double V, double Speed, double Sway, double Size, double Twinkle, double Phase);

    // Warm-up: the two ribbons travel in opposite directions, and each one's waves pull against each other.
    // Settled: every wave travels left at about the same speed; the back ribbon follows the front one, a little
    // behind and above, and the lines bunch up and spread out without crossing.
    private static readonly Ribbon FrontRibbon = new(
        Warmup: new(0.62, 0.075, 0.70, 0.16, 0.035, 1.55, 0.23, 0.16, 0.50, 0.19, 0.0, 0.0, 0.37, 0.006),
        Settled: new(0.62, 0.075, 0.60, 0.22, 0.025, 1.20, -0.30, 0.13, 0.50, 0.20, 0.55, 0.0, 0.04, 0.004),
        Lines: 26);
    private static readonly Ribbon BackRibbon = new(
        Warmup: new(0.55, 0.055, 0.95, -0.12, 0.030, 1.90, 0.17, 0.10, 0.75, 0.26, 0.0, 2.1, 0.37, 0.006),
        Settled: new(0.575, 0.065, 0.60, 0.22, 0.020, 1.20, -0.30, 0.08, 0.55, 0.18, 0.6, 0.6, 0.04, 0.004),
        Lines: 16);

    /// <summary>
    /// One shape of a see-through sheet (PS3 waves), seen from slightly above: its centre line, how tall it looks
    /// (Spread; negative where it has turned over) and how much it bulges across its width (Fold). Where the bulge
    /// is steeper than the sheet's tilt, the sheet folds over and you see it edge-on, as a bright crease.
    /// </summary>
    private readonly record struct SheetShape(
        double Y, double A1, double F1, double S1, double A2, double F2, double S2,
        double Spread, double SpreadF, double SpreadS, double SpreadBase,
        double Fold, double FoldF, double FoldS, double Phase);

    /// <summary>A sheet with a warm-up and a settled shape (see <see cref="Ribbon"/>), and how strongly it shows.</summary>
    private readonly record struct Sheet(SheetShape Warmup, SheetShape Settled, double Strength);

    // Like the PS3 starting up: in the warm-up the four sheets are disjointed, scattered up and down the window,
    // each at its own pace and some running the other way, twisting right over. Then they come together: once
    // settled they lie almost on top of each other, a little out of step like layers of one wave, all flowing
    // left together and only now and then folding into a bright crease. The first one is the main, front sheet.
    private static readonly Sheet[] Ps3Sheets =
    [
        new(Warmup: new(0.45, 0.080, 0.70, 0.50, 0.035, 1.55, 0.35, 0.20, 0.55, 0.30, 0.0, 0.050, 0.90, -0.40, 0.0),
            Settled: new(0.60, 0.070, 0.55, 0.20, 0.025, 1.15, -0.28, 0.24, 0.45, 0.18, 0.45, 0.040, 0.70, 0.23, 0.0),
            Strength: 1.0),
        new(Warmup: new(0.72, 0.070, 1.10, -0.45, 0.030, 1.90, 0.25, 0.13, 0.75, 0.35, 0.0, 0.040, 1.10, 0.45, 2.1),
            Settled: new(0.575, 0.065, 0.55, 0.20, 0.022, 1.15, -0.28, 0.16, 0.60, 0.16, 0.50, 0.030, 0.80, 0.20, 0.25),
            Strength: 0.6),
        new(Warmup: new(0.32, 0.060, 0.85, -0.35, 0.025, 2.20, -0.30, 0.10, 0.90, 0.25, 0.0, 0.035, 1.30, 0.35, 4.0),
            Settled: new(0.625, 0.060, 0.55, 0.20, 0.020, 1.15, -0.28, 0.11, 0.70, 0.20, 0.50, 0.025, 0.90, 0.22, 0.5),
            Strength: 0.45),
        new(Warmup: new(0.82, 0.050, 1.40, 0.40, 0.020, 2.60, 0.40, 0.08, 1.10, 0.40, 0.0, 0.030, 1.50, -0.30, 5.3),
            Settled: new(0.555, 0.055, 0.55, 0.20, 0.018, 1.15, -0.28, 0.08, 0.80, 0.15, 0.55, 0.020, 1.00, 0.18, 0.75),
            Strength: 0.35),
    ];

    private const int SheetSegments = 40;    // strips across a sheet's width
    private const double SheetFace = 0.085;  // opacity of a sheet seen face-on

    // Across a sheet's width (k from -0.5 to 0.5): its bulge, centred so the sheet's middle stays on the centre
    // line, and how much of it there is: less near its edges, so it has no hard outline.
    private static readonly double[] SheetAcross = Enumerable.Range(0, SheetSegments + 1)
        .Select(i => i / (double)SheetSegments - 0.5).ToArray();
    private static readonly double[] SheetBulge = SheetAcross.Select(k => Math.Cos(Math.PI * k) - 2 / Math.PI).ToArray();
    private static readonly double[] SheetWeight = Enumerable.Range(0, SheetSegments)
        .Select(i => 0.35 + 0.65 * Math.Sin(Math.PI * (i + 0.5) / SheetSegments)).ToArray();

    // PSP waves: one soft wave, brightest along its top edge and fading out towards the bottom, drifting left so
    // that every part of it rises and falls in turn. (The PS3 waves are the ones with several.)
    private static readonly Band PspWave = new(0.55, 0.100, 0.55, 0.40, 0.020, 1.10, -0.20, 0.18, 0.030, 0.60, 0.15, 0.6);
    private const double PspBody = 0.09; // the wave's opacity just under its top edge
    private const double PspRim = 0.36;  // and the extra brightness right on the edge

    /// <summary>
    /// Opacity a sheet pixel ends up with, from how much sheet lies over it (in 1/256ths). Like light through
    /// layers of thin fabric, more layers block more, but never quite everything.
    /// </summary>
    private static readonly byte[] SheetTone = Enumerable.Range(0, 1024)
        .Select(i => (byte)Math.Round(255 * 0.92 * (1 - Math.Exp(-i / 256.0 / 0.92)))).ToArray();

    /// <summary>A 4x4 ordered dither: hides the steps between the few shades a faint white overlay can have.</summary>
    private static readonly float[] Dither = new[] { 0, 8, 2, 10, 12, 4, 14, 6, 3, 11, 1, 9, 15, 7, 13, 5 }
        .Select(v => (v + 0.5f) / 16).ToArray();

    private static readonly Band[] SilkBands =
    [
        new(0.70, 0.035, 0.40, 0.07, 0.015, 2.10, 0.21, 0.10, 0.04, 0.60, 0.16, 3.7),
        new(0.57, 0.045, 0.75, -0.09, 0.018, 1.70, 0.12, 0.14, 0.05, 1.10, 0.10, 1.9),
        new(0.63, 0.060, 0.55, 0.11, 0.022, 1.30, 0.17, 0.20, 0.07, 0.80, 0.13, 0.0),
    ];
    private static readonly double[] SilkStrength = [0.55, 0.75, 1.0];

    private static readonly Band[] Curtains =
    [
        new(0.02, 0.14, 0.55, 0.10, 0.05, 1.60, 0.15, 0.36, 0.10, 0.90, 0.12, 0.0),
        new(0.08, 0.12, 0.70, -0.08, 0.04, 1.90, 0.12, 0.30, 0.08, 1.20, 0.09, 1.7),
        new(0.14, 0.10, 0.45, 0.06, 0.05, 2.30, 0.18, 0.28, 0.09, 0.70, 0.14, 3.1),
        new(0.20, 0.09, 0.85, -0.11, 0.03, 1.40, 0.10, 0.24, 0.07, 1.50, 0.11, 4.4),
    ];
    private static readonly double[] CurtainHues = [-45, -15, 20, 50];

    private readonly DrawingGroup _drawing = new();
    private readonly DispatcherTimer _timer = new(DispatcherPriority.Render);
    private readonly Light[] _lights = CreateLights(110);

    private BackgroundStyle _style;
    private Color _color = Color.FromRgb(0x2E, 0x86, 0xDE);
    private bool _dark = true;
    private bool _animate;
    private bool _moveWhenInactive = true;
    private bool _windowActive = true;
    private bool _outOfSight;
    private long _nextSightCheck;
    private double _time = StillMoment;
    private long _lastTick;
    private double _warmupStart = double.NaN; // animation time the waves' warm-up began, NaN once settled
    private double _harmony = 1;              // 0 = warm-up shape, 1 = settled shape

    // Built by Configure.
    private Brush _sky = Brushes.Black;
    private ImageSource? _glow;     // soft white dot, drawn as a picture: far cheaper than a gradient-filled circle
    private ImageSource? _tintGlow; // the same in a light tint of the colour
    private Brush _sheet = Brushes.Transparent;
    private Brush _silkFill = Brushes.Transparent;
    private Brush _sheen = Brushes.Transparent;
    private Brush[] _curtains = [];
    private double _lineAlpha;  // wave lines: opacity of most lines,
    private double _edgeAlpha;  // the ribbon's outer lines
    private double _faintAlpha; // and the ribbon at the back
    private Pen _crestGlow = new();
    private Pen _crest = new();
    private Pen _underside = new();

    // Reused between frames.
    private double[] _a = [];
    private double[] _b = [];
    private Point[] _points = [];
    private WriteableBitmap? _lineBitmap;
    private int _bandTop = int.MaxValue; // rows the wave lines touched last frame
    private int _bandBottom = -1;
    private double[] _columnBase = [];
    private double[] _columnSpread = [];
    private double[] _columnSin = [];
    private double[] _columnCos = [];
    private double[] _columnWarmupSin = [];
    private double[] _columnWarmupCos = [];
    private WriteableBitmap? _sheetBitmap;
    private float[] _sheetColumn = [];  // how much sheet lies over each pixel of the column being plotted
    private int _sheetTop = int.MaxValue; // rows the sheets touched last frame
    private int _sheetBottom = -1;

    public AnimatedBackground()
    {
        IsHitTestVisible = false;
        ClipToBounds = true;
        _timer.Tick += (_, _) => OnFrame();
        IsVisibleChanged += (_, _) =>
        {
            // Like switching the console on: the waves warm up again each time the window opens, from the tray too.
            if (IsVisible) StartWarmup();
            UpdateTimer();
        };
        SizeChanged += (_, _) => Redraw();
    }

    private void StartWarmup()
    {
        if (_style is BackgroundStyle.Waves or BackgroundStyle.Ps3Waves) _warmupStart = _time;
    }

    /// <summary>
    /// The style, its colour and whether it moves. <paramref name="dark"/> picks deep or pastel shades;
    /// <paramref name="moveWhenInactive"/> keeps it moving while another window is active.
    /// </summary>
    public void Configure(BackgroundStyle style, Color color, bool dark, bool animate, bool moveWhenInactive)
    {
        // The line and PS3 waves warm up when they appear: when the window opens (see the constructor), or when
        // you pick them.
        bool picked = style != _style;
        _style = style;
        if (picked) StartWarmup();
        _color = color;
        _dark = dark;
        _animate = animate;
        _moveWhenInactive = moveWhenInactive;
        if (!animate) _time = StillMoment;
        BuildBrushes();
        UpdateTimer();
        Redraw();
    }

    /// <summary>
    /// Tells the background whether its window is the one being used. While it isn't, the background only keeps
    /// moving if asked to, and then pauses whenever it's out of sight (see <see cref="WindowSight"/>).
    /// </summary>
    public void SetWindowActive(bool active)
    {
        _windowActive = active;
        _outOfSight = false;
        _nextSightCheck = 0;
        UpdateTimer();
    }

    protected override void OnRender(DrawingContext dc) => dc.DrawDrawing(_drawing);

    // ---------------------------------------------------------------- clock

    private bool ShouldRun => _animate && (_windowActive || _moveWhenInactive) && _style != BackgroundStyle.None && IsVisible;

    private void UpdateCache()
    {
        // While it holds still, keep it as a ready-made picture. Otherwise every small change in front of it
        // (a stick moving in the live view) makes WPF work out all the waves again for the area behind.
        bool cache = _style != BackgroundStyle.None && (!ShouldRun || _outOfSight);
        if ((CacheMode is not null) != cache) CacheMode = cache ? new BitmapCache { SnapsToDevicePixels = true } : null;
    }

    private void UpdateTimer()
    {
        bool run = ShouldRun;
        UpdateCache();

        // 30 frames per second, except the aurora: it drifts so slowly that 15 look the same, and its many
        // see-through layers are the most work to draw.
        _timer.Interval = TimeSpan.FromMilliseconds(_style == BackgroundStyle.Aurora ? 66 : 33);

        if (run == _timer.IsEnabled) return;
        if (run)
        {
            _lastTick = Stopwatch.GetTimestamp();
            _timer.Start();
        }
        else
        {
            _timer.Stop();
        }
    }

    private void OnFrame()
    {
        long now = Stopwatch.GetTimestamp();
        double elapsed = (now - _lastTick) / (double)Stopwatch.Frequency;
        _lastTick = now;

        if (!_windowActive)
        {
            // Moving while another window is active: hold still whenever nobody can see it anyway.
            if (now >= _nextSightCheck)
            {
                _nextSightCheck = now + Stopwatch.Frequency;
                bool hidden = WindowSight.IsOutOfSight(this);
                if (hidden != _outOfSight)
                {
                    _outOfSight = hidden;
                    UpdateCache();
                }
            }
            if (_outOfSight) return;
        }

        _time += Math.Min(elapsed, 0.1); // no jump after a pause
        Redraw();
    }

    /// <summary>
    /// How far the waves have settled: a moment of pure warm-up, then an eased change to the settled shape.
    /// Without animation there's no warm-up to watch, so the still picture is always the settled shape.
    /// </summary>
    private void UpdateHarmony()
    {
        if (double.IsNaN(_warmupStart) || !_animate)
        {
            _harmony = 1;
            return;
        }
        double p = Math.Clamp((_time - _warmupStart - WarmupHold) / WarmupSettle, 0, 1);
        _harmony = p * p * (3 - 2 * p);
        if (p >= 1) _warmupStart = double.NaN;
    }

    // ---------------------------------------------------------------- colours

    private void BuildBrushes()
    {
        var (h, s, _) = ToHsv(_color);
        Color top, middle, bottom;
        if (_dark)
        {
            top = FromHsv(h, s * 0.85, 0.42);
            middle = FromHsv(h, s * 0.95, 0.22);
            bottom = FromHsv(h, s, 0.08);
        }
        else
        {
            top = FromHsv(h, s * 0.22, 0.98);
            middle = FromHsv(h, s * 0.42, 0.91);
            bottom = FromHsv(h, s * 0.62, 0.78);
        }
        _sky = Freeze(new LinearGradientBrush(
            [new GradientStop(top, 0), new GradientStop(middle, 0.5), new GradientStop(bottom, 1)],
            new Point(0.2, 0), new Point(0.8, 1)));

        // White shows less on a pale background, so it gets stronger there.
        double ink = _dark ? 1.0 : 1.7;
        Color White(double alpha) => Color.FromArgb((byte)Math.Clamp(alpha * ink * 255, 0, 255), 255, 255, 255);
        SolidColorBrush Solid(Color c) => Freeze(new SolidColorBrush(c));

        _lineAlpha = 0.12 * ink;
        _edgeAlpha = 0.32 * ink;
        _faintAlpha = 0.07 * ink;
        _sheet = Solid(White(0.04));

        _crestGlow = Freeze(new Pen(Solid(White(0.06)), 8) { LineJoin = PenLineJoin.Round });
        _crest = Freeze(new Pen(Solid(White(0.50)), 1.5));
        _underside = Freeze(new Pen(Solid(White(0.12)), 1));
        _silkFill = Freeze(new LinearGradientBrush(
            [new GradientStop(White(0.20), 0), new GradientStop(White(0.07), 0.35), new GradientStop(White(0), 1)],
            new Point(0, 0), new Point(0, 1)));
        _sheen = Freeze(new RadialGradientBrush([new GradientStop(White(0.10), 0), new GradientStop(White(0), 1)])
        {
            Center = new Point(0.22, 0.12),
            GradientOrigin = new Point(0.22, 0.12),
            RadiusX = 0.65,
            RadiusY = 0.55,
        });

        _glow = GlowSprite(Colors.White);
        _tintGlow = GlowSprite(FromHsv(h, s * 0.45, 1));

        // Each curtain is drawn as stacked see-through layers, so these are faint on purpose.
        _curtains = CurtainHues.Select(offset =>
        {
            var c = FromHsv(h + offset, _dark ? 0.65 : 0.70, _dark ? 1.0 : 0.88);
            return (Brush)Solid(WithAlpha(c, _dark ? 0.045 : 0.05));
        }).ToArray();
    }

    /// <summary>A soft round glow, bright in the middle and fading to nothing, as a small picture.</summary>
    private static ImageSource GlowSprite(Color c)
    {
        const int size = 64;
        var brush = new RadialGradientBrush(
            [new GradientStop(c, 0), new GradientStop(WithAlpha(c, 0.35), 0.3), new GradientStop(WithAlpha(c, 0), 1)]);
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen()) dc.DrawEllipse(brush, null, new Point(size / 2.0, size / 2.0), size / 2.0, size / 2.0);
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        bitmap.Freeze();
        return bitmap;
    }

    // ---------------------------------------------------------------- drawing

    private void Redraw()
    {
        try
        {
            RedrawCore();
        }
        catch (Exception ex)
        {
            // A drawing bug must never take Scp4Windows down (or fill the log 30 times a second): go plain instead.
            Log.Error("Background drawing failed; showing the plain background instead", ex);
            _style = BackgroundStyle.None;
            UpdateTimer();
            using (_drawing.Open())
            {
            }
        }
    }

    private void RedrawCore()
    {
        double w = ActualWidth, h = ActualHeight;
        using var dc = _drawing.Open();
        if (_style == BackgroundStyle.None || w < 1 || h < 1) return;

        // A point every 16 px still looks smooth on these gentle curves. Fewer points means less work for WPF,
        // which turns every shape into triangles on the CPU, every frame.
        int n = Math.Clamp((int)(w / 16) + 2, 16, 200);
        if (_points.Length != n)
        {
            _a = new double[n];
            _b = new double[n];
            _points = new Point[n];
        }

        UpdateHarmony();
        dc.DrawRectangle(_sky, null, new Rect(0, 0, w, h));
        switch (_style)
        {
            case BackgroundStyle.Waves:
                DrawWaves(dc, w, h, _time);
                break;
            case BackgroundStyle.Ps3Waves:
                DrawPs3Waves(dc, w, h, _time);
                break;
            case BackgroundStyle.PspWaves:
                dc.DrawImage(PlotSheets(w, h, _time), new Rect(0, 0, w, h));
                break;
            case BackgroundStyle.Silk:
                DrawSilk(dc, w, h, _time);
                break;
            case BackgroundStyle.Aurora:
                DrawAurora(dc, w, h, _time);
                break;
            case BackgroundStyle.Particles:
                DrawParticles(dc, w, h, _time);
                break;
        }
    }

    private void DrawWaves(DrawingContext dc, double w, double h, double t)
    {
        DrawRibbonSheet(dc, w, h, t, FrontRibbon);
        dc.DrawImage(PlotWaveLines(w, h, t), new Rect(0, 0, w, h));

        // Sparkles drifting along the front ribbon; they come out as the waves settle.
        double sparkle = 0.85 * (0.3 + 0.7 * _harmony);
        for (int i = 0; i < 40; i++)
        {
            var l = _lights[i];
            double u = Frac(l.U + l.Speed * 0.35 * t);
            double y = RibbonCentre(FrontRibbon, u, t) + (l.V - 0.5) * 0.30 + 0.015 * Math.Sin(l.Sway * t + l.Phase);
            Glow(dc, _glow, u * w, y * h, 1.5 + l.Size * 4, sparkle * Twinkle(l, t));
        }
    }

    private static double Centre(in Wave w, double u, double t) =>
        w.Y + w.A1 * Math.Sin(Tau * w.F1 * u + w.S1 * t + w.Phase) + w.A2 * Math.Sin(Tau * w.F2 * u - w.S2 * t + w.Phase * 1.7);

    private static double Spread(in Wave w, double u, double t) =>
        w.Spread * (w.SpreadBase + (1 - w.SpreadBase) * Math.Sin(Tau * w.SpreadF * u + w.SpreadS * t + w.Phase * 0.6));

    // The ribbon's shape at this moment: the warm-up and settled shapes mixed by how far it has settled.
    // Mixing positions (not speeds) keeps the change smooth, with no sudden jumps or bursts of speed.

    private double RibbonCentre(in Ribbon r, double u, double t)
    {
        double settled = Centre(r.Settled, u, t);
        return _harmony >= 1 ? settled : settled * _harmony + Centre(r.Warmup, u, t * WarmupSpeed) * (1 - _harmony);
    }

    private double RibbonSpread(in Ribbon r, double u, double t)
    {
        double settled = Spread(r.Settled, u, t);
        return _harmony >= 1 ? settled : settled * _harmony + Spread(r.Warmup, u, t * WarmupSpeed) * (1 - _harmony);
    }

    /// <summary>A faint fill between the ribbon's outermost lines.</summary>
    private void DrawRibbonSheet(DrawingContext dc, double w, double h, double t, in Ribbon r)
    {
        int n = _points.Length;
        for (int j = 0; j < n; j++)
        {
            double u = j / (double)(n - 1);
            _a[j] = RibbonCentre(r, u, t) * h;
            _b[j] = RibbonSpread(r, u, t) * h;
        }

        var sheet = new StreamGeometry();
        using (var g = sheet.Open())
        {
            for (int j = 0; j < n; j++) _points[j] = new Point(w * j / (n - 1), _a[j] - _b[j] * 0.5);
            g.BeginFigure(_points[0], isFilled: true, isClosed: true);
            g.PolyLineTo(Rest(_points), isStroked: false, isSmoothJoin: false);
            for (int j = 0; j < n; j++) _points[j] = new Point(w * (n - 1 - j) / (n - 1), _a[n - 1 - j] + _b[n - 1 - j] * 0.5);
            g.PolyLineTo(_points, isStroked: false, isSmoothJoin: false);
        }
        sheet.Freeze();
        dc.DrawGeometry(_sheet, null, sheet);
    }

    // ---------------------------------------------------------------- wave lines, plotted by hand

    /// <summary>
    /// Plots both ribbons' lines into a bitmap at screen resolution. Drawn as WPF lines, these ~30 long, thin,
    /// anti-aliased lines cost about a fifth of a CPU core (WPF turns each into triangles on the CPU, every
    /// frame); plotted directly they take a fraction of a millisecond. The lines run mostly sideways, so each
    /// pixel column splits the line's position over the two pixels it falls between.
    /// </summary>
    private unsafe WriteableBitmap PlotWaveLines(double w, double h, double t)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        int pw = Math.Max(1, (int)Math.Round(w * dpi.DpiScaleX));
        int ph = Math.Max(1, (int)Math.Round(h * dpi.DpiScaleY));
        if (_lineBitmap is null || _lineBitmap.PixelWidth != pw || _lineBitmap.PixelHeight != ph)
        {
            _lineBitmap = new WriteableBitmap(pw, ph, 96 * dpi.DpiScaleX, 96 * dpi.DpiScaleY, PixelFormats.Pbgra32, null);
            _bandTop = int.MaxValue;
            _bandBottom = -1;
            _columnBase = new double[pw];
            _columnSpread = new double[pw];
            _columnSin = new double[pw];
            _columnCos = new double[pw];
            _columnWarmupSin = new double[pw];
            _columnWarmupCos = new double[pw];
        }

        var bitmap = _lineBitmap;
        bitmap.Lock();
        try
        {
            int stride = bitmap.BackBufferStride / 4;
            // A span rather than raw pointer writes: a mistake here throws instead of corrupting memory.
            var pixels = new Span<uint>((void*)bitmap.BackBuffer, stride * ph);

            // Rub out the previous frame's lines.
            if (_bandBottom >= _bandTop) pixels.Slice(_bandTop * stride, (_bandBottom - _bandTop + 1) * stride).Clear();

            int top = int.MaxValue, bottom = -1;
            double strength = Math.Min(dpi.DpiScaleY, 2); // one-pixel lines look thinner on a high-DPI screen
            double hPx = h * dpi.DpiScaleY;
            PlotRibbon(pixels, stride, pw, ph, hPx, t, BackRibbon, Alpha(_faintAlpha * strength), Alpha(_lineAlpha * strength), ref top, ref bottom);
            PlotRibbon(pixels, stride, pw, ph, hPx, t, FrontRibbon, Alpha(_lineAlpha * strength), Alpha(_edgeAlpha * strength), ref top, ref bottom);

            int dirtyTop = Math.Min(top, _bandTop), dirtyBottom = Math.Max(bottom, _bandBottom);
            if (dirtyBottom >= dirtyTop) bitmap.AddDirtyRect(new Int32Rect(0, dirtyTop, pw, dirtyBottom - dirtyTop + 1));
            _bandTop = top;
            _bandBottom = bottom;
        }
        finally
        {
            bitmap.Unlock();
        }
        return bitmap;
    }

    private static int Alpha(double opacity) => (int)Math.Clamp(opacity * 255, 0, 255);

    private void PlotRibbon(Span<uint> pixels, int stride, int pw, int ph, double hPx, double t, in Ribbon r,
                            int innerAlpha, int edgeAlpha, ref int top, ref int bottom)
    {
        // Everything that's the same for all lines of the ribbon, once per pixel column.
        bool warming = _harmony < 1;
        double warmupT = t * WarmupSpeed;
        for (int x = 0; x < pw; x++)
        {
            double u = (x + 0.5) / pw;
            _columnBase[x] = RibbonCentre(r, u, t) * hPx;
            _columnSpread[x] = RibbonSpread(r, u, t) * hPx;
            double a = Tau * 2.3 * u + 0.45 * t + r.Settled.Phase;
            _columnSin[x] = Math.Sin(a);
            _columnCos[x] = Math.Cos(a);
            if (warming)
            {
                double b = Tau * 2.3 * u + 0.45 * warmupT + r.Warmup.Phase;
                _columnWarmupSin[x] = Math.Sin(b);
                _columnWarmupCos[x] = Math.Cos(b);
            }
        }

        // Each line wobbles a little, LineStep out of step with its neighbour (a lot while warming up, barely once
        // settled): sin(a + step*i) = sin(a)*cos(step*i) + cos(a)*sin(step*i).
        double settledWobble = hPx * r.Settled.Wobble * _harmony;
        double warmupWobble = warming ? hPx * r.Warmup.Wobble * (1 - _harmony) : 0;
        for (int i = 0; i < r.Lines; i++)
        {
            double k = i / (r.Lines - 1.0) - 0.5;
            double c = Math.Cos(i * r.Settled.LineStep) * settledWobble, s = Math.Sin(i * r.Settled.LineStep) * settledWobble;
            double wc = Math.Cos(i * r.Warmup.LineStep) * warmupWobble, ws = Math.Sin(i * r.Warmup.LineStep) * warmupWobble;
            int alpha = i == 0 || i == r.Lines - 1 ? edgeAlpha : innerAlpha;
            double previous = double.NaN;
            for (int x = 0; x < pw; x++)
            {
                double y = _columnBase[x] + _columnSpread[x] * k
                         + _columnSin[x] * c + _columnCos[x] * s
                         + _columnWarmupSin[x] * wc + _columnWarmupCos[x] * ws; // zero once settled
                PlotPoint(pixels, stride, ph, x, y, previous, alpha, ref top, ref bottom);
                previous = y;
            }
        }
    }

    private static void PlotPoint(Span<uint> pixels, int stride, int ph, int x, double y, double previous, int alpha,
                                  ref int top, ref int bottom)
    {
        // Pixel row r covers r..r+1, so a line at y = 10.0 lights rows 9 and 10 equally.
        double centre = y - 0.5;
        int row = (int)Math.Floor(centre);
        double f = centre - row;
        Blend(pixels, stride, ph, x, row, (int)(alpha * (1 - f)), ref top, ref bottom);
        Blend(pixels, stride, ph, x, row + 1, (int)(alpha * f), ref top, ref bottom);

        // Steeper than about a pixel per column: fill the rows in between so the line doesn't break up.
        if (!double.IsNaN(previous) && Math.Abs(y - previous) > 1.5)
        {
            int from = (int)Math.Floor(Math.Min(y, previous) - 0.5) + 2;
            int to = Math.Min((int)Math.Floor(Math.Max(y, previous) - 0.5) - 1, from + 64);
            for (int fill = from; fill <= to; fill++) Blend(pixels, stride, ph, x, fill, alpha * 3 / 4, ref top, ref bottom);
        }
    }

    /// <summary>Adds white at <paramref name="a"/>/255 opacity on top of what's there (premultiplied BGRA).</summary>
    private static void Blend(Span<uint> pixels, int stride, int ph, int x, int y, int a, ref int top, ref int bottom)
    {
        if (a <= 0 || (uint)y >= (uint)ph) return;
        ref uint pixel = ref pixels[y * stride + x];
        uint old = pixel >> 24;
        uint result = old + ((uint)a * (255 - old) + 127) / 255;
        pixel = result * 0x01010101u;
        if (y < top) top = y;
        if (y > bottom) bottom = y;
    }

    // ---------------------------------------------------------------- PS3 and PSP waves: see-through sheets

    private void DrawPs3Waves(DrawingContext dc, double w, double h, double t)
    {
        dc.DrawImage(PlotSheets(w, h, t), new Rect(0, 0, w, h));

        // Tiny sparkles riding on the front sheet; they come out as the waves settle.
        double sparkle = 0.8 * (0.25 + 0.75 * _harmony);
        for (int i = 0; i < 36; i++)
        {
            var l = _lights[40 + i];
            double u = Frac(l.U + l.Speed * 0.3 * t);
            double y = SheetY(Ps3Sheets[0], u, t, (l.V - 0.5) * 1.1) + 0.01 * Math.Sin(l.Sway * t + l.Phase);
            Glow(dc, _glow, u * w, y * h, 1.2 + l.Size * 2.6, sparkle * Twinkle(l, t));
        }
    }

    /// <summary>
    /// Plots the PS3 sheets or the PSP bands into a bitmap at half the screen's resolution: they're soft, so it
    /// looks the same scaled up, and it's a quarter of the pixels. Each pixel column adds up how much sheet lies
    /// over each of its pixels, then turns that into how white the pixel is.
    /// </summary>
    private unsafe WriteableBitmap PlotSheets(double w, double h, double t)
    {
        var dpi = VisualTreeHelper.GetDpi(this);
        int pw = Math.Max(1, (int)Math.Ceiling(w * dpi.DpiScaleX / 2));
        int ph = Math.Max(1, (int)Math.Ceiling(h * dpi.DpiScaleY / 2));
        if (_sheetBitmap is null || _sheetBitmap.PixelWidth != pw || _sheetBitmap.PixelHeight != ph)
        {
            _sheetBitmap = new WriteableBitmap(pw, ph, 48 * dpi.DpiScaleX, 48 * dpi.DpiScaleY, PixelFormats.Pbgra32, null);
            _sheetColumn = new float[ph];
            _sheetTop = int.MaxValue;
            _sheetBottom = -1;
        }

        // White shows less on a pale background, so it gets stronger there.
        double ink = _dark ? 1.0 : 1.7;
        bool ps3 = _style == BackgroundStyle.Ps3Waves;
        var bitmap = _sheetBitmap;
        bitmap.Lock();
        try
        {
            int stride = bitmap.BackBufferStride / 4;
            // Spans rather than raw pointer writes: a mistake here throws instead of corrupting memory.
            var pixels = new Span<uint>((void*)bitmap.BackBuffer, stride * ph);
            var column = _sheetColumn.AsSpan();

            int top = int.MaxValue, bottom = -1;
            for (int x = 0; x < pw; x++)
            {
                double u = (x + 0.5) / pw;
                int lo = int.MaxValue, hi = -1;
                if (ps3)
                {
                    foreach (var sheet in Ps3Sheets) AddSheet(column, ph, sheet, u, t, ink, ref lo, ref hi);
                }
                else
                {
                    AddPspWave(column, ph, PspWave, u, t, ink, ref lo, ref hi);
                }

                // Write this column's pixels, and clear the ones the last frame lit that are now empty.
                int from = Math.Min(lo, _sheetTop), to = Math.Max(hi, _sheetBottom);
                for (int r = from; r <= to; r++)
                {
                    float amount = column[r];
                    column[r] = 0;
                    int level = amount <= 0 ? 0 : Math.Min((int)(amount * 256 + Dither[((r & 3) << 2) | (x & 3)]), SheetTone.Length - 1);
                    pixels[r * stride + x] = SheetTone[level] * 0x01010101u; // premultiplied white
                }
                if (lo < top) top = lo;
                if (hi > bottom) bottom = hi;
            }

            int dirtyTop = Math.Min(top, _sheetTop), dirtyBottom = Math.Max(bottom, _sheetBottom);
            if (dirtyBottom >= dirtyTop) bitmap.AddDirtyRect(new Int32Rect(0, dirtyTop, pw, dirtyBottom - dirtyTop + 1));
            _sheetTop = top;
            _sheetBottom = bottom;
        }
        finally
        {
            bitmap.Unlock();
        }
        return bitmap;
    }

    private static double SheetCentre(in SheetShape s, double u, double t) =>
        s.Y + s.A1 * Math.Sin(Tau * s.F1 * u + s.S1 * t + s.Phase) + s.A2 * Math.Sin(Tau * s.F2 * u - s.S2 * t + s.Phase * 1.7);

    private static double SheetSpread(in SheetShape s, double u, double t) =>
        s.Spread * (s.SpreadBase + (1 - s.SpreadBase) * Math.Sin(Tau * s.SpreadF * u + s.SpreadS * t + s.Phase * 0.6));

    private static double SheetFold(in SheetShape s, double u, double t) =>
        s.Fold * Math.Sin(Tau * s.FoldF * u + s.FoldS * t + s.Phase * 1.3);

    /// <summary>The sheet's shape in this pixel column at this moment, warm-up and settled shapes mixed.</summary>
    private (double Centre, double Spread, double Fold) SheetAt(in Sheet s, double u, double t)
    {
        var a = s.Settled;
        double centre = SheetCentre(a, u, t), spread = SheetSpread(a, u, t), fold = SheetFold(a, u, t);
        if (_harmony < 1)
        {
            var b = s.Warmup;
            double wt = t * WarmupSpeed, m = _harmony;
            centre = centre * m + SheetCentre(b, u, wt) * (1 - m);
            spread = spread * m + SheetSpread(b, u, wt) * (1 - m);
            fold = fold * m + SheetFold(b, u, wt) * (1 - m);
        }
        return (centre, spread, fold);
    }

    /// <summary>Height (as a fraction of the window) of the point <paramref name="k"/> across the sheet (-0.5 to 0.5).</summary>
    private double SheetY(in Sheet s, double u, double t, double k)
    {
        var (centre, spread, fold) = SheetAt(s, u, t);
        return centre + spread * k + fold * (Math.Cos(Math.PI * k) - 2 / Math.PI);
    }

    /// <summary>
    /// Adds one sheet to the column. The sheet is cut into strips across its width; each strip spreads the same
    /// amount of sheet over the pixels it covers. Where the sheet is seen edge-on its strips crowd into a few
    /// pixels, which makes them brighter, just like a real see-through sheet catching the light at its folds.
    /// </summary>
    private void AddSheet(Span<float> column, int ph, in Sheet s, double u, double t, double ink, ref int lo, ref int hi)
    {
        var (centre, spread, fold) = SheetAt(s, u, t);
        // Seen face-on at its usual height, the strips together give the sheet SheetFace opacity.
        double perStrip = SheetFace * s.Strength * ink * s.Settled.Spread * ph / SheetSegments;
        double previous = (centre + spread * SheetAcross[0] + fold * SheetBulge[0]) * ph;
        for (int i = 1; i <= SheetSegments; i++)
        {
            double y = (centre + spread * SheetAcross[i] + fold * SheetBulge[i]) * ph;
            SpreadOver(column, ph, previous, y, perStrip * SheetWeight[i - 1], ref lo, ref hi);
            previous = y;
        }
    }

    /// <summary>Spreads <paramref name="amount"/> evenly over the pixels between two heights, at least one pixel's worth.</summary>
    private static void SpreadOver(Span<float> column, int ph, double a, double b, double amount, ref int lo, ref int hi)
    {
        if (b < a) (a, b) = (b, a);
        if (b - a < 1)
        {
            double mid = (a + b) / 2;
            a = mid - 0.5;
            b = mid + 0.5;
        }
        double perPixel = amount / (b - a);
        int first = Math.Max((int)Math.Floor(a), 0), last = Math.Min((int)Math.Floor(b), ph - 1);
        if (first > last) return;
        for (int r = first; r <= last; r++)
        {
            // Pixel row r covers r to r+1; the ends only partly.
            double cover = Math.Min(b, r + 1) - Math.Max(a, r);
            if (cover > 0) column[r] += (float)(perPixel * cover);
        }
        if (first < lo) lo = first;
        if (last > hi) hi = last;
    }

    /// <summary>Adds the PSP wave: a thin bright top edge, then a soft body fading out towards its bottom.</summary>
    private static void AddPspWave(Span<float> column, int ph, in Band b, double u, double t, double ink, ref int lo, ref int hi)
    {
        double top = (b.Y + b.A1 * Math.Sin(Tau * b.F1 * u + b.S1 * t + b.Phase)
                          + b.A2 * Math.Sin(Tau * b.F2 * u - b.S2 * t + b.Phase * 1.3)) * ph;
        double thick = (b.Thick + b.ThickA * Math.Sin(Tau * b.ThickF * u + b.ThickS * t + b.Phase)) * ph;
        if (thick < 2) return;

        int first = Math.Max((int)Math.Floor(top), 0), last = Math.Min((int)Math.Ceiling(top + thick), ph - 1);
        if (first > last) return;
        const double rimWidth = 1.4; // pixels of the half-size bitmap
        double body = PspBody * ink, rim = PspRim * ink;
        for (int r = first; r <= last; r++)
        {
            double below = r + 0.5 - top; // how far under the top edge this pixel's middle is
            double s = below / thick;     // 0 at the top edge, 1 at the bottom
            double cover = Math.Clamp(r + 1 - top, 0, 1);
            double fade = s < 0.5 ? 1 : 1 - Smoothstep((s - 0.5) / 0.5);
            double amount = body * (1 - 0.45 * Math.Max(s, 0)) * fade;
            if (below < 4 * rimWidth) amount += rim * Math.Exp(-below * below / (rimWidth * rimWidth));
            column[r] += (float)(amount * cover);
        }
        if (first < lo) lo = first;
        if (last > hi) hi = last;
    }

    private static double Smoothstep(double p)
    {
        p = Math.Clamp(p, 0, 1);
        return p * p * (3 - 2 * p);
    }

    private void DrawSilk(DrawingContext dc, double w, double h, double t)
    {
        int n = _points.Length;
        for (int b = 0; b < SilkBands.Length; b++)
        {
            ComputeBand(SilkBands[b], h, t, curtain: false);

            var fill = new StreamGeometry();
            var crest = new StreamGeometry();
            var underside = new StreamGeometry();
            using (var fg = fill.Open())
            using (var cg = crest.Open())
            using (var ug = underside.Open())
            {
                for (int j = 0; j < n; j++) _points[j] = new Point(w * j / (n - 1), _a[j]);
                fg.BeginFigure(_points[0], isFilled: true, isClosed: true);
                fg.PolyLineTo(Rest(_points), isStroked: false, isSmoothJoin: false);
                cg.BeginFigure(_points[0], isFilled: false, isClosed: false);
                cg.PolyLineTo(Rest(_points), isStroked: true, isSmoothJoin: true);

                for (int j = 0; j < n; j++) _points[j] = new Point(w * (n - 1 - j) / (n - 1), _a[n - 1 - j] + _b[n - 1 - j]);
                fg.PolyLineTo(_points, isStroked: false, isSmoothJoin: false);
                ug.BeginFigure(_points[0], isFilled: false, isClosed: false);
                ug.PolyLineTo(Rest(_points), isStroked: true, isSmoothJoin: false);
            }
            fill.Freeze();
            crest.Freeze();
            underside.Freeze();

            dc.PushOpacity(SilkStrength[b]);
            dc.DrawGeometry(_silkFill, null, fill);
            dc.DrawGeometry(null, _crestGlow, crest);
            dc.DrawGeometry(null, _crest, crest);
            dc.DrawGeometry(null, _underside, underside);
            dc.Pop();
        }
        dc.DrawRectangle(_sheen, null, new Rect(0, 0, w, h));
    }

    private void DrawAurora(DrawingContext dc, double w, double h, double t)
    {
        // Stars behind the curtains, only at night.
        if (_dark)
        {
            for (int i = 0; i < 70; i++)
            {
                var l = _lights[i];
                Glow(dc, _glow, l.U * w, l.V * 0.6 * h, 1.2 + l.Size * 1.8, 0.15 + 0.55 * Twinkle(l, t * 0.5));
            }
        }

        // A curtain glows most at its lower edge and fades out upwards. Stacking faint layers that all end at the
        // lower edge, but start lower and lower, gives that fade along the wavy edge (a gradient brush couldn't
        // follow the wave).
        const int layers = 10;
        int n = _points.Length;
        for (int c = 0; c < Curtains.Length; c++)
        {
            ComputeBand(Curtains[c], h, t, curtain: true);
            for (int k = 0; k < layers; k++)
            {
                // Separate geometries: overlapping figures in one geometry would be filled only once.
                double start = Math.Pow(k / (double)layers, 0.7);
                var g = new StreamGeometry();
                using (var ctx = g.Open())
                {
                    for (int j = 0; j < n; j++) _points[j] = new Point(w * j / (n - 1), _a[j] + _b[j] * start);
                    ctx.BeginFigure(_points[0], isFilled: true, isClosed: true);
                    ctx.PolyLineTo(Rest(_points), isStroked: false, isSmoothJoin: false);
                    for (int j = 0; j < n; j++) _points[j] = new Point(w * (n - 1 - j) / (n - 1), _a[n - 1 - j] + _b[n - 1 - j]);
                    ctx.PolyLineTo(_points, isStroked: false, isSmoothJoin: false);
                }
                g.Freeze();
                dc.DrawGeometry(_curtains[c], null, g);
            }
        }
    }

    /// <summary>Fills _a with the band's top edge and _b with its thickness, in pixels.</summary>
    private void ComputeBand(in Band b, double h, double t, bool curtain)
    {
        int n = _points.Length;
        for (int j = 0; j < n; j++)
        {
            double u = j / (double)(n - 1);
            double s1 = Math.Sin(Tau * b.F1 * u + b.S1 * t + b.Phase);
            // Curtains hang from the top, so their first wave only ever pushes them down.
            double first = curtain ? 0.5 + 0.5 * s1 : s1;
            _a[j] = (b.Y + b.A1 * first + b.A2 * Math.Sin(Tau * b.F2 * u - b.S2 * t + b.Phase * 1.3)) * h;
            _b[j] = (b.Thick + b.ThickA * Math.Sin(Tau * b.ThickF * u + b.ThickS * t + b.Phase)) * h;
        }
    }

    private void DrawParticles(DrawingContext dc, double w, double h, double t)
    {
        for (int i = 0; i < _lights.Length; i++)
        {
            var l = _lights[i];
            double v = Frac(l.V - l.Speed * 0.6 * t); // rising
            double x = (l.U + 0.03 * Math.Sin(l.Sway * t + l.Phase)) * w;
            double y = (v * 1.1 - 0.05) * h;
            double radius = 2 + l.Size * l.Size * 26;          // mostly small, a few big soft ones
            double alpha = (0.15 + 0.5 * Twinkle(l, t)) * (1 - 0.7 * l.Size);
            Glow(dc, i % 3 == 0 ? _tintGlow : _glow, x, y, radius, alpha * (_dark ? 1 : 1.3));
        }
    }

    // ---------------------------------------------------------------- helpers

    private static ArraySegment<Point> Rest(Point[] points) => new(points, 1, points.Length - 1);

    private static void Glow(DrawingContext dc, ImageSource? sprite, double x, double y, double radius, double alpha)
    {
        if (sprite is null || alpha <= 0.01) return;
        dc.PushOpacity(Math.Min(alpha, 1));
        dc.DrawImage(sprite, new Rect(x - radius, y - radius, radius * 2, radius * 2));
        dc.Pop();
    }

    private static double Twinkle(in Light l, double t)
    {
        double s = 0.5 + 0.5 * Math.Sin(l.Twinkle * t + l.Phase);
        return s * s;
    }

    private static double Frac(double x) => x - Math.Floor(x);

    private static Light[] CreateLights(int count)
    {
        var random = new Random(7); // the same sky every time
        return Enumerable.Range(0, count).Select(_ => new Light(
            U: random.NextDouble(),
            V: random.NextDouble(),
            Speed: 0.01 + random.NextDouble() * 0.03,
            Sway: 0.1 + random.NextDouble() * 0.3,
            Size: random.NextDouble(),
            Twinkle: 0.3 + random.NextDouble() * 1.2,
            Phase: random.NextDouble() * Tau)).ToArray();
    }

    private static T Freeze<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }

    private static Color WithAlpha(Color c, double alpha) => Color.FromArgb((byte)Math.Clamp(alpha * 255, 0, 255), c.R, c.G, c.B);

    internal static (double H, double S, double V) ToHsv(Color c)
    {
        double r = c.R / 255.0, g = c.G / 255.0, b = c.B / 255.0;
        double max = Math.Max(r, Math.Max(g, b)), min = Math.Min(r, Math.Min(g, b)), d = max - min;
        double h = d == 0 ? 0
            : max == r ? 60 * ((g - b) / d % 6)
            : max == g ? 60 * ((b - r) / d + 2)
            : 60 * ((r - g) / d + 4);
        if (h < 0) h += 360;
        return (h, max == 0 ? 0 : d / max, max);
    }

    internal static Color FromHsv(double h, double s, double v)
    {
        h = ((h % 360) + 360) % 360;
        s = Math.Clamp(s, 0, 1);
        v = Math.Clamp(v, 0, 1);
        double c = v * s, x = c * (1 - Math.Abs(h / 60 % 2 - 1)), m = v - c;
        var (r, g, b) = (h / 60) switch
        {
            < 1 => (c, x, 0d),
            < 2 => (x, c, 0d),
            < 3 => (0d, c, x),
            < 4 => (0d, x, c),
            < 5 => (x, 0d, c),
            _ => (c, 0d, x),
        };
        return Color.FromRgb((byte)Math.Round((r + m) * 255), (byte)Math.Round((g + m) * 255), (byte)Math.Round((b + m) * 255));
    }

    /// <summary>
    /// Whether a window can't be seen right now, so its background needn't move: a full-screen game, video or
    /// presentation is running, or the window you're using completely covers it.
    /// </summary>
    private static class WindowSight
    {
        private const int DwmwaExtendedFrameBounds = 9;
        private const uint GaRoot = 2;

        [StructLayout(LayoutKind.Sequential)]
        private struct Rect32
        {
            public int Left, Top, Right, Bottom;
        }

        [DllImport("user32.dll")]
        private static extern IntPtr GetForegroundWindow();

        [DllImport("user32.dll")]
        private static extern IntPtr GetAncestor(IntPtr hwnd, uint flags);

        [DllImport("user32.dll")]
        private static extern bool GetWindowRect(IntPtr hwnd, out Rect32 rect);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(IntPtr hwnd, StringBuilder name, int capacity);

        [DllImport("dwmapi.dll")]
        private static extern int DwmGetWindowAttribute(IntPtr hwnd, int attribute, out Rect32 value, int size);

        [DllImport("shell32.dll")]
        private static extern int SHQueryUserNotificationState(out int state);

        public static bool IsOutOfSight(Visual visual)
        {
            try
            {
                // 2 = a full-screen app, 3 = a full-screen Direct3D game, 4 = presentation mode.
                if (SHQueryUserNotificationState(out int state) == 0 && state is 2 or 3 or 4) return true;

                if (PresentationSource.FromVisual(visual) is not HwndSource source) return false;
                IntPtr own = GetAncestor(source.Handle, GaRoot);
                IntPtr front = GetForegroundWindow();
                // The desktop counts as "active" after clicking on it, but it's behind everything.
                if (front == IntPtr.Zero || front == own || IsDesktop(front)) return false;
                return Bounds(front) is { } f && Bounds(own) is { } o &&
                       f.Left <= o.Left && f.Top <= o.Top && f.Right >= o.Right && f.Bottom >= o.Bottom;
            }
            catch
            {
                return false; // when unsure, keep moving
            }
        }

        private static Rect32? Bounds(IntPtr hwnd)
        {
            // The visible frame, without the invisible resize borders Windows 10 and 11 put around windows.
            if (DwmGetWindowAttribute(hwnd, DwmwaExtendedFrameBounds, out var rect, Marshal.SizeOf<Rect32>()) == 0) return rect;
            return GetWindowRect(hwnd, out rect) ? rect : null;
        }

        private static bool IsDesktop(IntPtr hwnd)
        {
            var name = new StringBuilder(32);
            GetClassName(hwnd, name, name.Capacity);
            return name.ToString() is "Progman" or "WorkerW";
        }
    }
}
