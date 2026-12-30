using Optimus.Core.Game;
using Optimus.Infrastructure.Game;
using Sc.Game.Telemetry.V1;

namespace Optimus.Infrastructure.Tests;

/// <summary>Où est le joueur et où mène son saut, lus dans la trame du jeu.</summary>
public sealed class TelemetryLocationTests
{
    private static TelemetryStreamResponse Frame(GameState state, params string[] places)
    {
        ActorLocation location = new();
        location.Hierarchy.AddRange(places.Select(p => new LocationName { DisplayName = p }));

        return new TelemetryStreamResponse
        {
            Game = new() { State = state },
            Actor = new() { State = new() { Location = location } },
        };
    }

    [Fact]
    public void A_pied_on_sait_ou_l_on_est()
    {
        ShipSnapshot read = TelemetryMapping.Read(Frame(GameState.InGame, "Stanton", "Hurston", "", "Lorville"));

        Assert.False(read.InVehicle);
        Assert.Equal("Stanton › Hurston › Lorville", read.Location);
    }

    [Fact]
    public void Au_menu_on_n_est_nulle_part() =>
        Assert.Equal(ShipSnapshot.Nothing, TelemetryMapping.Read(Frame(GameState.FrontEnd, "Stanton")));

    [Fact]
    public void Un_lieu_inconnu_n_est_pas_un_texte_vide() =>
        Assert.Null(TelemetryMapping.Read(Frame(GameState.InGame)).Location);

    [Fact]
    public void Le_saut_dit_ou_il_mene_et_quand_il_arrive()
    {
        TelemetryStreamResponse frame = Frame(GameState.InGame, "Stanton");
        frame.Vehicle = new()
        {
            State = new()
            {
                Name = "Titan",
                QuantumTravel = new()
                {
                    State = QuantumTravelState.Traveling,
                    Destination = new() { DisplayName = "microTech" },
                    EtaSeconds = 41.6f,
                },
            },
        };

        ShipSnapshot read = TelemetryMapping.Read(frame);

        Assert.Equal(("Stanton", "microTech", 42), (read.Location, read.QuantumDestination, read.QuantumEta));

        // Deux trames identiques doivent rester égales, sans quoi l'écran se redessinerait sans fin.
        Assert.Equal(read, TelemetryMapping.Read(frame.Clone()));

        frame.Vehicle.State.QuantumTravel = new() { State = QuantumTravelState.Idle };
        read = TelemetryMapping.Read(frame);

        Assert.Equal((null, null), (read.QuantumDestination, read.QuantumEta));
    }

    [Fact]
    public void Le_vaisseau_dit_sa_forme_ses_faces_et_ses_pannes()
    {
        VehicleShields shields = new();
        shields.Faces.AddRange([1f, 0.504f, 0.25f, 0f]);

        TelemetryStreamResponse frame = Frame(GameState.InGame);
        frame.Vehicle = new()
        {
            State = new()
            {
                ClassName = "AEGS_Gladius",
                Type = VehicleType.Spaceship,
                Shields = shields,
                Annunciators = new()
                {
                    Pwr = VehicleAnnunciator.Types.AnnunciatorState.Off,
                    Wpn = VehicleAnnunciator.Types.AnnunciatorState.MinorFlashing,
                    Thr = VehicleAnnunciator.Types.AnnunciatorState.MajorOn,
                    Misl = VehicleAnnunciator.Types.AnnunciatorState.MajorFlashing,
                    Radr = VehicleAnnunciator.Types.AnnunciatorState.Nominal,
                },
            },
        };

        ShipSnapshot read = TelemetryMapping.Read(frame);

        Assert.Equal(ShipShape.Fighter, read.Shape);
        Assert.Equal(new ShieldFaces(4, 1f, 0.5f, 0.25f, 0f), read.Faces);
        Assert.Equal(
            new ShipAlerts(Weapons: ShipAlert.Minor, Thrusters: ShipAlert.Major, Missile: ShipAlert.Major),
            read.Alerts);

        // Deux trames identiques restent égales, faces comprises.
        Assert.Equal(read, TelemetryMapping.Read(frame.Clone()));

        frame.Vehicle.State.Type = VehicleType.Ground;
        frame.Vehicle.State.Shields = null;
        read = TelemetryMapping.Read(frame);

        Assert.Equal((ShipShape.Ground, null), (read.Shape, read.Faces));
    }

    [Fact]
    public void Les_reservoirs_et_l_oxygene_se_lisent()
    {
        TelemetryStreamResponse frame = Frame(GameState.InGame);
        frame.Actor ??= new();
        frame.Actor.Vitals = new() { Oxygen = new() { Current = 45f, Max = 100f }, Health = new() { Current = 60f, Max = 80f } };

        // A pied : l'oxygene, et rien d'autre.
        ShipSnapshot walking = TelemetryMapping.Read(frame);
        Assert.Equal((0.45f, null, null), (walking.Oxygen, walking.HydrogenFuel, walking.QuantumFuel));
        Assert.Equal(0.75f, walking.PilotHealth);

        frame.Vehicle = new() { State = new() { Flight = new() { Instruments = new() { HydrogenFuel = 0.604f } } } };
        ShipSnapshot flying = TelemetryMapping.Read(frame);
        Assert.Equal((0.45f, 0.6f, null), (flying.Oxygen, flying.HydrogenFuel, flying.QuantumFuel));
        Assert.Equal(0.75f, flying.PilotHealth);

        frame.Vehicle.State.Flight.Instruments.QuantumFuel = 0.25f;
        frame.Actor.Vitals.Oxygen.Max = 0;
        flying = TelemetryMapping.Read(frame);
        Assert.Equal((null, 0.25f), (flying.Oxygen, flying.QuantumFuel));
    }

    /// <summary>Le jeu n'envoie le détail d'un contrat qu'une fois. Il faut s'en souvenir.</summary>
    [Fact]
    public void Le_contrat_suivi_se_retient_d_une_trame_a_l_autre()
    {
        ContractMemory memory = new();
        TelemetryStreamResponse frame = Frame(GameState.InGame, "Stanton");
        Assert.Null(TelemetryMapping.Read(frame, memory).Contract);

        ActorContract tracked = new() { Revision = 4 };
        frame.Actor.State.TrackedContract = tracked;
        Assert.Equal(new TrackedContract(), TelemetryMapping.Read(frame, memory).Contract);

        tracked.Details = new()
        {
            Title = "Livraison",
            CurrentObjective = new() { Text = "Deliver 3/5 boxes" },
            ObjectivesCompleted = 1,
            ObjectivesTotal = 4,
            EndsAtUnixMs = 1_800_000_000_000,
        };
        TrackedContract expected = new(
            "Livraison", "Deliver 3/5 boxes", 1, 4, DateTimeOffset.FromUnixTimeMilliseconds(1_800_000_000_000));
        Assert.Equal(expected, TelemetryMapping.Read(frame, memory).Contract);

        tracked.Details = null;
        Assert.Equal(expected, TelemetryMapping.Read(frame, memory).Contract);

        // En vaisseau aussi.
        frame.Vehicle = new() { State = new() };
        Assert.Equal(expected, TelemetryMapping.Read(frame, memory).Contract);

        // Abandonné, il ne doit pas resservir de titre au contrat suivant.
        frame.Actor.State.TrackedContract = null;
        Assert.Null(TelemetryMapping.Read(frame, memory).Contract);
        frame.Actor.State.TrackedContract = new() { Revision = 5 };
        Assert.Equal(new TrackedContract(), TelemetryMapping.Read(frame, memory).Contract);
    }
}
