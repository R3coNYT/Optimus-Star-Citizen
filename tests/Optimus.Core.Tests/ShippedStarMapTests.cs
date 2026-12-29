using Optimus.Core.StarMap;

namespace Optimus.Core.Tests;

/// <summary>La carte réellement livrée avec Optimus.</summary>
public sealed class ShippedStarMapTests
{
    private static readonly StarMapCatalog Map = StarMapCatalog.Load(
        Path.Combine(TestData.RepositoryRoot, "data", "starmap", "starmap.json"));

    private static MapSpot Spot(string name) => Map.Systems.SelectMany(s => s.Spots).Single(s => s.Name == name);

    [Fact]
    public void Les_trois_systemes_y_sont() =>
        Assert.Equal(["Stanton", "Pyro", "Nyx"], Map.Systems.Select(s => s.Name));

    /// <summary>Un nom en double rendrait la recherche et « Ma position » ambigus.</summary>
    [Fact]
    public void Chaque_nom_est_unique()
    {
        string[] names = Map.Systems.SelectMany(s => s.Spots).Select(s => s.Name).ToArray();

        Assert.Equal(names.Length, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());
    }

    /// <summary>Un lieu flottant à trois rayons du sol trahirait un repère confondu avec un autre.</summary>
    [Fact]
    public void Les_lieux_tiennent_pres_de_leur_astre() =>
        Assert.All(
            Map.Systems.SelectMany(s => s.Spots).Where(s => !s.IsBody && s.Parent is { IsGlobe: true }),
            s => Assert.InRange(s.At.Length / s.Parent!.Radius, 0.95, 2.5));

    /// <summary>Chaque point doit se voir dans la scène où la carte prétend l'emmener.</summary>
    [Fact]
    public void Tout_ce_qui_se_cherche_se_montre()
    {
        foreach (MapSystem system in Map.Systems)
        {
            Assert.All(
                system.Spots.Where(s => s.Kind is not (MapKind.Lagrange or MapKind.Jump)),
                s => Assert.NotNull(MapScene.For(system, MapScene.CenterFor(s, system), DateTimeOffset.UtcNow).Find(s)));
        }
    }

    [Theory]
    [InlineData("Stanton › Hurston › Lorville", "Lorville")]
    [InlineData("Stanton › Crusader › Yela › Grim HEX", "Grim HEX")]
    [InlineData("Stanton › Pyro Gateway", "Pyro Gateway (Stanton)")]
    [InlineData("Nyx › Pyro Gateway", "Pyro Gateway (Nyx)")]
    [InlineData("Nyx › Levski", "Levski")]
    [InlineData("Stanton › ARC-L1 Wide Forest Station", "ARC-L1 Wide Forest Station")]
    public void Les_noms_du_jeu_se_retrouvent(string path, string expected) =>
        Assert.Equal(expected, Map.Locate(path)?.Name);

    /// <summary>
    /// Jour, heure locale et minutes avant le prochain lever ou coucher, à deux dates fixes. Les
    /// valeurs viennent des formules de VerseTime, recalculées à part de ce code.
    /// </summary>
    [Theory]
    [InlineData("Area18", 1767225600, false, 22.095, 62.47)]
    [InlineData("Area18", 1782907200, true, 13.529, 33.76)]
    [InlineData("Lorville", 1767225600, false, 22.323, 43.81)]
    [InlineData("Lorville", 1782907200, true, 9.161, 58.59)]
    [InlineData("New Babbage", 1767225600, true, 11.859, 66.28)]
    [InlineData("New Babbage", 1782907200, false, 18.616, 114.22)]
    [InlineData("Orison", 1767225600, true, 9.815, 111.57)]
    [InlineData("Orison", 1782907200, true, 12.638, 75.57)]
    [InlineData("Shubin Mining Facility SMCa-6", 1767225600, false, 1.447, 51.93)]
    [InlineData("Shubin Mining Facility SMCa-6", 1782907200, false, 1.917, 46.53)]
    [InlineData("The Necropolis", 1767225600, true, 4.698, 152.83)]
    [InlineData("The Necropolis", 1782907200, true, 11.456, 83.23)]
    [InlineData("Scarper's Turn", 1767225600, false, 18.425, 83.05)]
    [InlineData("Scarper's Turn", 1782907200, true, 12.906, 36.55)]
    public void Le_jour_et_la_nuit_suivent_VerseTime(string name, long when, bool day, double local, double minutes)
    {
        Daylight light = Sunlight.At(Spot(name), DateTimeOffset.FromUnixTimeSeconds(when))!;

        Assert.Equal(day, light.IsDay);
        Assert.InRange(light.LocalTime.TotalHours, local - 0.01, local + 0.01);
        Assert.InRange(light.NextChange!.Value.TotalMinutes, minutes - 0.05, minutes + 0.05);
    }
}
