using System.Text.Json;
using Optimus.Core.Domain.Commands;
using Optimus.Core.Game;
using Optimus.Core.Loading;
using Optimus.Core.Tablet;
using Optimus.Core.Tests;
using Optimus.Infrastructure.Game;
using Optimus.Infrastructure.Tablet;

namespace Optimus.Infrastructure.Tests;

public sealed class RuntimeTabletHostTests
{
    private static readonly ShipSnapshot Titan = new(
        VehicleName: "Titan", InGame: true, InVehicle: true, LightsOn: true, HydrogenFuel: 0.7f, Location: "Stanton › Hurston");

    /// <summary>La case à part décide seule : décochée, aucune mesure du jeu ne part vers la tablette.</summary>
    [Fact]
    public async Task Le_vaisseau_ne_part_que_si_le_pilote_l_a_voulu()
    {
        await using TelemetryLink link = new();
        Assert.Null(RuntimeTabletHost.ShipOf(new TabletSettings(true, ShowShip: true), link, k => k));

        link.Receive(Titan);
        Assert.Null(RuntimeTabletHost.ShipOf(null, link, k => k));
        Assert.Null(RuntimeTabletHost.ShipOf(new TabletSettings(true), link, k => k));

        JsonElement ship = JsonSerializer.SerializeToElement(
            RuntimeTabletHost.ShipOf(new TabletSettings(true, ShowShip: true), link, k => k));

        Assert.Equal("Titan", ship.GetProperty("name").GetString());
        Assert.True(ship.GetProperty("states").GetProperty("ship.lights.toggle").GetBoolean());
        Assert.Contains(ship.GetProperty("readings").EnumerateArray(), r =>
            (r.GetProperty("label").GetString(), r.GetProperty("value").GetString(), r.GetProperty("tone").GetString())
            == ("Ship.Hydrogen", "70 %", "nominal"));

        // Ce que la page ne montre pas n'a pas a voyager.
        Assert.DoesNotContain("Hurston", ship.GetRawText(), StringComparison.Ordinal);
    }

    /// <summary>Les clés se composent : <c>LocalizationKeyTests</c>, qui cherche des littéraux, ne les voit pas.</summary>
    [Theory]
    [InlineData("fr")]
    [InlineData("en")]
    public void Chaque_mot_de_la_page_existe(string language)
    {
        string root = TestData.RepositoryRoot;
        string strings = File.ReadAllText(Path.Combine(root, "src", "Optimus.App", "Localization", $"Strings.{language}.xaml"));
        string web = Path.Combine(root, "src", "Optimus.Infrastructure", "Tablet", "Web");
        string host = File.ReadAllText(Path.Combine(root, "src", "Optimus.Infrastructure", "Tablet", "RuntimeTabletHost.cs"));

        IEnumerable<string> keys = RuntimeTabletHost.TextKeys.Select(k => "Tablet." + k)
            .Concat(RuntimeTabletHost.GroupKeys.Select(k => "Tablet.Group." + k))
            .Concat(System.Text.RegularExpressions.Regex.Matches(host, "\"((?:Tablet|Shop)\\.\\w+)\"").Select(m => m.Groups[1].Value));
        Assert.All(keys, k => Assert.Contains($"x:Key=\"{k}\"", strings, StringComparison.Ordinal));

        // Et ce que la page demande lui est bien servi.
        IEnumerable<string> asked = System.Text.RegularExpressions.Regex
            .Matches(File.ReadAllText(Path.Combine(web, "tablet.html")), "data-t=\"(\\w+)\"")
            .Concat(System.Text.RegularExpressions.Regex.Matches(
                File.ReadAllText(Path.Combine(web, "tablet.js")), "\\bt\\.([A-Z]\\w+)"))
            .Select(m => m.Groups[1].Value);
        Assert.All(asked.Where(k => k != "Language"), k => Assert.Contains(k, RuntimeTabletHost.TextKeys));
    }

    [Fact]
    public void Chaque_categorie_livree_a_son_nom()
    {
        CommandCatalog catalog = JsonCatalogLoader.LoadCatalog(Path.Combine(
            TestData.RepositoryRoot, "data", "commands", "starcitizen.core.json")).Value;

        Assert.All(
            catalog.Commands.Where(c => c.Kind is CommandKind.Action or CommandKind.Macro).Select(c => c.Category).Distinct(),
            category => Assert.Contains(category, RuntimeTabletHost.GroupKeys));
    }
}
