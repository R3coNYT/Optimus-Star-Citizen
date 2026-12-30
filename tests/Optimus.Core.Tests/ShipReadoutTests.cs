using Optimus.Core.Game;

namespace Optimus.Core.Tests;

/// <summary>
/// Ce que le Cockpit montre du vaisseau.
///
/// Une seule règle compte vraiment : ce que le jeu n'a pas dit ne s'affiche pas. Une case
/// « Portes : fermées » sur un vaisseau qui n'en rapporte pas serait une invention.
/// </summary>
public sealed class ShipReadoutTests
{
    private static readonly ShipSnapshot Flying = new(
        VehicleName: "Aegis Avenger Titan", InGame: true, InVehicle: true);

    [Fact]
    public void Ce_que_le_jeu_ne_dit_pas_ne_s_affiche_pas()
    {
        Assert.Empty(ShipReadout.From(Flying));
        Assert.Empty(ShipReadout.From(ShipSnapshot.Nothing));
    }

    [Fact]
    public void Un_feu_allume_se_distingue_d_un_feu_eteint()
    {
        ShipReadout on = Assert.Single(ShipReadout.From(Flying with { LightsOn = true }));
        ShipReadout off = Assert.Single(ShipReadout.From(Flying with { LightsOn = false }));

        Assert.Equal(("Ship.Lights", "Ship.On", ReadoutTone.Active), (on.LabelKey, on.ValueKey, on.Tone));
        Assert.Equal(("Ship.Lights", "Ship.Off", ReadoutTone.Idle), (off.LabelKey, off.ValueKey, off.Tone));
    }

    [Theory]
    [InlineData(Deployment.Deploying)]
    [InlineData(Deployment.Retracting)]
    public void Un_train_en_mouvement_se_dit_en_mouvement(Deployment gear)
    {
        ShipReadout readout = Assert.Single(ShipReadout.From(Flying with { Gear = gear }));

        Assert.Equal(("Ship.Gear", "Ship.Moving"), (readout.LabelKey, readout.ValueKey));
    }

    [Theory]
    [InlineData(1f, 100, ReadoutTone.Nominal)]
    [InlineData(0.454f, 45, ReadoutTone.Attention)]
    [InlineData(0.1f, 10, ReadoutTone.Critical)]
    [InlineData(1.2f, 100, ReadoutTone.Nominal)]
    [InlineData(0.004f, 1, ReadoutTone.Critical)]
    public void L_etat_general_se_lit_en_pourcentage(float health, int percent, ReadoutTone tone)
    {
        ShipReadout readout = Assert.Single(ShipReadout.From(Flying with { Health = health }));

        Assert.Equal((percent, tone), (readout.Percent!.Value, readout.Tone));
        Assert.Null(readout.ValueKey);
    }

    /// <summary>Les états publiés sont ceux qu'Optimus emploie lui-même pour dire « déjà fait ».</summary>
    [Fact]
    public void Les_etats_publies_sont_ceux_que_le_moteur_consulte()
    {
        ShipSnapshot ship = Flying with
        {
            LightsOn = true, DoorsOpen = false, DoorsLocked = true, Powerplants = true, Engines = false,
            Weapons = true, ShieldGenerators = false, Gear = Deployment.Deployed, Vtol = Deployment.Retracted,
        };

        IReadOnlyDictionary<string, bool> states = ship.Observations();

        Assert.Equal(9, states.Count);
        Assert.All(states, state => Assert.Equal(ship.Observed(state.Key), state.Value));
        Assert.Empty(ShipSnapshot.Nothing.Observations());
    }

    /// <summary>
    /// Les clés passent par une variable : <c>LocalizationKeyTests</c>, qui cherche des littéraux
    /// dans l'application, ne les verrait pas.
    /// </summary>
    [Theory]
    [InlineData("fr")]
    [InlineData("en")]
    public void Chaque_indicateur_a_son_texte(string language)
    {
        string strings = File.ReadAllText(Path.Combine(
            TestData.RepositoryRoot, "src", "Optimus.App", "Localization", $"Strings.{language}.xaml"));

        ShipSnapshot full = Flying with
        {
            LightsOn = true, DoorsOpen = true, DoorsLocked = true, Powerplants = true, Engines = true,
            Weapons = true, ShieldGenerators = true, Health = 1, ShieldLevel = 1, QuantumActive = true,
            HydrogenFuel = 1, QuantumFuel = 1, QuantumEta = 60, PilotHealth = 1, Oxygen = 1,
            Alerts = new ShipAlerts(
                ShipAlert.Minor, ShipAlert.Major, ShipAlert.Minor, ShipAlert.Major,
                ShipAlert.Minor, ShipAlert.Major, ShipAlert.Minor, ShipAlert.Major),
        };

        IEnumerable<ShipSnapshot> cases =
            from gear in Enum.GetValues<Deployment>()
            from mode in Enum.GetValues<ShipMasterMode>()
            select full with { Gear = gear, Vtol = gear, MasterMode = mode };

        IEnumerable<string> keys = cases
            .Append(full with
            {
                LightsOn = false, DoorsOpen = false, DoorsLocked = false,
            })
            .SelectMany(ShipReadout.From)
            .SelectMany(r => new[] { r.LabelKey, r.ValueKey })
            .OfType<string>()
            .Distinct();

        Assert.All(keys, key => Assert.Contains($"x:Key=\"{key}\"", strings, StringComparison.Ordinal));
    }

    [Fact]
    public void Les_reservoirs_et_l_heure_d_arrivee_s_affichent()
    {
        IReadOnlyList<ShipReadout> readouts = ShipReadout.From(Flying with
        {
            HydrogenFuel = 0.7f, QuantumFuel = 0.25f, QuantumActive = true, QuantumEta = 135,
        });

        Assert.Equal(
            [
                new("Ship.Hydrogen", null, 70, ReadoutTone.Nominal),
                new("Ship.JumpFuel", null, 25, ReadoutTone.Critical),
                new("Ship.Quantum", "Ship.Engaged", null, ReadoutTone.Active),
                new("Ship.Arrival", null, null, ReadoutTone.Active, 135),
            ],
            readouts);

        // Le jeu laisse parfois une heure d'arrivée derrière un saut fini.
        Assert.Empty(ShipReadout.From(Flying with { QuantumEta = 135 }));
    }

    [Fact]
    public void Un_vehicule_sans_reservoir_n_affiche_pas_zero()
    {
        Assert.Empty(ShipReadout.From(Flying with { Shape = ShipShape.Ground, HydrogenFuel = 0f }));
        Assert.Equal(0, Assert.Single(ShipReadout.From(Flying with { HydrogenFuel = 0f })).Percent);
    }

    /// <summary>La santé et l'oxygène suivent le pilote, pas le vaisseau.</summary>
    [Fact]
    public void Le_pilote_se_lit_aussi_a_pied()
    {
        ShipSnapshot walking = ShipSnapshot.Nothing with { InGame = true, PilotHealth = 0.8f, Oxygen = 0.4f };
        ShipReadout[] pilot =
        [
            new("Ship.PilotHealth", null, 80, ReadoutTone.Nominal),
            new("Ship.Oxygen", null, 40, ReadoutTone.Attention),
        ];

        Assert.Equal(pilot, ShipReadout.From(walking));
        Assert.Equal(pilot, ShipReadout.From(Flying with { PilotHealth = 0.8f, Oxygen = 0.4f }));
    }
}
