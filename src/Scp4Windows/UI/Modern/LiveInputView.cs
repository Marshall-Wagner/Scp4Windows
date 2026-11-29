using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Scp4Windows.Controllers;

namespace Scp4Windows.UI.Modern;

/// <summary>
/// Draws the controller (a charcoal pad with a bold outline, a round plate behind the D-pad and the face buttons,
/// deep stick wells, shoulder buttons peeking out at the top) and lights up whatever is pressed: buttons, D-pad,
/// stick positions and how far each trigger is pulled. Pressed face buttons glow in their own colour, everything
/// else in the Windows accent colour. The DualShock 3 gets the classic wide DualShock shape; the DualShock 4 and
/// DualSense their own deeper one, with the big touchpad between the D-pad and the face buttons, right above the
/// sticks, and the PS button between the sticks. Drawn at a fixed design size; put it in a Viewbox to scale it.
/// </summary>
public sealed class LiveInputView : FrameworkElement
{
    private const double DesignWidth = 560;

    // How far the shoulder buttons stick out past the front edge: L1/R1 only a little, L2/R2 a little more
    // behind them.
    private const double BumperShows = 14, TriggerShows = 16;

    /// <summary>
    /// Where everything goes on one controller shape, in design units, for the left half (the right half mirrors
    /// it). The D-pad sits at DpadX, the face buttons at DesignWidth - DpadX. ShoulderBase is the front edge's
    /// height under the shoulder buttons.
    /// </summary>
    private sealed record Layout(
        Geometry Body, double Height, double ShoulderBase,
        double DpadX, double ClusterY, double PlateRadius,
        double ArmInner, double ArmOuter, double ArmHalf, // D-pad buttons: point, outer end and half width, from the D-pad's centre
        double FaceOffset, double FaceRadius,             // face buttons around their centre
        double StickX, double StickY, double WellRadius, double CapRadius, double StickTravel)
    {
        /// <summary>Where the drawing starts: just above the tips of L2/R2.</summary>
        public double Top => ShoulderBase - BumperShows - TriggerShows - 4;
    }

    /// <summary>The DualShock 3 (and 1 and 2): about twice as wide as it is deep, sticks low in the middle.</summary>
    private static readonly Layout ClassicLayout = new(
        Body: CreateBody(70,
        [
            (new(240, 70), new(215, 61), new(190, 60)),    // front edge, almost straight
            (new(165, 59), new(125, 57), new(96, 60)),     // above the D-pad
            (new(72, 62), new(58, 78), new(54, 100)),      // rounded front corner
            (new(50, 128), new(46, 160), new(46, 190)),    // side, close around the D-pad
            (new(46, 222), new(32, 246), new(36, 270)),    // handle's outer edge, going down and out
            (new(40, 302), new(58, 322), new(86, 322)),    // rounded end of the handle, further out than the D-pad
            (new(110, 322), new(130, 314), new(150, 304)), // handle's inner edge, slanting up and in
            (new(166, 296), new(180, 288), new(196, 288)), // into the back edge
            (new(220, 288), new(250, 288), new(280, 288)), // straight back edge, the same distance behind both sticks
        ]),
        Height: 330, ShoulderBase: 58,
        DpadX: 112, ClusterY: 156, PlateRadius: 52,
        ArmInner: 2.5, ArmOuter: 35, ArmHalf: 11,
        FaceOffset: 28, FaceRadius: 14,
        StickX: 226, StickY: 244, WellRadius: 36, CapRadius: 22, StickTravel: 12);

    /// <summary>
    /// The DualShock 4 and DualSense, in the real controller's proportions (about 1.7 times as wide as it is deep):
    /// a straight front edge, sides close around the D-pad and face buttons, handles splaying down and outwards,
    /// and a straight back edge just behind the sticks.
    /// </summary>
    private static readonly Layout ModernLayout = new(
        Body: CreateBody(64,
        [
            (new(220, 64), new(160, 64), new(120, 64)),    // straight front edge
            (new(92, 64), new(68, 70), new(60, 96)),       // rounded front corner
            (new(54, 116), new(54, 140), new(54, 165)),    // side, close around the D-pad
            (new(54, 200), new(38, 250), new(34, 290)),    // handle's outer edge, going down and out
            (new(30, 336), new(54, 360), new(84, 360)),    // rounded end of the handle
            (new(110, 360), new(128, 342), new(142, 316)), // handle's inner edge, slanting up and in
            (new(150, 290), new(158, 267), new(176, 267)), // round under the stick
            (new(210, 267), new(245, 267), new(280, 267)), // straight back edge, the same distance behind both sticks
        ]),
        Height: 370, ShoulderBase: 64,
        DpadX: 122, ClusterY: 140, PlateRadius: 50,
        ArmInner: 2.5, ArmOuter: 38, ArmHalf: 12.5,
        FaceOffset: 32, FaceRadius: 15,
        StickX: 204, StickY: 214, WellRadius: 39, CapRadius: 28, StickTravel: 13);

    // DualShock 4 / DualSense middle: the touchpad fills the space between the D-pad and the face buttons, from
    // the front edge down to just above the sticks. Share/Create and Options sit beside its front corners, with
    // their names printed above them, clear of the touchpad.
    private const double PadTop = 70, PadBottom = 156; // the touchpad's front and back edges
    private const double PadHalf = 88;                 // half its width
    private static readonly Geometry Touchpad = CreateTouchpad();
    private static readonly Rect ShareRect = new(163, 80, 10, 26);
    private static readonly Point PsCentreModern = new(280, 200);

    private static readonly Geometry ClassicSilhouette = CreateSilhouette(ClassicLayout, touchpad: false);
    private static readonly Geometry ModernSilhouette = CreateSilhouette(ModernLayout, touchpad: true);

    /// <summary>
    /// The controller's outline with its sticks, D-pad, face buttons (and touchpad) cut out: a small one-colour
    /// picture of the controller, as on its card in the controller list.
    /// </summary>
    internal static Geometry Silhouette(ControllerKind kind) =>
        kind == ControllerKind.DualShock3 ? ClassicSilhouette : ModernSilhouette;

    private static Geometry CreateSilhouette(Layout l, bool touchpad)
    {
        var holes = new GeometryGroup { FillRule = FillRule.Nonzero };
        foreach (double x in new[] { l.StickX, DesignWidth - l.StickX })
            holes.Children.Add(new EllipseGeometry(new Point(x, l.StickY), l.WellRadius * 0.8, l.WellRadius * 0.8));
        double arm = l.ArmOuter, half = l.ArmHalf;
        holes.Children.Add(new RectangleGeometry(new Rect(l.DpadX - arm, l.ClusterY - half, arm * 2, half * 2)));
        holes.Children.Add(new RectangleGeometry(new Rect(l.DpadX - half, l.ClusterY - arm, half * 2, arm * 2)));
        double faceX = DesignWidth - l.DpadX;
        foreach (var (dx, dy) in new[] { (0.0, -1.0), (1.0, 0.0), (0.0, 1.0), (-1.0, 0.0) })
            holes.Children.Add(new EllipseGeometry(new Point(faceX + dx * l.FaceOffset, l.ClusterY + dy * l.FaceOffset), l.FaceRadius, l.FaceRadius));
        if (touchpad) holes.Children.Add(Touchpad);

        var silhouette = new CombinedGeometry(GeometryCombineMode.Exclude, l.Body, holes).GetFlattenedPathGeometry();
        silhouette.Freeze();
        return silhouette;
    }

    private Typeface _labelFace = new(new FontFamily("Segoe UI"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);

    // The pad's own colours, the same in light and dark mode: it's a picture of a black controller.
    private static readonly Brush BodyFill = Frozen(new LinearGradientBrush(Color.FromRgb(0x5C, 0x5C, 0x5C), Color.FromRgb(0x3A, 0x3A, 0x3A), 90));
    private static readonly Pen BodyEdge = Frozen(new Pen(Solid(0x0E, 0x0E, 0x0E), 3) { LineJoin = PenLineJoin.Round });
    private static readonly Brush PlateFill = Solid(0x33, 0x33, 0x33);
    private static readonly Pen PlateEdge = Frozen(new Pen(Solid(0x20, 0x20, 0x20), 1.5));
    private static readonly Brush ButtonFill = Solid(0x4A, 0x4A, 0x4A);
    private static readonly Pen ButtonEdge = Frozen(new Pen(Solid(0x12, 0x12, 0x12), 1.5));
    private static readonly Brush Marking = Solid(0xAA, 0xAA, 0xAA);   // arrows and printed labels
    private static readonly Brush DarkPart = Solid(0x2A, 0x2A, 0x2A);  // touchpad, PS button, speaker holes
    private static readonly Brush WellFill = Solid(0x22, 0x22, 0x22);
    private static readonly Pen WellEdge = Frozen(new Pen(Solid(0x0E, 0x0E, 0x0E), 2));
    private static readonly Brush CapFill = Solid(0x6E, 0x6E, 0x6E);
    private static readonly Brush CapDish = Solid(0x61, 0x61, 0x61);
    private static readonly Pen CapRing = Frozen(new Pen(Solid(0x55, 0x55, 0x55), 3));
    private static readonly Pen Crosshair = Frozen(new Pen(Solid(0x38, 0x38, 0x38), 1));

    // Face button symbols in their traditional colours.
    private static readonly Color TriangleColour = Color.FromRgb(0x3F, 0xC4, 0xA6);
    private static readonly Color CircleColour = Color.FromRgb(0xE8, 0x4F, 0x5F);
    private static readonly Color CrossColour = Color.FromRgb(0x78, 0xA6, 0xE8);
    private static readonly Color SquareColour = Color.FromRgb(0xE3, 0x82, 0xB8);

    private enum Symbol { Triangle, Circle, Cross, Square }

    private PadState _state = PadState.Neutral;
    private ControllerKind _kind = ControllerKind.DualShock4;
    private Brush _accent = Brushes.DodgerBlue;
    private Brush _onAccent = Brushes.White;
    private double _dip = 1;

    private Layout Shape => _kind == ControllerKind.DualShock3 ? ClassicLayout : ModernLayout;

    /// <summary>
    /// An outline from the middle of the front edge (at <paramref name="frontY"/>) round the left half to the
    /// middle of the back edge, then the same mirrored and walked backwards for the right half.
    /// </summary>
    private static Geometry CreateBody(double frontY, (Point C1, Point C2, Point End)[] left)
    {
        var start = new Point(DesignWidth / 2, frontY);
        static Point Mirror(Point p) => new(DesignWidth - p.X, p.Y);

        var figure = new PathFigure { StartPoint = start, IsClosed = true, IsFilled = true };
        foreach (var (c1, c2, end) in left) figure.Segments.Add(new BezierSegment(c1, c2, end, true));
        for (int i = left.Length - 1; i >= 0; i--)
        {
            var from = i == 0 ? start : left[i - 1].End;
            figure.Segments.Add(new BezierSegment(Mirror(left[i].C2), Mirror(left[i].C1), Mirror(from), true));
        }
        var body = new PathGeometry([figure]);
        body.Freeze();
        return body;
    }

    /// <summary>
    /// The touchpad: the same width all the way down, with sides going straight up to the front edge and a back
    /// edge running flat across just above the sticks. Its back corners curve gently: the flat edge slopes slowly
    /// upwards into each side.
    /// </summary>
    private static Geometry CreateTouchpad()
    {
        const double front = 8;               // front corner size
        const double run = 30, rise = 24;     // back corners: how far along and how far up the curve goes
        const double k = 0.55;                // a quarter ellipse
        const double left = DesignWidth / 2 - PadHalf, right = DesignWidth / 2 + PadHalf;
        var g = new StreamGeometry();
        using (var c = g.Open())
        {
            c.BeginFigure(new Point(left + front, PadTop), isFilled: true, isClosed: true);
            c.LineTo(new Point(right - front, PadTop), true, true);
            c.QuadraticBezierTo(new Point(right, PadTop), new Point(right, PadTop + front), true, true);
            c.LineTo(new Point(right, PadBottom - rise), true, true); // straight down the side
            c.BezierTo(new Point(right, PadBottom - rise * (1 - k)), new Point(right - run * (1 - k), PadBottom),
                       new Point(right - run, PadBottom), true, true);
            c.LineTo(new Point(left + run, PadBottom), true, true); // flat across, above the sticks
            c.BezierTo(new Point(left + run * (1 - k), PadBottom), new Point(left, PadBottom - rise * (1 - k)),
                       new Point(left, PadBottom - rise), true, true);
            c.LineTo(new Point(left, PadTop + front), true, true);
            c.QuadraticBezierTo(new Point(left, PadTop), new Point(left + front, PadTop), true, true);
        }
        g.Freeze();
        return g;
    }

    public void Update(in PadState state, ControllerKind kind)
    {
        if (LooksTheSame(state, _state) && kind == _kind) return;
        bool reshape = (kind == ControllerKind.DualShock3) != (_kind == ControllerKind.DualShock3);
        _state = state;
        _kind = kind;
        if (reshape) InvalidateMeasure(); // the two shapes have different depths
        InvalidateVisual();
    }

    /// <summary>
    /// Sticks at rest jitter by a count or two, which would move the cap by a fraction of a pixel. Ignoring that
    /// saves redrawing (and with a background, re-compositing the window) 30 times a second for nothing.
    /// </summary>
    private static bool LooksTheSame(in PadState a, in PadState b) =>
        a.Buttons == b.Buttons &&
        Near(a.LX, b.LX, 2) && Near(a.LY, b.LY, 2) && Near(a.RX, b.RX, 2) && Near(a.RY, b.RY, 2) &&
        Near(a.L2, b.L2, 1) && Near(a.R2, b.R2, 1);

    private static bool Near(byte a, byte b, int tolerance) => Math.Abs(a - b) <= tolerance;

    protected override Size MeasureOverride(Size availableSize) => new(DesignWidth, Shape.Height - Shape.Top);

    protected override void OnRender(DrawingContext dc)
    {
        _accent = TryFindResource("AccentFillColorDefaultBrush") as Brush ?? Brushes.DodgerBlue;
        _onAccent = TryFindResource("TextOnAccentFillColorPrimaryBrush") as Brush ?? Brushes.White;
        _dip = VisualTreeHelper.GetDpi(this).PixelsPerDip;
        // Printed labels in the same font as the rest of the window.
        var font = System.Windows.Documents.TextElement.GetFontFamily(this);
        if (!Equals(_labelFace.FontFamily, font)) _labelFace = new Typeface(font, FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal);
        var s = _state;
        var l = Shape;
        double faceX = DesignWidth - l.DpadX;
        dc.PushTransform(new TranslateTransform(0, -l.Top)); // no empty space above the shoulder buttons

        // Shoulder buttons peek out from behind the top corners: L2/R2 at the back, L1/R1 in front of them. Both
        // reach well under the body, so only their tips show.
        double bumperTop = l.ShoulderBase - BumperShows, triggerTop = bumperTop - TriggerShows;
        Trigger(dc, new Rect(l.DpadX - 44, triggerTop, 88, 40), "L2", s.L2);
        Trigger(dc, new Rect(faceX - 44, triggerTop, 88, 40), "R2", s.R2);
        Bumper(dc, new Rect(l.DpadX - 48, bumperTop, 96, BumperShows + 18), "L1", s.Has(PadButtons.L1));
        Bumper(dc, new Rect(faceX - 48, bumperTop, 96, BumperShows + 18), "R1", s.Has(PadButtons.R1));

        dc.DrawGeometry(BodyFill, BodyEdge, l.Body);

        // Round plates under the D-pad and the face buttons.
        dc.DrawEllipse(PlateFill, PlateEdge, new Point(l.DpadX, l.ClusterY), l.PlateRadius, l.PlateRadius);
        dc.DrawEllipse(PlateFill, PlateEdge, new Point(faceX, l.ClusterY), l.PlateRadius, l.PlateRadius);

        // D-pad: four separate arrow buttons in a cross.
        DpadArm(dc, l, new Vector(0, -1), s.Has(PadButtons.DpadUp));
        DpadArm(dc, l, new Vector(0, 1), s.Has(PadButtons.DpadDown));
        DpadArm(dc, l, new Vector(-1, 0), s.Has(PadButtons.DpadLeft));
        DpadArm(dc, l, new Vector(1, 0), s.Has(PadButtons.DpadRight));

        // Face buttons.
        double o = l.FaceOffset, r = l.FaceRadius;
        FaceButton(dc, new Point(faceX, l.ClusterY - o), r, Symbol.Triangle, TriangleColour, s.Has(PadButtons.Triangle));
        FaceButton(dc, new Point(faceX + o, l.ClusterY), r, Symbol.Circle, CircleColour, s.Has(PadButtons.Circle));
        FaceButton(dc, new Point(faceX, l.ClusterY + o), r, Symbol.Cross, CrossColour, s.Has(PadButtons.Cross));
        FaceButton(dc, new Point(faceX - o, l.ClusterY), r, Symbol.Square, SquareColour, s.Has(PadButtons.Square));

        bool dualSense = _kind is ControllerKind.DualSense or ControllerKind.DualSenseEdge;
        Point psCentre;
        double psRadius;
        if (_kind == ControllerKind.DualShock3)
        {
            // Select and Start in the middle, the PS button between the sticks.
            bool select = s.Has(PadButtons.Share), start = s.Has(PadButtons.Options);
            dc.DrawRoundedRectangle(select ? _accent : DarkPart, ButtonEdge, new Rect(219, 150, 20, 10), 4, 4);
            dc.DrawGeometry(start ? _accent : DarkPart, ButtonEdge, Polygon(new(325, 148), new(339, 155), new(325, 162)));
            Label(dc, "SELECT", new Point(229, 175), 7.5, Marking);
            Label(dc, "START", new Point(331, 175), 7.5, Marking);
            psCentre = new Point(280, 200);
            psRadius = 12;
        }
        else
        {
            bool touch = s.Has(PadButtons.TouchClick);
            dc.DrawGeometry(touch ? _accent : DarkPart, PlateEdge, Touchpad);
            Label(dc, "Touchpad", new Point(DesignWidth / 2, (PadTop + PadBottom) / 2), 9, touch ? _onAccent : Marking);

            var options = new Rect(DesignWidth - ShareRect.Right, ShareRect.Y, ShareRect.Width, ShareRect.Height);
            dc.DrawRoundedRectangle(s.Has(PadButtons.Share) ? _accent : DarkPart, ButtonEdge, ShareRect, 5, 5);
            dc.DrawRoundedRectangle(s.Has(PadButtons.Options) ? _accent : DarkPart, ButtonEdge, options, 5, 5);
            Label(dc, dualSense ? "CREATE" : "SHARE", new Point(ShareRect.X + ShareRect.Width / 2, ShareRect.Y - 8), 7, Marking);
            Label(dc, "OPTIONS", new Point(options.X + options.Width / 2, options.Y - 8), 7, Marking);

            psCentre = PsCentreModern;
            psRadius = 15;
            if (dualSense)
            {
                // Microphone mute, just below the PS button.
                dc.DrawRoundedRectangle(s.Has(PadButtons.Mute) ? _accent : DarkPart, ButtonEdge,
                    new Rect(psCentre.X - 11, psCentre.Y + 22, 22, 7), 3.5, 3.5);
            }
            else
            {
                // The DualShock 4's speaker: a small grid of holes below the PS button.
                for (int row = 0; row < 3; row++)
                    for (int col = 0; col < 7; col++)
                        dc.DrawEllipse(DarkPart, null, new Point(psCentre.X - 15 + col * 5, psCentre.Y + 26 + row * 5), 1.3, 1.3);
            }
        }

        bool ps = s.Has(PadButtons.PS);
        dc.DrawEllipse(ps ? _accent : DarkPart, ButtonEdge, psCentre, psRadius, psRadius);
        PlayStationLogo(dc, psCentre, psRadius, ps ? _onAccent : Marking);

        Stick(dc, l, new Point(l.StickX, l.StickY), s.LX, s.LY, s.Has(PadButtons.L3), "L3");
        Stick(dc, l, new Point(DesignWidth - l.StickX, l.StickY), s.RX, s.RY, s.Has(PadButtons.R3), "R3");
        dc.Pop();
    }

    // ---------------------------------------------------------------- parts

    /// <summary>An analogue trigger: fills up as it's pulled and shows how far.</summary>
    private void Trigger(DrawingContext dc, Rect r, string label, byte value)
    {
        dc.DrawRoundedRectangle(ButtonFill, ButtonEdge, r, 7, 7);
        double fraction = value / 255.0;
        if (value > 0)
        {
            dc.PushClip(new RectangleGeometry(r, 7, 7));
            dc.DrawRectangle(_accent, null, new Rect(r.X, r.Y, r.Width * fraction, r.Height));
            dc.Pop();
        }
        // Only the tip shows above the bumper in front; centre the label in it.
        Label(dc, value > 0 ? $"{label} {value * 100 / 255}%" : label, new Point(r.X + r.Width / 2, r.Y + TriggerShows / 2 + 0.5), 8.5,
              fraction > 0.5 ? _onAccent : Marking);
    }

    private void Bumper(DrawingContext dc, Rect r, string label, bool pressed)
    {
        dc.DrawRoundedRectangle(pressed ? _accent : ButtonFill, ButtonEdge, r, 7, 7);
        // The body covers the rest; centre the label in what shows.
        Label(dc, label, new Point(r.X + r.Width / 2, r.Y + BumperShows / 2 + 0.5), 8.5, pressed ? _onAccent : Marking);
    }

    /// <summary>
    /// One D-pad button, pointing along <paramref name="dir"/> from the D-pad's centre, as on a DualShock: a
    /// rectangle on the outside that comes to a point towards the middle, where the four buttons' points meet with
    /// thin diagonal gaps between them.
    /// </summary>
    private void DpadArm(DrawingContext dc, Layout l, Vector dir, bool pressed)
    {
        var centre = new Point(l.DpadX, l.ClusterY);
        var perp = new Vector(-dir.Y, dir.X);
        double half = l.ArmHalf, outer = l.ArmOuter, point = l.ArmInner;
        double square = point + half; // where the 45° edges down to the point begin
        const double corner = 3;      // rounding of the outer corners
        Point At(double along, double across) => centre + dir * along + perp * across;

        var shape = new StreamGeometry();
        using (var c = shape.Open())
        {
            c.BeginFigure(At(point, 0), isFilled: true, isClosed: true);
            c.LineTo(At(square, half), true, true);
            c.LineTo(At(outer - corner, half), true, true);
            c.QuadraticBezierTo(At(outer, half), At(outer, half - corner), true, true);
            c.LineTo(At(outer, -half + corner), true, true);
            c.QuadraticBezierTo(At(outer, -half), At(outer - corner, -half), true, true);
            c.LineTo(At(square, -half), true, true);
        }
        shape.Freeze();
        dc.DrawGeometry(pressed ? _accent : ButtonFill, ButtonEdge, shape);

        // The arrow, on the rectangular part.
        double length = outer - square;
        var tip = At(square + length * 0.72, 0);
        var baseMid = At(square + length * 0.30, 0);
        double width = half * 0.45;
        dc.DrawGeometry(pressed ? _onAccent : Marking, null, Polygon(tip, baseMid + perp * width, baseMid - perp * width));
    }

    private static void FaceButton(DrawingContext dc, Point c, double radius, Symbol symbol, Color colour, bool pressed)
    {
        // A pressed button lights up in its own colour, with the symbol in white.
        dc.DrawEllipse(pressed ? new SolidColorBrush(colour) : ButtonFill, ButtonEdge, c, radius, radius);
        double k = radius / 14; // the symbols were drawn for a 14 px button
        var pen = new Pen(pressed ? Brushes.White : new SolidColorBrush(colour), 2.2 * k) { LineJoin = PenLineJoin.Round };
        switch (symbol)
        {
            case Symbol.Triangle:
                dc.DrawGeometry(null, pen, Polygon(new(c.X, c.Y - 7 * k), new(c.X + 7 * k, c.Y + 5 * k), new(c.X - 7 * k, c.Y + 5 * k)));
                break;
            case Symbol.Circle:
                dc.DrawEllipse(null, pen, c, 6.5 * k, 6.5 * k);
                break;
            case Symbol.Cross:
                dc.DrawLine(pen, new Point(c.X - 5.5 * k, c.Y - 5.5 * k), new Point(c.X + 5.5 * k, c.Y + 5.5 * k));
                dc.DrawLine(pen, new Point(c.X + 5.5 * k, c.Y - 5.5 * k), new Point(c.X - 5.5 * k, c.Y + 5.5 * k));
                break;
            case Symbol.Square:
                dc.DrawRectangle(null, pen, new Rect(c.X - 5.5 * k, c.Y - 5.5 * k, 11 * k, 11 * k));
                break;
        }
    }

    // The PlayStation logo on the PS button, as on the DualShock 3 and later, in one colour like on the button:
    // a tall P standing upright, with an open slot between its stem and its bowl, in front of a wide S lying flat
    // on the ground behind it. Traced in a 1600x1100 box (centre about 800, 555) and scaled to the button.

    /// <summary>The P: stem, slanted foot, bowl, and the slot down the inside of the bowl.</summary>
    private static readonly Geometry LogoP = Frozen(Geometry.Parse(
        "M 633,37 L 910,108 C 1100,160 1200,260 1200,410 C 1200,560 1150,650 1030,650 C 990,650 960,642 938,635 " +
        "L 938,258 C 938,232 915,222 895,222 C 872,222 853,232 853,252 L 853,1072 L 633,1000 Z"));

    /// <summary>
    /// The S: its outline (the part behind the P's stem only has to stay hidden by the stem), minus the two slots
    /// that open into its bends.
    /// </summary>
    private static readonly Geometry LogoS = Frozen(Geometry.Parse(
        "F0 " +
        "M 228,745 L 633,607 L 853,733 C 960,695 1060,670 1160,672 C 1350,680 1470,720 1480,795 " +
        "C 1485,840 1420,875 1365,892 L 853,1072 L 633,937 C 560,962 460,968 380,960 C 280,950 120,925 117,860 " +
        "C 115,800 165,765 228,745 Z " +
        "M 633,728 L 365,823 C 330,838 340,872 395,883 C 410,885 425,880 425,880 L 633,810 Z " +
        "M 853,860 L 1160,755 C 1220,742 1285,745 1282,768 C 1278,790 1240,803 1225,808 L 853,933 Z"));

    private static void PlayStationLogo(DrawingContext dc, Point centre, double buttonRadius, Brush brush)
    {
        double scale = buttonRadius * 0.00117; // about 1.6 button radii wide, clear of the rim
        dc.PushTransform(new MatrixTransform(scale, 0, 0, scale, centre.X - 800 * scale, centre.Y - 555 * scale));
        dc.DrawGeometry(brush, null, LogoS);
        dc.DrawGeometry(brush, null, LogoP);
        dc.Pop();
    }

    /// <summary>
    /// A stick well with the cap moved to where the stick points. The cap carries the stick's button name (L3/R3)
    /// as a hint that pressing the stick in is a button too; pressing it lights the cap.
    /// </summary>
    private void Stick(DrawingContext dc, Layout l, Point c, byte rawX, byte rawY, bool clicked, string label)
    {
        double well = l.WellRadius, capRadius = l.CapRadius;
        dc.DrawEllipse(WellFill, WellEdge, c, well, well);
        dc.DrawLine(Crosshair, new Point(c.X - well + 5, c.Y), new Point(c.X + well - 5, c.Y));
        dc.DrawLine(Crosshair, new Point(c.X, c.Y - well + 5), new Point(c.X, c.Y + well - 5));

        // 0..255 with 128 at rest; PlayStation Y grows downwards, which is also the screen direction.
        double x = Math.Clamp((rawX - 127.5) / 127.5, -1, 1);
        double y = Math.Clamp((rawY - 127.5) / 127.5, -1, 1);
        double length = Math.Sqrt(x * x + y * y);
        if (length > 1)
        {
            x /= length;
            y /= length;
        }
        var cap = new Point(c.X + x * l.StickTravel, c.Y + y * l.StickTravel);
        dc.DrawEllipse(clicked ? _accent : CapFill, CapRing, cap, capRadius, capRadius);
        if (!clicked) dc.DrawEllipse(CapDish, null, cap, capRadius * 0.64, capRadius * 0.64); // the dished top
        Label(dc, label, cap, capRadius * 0.4, clicked ? _onAccent : Marking);
    }

    // ---------------------------------------------------------------- helpers

    private static Geometry Polygon(params Point[] points)
    {
        var g = new StreamGeometry();
        using (var ctx = g.Open())
        {
            ctx.BeginFigure(points[0], isFilled: true, isClosed: true);
            ctx.PolyLineTo(points[1..], isStroked: true, isSmoothJoin: true);
        }
        g.Freeze();
        return g;
    }

    private void Label(DrawingContext dc, string text, Point center, double size, Brush brush)
    {
        var ft = new FormattedText(text, CultureInfo.CurrentUICulture, FlowDirection.LeftToRight, _labelFace, size, brush, _dip);
        dc.DrawText(ft, new Point(center.X - ft.Width / 2, center.Y - ft.Height / 2));
    }

    private static SolidColorBrush Solid(byte r, byte g, byte b) => Frozen(new SolidColorBrush(Color.FromRgb(r, g, b)));

    private static T Frozen<T>(T freezable) where T : Freezable
    {
        freezable.Freeze();
        return freezable;
    }
}
