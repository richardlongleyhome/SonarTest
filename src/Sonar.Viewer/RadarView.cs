using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Sonar.Core;
using Sonar.Core.Tracking;

namespace Sonar.Viewer;

/// <summary>Everything needed to draw one scenario. Tracks have one entry per second.</summary>
public sealed class Scene
{
    public Scene(Scenario scenario)
    {
        Scenario = scenario;
        Submarine = scenario.SubmarineTrack();
        Ship = scenario.ShipTrack();
        MaxRange = FarthestRange();
        ShipSailed = Sailed.Along(Ship.Length, i => (Ship[i].X, Ship[i].Y));
        FitTo(null);
    }

    /// <summary>A preview of tracks still being drawn up. The ship is left out until it has been placed.</summary>
    public Scene(VesselPlan submarine, VesselPlan? ship, int duration)
    {
        Submarine = VesselSimulator.Run(submarine, duration);
        Ship = ship is null ? [] : VesselSimulator.Run(ship, duration);
        MaxRange = FarthestRange();
        ShipSailed = [];
        Changes = [.. submarine.Orders.Select(o => (Submarine[(int)o.Time], (int)o.Time)), .. ship?.Orders.Select(o => (Ship[(int)o.Time], (int)o.Time)) ?? []];
        FitTo(null);
    }

    private double FarthestRange() => Submarine.Zip(Ship, (a, b) => Units.Distance(a.X, a.Y, b.X, b.Y)).DefaultIfEmpty(0).Max();

    /// <summary>Sizes the fixed view to hold both real tracks and the estimate, ignoring any of it that is wildly far away.</summary>
    public void FitTo(EstimatedTrack? estimate)
    {
        List<(double X, double Y)> points = Submarine.Concat(Ship).Select(s => (s.X, s.Y)).ToList();
        Fit();
        if (estimate is null) return;
        double limit = Radius * 2;
        points.AddRange(estimate.X.Zip(estimate.Y).Where(p => Units.Distance(CentreX, CentreY, p.First, p.Second) < limit));
        Fit();

        void Fit()
        {
            CentreX = (points.Min(p => p.X) + points.Max(p => p.X)) / 2;
            CentreY = (points.Min(p => p.Y) + points.Max(p => p.Y)) / 2;
            Radius = points.Max(p => Units.Distance(CentreX, CentreY, p.X, p.Y)) * 1.15 + 100;
        }
    }

    /// <summary>Null for a preview.</summary>
    public Scenario? Scenario { get; }
    /// <summary>Where each change starts, to label on a preview.</summary>
    public IReadOnlyList<(VesselState At, int Time)> Changes { get; } = [];
    public VesselState[] Submarine { get; }
    /// <summary>Empty in a preview until the ship has been placed.</summary>
    public VesselState[] Ship { get; }
    /// <summary>Metres the real ship has sailed by each second.</summary>
    public double[] ShipSailed { get; }
    public double MaxRange { get; }
    public double CentreX { get; private set; }
    public double CentreY { get; private set; }
    public double Radius { get; private set; }
}

/// <summary>An estimated track worked out second by second, ready to draw.</summary>
public sealed class EstimatedTrack
{
    public EstimatedTrack(TrackEstimate estimate, int time, int duration)
    {
        Estimate = estimate;
        Time = time;
        X = new double[duration + 1];
        Y = new double[duration + 1];
        estimate.Motion.Positions(Enumerable.Range(0, duration + 1).Select(t => (double)t).ToArray(), X, Y);
        Distance = Sailed.Along(X.Length, i => (X[i], Y[i]));
    }

    public TrackEstimate Estimate { get; }
    /// <summary>When the last bearing used was heard.</summary>
    public int Time { get; }
    public double[] X { get; }
    public double[] Y { get; }
    /// <summary>Metres sailed by each second.</summary>
    public double[] Distance { get; }
}

internal static class Sailed
{
    /// <summary>Running total of the distance along a track.</summary>
    public static double[] Along(int count, Func<int, (double X, double Y)> at)
    {
        var total = new double[count];
        for (int i = 1; i < count; i++)
        {
            var (x0, y0) = at(i - 1);
            var (x1, y1) = at(i);
            total[i] = total[i - 1] + Units.Distance(x0, y0, x1, y1);
        }
        return total;
    }
}

/// <summary>The radar-style scope, north up.</summary>
public sealed class RadarView : FrameworkElement
{
    private const int TrackStep = 5, BearingLines = 12;
    private static readonly Brush Background = Frozen(0x06, 0x14, 0x0D), Rim = Frozen(0x2F, 0x6B, 0x47),
        Submarine = Frozen(0x5C, 0xC8, 0xFF), Actual = Frozen(0x5B, 0xE3, 0x7D), Estimate = Frozen(0xFF, 0xB8, 0x4D),
        Text = Frozen(0xA9, 0xC9, 0xB5), Band = Frozen(0xFF, 0xB8, 0x4D, 0x38);
    private static readonly Pen RimPen = Line(Rim, 1.5), GridPen = Line(Frozen(0x28, 0x58, 0x3D), 1),
        SubmarinePen = Line(Submarine, 2), ActualPen = Line(Actual, 2), EstimatePen = Line(Estimate, 2, 5, 3), BandPen = Line(Estimate, 1),
        RivalPen = Line(Estimate, 2, 1, 2);

    private Scene? _scene;
    private EstimatedTrack? _estimate;
    private double _time;

    public bool FollowSubmarine { get; set; }
    public bool ShowActual { get; set; } = true;
    public bool ShowBearings { get; set; } = true;

    public void Show(Scene? scene, EstimatedTrack? estimate, double time)
    {
        _scene = scene;
        _estimate = estimate;
        _time = time;
        InvalidateVisual();
    }

    protected override void OnRender(DrawingContext dc)
    {
        double size = Math.Min(ActualWidth, ActualHeight) / 2 - 26;
        if (size < 40) return;
        var middle = new Point(ActualWidth / 2, ActualHeight / 2);
        dc.DrawEllipse(Background, RimPen, middle, size, size);
        DrawCompass(dc, middle, size);
        if (_scene is null) return;

        int now = Math.Clamp((int)_time, 0, _scene.Submarine.Length - 1);
        VesselState sub = _scene.Submarine[now];
        bool showShip = ShowActual && _scene.Ship.Length > 0;
        double radius = FollowSubmarine ? _scene.MaxRange * 1.15 : _scene.Radius;
        double originX = FollowSubmarine ? sub.X : _scene.CentreX, originY = FollowSubmarine ? sub.Y : _scene.CentreY;
        double scale = size / radius;
        Point At(double x, double y) => new(middle.X + (x - originX) * scale, middle.Y - (y - originY) * scale);

        dc.PushClip(new EllipseGeometry(middle, size, size));
        Point subPoint = At(sub.X, sub.Y);
        DrawRangeRings(dc, subPoint, radius, scale);
        if (ShowBearings && _scene.Scenario is not null) DrawBearings(dc, At, now, radius * 3);
        if (_estimate is not null) DrawUncertainty(dc, At, sub, now);

        DrawTrack(dc, SubmarinePen, now, i => At(_scene.Submarine[i].X, _scene.Submarine[i].Y));
        if (showShip) DrawTrack(dc, ActualPen, now, i => At(_scene.Ship[i].X, _scene.Ship[i].Y));
        if (_estimate is not null)
        {
            DrawTrack(dc, EstimatePen, now, i => At(_estimate.X[i], _estimate.Y[i]));
            Point p = At(_estimate.X[now], _estimate.Y[now]);
            dc.DrawGeometry(null, EstimatePen, Shape(p, 8, 0, 90, 180, 270)); // diamond
            if (_estimate.Estimate is { IsDirectionCertain: false, RivalCourse: { } rival })
            {
                Point tip = Polar(p, 48, rival);
                dc.DrawLine(RivalPen, Polar(p, 10, rival), tip);
                dc.DrawLine(BandPen, tip, Polar(tip, 10, rival + 150));
                dc.DrawLine(BandPen, tip, Polar(tip, 10, rival - 150));
            }
        }
        if (showShip) dc.DrawEllipse(Actual, null, At(_scene.Ship[now].X, _scene.Ship[now].Y), 5, 5);
        foreach (var (change, when) in _scene.Changes)
        {
            Point p = At(change.X, change.Y);
            dc.DrawEllipse(Text, null, p, 3, 3);
            dc.DrawText(Label(CustomScenario.Clock(when)), new Point(p.X + 6, p.Y - 16));
        }
        dc.DrawGeometry(Submarine, null, Shape(subPoint, 9, sub.Heading, sub.Heading + 140, sub.Heading + 220)); // points along its course
        dc.Pop();
    }

    private void DrawCompass(DrawingContext dc, Point middle, double size)
    {
        for (int bearing = 0; bearing < 360; bearing += 10)
        {
            bool major = bearing % 30 == 0;
            dc.DrawLine(RimPen, Polar(middle, size, bearing), Polar(middle, size - (major ? 9 : 4), bearing));
            if (!major) continue;
            FormattedText label = Label(bearing.ToString("000"));
            Point p = Polar(middle, size + 14, bearing);
            dc.DrawText(label, new Point(p.X - label.Width / 2, p.Y - label.Height / 2));
        }
    }

    private void DrawRangeRings(DrawingContext dc, Point centre, double radius, double scale)
    {
        double spacing = new double[] { 1_000, 2_000, 5_000, 10_000, 20_000 }.FirstOrDefault(s => radius / s <= 5, 50_000);
        for (double range = spacing; range < radius * 2; range += spacing)
        {
            dc.DrawEllipse(null, GridPen, centre, range * scale, range * scale);
            dc.DrawText(Label($"{range / 1000:0} km"), new Point(centre.X + 4, centre.Y - range * scale));
        }
    }

    private void DrawBearings(DrawingContext dc, Func<double, double, Point> at, int now, double length)
    {
        Scenario s = _scene!.Scenario!;
        int latest = Math.Min(now / s.ReadingIntervalSeconds, s.MeasuredBearings.Length - 1);
        for (int i = Math.Max(0, latest - BearingLines + 1); i <= latest; i++)
        {
            if (!s.CanHear(i * s.ReadingIntervalSeconds)) continue;
            VesselState from = _scene.Submarine[i * s.ReadingIntervalSeconds];
            double b = Units.ToRadians(s.MeasuredBearings[i]);
            dc.PushOpacity(.08 + .5 * (i - latest + BearingLines) / BearingLines);
            dc.DrawLine(RimPen, at(from.X, from.Y), at(from.X + length * Math.Sin(b), from.Y + length * Math.Cos(b)));
            dc.Pop();
        }
    }

    /// <summary>Shades where the tracker thinks the ship is: its range interval, moved on from when it was calculated.</summary>
    private void DrawUncertainty(DrawingContext dc, Func<double, double, Point> at, VesselState sub, int now)
    {
        double range = Units.Distance(sub.X, sub.Y, _estimate!.X[now], _estimate.Y[now]);
        double bearing = Units.Bearing(sub.X, sub.Y, _estimate.X[now], _estimate.Y[now]);
        double low = range * _estimate.Estimate.RangeLow / _estimate.Estimate.FinalRange;
        double high = range * _estimate.Estimate.RangeHigh / _estimate.Estimate.FinalRange;
        double spread = Math.Max(2, 2 * _scene!.Scenario!.BearingSigma);

        Point Edge(double r, double offset)
        {
            double b = Units.ToRadians(bearing + offset);
            return at(sub.X + r * Math.Sin(b), sub.Y + r * Math.Cos(b));
        }
        IEnumerable<double> offsets = Enumerable.Range(-4, 9).Select(i => i * spread / 4);
        Point[] points = [.. offsets.Select(o => Edge(low, o)), .. offsets.Reverse().Select(o => Edge(high, o))];
        dc.DrawGeometry(Band, BandPen, Polygon(points));
    }

    private static void DrawTrack(DrawingContext dc, Pen pen, int now, Func<int, Point> at)
    {
        if (now == 0) return;
        var g = new StreamGeometry();
        using (StreamGeometryContext c = g.Open())
        {
            c.BeginFigure(at(0), false, false);
            for (int i = TrackStep; i < now; i += TrackStep) c.LineTo(at(i), true, true);
            c.LineTo(at(now), true, true);
        }
        g.Freeze();
        dc.DrawGeometry(null, pen, g);
    }

    private static Geometry Shape(Point centre, double size, params double[] angles) =>
        Polygon(angles.Select(a => Polar(centre, size, a)).ToArray());

    private static Geometry Polygon(Point[] points)
    {
        var g = new StreamGeometry();
        using (StreamGeometryContext c = g.Open())
        {
            c.BeginFigure(points[0], true, true);
            c.PolyLineTo(points[1..], true, true);
        }
        g.Freeze();
        return g;
    }

    private static Point Polar(Point centre, double distance, double bearing) => new(
        centre.X + distance * Math.Sin(Units.ToRadians(bearing)), centre.Y - distance * Math.Cos(Units.ToRadians(bearing)));

    private FormattedText Label(string text) => new(text, CultureInfo.CurrentCulture, FlowDirection.LeftToRight,
        new Typeface("Segoe UI"), 12, Text, VisualTreeHelper.GetDpi(this).PixelsPerDip);

    private static SolidColorBrush Frozen(byte r, byte g, byte b, byte a = 255)
    {
        var brush = new SolidColorBrush(Color.FromArgb(a, r, g, b));
        brush.Freeze();
        return brush;
    }

    private static Pen Line(Brush brush, double width, params double[] dashes)
    {
        var pen = new Pen(brush, width) { LineJoin = PenLineJoin.Round };
        if (dashes.Length > 0) pen.DashStyle = new DashStyle(dashes, 0);
        pen.Freeze();
        return pen;
    }
}
