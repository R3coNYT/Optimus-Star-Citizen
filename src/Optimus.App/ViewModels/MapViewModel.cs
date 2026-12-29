using System.Globalization;
using System.IO;
using System.Windows.Threading;
using Optimus.App.Localization;
using Optimus.App.Mvvm;
using Optimus.Core.Diagnostics;
using Optimus.Core.StarMap;
using Optimus.Infrastructure.Hosting;

namespace Optimus.App.ViewModels;

/// <summary>Un point dans la liste à droite de la carte.</summary>
public sealed record MapRow(MapSpot Spot, string Kind)
{
    public string Name => Spot.Name;
}

/// <summary>
/// La carte : où sont les choses, s'il y fait jour, et où l'on est.
///
/// <b>Elle se regarde, elle ne pilote pas.</b> Choisir un lieu ne pose aucun marqueur dans le jeu.
/// Tout fonctionne sans télémétrie ; quand elle est là, la position du joueur s'ajoute.
/// </summary>
public sealed class MapViewModel : ObservableObject
{
    private readonly OptimusRuntime _runtime;
    private readonly DispatcherTimer _sun = new() { Interval = TimeSpan.FromSeconds(15) };

    private StarMapCatalog? _map;
    private MapSystem? _system;
    private MapSpot? _center;
    private MapSpot? _selected;
    private bool _isOpen;
    private bool _failed;
    private string _query = string.Empty;
    private string? _location;
    private string? _goal;

    public MapViewModel(OptimusRuntime runtime)
    {
        _runtime = runtime;
        BackCommand = new RelayCommand(Back, () => CanGoBack);
        HereCommand = new RelayCommand(() => Show(Here), () => Here is not null);
        ApproachCommand = new RelayCommand(() => Enter(_selected!), () => CanApproach);
        _sun.Tick += (_, _) => Light();
    }

    public RelayCommand BackCommand { get; }

    public RelayCommand HereCommand { get; }

    public RelayCommand ApproachCommand { get; }

    public IReadOnlyList<string> Systems => _map?.Systems.Select(s => s.Name).ToArray() ?? [];

    public MapScene? Scene { get; private set; }

    public IReadOnlyList<MapRow> Rows { get; private set; } = [];

    /// <summary>Où est le joueur, si le jeu le dit et que la carte connaît l'endroit.</summary>
    public MapSpot? Here { get; private set; }

    /// <summary>Où mène le saut en cours.</summary>
    public MapSpot? Destination { get; private set; }

    public string HereText => Localizer.T("Map.Here");

    /// <summary>
    /// L'onglet est-il ouvert ? Poussé par l'écran. Fermé, la carte ne lit rien et ne calcule rien.
    /// </summary>
    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (!Set(ref _isOpen, value))
            {
                return;
            }

            _sun.IsEnabled = value;

            if (value)
            {
                Open();
            }
        }
    }

    public string? SystemName
    {
        get => _system?.Name;
        set
        {
            if (value is not null && value != _system?.Name && _map?.Systems.FirstOrDefault(s => s.Name == value) is MapSystem system)
            {
                Go(system, system.Star, null);
            }
        }
    }

    public string Query
    {
        get => _query;
        set
        {
            if (Set(ref _query, value))
            {
                List();
            }
        }
    }

    /// <summary>Choisi sur la carte. On ne change pas de vue : le pilote montre ce qu'il voit déjà.</summary>
    public MapSpot? Selected
    {
        get => _selected;
        set
        {
            if (Set(ref _selected, value))
            {
                Describe();
                Raise(nameof(SelectedRow));
            }
        }
    }

    /// <summary>Choisi dans la liste. La carte va chercher l'endroit, où qu'il soit.</summary>
    public MapRow? SelectedRow
    {
        get => Rows.FirstOrDefault(r => r.Spot == _selected);
        set
        {
            // La liste se vide à chaque recherche et rend « rien » : ce n'est pas un choix du pilote.
            if (value is not null && value.Spot != _selected)
            {
                Show(value.Spot);
            }
        }
    }

    public bool CanGoBack => _center is { Kind: not MapKind.Star };

    public bool CanApproach => _selected is { IsGlobe: true } && _selected != _center;

    /// <summary>Le chemin de ce qu'on regarde : « Stanton › Hurston ».</summary>
    public string Trail
    {
        get
        {
            List<string> names = [];

            for (MapSpot? s = _center; s is not null; s = s.Parent)
            {
                names.Insert(0, s.Name);
            }

            return string.Join(StarMapCatalog.PathSeparator, names);
        }
    }

    public string Title => _selected?.Name ?? _center?.Name ?? string.Empty;

    public string Details { get; private set; } = string.Empty;

    public string DayNight { get; private set; } = string.Empty;

    public string Shops { get; private set; } = string.Empty;

    /// <summary>Ce que le jeu dit de notre position, ou pourquoi il n'en dit rien.</summary>
    public string Status
    {
        get
        {
            if (_failed)
            {
                return Localizer.T("Map.Failed");
            }

            if (_location is null)
            {
                return Localizer.T(_runtime.Telemetry.IsLive ? "Map.NoPlace" : "Map.NoTelemetry");
            }

            if (_goal is null)
            {
                return Localizer.T("Map.YouAre", _location);
            }

            return _runtime.Telemetry.Snapshot.QuantumEta is int seconds
                ? Localizer.T("Map.JumpEta", _goal, $"{seconds / 60}:{seconds % 60:00}")
                : Localizer.T("Map.Jump", _goal);
        }
    }

    private static CultureInfo Culture => CultureInfo.GetCultureInfo(Localizer.Current);

    /// <summary>Recompose ce qui dépend de la langue.</summary>
    public void Refresh()
    {
        Raise(nameof(HereText));
        Raise(nameof(Status));
        List();
        Describe();
    }

    /// <summary>
    /// Relit la position donnée par le jeu. À appeler sur le fil de l'interface.
    ///
    /// La vue ne suit pas le joueur : un pilote qui étudie Pyro pendant son trajet n'a pas demandé
    /// qu'on la lui arrache. « Ma position » l'y ramène quand il veut.
    /// </summary>
    public void RefreshLocation()
    {
        if (!IsOpen)
        {
            return;
        }

        string? location = _runtime.Telemetry.Snapshot.Location;
        string? goal = _runtime.Telemetry.Snapshot.QuantumDestination;

        if (location != _location || goal != _goal)
        {
            (_location, _goal) = (location, goal);
            Here = _map?.Locate(location);
            Destination = goal is null || Here is null
                ? null
                : _map?.Locate(Here.System + StarMapCatalog.PathSeparator + goal);

            // Un nom inconnu retombe sur l'étoile : ce n'est pas là que mène le saut.
            if (Destination?.Kind == MapKind.Star)
            {
                Destination = null;
            }

            Raise(nameof(Here));
            Raise(nameof(Destination));
            HereCommand.RaiseCanExecuteChanged();
            Describe();
        }

        Raise(nameof(Status));
    }

    /// <summary>Double-clic sur la carte : s'approcher de l'astre, ou reculer si l'on a visé le vide.</summary>
    public void OpenFromMap(MapSpot? spot)
    {
        if (spot is null || spot == _center)
        {
            Back();
        }
        else if (spot.IsGlobe)
        {
            Enter(spot);
        }
    }

    private void Open()
    {
        if (_map is null && !_failed)
        {
            string path = Path.Combine(_runtime.DataRoot, "data", "starmap", "starmap.json");

            try
            {
                _map = StarMapCatalog.Load(path);
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or InvalidDataException)
            {
                // Une carte absente n'empêche rien d'autre : l'onglet le dit, et Optimus continue.
                _failed = true;
                DiagnosticLog.Error("star map: file not read", e);
                Raise(nameof(Status));
                return;
            }

            Raise(nameof(Systems));
        }

        RefreshLocation();

        if (_system is null && _map is { Systems.Count: > 0 })
        {
            if (Here is MapSpot here)
            {
                Show(here);
            }
            else
            {
                Go(_map.Systems[0], _map.Systems[0].Star, null);
            }
        }
        else
        {
            Light();
        }

        _ = LoadShopsAsync();
    }

    /// <summary>Relit les prix déjà sur le disque. Aucun appel réseau : c'est l'affaire de la boutique.</summary>
    private async Task LoadShopsAsync()
    {
        await _runtime.Shop.LoadCachedAsync();
        Describe();
    }

    private void Back()
    {
        if (_center is { Kind: not MapKind.Star } from)
        {
            // Une lune ramène à sa planète, une planète à son système ; on garde l'œil sur elle.
            Go(_system!, from.Parent is { IsGlobe: true } planet ? planet : _system!.Star, from);
        }
    }

    private void Enter(MapSpot globe) => Go(_map!.SystemOf(globe), globe, null);

    private void Show(MapSpot? spot)
    {
        if (spot is null || _map is null)
        {
            return;
        }

        MapSystem system = _map.SystemOf(spot);

        // Déjà visible ici ? Alors on ne change pas de vue.
        Go(system, system == _system && Scene?.Find(spot) is not null ? _center! : MapScene.CenterFor(spot, system), spot);
    }

    private void Go(MapSystem system, MapSpot center, MapSpot? selected)
    {
        bool moved = center != _center;
        (_system, _center, _selected) = (system, center, selected);

        if (moved)
        {
            Light();
            Raise(nameof(SystemName));
            Raise(nameof(Trail));
            Raise(nameof(CanGoBack));
            BackCommand.RaiseCanExecuteChanged();
        }

        if (moved && Query.Trim().Length == 0)
        {
            List();
        }

        Raise(nameof(Selected));
        Raise(nameof(SelectedRow));
        Describe();
    }

    /// <summary>Remet le soleil à l'heure.</summary>
    private void Light()
    {
        if (_system is null || _center is null)
        {
            return;
        }

        Scene = MapScene.For(_system, _center, DateTimeOffset.UtcNow);
        Raise(nameof(Scene));
        Describe();
    }

    private void List()
    {
        IEnumerable<MapSpot> spots = Query.Trim().Length > 0
            ? _map?.Search(Query) ?? []
            : Scene?.Marks.Select(m => m.Spot).Where(s => s != _center)
                .OrderBy(s => s.Kind)
                .ThenBy(s => s.Name, StringComparer.CurrentCultureIgnoreCase) ?? Enumerable.Empty<MapSpot>();

        Rows = spots.Select(s => new MapRow(s, $"{KindName(s.Kind)}{Where(s)}")).ToArray();
        Raise(nameof(Rows));
        Raise(nameof(SelectedRow));
    }

    private void Describe()
    {
        MapSpot? spot = _selected ?? _center;
        Details = DayNight = Shops = string.Empty;

        if (spot is not null)
        {
            List<string> lines = [$"{KindName(spot.Kind)}{Where(spot)}"];

            if (spot.IsGlobe)
            {
                lines.Add(Localizer.T("Map.Radius", spot.Radius.ToString("N0", Culture)));

                if (spot.DayHours is double hours)
                {
                    lines.Add(Localizer.T("Map.DayLength", Span(TimeSpan.FromHours(hours))));
                }
            }

            // « À 1 000 km de vous » d'une planète sur laquelle on se tient n'aurait pas de sens.
            if (Here is MapSpot here && !Holds(spot, here) && StarMapCatalog.Distance(here, spot) is double km)
            {
                lines.Add(Localizer.T("Map.Away", Length(km)));
            }

            Details = string.Join(Environment.NewLine, lines);

            if (Sunlight.At(spot, DateTimeOffset.UtcNow) is Daylight light)
            {
                string time = light.LocalTime.ToString(@"hh\:mm", CultureInfo.InvariantCulture);

                DayNight = light.NextChange is TimeSpan next
                    ? Localizer.T(light.IsDay ? "Map.DayUntil" : "Map.NightUntil", time, Span(next))
                    : Localizer.T(light.IsDay ? "Map.DayAlways" : "Map.NightAlways", time);
            }

            IReadOnlyList<string> shops = _runtime.Shop.Catalog?.ShopsAt(spot.Name, spot.System) ?? [];

            if (shops.Count > 0)
            {
                Shops = string.Join(" · ", shops);
            }
        }

        Raise(nameof(Title));
        Raise(nameof(Details));
        Raise(nameof(DayNight));
        Raise(nameof(Shops));
        Raise(nameof(CanApproach));
        ApproachCommand.RaiseCanExecuteChanged();
    }

    /// <summary>Ce point est-il celui-là, ou l'astre qui le porte ?</summary>
    private static bool Holds(MapSpot outer, MapSpot spot) =>
        spot == outer || (!spot.IsBody && spot.Parent == outer);

    private static string Where(MapSpot spot) => spot.Parent switch
    {
        null => string.Empty,
        { Kind: MapKind.Star } star => $" · {star.Name}",
        MapSpot parent => $" · {parent.Name}, {spot.System}",
    };

    private static string KindName(MapKind kind) => Localizer.T(kind switch
    {
        MapKind.Star => "Map.KindStar",
        MapKind.Planet => "Map.KindPlanet",
        MapKind.Moon => "Map.KindMoon",
        MapKind.Lagrange => "Map.KindLagrange",
        MapKind.Jump => "Map.KindJump",
        MapKind.City => "Map.KindCity",
        MapKind.Station => "Map.KindStation",
        MapKind.Settlement => "Map.KindSettlement",
        MapKind.Outpost => "Map.KindOutpost",
        MapKind.Facility => "Map.KindFacility",
        MapKind.Bunker => "Map.KindBunker",
        MapKind.Shelter => "Map.KindShelter",
        MapKind.Comm => "Map.KindComm",
        MapKind.Asteroids => "Map.KindAsteroids",
        _ => "Map.KindLandmark",
    });

    /// <summary>Les unités du jeu : kilomètres près du sol, puis Mm, puis Gm entre les planètes.</summary>
    private static string Length(double km) => km switch
    {
        < 1_000 => $"{km.ToString("N0", Culture)} km",
        < 1_000_000 => $"{(km / 1_000).ToString("N1", Culture)} Mm",
        _ => $"{(km / 1_000_000).ToString("N1", Culture)} Gm",
    };

    private static string Span(TimeSpan span) => span.TotalMinutes >= 60
        ? string.Create(CultureInfo.InvariantCulture, $"{(int)span.TotalHours} h {span.Minutes:00}")
        : span.TotalSeconds >= 60
            ? string.Create(CultureInfo.InvariantCulture, $"{(int)span.TotalMinutes} min")
            : string.Create(CultureInfo.InvariantCulture, $"{(int)span.TotalSeconds} s");
}
