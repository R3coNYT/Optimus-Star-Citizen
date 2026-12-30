using System.Globalization;
using System.Windows;
using System.Windows.Media;
using Optimus.Core.Game;

namespace Optimus.App.Views;

/// <summary>
/// Le vaisseau vu de dessus, nez en haut : sa coque, ses boucliers face par face, ce qui tourne.
///
/// <b>La coque prend une seule couleur, parce que le jeu ne donne qu'un seul chiffre.</b> Il ne dit
/// pas quelle aile est touchée ; noircir l'une d'elles serait l'inventer.
/// </summary>
public sealed class ShipFigureView : FrameworkElement
{
    public static readonly DependencyProperty ShipProperty = DependencyProperty.Register(
        nameof(Ship), typeof(ShipSnapshot), typeof(ShipFigureView),
        new FrameworkPropertyMetadata(
            null, FrameworkPropertyMetadataOptions.AffectsRender, (d, _) => ((ShipFigureView)d).Settle()));

    /// <summary>En dessous, les cases manqueraient de place : elles passent avant le dessin.</summary>
    private const double NarrowestPanel = 660;

    private FrameworkElement? _panel;

    public ShipFigureView()
    {
        Loaded += (_, _) =>
        {
            _panel = Parent as FrameworkElement;

            if (_panel is not null)
            {
                _panel.SizeChanged += OnPanelSized;
            }

            Settle();
        };

        Unloaded += (_, _) =>
        {
            if (_panel is not null)
            {
                _panel.SizeChanged -= OnPanelSized;
            }
        };

        Settle();
    }

    public ShipSnapshot? Ship
    {
        get => (ShipSnapshot?)GetValue(ShipProperty);
        set => SetValue(ShipProperty, value);
    }

    protected override void OnRender(DrawingContext drawingContext)
    {
        if (Ship is not { } ship)
        {
            return;
        }

        DrawingContext dc = drawingContext;
        ShipDrawing drawing = ShipDrawing.Of(ship.Shape);
        Point center = new(ActualWidth / 2, ActualHeight / 2);
        double reach = (ActualHeight / 2) - 6;
        double scale = reach * 0.66;

        Point At(ShapePoint p, int side = 1) => new(center.X + (p.X * side * scale), center.Y + (p.Y * scale));

        if (ship.LightsOn == true)
        {
            DrawBeam(dc, At(drawing.Outline[0]), scale);
        }

        bool powered = ship.Powerplants != false;
        int? health = ShipReadout.ToPercent(ship.Health);
        string hull = !powered ? "TextMuted" : health is int left ? ToneKey(ShipReadout.ToneOf(left)) : "Accent";

        foreach (int side in (int[])[-1, 1])
        {
            foreach (ShapePoint engine in drawing.Engines)
            {
                DrawEngine(dc, At(engine, side), scale, ship);
            }

            foreach (ShapePoint gun in drawing.Guns)
            {
                Point tip = At(gun, side);
                Pen barrel = new(Tone(State(ship.Weapons, ship.Alerts.Weapons)), 2.4);
                dc.DrawLine(barrel, tip, new Point(tip.X, tip.Y - (0.2 * scale)));
            }
        }

        Brush skin = Tone(hull);
        dc.DrawGeometry(Faded(skin, 0.2), new Pen(skin, 1.6) { LineJoin = PenLineJoin.Round }, Mirror(drawing.Outline, At));
        dc.DrawGeometry(
            Faded(Tone(powered ? "Accent" : "TextMuted"), 0.35),
            new Pen(Tone(powered ? "Accent" : "TextMuted"), 1),
            Mirror(drawing.Canopy, At));

        DrawGear(dc, drawing, At, ship.Gear);

        if (ship.DoorsOpen == true)
        {
            // Une porte ouverte se voit d'un coup d'œil : c'est ce qu'on oublie avant de décoller.
            Point door = At(new ShapePoint(0, 0.62));
            dc.DrawRectangle(null, new Pen(Tone("Warn"), 1.6), new Rect(door.X - 6, door.Y - 4, 12, 8));
        }

        if (health is int percent)
        {
            Write(dc, percent, hull, new Point(center.X, center.Y + (0.28 * scale)));
        }

        DrawShields(dc, center, reach, ship);
    }

    private void OnPanelSized(object sender, SizeChangedEventArgs e) => Settle();

    private void Settle() => Visibility =
        Ship is null || (_panel is { ActualWidth: > 0 and < NarrowestPanel }) ? Visibility.Collapsed : Visibility.Visible;

    private void DrawShields(DrawingContext dc, Point center, double reach, ShipSnapshot ship)
    {
        if (ship.Faces is not ShieldFaces faces)
        {
            return;
        }

        bool on = ship.ShieldGenerators != false;
        double radius = reach - 3;

        // Angles à la façon d'une horloge : zéro en haut, vers le nez, puis dans le sens des aiguilles.
        (float Level, double Middle, double Width)[] arcs = faces.Count switch
        {
            1 => [(faces.Front, 0, 359.9)],
            2 => [(faces.Front, 0, 172), (faces.Back, 180, 172)],
            _ => [(faces.Front, 0, 82), (faces.Right, 90, 82), (faces.Back, 180, 82), (faces.Left, 270, 82)],
        };

        foreach ((float level, double middle, double width) in arcs)
        {
            if (ShipReadout.ToPercent(level) is not int percent)
            {
                continue;
            }

            string tone = on ? ToneKey(ShipReadout.ToneOf(percent)) : "TextMuted";

            // Le fond dit « ici, il y a une face », même à zéro ; l'arc vif se raccourcit avec la charge.
            dc.DrawGeometry(null, new Pen(Tone("LineFaint"), 5), Arc(center, radius, middle - (width / 2), width));

            if (percent > 0)
            {
                double filled = width * percent / 100;
                dc.DrawGeometry(null, new Pen(Tone(tone), 5), Arc(center, radius, middle - (filled / 2), filled));
            }

            if (faces.Count > 1)
            {
                double angle = middle * Math.PI / 180;
                double inner = radius - 14;
                Write(dc, percent, tone, new Point(
                    center.X + (Math.Sin(angle) * (inner - 4)), center.Y - (Math.Cos(angle) * inner)));
            }
        }
    }

    private void DrawEngine(DrawingContext dc, Point at, double scale, ShipSnapshot ship)
    {
        Brush tone = Tone(State(ship.Engines, ship.Alerts.Thrusters));

        if (ship.Engines == true)
        {
            double length = 0.34 * scale;
            LinearGradientBrush flame = new(((SolidColorBrush)tone).Color, Colors.Transparent, 90);
            dc.DrawGeometry(flame, null, Shape([
                new Point(at.X - 5, at.Y), new Point(at.X + 5, at.Y), new Point(at.X, at.Y + length)]));
        }

        dc.DrawRectangle(tone, null, new Rect(at.X - 5, at.Y - 1.5, 10, 3.5));
    }

    private void DrawBeam(DrawingContext dc, Point nose, double scale)
    {
        Color light = ((SolidColorBrush)Tone("Accent")).Color;
        LinearGradientBrush beam = new(Color.FromArgb(0, light.R, light.G, light.B), Color.FromArgb(120, light.R, light.G, light.B), 90);
        double length = 0.42 * scale;

        dc.DrawGeometry(beam, null, Shape([
            new Point(nose.X - 2, nose.Y), new Point(nose.X + 2, nose.Y),
            new Point(nose.X + (0.3 * scale), nose.Y - length), new Point(nose.X - (0.3 * scale), nose.Y - length)]));
    }

    private void DrawGear(DrawingContext dc, ShipDrawing drawing, Func<ShapePoint, int, Point> at, Deployment gear)
    {
        string? tone = gear switch
        {
            Deployment.Deployed => "Accent",
            Deployment.Deploying or Deployment.Retracting => "Warn",
            _ => null,
        };

        if (tone is null || drawing.Gear.Count == 0)
        {
            return;
        }

        foreach (Point foot in drawing.Gear.SelectMany(g => (Point[])[at(g, -1), at(g, 1)]).Append(at(new ShapePoint(0, -0.3), 1)))
        {
            dc.DrawRoundedRectangle(Tone(tone), null, new Rect(foot.X - 2, foot.Y - 4, 4, 8), 1.5, 1.5);
        }
    }

    private void Write(DrawingContext dc, int percent, string tone, Point middle)
    {
        FormattedText text = new(
            string.Create(CultureInfo.InvariantCulture, $"{percent}"),
            CultureInfo.InvariantCulture,
            FlowDirection.LeftToRight,
            new Typeface((FontFamily)FindResource("Face"), FontStyles.Normal, FontWeights.SemiBold, FontStretches.Normal),
            11,
            Tone(tone),
            VisualTreeHelper.GetDpi(this).PixelsPerDip);

        dc.DrawText(text, new Point(middle.X - (text.Width / 2), middle.Y - (text.Height / 2)));
    }

    /// <summary>Une panne l'emporte sur « en marche » : c'est elle qu'il faut voir.</summary>
    private static string State(bool? on, ShipAlert alert) => alert switch
    {
        ShipAlert.Major => "Danger",
        ShipAlert.Minor => "Warn",
        _ => on == true ? "Accent" : "TextMuted",
    };

    private static string ToneKey(ReadoutTone tone) => tone switch
    {
        ReadoutTone.Nominal => "Ok",
        ReadoutTone.Attention => "Warn",
        ReadoutTone.Critical => "Danger",
        _ => "Accent",
    };

    private Brush Tone(string key) => (Brush)FindResource(key);

    private static Brush Faded(Brush brush, double opacity)
    {
        Brush faded = brush.Clone();
        faded.Opacity = Math.Min(1, opacity);
        return faded;
    }

    private static Geometry Mirror(IReadOnlyList<ShapePoint> half, Func<ShapePoint, int, Point> at) =>
        Shape([.. half.Select(p => at(p, 1)), .. half.Reverse().Select(p => at(p, -1))]);

    private static StreamGeometry Shape(IReadOnlyList<Point> points)
    {
        StreamGeometry shape = new();

        using (StreamGeometryContext g = shape.Open())
        {
            g.BeginFigure(points[0], isFilled: true, isClosed: true);
            g.PolyLineTo([.. points.Skip(1)], isStroked: true, isSmoothJoin: true);
        }

        return shape;
    }

    private static StreamGeometry Arc(Point center, double radius, double start, double width)
    {
        Point On(double degrees) => new(
            center.X + (Math.Sin(degrees * Math.PI / 180) * radius),
            center.Y - (Math.Cos(degrees * Math.PI / 180) * radius));

        StreamGeometry arc = new();

        using (StreamGeometryContext g = arc.Open())
        {
            g.BeginFigure(On(start), isFilled: false, isClosed: false);
            g.ArcTo(On(start + width), new Size(radius, radius), 0, width > 180, SweepDirection.Clockwise, true, true);
        }

        return arc;
    }
}
