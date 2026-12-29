using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Media.Media3D;
using Optimus.Core.StarMap;

namespace Optimus.App.Views;

/// <summary>
/// La carte en trois dimensions.
///
/// Trois couches : la lueur derrière, les sphères au milieu, les marques et les noms devant. Les
/// astres sont dessinés ici, à partir d'une teinte : aucune image du jeu.
///
/// <b>Rien ne bouge tout seul.</b> La vue ne se redessine qu'à un geste du pilote ou quand la scène
/// change : Optimus tourne à côté d'un jeu qui a besoin de la carte graphique.
/// </summary>
public sealed class StarMapView : Grid
{
    public static readonly DependencyProperty SceneProperty = DependencyProperty.Register(
        nameof(Scene), typeof(MapScene), typeof(StarMapView),
        new PropertyMetadata(null, (d, e) => ((StarMapView)d).OnScene((MapScene?)e.OldValue)));

    public static readonly DependencyProperty SelectedProperty = DependencyProperty.Register(
        nameof(Selected), typeof(MapSpot), typeof(StarMapView),
        new FrameworkPropertyMetadata(
            null,
            FrameworkPropertyMetadataOptions.BindsTwoWayByDefault,
            (d, _) => ((StarMapView)d).OnSelected()));

    public static readonly DependencyProperty HereProperty = DependencyProperty.Register(
        nameof(Here), typeof(MapSpot), typeof(StarMapView), new PropertyMetadata(null, Redraw));

    public static readonly DependencyProperty DestinationProperty = DependencyProperty.Register(
        nameof(Destination), typeof(MapSpot), typeof(StarMapView), new PropertyMetadata(null, Redraw));

    public static readonly DependencyProperty HereTextProperty = DependencyProperty.Register(
        nameof(HereText), typeof(string), typeof(StarMapView), new PropertyMetadata(string.Empty, Redraw));

    private const double MarkSize = 3.5;
    private const double ClickReach = 14;

    private static readonly MeshGeometry3D Ball = MakeBall();
    private static readonly Dictionary<string, ImageBrush> Skins = [];

    private readonly Orbit _orbit = new();
    private readonly Layer _back;
    private readonly Layer _front;
    private readonly Viewport3D _space = new() { IsHitTestVisible = false, ClipToBounds = true };
    private readonly PerspectiveCamera _camera = new() { FieldOfView = Orbit.FieldOfView, NearPlaneDistance = 0.02 };
    private readonly Dictionary<(string Text, string Tone, bool Strong), FormattedText> _texts = [];

    private Point? _dragFrom;
    private Point _pressedAt;
    private bool _dragged;
    private bool _clicking;
    private MapMark? _hovered;

    public StarMapView()
    {
        Background = Brushes.Transparent;
        ClipToBounds = true;
        Focusable = true;
        _back = new Layer(DrawBack);
        _front = new Layer(DrawFront);
        _space.Camera = _camera;
        Children.Add(_back);
        Children.Add(_space);
        Children.Add(_front);
        SizeChanged += (_, e) =>
        {
            // La scène arrive avant que l'onglet ait une taille : le vrai cadrage se fait ici.
            if (e.PreviousSize.Width < 1)
            {
                Reframe();
                TurnToSelected();
            }

            Refresh();
        };
    }

    /// <summary>Double-clic sur un astre : le pilote veut le voir de près. <c>null</c> : revenir en arrière.</summary>
    public event EventHandler<MapSpot?>? Opened;

    public MapScene? Scene
    {
        get => (MapScene?)GetValue(SceneProperty);
        set => SetValue(SceneProperty, value);
    }

    public MapSpot? Selected
    {
        get => (MapSpot?)GetValue(SelectedProperty);
        set => SetValue(SelectedProperty, value);
    }

    /// <summary>Où est le joueur, si le jeu le dit.</summary>
    public MapSpot? Here
    {
        get => (MapSpot?)GetValue(HereProperty);
        set => SetValue(HereProperty, value);
    }

    /// <summary>Où mène le saut en cours.</summary>
    public MapSpot? Destination
    {
        get => (MapSpot?)GetValue(DestinationProperty);
        set => SetValue(DestinationProperty, value);
    }

    /// <summary>Ce qu'on écrit à côté du joueur, dans sa langue.</summary>
    public string HereText
    {
        get => (string)GetValue(HereTextProperty);
        set => SetValue(HereTextProperty, value);
    }

    protected override void OnMouseDown(MouseButtonEventArgs e)
    {
        base.OnMouseDown(e);
        Focus();

        if (e.ChangedButton == MouseButton.Left && e.ClickCount == 2)
        {
            Opened?.Invoke(this, Under(e.GetPosition(this))?.Spot);
            _dragFrom = null;
            return;
        }

        if (e.ChangedButton is MouseButton.Left or MouseButton.Right && _dragFrom is null)
        {
            _dragFrom = _pressedAt = e.GetPosition(this);
            _dragged = false;
            CaptureMouse();
        }
    }

    protected override void OnMouseMove(MouseEventArgs e)
    {
        base.OnMouseMove(e);
        Point at = e.GetPosition(this);

        if (_dragFrom is not Point from)
        {
            MapMark? under = Under(at);

            if (under != _hovered)
            {
                _hovered = under;
                Cursor = under is null ? null : Cursors.Hand;
                _front.InvalidateVisual();
            }

            return;
        }

        // Une main qui tremble de deux pixels clique, elle ne tourne pas la carte.
        if (!_dragged && (at - _pressedAt).Length < 4)
        {
            return;
        }

        _dragged = true;
        Vector move = at - from;
        _dragFrom = at;

        if (e.RightButton == MouseButtonState.Pressed)
        {
            _orbit.Slide(-move.X / ActualWidth, move.Y / ActualWidth);
        }
        else
        {
            _orbit.Turn(-move.X * 0.35, move.Y * 0.35);
        }

        Refresh();
    }

    protected override void OnMouseUp(MouseButtonEventArgs e)
    {
        base.OnMouseUp(e);

        if (_dragFrom is null)
        {
            return;
        }

        _dragFrom = null;
        ReleaseMouseCapture();

        if (!_dragged && e.ChangedButton == MouseButton.Left && Under(e.GetPosition(this)) is MapMark mark)
        {
            _clicking = true;
            SetCurrentValue(SelectedProperty, mark.Spot);
            _clicking = false;
        }
    }

    protected override void OnLostMouseCapture(MouseEventArgs e)
    {
        base.OnLostMouseCapture(e);
        _dragFrom = null;
    }

    protected override void OnMouseWheel(MouseWheelEventArgs e)
    {
        base.OnMouseWheel(e);
        _orbit.Zoom(Math.Pow(0.88, e.Delta / 120.0));
        Refresh();
        e.Handled = true;
    }

    protected override void OnMouseLeave(MouseEventArgs e)
    {
        base.OnMouseLeave(e);

        if (_hovered is not null)
        {
            _hovered = null;
            _front.InvalidateVisual();
        }
    }

    private static void Redraw(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        StarMapView view = (StarMapView)d;
        view._texts.Clear();
        view._front.InvalidateVisual();
    }

    private void OnScene(MapScene? before)
    {
        _hovered = null;

        // Le soleil avance et la scène se refait : la vue du pilote, elle, ne doit pas sauter.
        if (Scene is MapScene scene && scene.Center != before?.Center)
        {
            _texts.Clear();
            Reframe();
        }

        Build();
        TurnToSelected();
        Refresh();
    }

    /// <summary>Recule juste assez pour que tout tienne, que la fenêtre soit large ou écrasée.</summary>
    private void Reframe()
    {
        double shape = ActualHeight < 1 ? 1.8 : Math.Max(1, ActualWidth / ActualHeight);

        if (Scene is { IsSystem: true })
        {
            _orbit.Frame(-60, 38, 16 * shape, 1.5, 60);
        }
        else if (Scene is not null)
        {
            _orbit.Frame(20, 18, 3.1 * shape, 1.5, 20);

            // On ouvre côté jour, un peu de biais : la limite de la nuit donne le relief.
            if (Scene.Sun is MapPoint sun)
            {
                _orbit.Face(sun);
                _orbit.Turn(35, 12);
            }
        }
    }

    private void OnSelected()
    {
        // Un clic désigne ce qu'on voit déjà : seul un choix venu de la liste fait tourner la carte.
        if (!_clicking)
        {
            TurnToSelected();
        }

        Refresh();
    }

    private void TurnToSelected()
    {
        if (Scene is { IsSystem: false } scene && scene.Find(Selected) is { At.Length: > 0 } mark && Hidden(mark))
        {
            _orbit.Face(mark.At);
        }
    }

    private void Refresh()
    {
        MapPoint eye = _orbit.Eye;
        MapPoint look = _orbit.Look;
        _camera.Position = new Point3D(eye.X, eye.Y, eye.Z);
        _camera.LookDirection = new Vector3D(look.X, look.Y, look.Z);
        _camera.UpDirection = new Vector3D(0, 0, 1);
        _back.InvalidateVisual();
        _front.InvalidateVisual();
    }

    private void Build()
    {
        _space.Children.Clear();

        if (Scene is not MapScene scene)
        {
            return;
        }

        Model3DGroup world = new();

        // Sans soleil connu, un éclairage doux de partout : mieux vaut pas d'ombre qu'une fausse.
        bool sunless = !scene.IsSystem && scene.Sun is null;
        world.Children.Add(new AmbientLight(
            sunless ? Color.FromRgb(200, 200, 200)
            : scene.IsSystem ? Color.FromRgb(110, 116, 124) // de loin, une planète à contre-jour doit rester visible
            : Color.FromRgb(38, 44, 52)));

        if (scene.IsSystem)
        {
            world.Children.Add(new PointLight(Colors.White, new Point3D()));
        }
        else if (scene.Sun is MapPoint sun)
        {
            world.Children.Add(new DirectionalLight(Colors.White, new Vector3D(-sun.X, -sun.Y, -sun.Z)));
        }

        foreach (MapMark mark in scene.Marks.Where(m => m.Size > 0))
        {
            world.Children.Add(new GeometryModel3D(Ball, Skin(mark.Spot))
            {
                Transform = new MatrixTransform3D(new Matrix3D(
                    mark.Size, 0, 0, 0, 0, mark.Size, 0, 0, 0, 0, mark.Size, 0, mark.At.X, mark.At.Y, mark.At.Z, 1)),
            });
        }

        _space.Children.Add(new ModelVisual3D { Content = world });
    }

    /// <summary>Ce point est-il derrière un astre ?</summary>
    private bool Hidden(MapMark mark) => Hidden(mark.At, mark);

    private bool Hidden(MapPoint at, MapMark? self = null) =>
        Scene!.Marks.Any(m => m.Size > 0 && m != self && _orbit.Hides(m.At, m.Size, at));

    private (Point At, double Scale)? OnScreen(MapPoint at)
    {
        double half = ActualWidth / 2;

        return _orbit.Project(at) is (double x, double y, double scale)
            ? (new Point(half + (x * half), (ActualHeight / 2) - (y * half)), scale * half)
            : null;
    }

    private MapMark? Under(Point mouse)
    {
        MapMark? best = null;
        double nearest = double.MaxValue;

        foreach (MapMark mark in Scene?.Marks ?? [])
        {
            if (OnScreen(mark.At) is not (Point at, double scale))
            {
                continue;
            }

            double off = (mouse - at).Length;

            // Un lieu passe avant l'astre qui le porte, sinon la planète avalerait tous les clics.
            double reach = Math.Max(ClickReach, mark.Size * scale);
            double score = mark.Size > 0 ? 1000 + off : off;

            if (off <= reach && score < nearest && !Hidden(mark))
            {
                (best, nearest) = (mark, score);
            }
        }

        return best;
    }

    private void DrawBack(DrawingContext dc)
    {
        if (Scene is not { } scene)
        {
            return;
        }

        foreach (MapMark mark in scene.Marks.Where(m => m.Spot.Kind == MapKind.Star || (!scene.IsSystem && m.At == default)))
        {
            if (OnScreen(mark.At) is (Point at, double scale))
            {
                bool star = mark.Spot.Kind == MapKind.Star;
                double radius = mark.Size * scale * (star ? 3 : 1.16);
                Color tint = Tint(mark.Spot);
                RadialGradientBrush glow = new();
                glow.GradientStops.Add(new GradientStop(Color.FromArgb(star ? (byte)130 : (byte)65, tint.R, tint.G, tint.B), star ? 0.3 : 0.86));
                glow.GradientStops.Add(new GradientStop(Color.FromArgb(0, tint.R, tint.G, tint.B), 1));
                dc.DrawEllipse(glow, null, at, radius, radius);
            }
        }
    }

    private void DrawFront(DrawingContext dc)
    {
        if (Scene is not { } scene || ActualWidth < 1)
        {
            return;
        }

        Brush faint = Tone("LineFaint");

        if (scene.IsSystem)
        {
            Pen orbit = Line(faint, 1);

            foreach (MapMark planet in scene.Marks.Where(m => m.Spot.Kind == MapKind.Planet))
            {
                DrawCircle(dc, orbit, Math.Sqrt((planet.At.X * planet.At.X) + (planet.At.Y * planet.At.Y)), planet.At.Z);
            }
        }
        else if (scene.Center.Ring is (double inner, double outer))
        {
            Pen ring = Line(Tone("TextMuted"), 1, 0.45);

            for (int i = 0; i <= 6; i++)
            {
                DrawCircle(dc, ring, (inner + ((outer - inner) * i / 6)) / scene.Center.Radius, 0);
            }
        }

        MapMark? here = scene.Nearest(Here);
        MapMark? goal = scene.Nearest(Destination);

        if (here is not null && goal is not null && here != goal
            && OnScreen(here.At) is (Point from, _) && OnScreen(goal.At) is (Point to, _))
        {
            dc.DrawLine(new Pen(Tone("Ok"), 1.6) { DashStyle = DashStyles.Dash }, from, to);
        }

        MapMark? chosen = scene.Find(Selected);
        List<Rect> taken = [];

        // Les noms importants d'abord : les suivants ne s'écrivent que s'il reste de la place.
        foreach (MapMark mark in scene.Marks.OrderBy(m =>
                     m == here ? 0 : m == chosen ? 1 : m == goal ? 2 : m == _hovered ? 3 : 4 + (int)m.Spot.Kind))
        {
            if (OnScreen(mark.At) is not (Point at, double scale) || Hidden(mark))
            {
                continue;
            }

            bool strong = mark == here || mark == chosen || mark == goal || mark == _hovered;
            string tone = mark == here || mark == goal ? "Ok" : strong ? "Accent" : ToneOf(mark.Spot.Kind);
            double size = mark.Size * scale;

            if (mark.Size == 0)
            {
                DrawMark(dc, mark.Spot.Kind, Tone(tone), at);
            }

            if (strong)
            {
                double ring = Math.Max(size + 5, 9);
                dc.DrawEllipse(null, new Pen(Tone(tone), 1.4), at, ring, ring);
            }

            // L'astre qu'on regarde porte déjà son nom au-dessus de la liste.
            if ((mark.At == default && !scene.IsSystem && mark != here) || !(strong || Named(mark.Spot.Kind)))
            {
                continue;
            }

            string name = mark == here ? $"{HereText} · {(Here ?? mark.Spot).Name}" : mark.Spot.Name;
            FormattedText text = Text(name, tone, strong);
            Point corner = new(at.X + Math.Max(size, 5) + 6, at.Y - (text.Height / 2));
            Rect box = new(corner, new Size(text.Width, text.Height));

            if (strong || !taken.Exists(t => t.IntersectsWith(box)))
            {
                if (strong)
                {
                    dc.DrawRectangle(new SolidColorBrush(Color.FromArgb(190, 5, 9, 14)), null, Rect.Inflate(box, 4, 1));
                }

                dc.DrawText(text, corner);
                taken.Add(Rect.Inflate(box, 4, 1));
            }
        }
    }

    /// <summary>De loin, seuls les grands noms s'écrivent ; en s'approchant, tout le monde a le sien.</summary>
    private bool Named(MapKind kind) =>
        kind <= MapKind.Station && kind != MapKind.Lagrange
        || (Scene!.IsSystem ? _orbit.Distance < 9 : _orbit.Distance < 2.8);

    private void DrawCircle(DrawingContext dc, Pen pen, double radius, double height)
    {
        const int Steps = 120;
        Point? last = null;

        for (int i = 0; i <= Steps; i++)
        {
            MapPoint at = (MapPoint.Toward(i * 360.0 / Steps, 0) * radius) + new MapPoint(0, 0, height);
            Point? here = Hidden(at) ? null : OnScreen(at)?.At;

            if (last is Point a && here is Point b)
            {
                dc.DrawLine(pen, a, b);
            }

            last = here;
        }
    }

    /// <summary>La forme dit le genre : on reconnaît une station d'un bunker sans lire son nom.</summary>
    private static void DrawMark(DrawingContext dc, MapKind kind, Brush brush, Point at)
    {
        switch (kind)
        {
            case MapKind.City:
                dc.DrawEllipse(brush, null, at, MarkSize + 1.5, MarkSize + 1.5);
                break;

            case MapKind.Station or MapKind.Jump:
                StreamGeometry diamond = new();

                using (StreamGeometryContext g = diamond.Open())
                {
                    double r = MarkSize + 2;
                    g.BeginFigure(new Point(at.X, at.Y - r), true, true);
                    g.LineTo(new Point(at.X + r, at.Y), true, false);
                    g.LineTo(new Point(at.X, at.Y + r), true, false);
                    g.LineTo(new Point(at.X - r, at.Y), true, false);
                }

                dc.DrawGeometry(kind == MapKind.Station ? brush : null, new Pen(brush, 1.3), diamond);
                break;

            case MapKind.Bunker or MapKind.Facility:
                dc.DrawRectangle(null, new Pen(brush, 1.2), new Rect(at.X - 3, at.Y - 3, 6, 6));
                break;

            default:
                dc.DrawEllipse(brush, null, at, MarkSize - 1, MarkSize - 1);
                break;
        }
    }

    private static string ToneOf(MapKind kind) => kind switch
    {
        MapKind.City => "Warn",
        <= MapKind.Moon => "Text",
        MapKind.Station or MapKind.Jump => "Accent",
        _ => "TextMuted",
    };

    private Brush Tone(string key) => (Brush)FindResource(key);

    private static Pen Line(Brush brush, double width, double opacity = 1)
    {
        Brush faded = brush.Clone();
        faded.Opacity = opacity;
        Pen pen = new(faded, width);
        pen.Freeze();
        return pen;
    }

    private FormattedText Text(string text, string tone, bool strong)
    {
        if (!_texts.TryGetValue((text, tone, strong), out FormattedText? made))
        {
            made = new FormattedText(
                text,
                CultureInfo.CurrentUICulture,
                FlowDirection.LeftToRight,
                new Typeface(
                    (FontFamily)FindResource("Face"),
                    FontStyles.Normal,
                    strong ? FontWeights.SemiBold : FontWeights.Normal,
                    FontStretches.Normal),
                strong ? 12.5 : 11.5,
                Tone(tone),
                VisualTreeHelper.GetDpi(this).PixelsPerDip);

            _texts[(text, tone, strong)] = made;
        }

        return made;
    }

    private static Color Tint(MapSpot spot) =>
        spot.Color is { Length: 6 } hex
        && int.TryParse(hex, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out int rgb)
            ? Color.FromRgb((byte)(rgb >> 16), (byte)(rgb >> 8), (byte)rgb)
            : Color.FromRgb(140, 160, 175);

    private static Material Skin(MapSpot spot)
    {
        if (spot.Kind == MapKind.Star)
        {
            return new EmissiveMaterial(new SolidColorBrush(Tint(spot)));
        }

        if (!Skins.TryGetValue(spot.Name, out ImageBrush? skin))
        {
            skin = Skins[spot.Name] = Paint(Tint(spot), spot.Name);
        }

        return new DiffuseMaterial(skin);
    }

    /// <summary>
    /// Une surface de fantaisie, toujours la même pour un astre donné, avec ses méridiens. Elle ne
    /// prétend pas être le vrai relief : elle dit « planète », et donne prise à l'œil quand ça tourne.
    /// </summary>
    private static ImageBrush Paint(Color tint, string name)
    {
        const int W = 360, H = 180;
        byte[] pixels = new byte[W * H * 4];
        int seed = name.Aggregate(17, (a, c) => (a * 31) + c);
        Random random = new(seed);
        (MapPoint Way, double Size, double Lift)[] stains = Enumerable.Range(0, 70)
            .Select(_ => (
                MapPoint.Toward(random.NextDouble() * 360, Math.Asin((random.NextDouble() * 2) - 1) * 180 / Math.PI),
                0.08 + (random.NextDouble() * 0.45),
                (random.NextDouble() * 0.5) - 0.27))
            .ToArray();

        for (int y = 0; y < H; y++)
        {
            for (int x = 0; x < W; x++)
            {
                MapPoint at = MapPoint.Toward(x, 90 - y);
                double light = 0.95;

                foreach ((MapPoint way, double size, double lift) in stains)
                {
                    double off = (at - way).Length / size;

                    if (off < 1)
                    {
                        light += lift * (1 - (off * off)) * (1 - (off * off));
                    }
                }

                if (x % 30 == 0 || (y % 30 == 0 && y > 0))
                {
                    light += 0.16;
                }

                int i = ((y * W) + x) * 4;
                pixels[i] = (byte)Math.Clamp(tint.B * light, 0, 255);
                pixels[i + 1] = (byte)Math.Clamp(tint.G * light, 0, 255);
                pixels[i + 2] = (byte)Math.Clamp(tint.R * light, 0, 255);
                pixels[i + 3] = 255;
            }
        }

        ImageBrush brush = new(BitmapSource.Create(W, H, 96, 96, PixelFormats.Bgra32, null, pixels, W * 4));
        brush.Freeze();
        return brush;
    }

    private static MeshGeometry3D MakeBall()
    {
        const int Around = 72, Down = 36;
        MeshGeometry3D mesh = new();

        for (int j = 0; j <= Down; j++)
        {
            for (int i = 0; i <= Around; i++)
            {
                MapPoint p = MapPoint.Toward(i * 360.0 / Around, 90 - (j * 180.0 / Down));
                mesh.Positions.Add(new Point3D(p.X, p.Y, p.Z));
                mesh.Normals.Add(new Vector3D(p.X, p.Y, p.Z));
                mesh.TextureCoordinates.Add(new Point((double)i / Around, (double)j / Down));

                if (i < Around && j < Down)
                {
                    int a = (j * (Around + 1)) + i;
                    int b = a + Around + 1;

                    foreach (int k in (int[])[a, b, a + 1, a + 1, b, b + 1])
                    {
                        mesh.TriangleIndices.Add(k);
                    }
                }
            }
        }

        mesh.Freeze();
        return mesh;
    }

    private sealed class Layer(Action<DrawingContext> draw) : FrameworkElement
    {
        protected override void OnRender(DrawingContext drawingContext) => draw(drawingContext);

        protected override HitTestResult? HitTestCore(PointHitTestParameters hitTestParameters) => null;
    }
}
