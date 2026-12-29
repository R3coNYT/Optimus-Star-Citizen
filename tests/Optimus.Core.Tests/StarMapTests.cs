using Optimus.Core.StarMap;

namespace Optimus.Core.Tests;

/// <summary>
/// La carte, sur un système inventé dont chaque réponse se calcule de tête.
///
/// L'étoile est à l'origine et la planète Alpha à 1000 km sur l'axe X, avec un rayon de 100 km et
/// un jour de quatre heures. Au 1er janvier 2020, point de départ de l'horloge du jeu, le soleil
/// d'Alpha est à la verticale de la longitude 90.
/// </summary>
public sealed class StarMapTests : IDisposable
{
    private const string Json = """
        { "systems": [
          { "name": "Test", "spots": [
            { "name": "Test", "kind": "star", "at": [0, 0, 0], "radius": 50 },
            { "name": "Alpha", "kind": "planet", "parent": "Test", "at": [1000, 0, 0], "radius": 100,
              "day_hours": 4, "day_offset": 0, "color": "8A6547", "ring": [150, 200] },
            { "name": "Lune", "kind": "moon", "parent": "Alpha", "at": [1000, 500, 0], "radius": 20 },
            { "name": "Alp-L1", "kind": "lagrange", "parent": "Alpha", "at": [900, 0, 0] },
            { "name": "Alp-L2", "kind": "lagrange", "parent": "Alpha", "at": [2000, 0, 0] },
            { "name": "Test-Autre JP", "kind": "jump", "parent": "Test", "at": [0, -1500, 0] },
            { "name": "Midi", "kind": "city", "parent": "Alpha", "at": [0, 100, 0] },
            { "name": "Minuit", "kind": "bunker", "parent": "Alpha", "at": [0, -98, 0] },
            { "name": "Ouest", "kind": "outpost", "parent": "Alpha", "at": [100, 0, 0] },
            { "name": "Alp-L1 Station Dorée", "kind": "station", "parent": "Alp-L1", "at": [1, 2, 0] },
            { "name": "Autre Gateway (Test)", "kind": "station", "parent": "Test-Autre JP", "at": [0, 0, 0] }
          ] },
          { "name": "Autre", "spots": [
            { "name": "Autre", "kind": "star", "at": [0, 0, 0] },
            { "name": "Autre Gateway (Autre)", "kind": "station", "parent": "Autre", "at": [10, 0, 0] }
          ] } ] }
        """;

    private static readonly DateTimeOffset Start = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);

    private readonly string _file = Path.Combine(Path.GetTempPath(), $"optimus-map-{Guid.NewGuid():N}.json");
    private readonly StarMapCatalog _map;

    public StarMapTests()
    {
        File.WriteAllText(_file, Json);
        _map = StarMapCatalog.Load(_file);
    }

    public void Dispose() => File.Delete(_file);

    private MapSpot Spot(string name) => _map.Systems.SelectMany(s => s.Spots).Single(s => s.Name == name);

    private MapScene Scene(string center) => MapScene.For(_map.Systems[0], Spot(center), Start);

    [Fact]
    public void Le_fichier_se_lit_avec_ses_parents_et_ses_mesures()
    {
        MapSpot alpha = Spot("Alpha");

        Assert.Equal(["Test", "Autre"], _map.Systems.Select(s => s.Name));
        Assert.Same(alpha, Spot("Midi").Parent);
        Assert.Equal((100, 4d, "8A6547"), (alpha.Radius, alpha.DayHours, alpha.Color));
        Assert.Equal((150, 200), alpha.Ring);
        Assert.Null(Spot("Lune").DayHours);
    }

    [Theory]
    [InlineData("pas du json")]
    [InlineData("{}")]
    [InlineData("""{ "systems": [ { "name": "X", "spots": [] } ] }""")]
    [InlineData("""{ "systems": [ { "name": "X", "spots": [ { "name": "X", "kind": "poney", "at": [0,0,0] } ] } ] }""")]
    [InlineData("""{ "systems": [ { "name": "X", "spots": [ { "name": "X", "kind": "star", "at": [0] } ] } ] }""")]
    public void Un_fichier_abime_se_dit_illisible(string content)
    {
        File.WriteAllText(_file, content);

        Assert.Throws<InvalidDataException>(() => StarMapCatalog.Load(_file));
    }

    [Theory]
    [InlineData("Midi", 0, true, 12, 1)]
    [InlineData("Minuit", 0, false, 0, 1)]

    // Le soleil va vers l'ouest : à l'ouest de midi, c'est encore l'aube.
    [InlineData("Ouest", 0.5, true, 9, 1.5)]
    [InlineData("Midi", 2, false, 0, 1)]
    [InlineData("Midi", 4, true, 12, 1)]
    public void L_heure_locale_suit_la_rotation(string place, double hours, bool day, double local, double next)
    {
        Daylight light = Sunlight.At(Spot(place), Start.AddHours(hours))!;

        Assert.Equal(day, light.IsDay);
        Assert.Equal(local, light.LocalTime.TotalHours, 3);
        Assert.Equal(next, light.NextChange!.Value.TotalHours, 3);
    }

    /// <summary>Attendre le temps annoncé doit bien mener à l'autre moitié de la journée.</summary>
    [Fact]
    public void Le_changement_annonce_arrive_a_l_heure()
    {
        for (int minutes = 0; minutes < 480; minutes += 7)
        {
            DateTimeOffset when = Start.AddMinutes(minutes);
            Daylight now = Sunlight.At(Spot("Ouest"), when)!;

            Assert.Equal(now.IsDay, Sunlight.At(Spot("Ouest"), when + now.NextChange!.Value - TimeSpan.FromSeconds(5))!.IsDay);
            Assert.NotEqual(now.IsDay, Sunlight.At(Spot("Ouest"), when + now.NextChange!.Value + TimeSpan.FromSeconds(5))!.IsDay);
        }
    }

    [Theory]
    [InlineData("Lune")]
    [InlineData("Alp-L1 Station Dorée")]
    public void Sans_sol_ni_rotation_connue_il_n_y_a_pas_d_heure(string name) =>
        Assert.Null(Sunlight.At(Spot(name), Start));

    [Fact]
    public void Au_pole_le_soleil_peut_ne_jamais_se_coucher()
    {
        MapSpot star = new("S", MapKind.Star, "S", null, new MapPoint(0, 0, 500));
        MapSpot globe = new("G", MapKind.Planet, "S", star, new MapPoint(1000, 0, 0)) { Radius = 10, DayHours = 4 };

        Daylight north = Sunlight.At(new("N", MapKind.City, "S", globe, new MapPoint(0.1, 0, 10)), Start)!;
        Daylight south = Sunlight.At(new("Z", MapKind.City, "S", globe, new MapPoint(0.1, 0, -10)), Start)!;

        Assert.Equal((true, null), (north.IsDay, north.NextChange));
        Assert.Equal((false, null), (south.IsDay, south.NextChange));
    }

    [Theory]
    [InlineData("doree", "Alp-L1 Station Dorée")]
    [InlineData("alpl1", "Alp-L1")]
    [InlineData("station alp-l1", "Alp-L1 Station Dorée")]
    [InlineData("alp", "Alpha")]
    public void On_cherche_sans_soin_des_accents_ni_des_tirets(string query, string first) =>
        Assert.Equal(first, _map.Search(query)[0].Name);

    [Theory]
    [InlineData("")]
    [InlineData(null)]
    [InlineData("---")]
    [InlineData("nulle part")]
    public void Une_recherche_sans_reponse_rend_une_liste_vide(string? query) => Assert.Empty(_map.Search(query));

    [Theory]
    [InlineData("Test › Alpha › Midi", "Midi")]
    [InlineData("Test › Alpha › Un hangar inconnu", "Alpha")]
    [InlineData("Test › Quelque part", "Test")]
    [InlineData("Test System › Alpha", "Alpha")]
    [InlineData("Test › Autre Gateway", "Autre Gateway (Test)")]
    [InlineData("Autre › Autre Gateway", "Autre Gateway (Autre)")]
    public void Le_jeu_dit_un_nom_et_la_carte_le_retrouve(string path, string expected) =>
        Assert.Equal(expected, _map.Locate(path)?.Name);

    /// <summary>Deux portes portent ce nom : sans système, choisir serait inventer.</summary>
    [Theory]
    [InlineData("Autre Gateway")]
    [InlineData("Un lieu que personne ne connaît")]
    [InlineData(null)]
    public void Un_lieu_incertain_n_est_pas_devine(string? path) => Assert.Null(_map.Locate(path));

    [Fact]
    public void Les_distances_suivent_le_sol_puis_l_espace()
    {
        Assert.Equal(Math.PI * 50, StarMapCatalog.Distance(Spot("Midi"), Spot("Ouest"))!.Value, 3);
        Assert.Equal(1000, StarMapCatalog.Distance(Spot("Test"), Spot("Alpha"))!.Value, 3);
        Assert.Equal(Math.Sqrt((99 * 99) + 4), StarMapCatalog.Distance(Spot("Alp-L1 Station Dorée"), Spot("Alpha"))!.Value, 3);
        Assert.Null(StarMapCatalog.Distance(Spot("Alpha"), Spot("Autre")));
    }

    [Fact]
    public void Le_systeme_montre_ses_astres_et_ses_stations_pas_ses_villes()
    {
        MapScene scene = Scene("Test");

        // Le point L1 s'efface derrière la station qu'il abrite ; L2, vide, reste.
        Assert.Equal(
            ["Test", "Alpha", "Alp-L2", "Alp-L1 Station Dorée", "Autre Gateway (Test)"],
            scene.Marks.Select(m => m.Spot.Name));
        Assert.Equal(10, scene.Marks.Max(m => m.At.Length), 6);
        Assert.Equal(new MapPoint(5, 0, 0), scene.Find(Spot("Alpha"))!.At);
    }

    [Fact]
    public void De_pres_les_lieux_tiennent_au_sol_et_le_soleil_eclaire()
    {
        MapScene scene = Scene("Alpha");

        // Le bunker est à 98 km du centre, sous un sol à 100 : on le remonte à la surface.
        Assert.Equal(new MapPoint(0, -1, 0), scene.Find(Spot("Minuit"))!.At);
        Assert.Equal(1, scene.Sun!.Value.Y, 6);

        // La lune est à +Y dans l'espace, soit 90° avant le soleil vu de la planète.
        MapPoint moon = scene.Find(Spot("Lune"))!.At;
        Assert.Equal(1, moon.X / moon.Length, 6);
    }

    [Fact]
    public void Un_lieu_absent_de_la_scene_est_porte_par_son_astre()
    {
        Assert.Equal("Alpha", Scene("Test").Nearest(Spot("Midi"))?.Spot.Name);
        Assert.Equal("Midi", Scene("Alpha").Nearest(Spot("Midi"))?.Spot.Name);
        Assert.Null(Scene("Alpha").Nearest(Spot("Autre Gateway (Test)")));
        Assert.Null(Scene("Test").Nearest(null));
    }

    [Theory]
    [InlineData("Midi", "Alpha")]
    [InlineData("Lune", "Alpha")]
    [InlineData("Alpha", "Test")]
    [InlineData("Alp-L1 Station Dorée", "Test")]
    public void Chaque_point_a_sa_meilleure_vue(string spot, string center) =>
        Assert.Equal(center, MapScene.CenterFor(Spot(spot), _map.Systems[0]).Name);
}
