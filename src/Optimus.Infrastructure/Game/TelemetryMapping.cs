using Optimus.Core.Game;
using Sc.Game.Telemetry.V1;

namespace Optimus.Infrastructure.Game;

/// <summary>
/// Traduit une trame de CIG en un <see cref="ShipSnapshot"/>.
///
/// <b>Le seul fichier d'Optimus qui connaisse la forme des trames.</b> C'est tout son intérêt :
/// CIG annonce une API susceptible de changer sans compatibilité ascendante d'une version du jeu
/// à l'autre, et quand ce jour viendra il n'y aura qu'ici à regarder. Le moteur, lui, ne voit
/// jamais que des <c>bool?</c>.
///
/// <b>Ce qui n'est pas traduit est volontairement laissé de côté.</b> La trame porte la VRAM, la
/// latence serveur, les contrats en cours, les constantes du vaisseau, la position du joueur. Rien
/// de tout cela ne sert à décider si « éteins les lumières » a quelque chose à éteindre, et un
/// moteur qui en disposerait finirait par s'en servir.
/// </summary>
internal static class TelemetryMapping
{
    /// <summary>
    /// Rend l'instantané correspondant, ou <see cref="ShipSnapshot.Nothing"/> si le joueur n'est
    /// pas en jeu — au menu, en chargement, ou à pied.
    /// </summary>
    public static ShipSnapshot Read(TelemetryStreamResponse frame, ContractMemory? contracts = null)
    {
        ArgumentNullException.ThrowIfNull(frame);

        bool inGame = frame.Game?.State == GameState.InGame;
        TrackedContract? contract = contracts?.Read(frame.Actor?.State?.TrackedContract);

        // A pied, la trame n'a pas de vehicule : il n'y a rien a observer, et le dire est plus
        // honnete que de rendre un vaisseau dont tous les champs seraient faux.
        if (!inGame || frame.Vehicle?.State is not VehicleState vehicle)
        {
            return ShipSnapshot.Nothing with
            {
                InGame = inGame,
                Location = inGame ? Where(frame) : null,
                Oxygen = inGame ? Filled(frame.Actor?.Vitals?.Oxygen) : null,
                Contract = inGame ? contract : null,
                PilotHealth = inGame ? Filled(frame.Actor?.Vitals?.Health) : null,
            };
        }

        VehiclePowerState? power = vehicle.Power;
        VehicleFlightState? flight = vehicle.Flight?.State;
        VehicleDoorState? doors = vehicle.Doors;

        return new ShipSnapshot(
            VehicleName: string.IsNullOrWhiteSpace(vehicle.Name) ? vehicle.ClassName : vehicle.Name,
            InGame: true,
            InVehicle: true,
            LightsOn: vehicle.LightsEnabled,
            DoorsOpen: Opened(doors),
            DoorsLocked: Locked(doors),
            Powerplants: power?.Powerplants,
            Engines: power?.Engines,
            Weapons: power?.Weapons,
            Coolers: power?.Coolers,
            LifeSupport: power?.LifeSupport,
            ShieldGenerators: power?.ShieldGenerators,
            Shields: power?.ShieldEmitters,
            Gear: Deployed(flight?.Gear),
            Vtol: Deployed(flight?.Vtol),
            MasterMode: Mode(vehicle.MasterMode?.Mode),
            MasterModeSpooled: vehicle.MasterMode?.Spooled ?? true,
            Landed: flight?.IsLanded,
            Health: vehicle.HasHealth ? vehicle.Health : null,
            ShieldLevel: vehicle.Shields?.Level,
            QuantumActive: Traveling(vehicle.QuantumTravel?.State),
            Location: Where(frame),
            QuantumDestination: Named(vehicle.QuantumTravel?.Destination?.DisplayName),
            QuantumEta: vehicle.QuantumTravel is { HasEtaSeconds: true } travel
                ? (int)Math.Clamp(Math.Round(travel.EtaSeconds), 0, 86400)
                : null,
            Shape: vehicle.Type switch
            {
                VehicleType.Ground => ShipShape.Ground,
                VehicleType.Gravlev => ShipShape.Bike,
                _ => ShipDrawing.Recognize(vehicle.ClassName),
            },

            // Au centième : la charge bouge à chaque trame, et l'écran n'en montre pas davantage.
            Faces: vehicle.Shields is { } shields
                ? ShieldFaces.From(shields.Faces.Select(f => MathF.Round(f, 2)).ToArray())
                : null,
            Alerts: vehicle.Annunciators is { } lamps
                ? new ShipAlerts(
                    Lit(lamps.Pwr), Lit(lamps.Wpn), Lit(lamps.Thr), Lit(lamps.Shld),
                    Lit(lamps.Cool), Lit(lamps.Qdrv), Lit(lamps.Radr), Lit(lamps.Misl))
                : default,
            HydrogenFuel: vehicle.Flight?.Instruments is { } gauges ? MathF.Round(gauges.HydrogenFuel, 2) : null,
            QuantumFuel: vehicle.Flight?.Instruments is { HasQuantumFuel: true } tank
                ? MathF.Round(tank.QuantumFuel, 2)
                : null,
            Oxygen: Filled(frame.Actor?.Vitals?.Oxygen),
            Contract: contract,
            PilotHealth: Filled(frame.Actor?.Vitals?.Health));
    }

    /// <summary>Une jauge du pilote, entre 0 et 1. Sans maximum, elle ne dit rien.</summary>
    private static float? Filled(Gauge? gauge) =>
        gauge is { Max: > 0 } ? MathF.Round(gauge.Current / gauge.Max, 2) : null;

    /// <summary>
    /// Clignotant ou fixe, un voyant dit la même gravité. « Éteint » n'est pas une alerte : c'est un
    /// système que le pilote a coupé, et sa case le montre déjà.
    /// </summary>
    private static ShipAlert Lit(VehicleAnnunciator.Types.AnnunciatorState state) => state switch
    {
        VehicleAnnunciator.Types.AnnunciatorState.MinorFlashing
            or VehicleAnnunciator.Types.AnnunciatorState.MinorOn => ShipAlert.Minor,
        VehicleAnnunciator.Types.AnnunciatorState.MajorFlashing
            or VehicleAnnunciator.Types.AnnunciatorState.MajorOn => ShipAlert.Major,
        _ => ShipAlert.None,
    };

    /// <summary>
    /// Où est le joueur, en une seule ligne. Une ligne plutôt qu'une liste : deux instantanés se
    /// comparent par valeur, et deux listes identiques seraient toujours « différentes ».
    /// </summary>
    private static string? Where(TelemetryStreamResponse frame) => Named(string.Join(
        Core.StarMap.StarMapCatalog.PathSeparator,
        frame.Actor?.State?.Location?.Hierarchy
            .Select(l => l.DisplayName).Where(n => !string.IsNullOrWhiteSpace(n)) ?? []));

    private static string? Named(string? text) => string.IsNullOrWhiteSpace(text) ? null : text;

    private static bool? Opened(VehicleDoorState? doors) => doors?.OpenState switch
    {
        VehicleDoorState.Types.DoorOpenState.Opened => true,
        VehicleDoorState.Types.DoorOpenState.Closed => false,
        _ => null,
    };

    private static bool? Locked(VehicleDoorState? doors) => doors?.LockState switch
    {
        VehicleDoorState.Types.DoorLockState.Locked => true,
        VehicleDoorState.Types.DoorLockState.Unlocked => false,
        _ => null,
    };

    private static Deployment Deployed(VehicleComponentDeploymentState? state) => state switch
    {
        VehicleComponentDeploymentState.Retracted => Deployment.Retracted,
        VehicleComponentDeploymentState.Deploying => Deployment.Deploying,
        VehicleComponentDeploymentState.Deployed => Deployment.Deployed,
        VehicleComponentDeploymentState.Retracting => Deployment.Retracting,
        _ => Deployment.Unknown,
    };

    private static ShipMasterMode Mode(VehicleMasterMode? mode) => mode switch
    {
        VehicleMasterMode.Navigation => ShipMasterMode.Navigation,
        VehicleMasterMode.Scm => ShipMasterMode.Scm,
        VehicleMasterMode.Stealth => ShipMasterMode.Stealth,
        _ => ShipMasterMode.Unknown,
    };

    /// <summary>
    /// Le quantum est-il « en train de se passer » ?
    ///
    /// L'alignement compte autant que le voyage : c'est déjà une manœuvre engagée, et un copilote
    /// qui annoncerait « quantum inactif » pendant le calibrage dirait une chose fausse au moment
    /// précis où le pilote attend le contraire.
    /// </summary>
    private static bool Traveling(QuantumTravelState? state) =>
        state is QuantumTravelState.Aligning or QuantumTravelState.Traveling;
}
