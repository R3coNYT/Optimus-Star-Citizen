using System.Net.WebSockets;
using System.Text.Json;
using Optimus.Core.Api;
using Optimus.Core.Game;
using Optimus.Infrastructure.Api;
using Optimus.Infrastructure.Game;

namespace Optimus.Infrastructure.Tests;

/// <summary>
/// L'état du vaisseau, du jeu jusqu'au Stream Deck.
///
/// Éprouvé par une vraie WebSocket : c'est le chemin exact qu'emprunte le plugin.
/// </summary>
public sealed class ShipStreamTests : IAsyncLifetime
{
    private static readonly ShipSnapshot Titan = new(
        VehicleName: "Aegis Avenger Titan", InGame: true, InVehicle: true,
        LightsOn: true, Gear: Deployment.Deploying, MasterMode: ShipMasterMode.Scm,
        Health: 0.98f, ShieldLevel: 0.5f);

    private readonly TelemetryLink _link = new();
    private readonly ClientWebSocket _client = new();
    private LocalApiServer _server = null!;

    public async Task InitializeAsync()
    {
        ApiToken token = ApiToken.Issue("essai", ApiScope.Read);

        _server = await ApiFixture.StartAsync(_link, [token]);

        _client.Options.SetRequestHeader("Authorization", $"Bearer {token.Secret}");
        await _client.ConnectAsync(
            new UriBuilder(_server.Prefix) { Scheme = "ws", Path = "/ws/events" }.Uri, CancellationToken.None);
    }

    public async Task DisposeAsync()
    {
        _client.Dispose();
        await _server.DisposeAsync();
        await _link.DisposeAsync();
    }

    [Fact]
    public async Task Un_client_apprend_l_etat_du_vaisseau_des_qu_il_se_branche()
    {
        JsonElement frame = await NextShipAsync();

        Assert.Equal("off", frame.GetProperty("phase").GetString());
        Assert.False(frame.GetProperty("in_vehicle").GetBoolean());
        Assert.Empty(frame.GetProperty("states").EnumerateObject());
    }

    [Fact]
    public async Task Un_changement_du_vaisseau_part_sur_le_flux()
    {
        await NextShipAsync();
        _link.Receive(Titan);

        JsonElement frame = await NextShipAsync();

        Assert.Equal("live", frame.GetProperty("phase").GetString());
        Assert.Equal("Aegis Avenger Titan", frame.GetProperty("name").GetString());
        Assert.True(frame.GetProperty("states").GetProperty("ship.lights.toggle").GetBoolean());
        Assert.Equal("deploying", frame.GetProperty("gear").GetString());
        Assert.Equal("scm", frame.GetProperty("master_mode").GetString());
        Assert.Equal(98, frame.GetProperty("health").GetInt32());
        Assert.Equal(50, frame.GetProperty("shield_level").GetInt32());

        // Ce que le jeu ne dit pas est absent, et non faux : le train bouge, le VTOL est inconnu.
        Assert.False(frame.GetProperty("states").TryGetProperty("flight.landing_gear.toggle", out _));
        Assert.False(frame.TryGetProperty("vtol", out _));
    }

    [Fact]
    public async Task Le_lien_coupe_efface_le_vaisseau_chez_le_client()
    {
        await NextShipAsync();
        _link.Receive(Titan);
        await NextShipAsync();

        await _link.StopAsync();
        JsonElement frame = await NextShipAsync();

        Assert.Equal("off", frame.GetProperty("phase").GetString());
        Assert.Empty(frame.GetProperty("states").EnumerateObject());
        Assert.False(frame.TryGetProperty("name", out _));
    }

    /// <summary>
    /// Une variation invisible ne part pas : la charge des boucliers frémit vingt fois par
    /// seconde, et le client n'affiche que des pourcentages entiers.
    /// </summary>
    [Fact]
    public async Task Un_fremissement_invisible_ne_part_pas()
    {
        await NextShipAsync();
        _link.Receive(Titan);
        await NextShipAsync();

        await Task.Delay(300);
        _link.Receive(Titan with { ShieldLevel = 0.5001f });
        await Task.Delay(300);
        _link.Receive(Titan with { LightsOn = false });

        JsonElement frame = await NextShipAsync();
        Assert.False(frame.GetProperty("states").GetProperty("ship.lights.toggle").GetBoolean());
    }

    /// <summary>
    /// Deux envois simultanés sur une même WebSocket sont interdits par .NET, qui jette — et le
    /// client était alors débranché. Une rafale doit arriver entière et dans l'ordre.
    /// </summary>
    [Fact]
    public async Task Une_rafale_arrive_entiere_et_dans_l_ordre()
    {
        await NextShipAsync();

        Parallel.For(0, 200, i => _server.Broadcast(new { type = "essai", i }));
        _server.Broadcast(new { type = "fin" });

        int received = 0;

        while ((await NextAsync()).GetProperty("type").GetString() != "fin")
        {
            received++;
        }

        Assert.Equal(200, received);
    }

    private async Task<JsonElement> NextShipAsync()
    {
        while (true)
        {
            JsonElement frame = await NextAsync();

            if (frame.GetProperty("type").GetString() == "ship")
            {
                return frame;
            }
        }
    }

    private async Task<JsonElement> NextAsync()
    {
        using CancellationTokenSource patience = new(TimeSpan.FromSeconds(10));
        byte[] buffer = new byte[8192];
        WebSocketReceiveResult received = await _client.ReceiveAsync(buffer, patience.Token);

        Assert.True(received.EndOfMessage);

        return JsonDocument.Parse(buffer.AsMemory(0, received.Count)).RootElement.Clone();
    }

    [Fact]
    public async Task Les_releves_du_vaisseau_et_du_pilote_partent_aussi()
    {
        await NextShipAsync();
        _link.Receive(Titan with
        {
            HydrogenFuel = 0.7f, QuantumFuel = 0.25f, QuantumActive = true, QuantumEta = 135,
            PilotHealth = 0.8f, Oxygen = 0.9f,
        });

        JsonElement frame = await NextShipAsync();

        Assert.Equal(
            [70, 25, 135, 80, 90],
            new[] { "hydrogen_fuel", "quantum_fuel", "quantum_eta", "pilot_health", "oxygen" }
                .Select(name => frame.GetProperty(name).GetInt32()));

        // A pied, le pilote reste ; le vaisseau s'efface.
        await Task.Delay(300);
        _link.Receive(ShipSnapshot.Nothing with { InGame = true, PilotHealth = 0.8f });
        frame = await NextShipAsync();

        Assert.Equal(80, frame.GetProperty("pilot_health").GetInt32());
        Assert.False(frame.TryGetProperty("hydrogen_fuel", out _));
        Assert.False(frame.TryGetProperty("quantum_eta", out _));
    }

    /// <summary>
    /// Le plugin est en JavaScript : rien d'autre ne relie ce qu'il propose, ce qu'il dessine et ce
    /// qu'Optimus envoie. Un nom changé d'un côté laisserait une touche muette sans une erreur.
    /// </summary>
    [Fact]
    public async Task Chaque_releve_propose_par_le_plugin_existe_vraiment()
    {
        await NextShipAsync();
        _link.Receive(Titan with
        {
            Gear = Deployment.Deployed, HydrogenFuel = 1f, QuantumFuel = 1f, QuantumActive = true,
            QuantumEta = 60, PilotHealth = 1f, Oxygen = 1f,
        });
        JsonElement frame = await NextShipAsync();

        string plugin = Path.Combine(
            Optimus.Core.Tests.TestData.RepositoryRoot, "tools", "streamdeck", "com.optimus.copilot.sdPlugin");
        string code = File.ReadAllText(Path.Combine(plugin, "plugin.js"));
        string panel = File.ReadAllText(Path.Combine(plugin, "inspector.html"));
        panel = panel[panel.IndexOf("id=\"reading\"", StringComparison.Ordinal)..];
        panel = panel[..panel.IndexOf("</select>", StringComparison.Ordinal)];

        string[] readings = System.Text.RegularExpressions.Regex.Matches(panel, "value=\"(\\w+)\"")
            .Select(m => m.Groups[1].Value).ToArray();

        Assert.Equal(10, readings.Length);
        Assert.All(readings, reading => Assert.True(frame.TryGetProperty(reading, out _), $"{reading} n'est pas envoyé"));
        Assert.All(readings.Skip(1), reading => Assert.Contains($"case '{reading}'", code, StringComparison.Ordinal));
    }
}
