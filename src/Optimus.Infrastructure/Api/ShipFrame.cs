using Optimus.Core.Game;
using Optimus.Infrastructure.Game;

namespace Optimus.Infrastructure.Api;

/// <summary>
/// Le vaisseau tel que l'API le montre, dans <c>/api/status</c> et sur <c>/ws/events</c>.
///
/// Un champ que le jeu n'a pas renseigné est <b>absent</b> du JSON, jamais faux. Un client qui
/// veut allumer un bouton lit <see cref="States"/>, dont les clés sont les commandes du catalogue :
/// il n'a pas à connaître la correspondance entre une commande et un organe du vaisseau.
/// </summary>
public sealed record ShipFrame(
    TelemetryPhase Phase,
    bool InVehicle,
    string? Name,
    IReadOnlyDictionary<string, bool> States,
    Deployment? Gear,
    Deployment? Vtol,
    ShipMasterMode? MasterMode,
    bool? Landed,
    int? Health,
    int? ShieldLevel,
    bool? Quantum,
    int? QuantumEta,
    int? HydrogenFuel,
    int? QuantumFuel,
    int? PilotHealth,
    int? Oxygen)
{
    public string Type => "ship";

    public static ShipFrame From(TelemetryLink link)
    {
        ArgumentNullException.ThrowIfNull(link);

        ShipSnapshot ship = link.Snapshot;

        return new ShipFrame(
            link.Phase,
            ship.InVehicle,
            ship.InVehicle ? ship.VehicleName : null,
            ship.Observations(),
            ship.Gear == Deployment.Unknown ? null : ship.Gear,
            ship.Vtol == Deployment.Unknown ? null : ship.Vtol,
            ship.MasterMode == ShipMasterMode.Unknown ? null : ship.MasterMode,
            ship.Landed,
            ShipReadout.ToPercent(ship.Health),
            ShipReadout.ToPercent(ship.ShieldLevel),
            ship.InVehicle ? ship.QuantumActive : null,
            ship.QuantumActive ? ship.QuantumEta : null,
            ShipReadout.ToPercent(ShipReadout.HydrogenOf(ship)),
            ShipReadout.ToPercent(ship.QuantumFuel),
            ShipReadout.ToPercent(ship.PilotHealth),
            ShipReadout.ToPercent(ship.Oxygen));
    }
}
