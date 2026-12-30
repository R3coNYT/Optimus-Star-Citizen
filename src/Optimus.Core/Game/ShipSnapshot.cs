namespace Optimus.Core.Game;

/// <summary>Position d'un organe escamotable : train, VTOL, transformation.</summary>
public enum Deployment
{
    /// <summary>Le jeu ne le dit pas, ou le vaisseau n'en a pas.</summary>
    Unknown,

    Retracted,
    Deploying,
    Deployed,
    Retracting,
}

/// <summary>Mode principal du vaisseau.</summary>
public enum ShipMasterMode
{
    /// <summary>Non rapporté, ou vaisseau sans modes.</summary>
    Unknown,

    Navigation,
    Scm,
    Stealth,
}

/// <summary>
/// Ce que le jeu rapporte du vaisseau, à un instant donné.
///
/// <b>Pourquoi un type à nous plutôt que la trame de CIG.</b> Trois raisons, et la troisième
/// suffirait. D'abord <c>Optimus.Core</c> ne dépend d'aucune bibliothèque de transport : y faire
/// entrer gRPC le rendrait inéprouvable ailleurs qu'avec un jeu lancé. Ensuite CIG prévient que
/// son API changera sans compatibilité ascendante ; une trame qui se renomme ne doit casser qu'un
/// seul fichier, celui qui traduit. Enfin la trame brute porte cent fois ce dont le moteur a
/// besoin — la VRAM, la latence serveur, les contrats — et un moteur qui voit tout finit par s'en
/// servir.
///
/// <b>Les <c>bool?</c> sont délibérés.</b> <c>null</c> ne veut pas dire « faux » : il veut dire
/// « le jeu ne l'a pas dit », ce qui arrive pour tout vaisseau dépourvu de l'organe en question —
/// un Aurora n'a pas d'émetteurs de bouclier à signaler. Confondre les deux ferait dire à Optimus
/// « les boucliers sont éteints » là où la réponse honnête est « ce vaisseau n'en a pas ».
/// </summary>
/// <param name="VehicleName">Nom affichable du vaisseau, pour que le pilote reconnaisse la source.</param>
/// <param name="InGame">Le joueur est en jeu, et non au menu ni en chargement.</param>
/// <param name="InVehicle">Le joueur pilote quelque chose. Faux à pied : le vaisseau est alors inconnu.</param>
/// <param name="Location">Où est le joueur, du système au lieu précis, tel que le jeu le nomme. Connu même à pied.</param>
/// <param name="QuantumDestination">Où mène le saut en cours, ou <c>null</c>.</param>
/// <param name="QuantumEta">Secondes avant l'arrivée du saut, ou <c>null</c>.</param>
/// <param name="Shape">La silhouette qui le représente.</param>
/// <param name="Faces">Les boucliers face par face, ou <c>null</c> s'il n'en a pas.</param>
/// <param name="Alerts">Les voyants de panne allumés.</param>
/// <param name="HydrogenFuel">Le réservoir d'hydrogène, entre 0 et 1.</param>
/// <param name="QuantumFuel">Le réservoir quantum, ou <c>null</c> si le vaisseau n'en a pas.</param>
/// <param name="Oxygen">L'oxygène dans le sang du pilote, entre 0 et 1. Connu même à pied.</param>
/// <param name="Contract">Le contrat suivi, ou <c>null</c> s'il n'y en a pas. Connu même à pied.</param>
/// <param name="PilotHealth">La santé du pilote, entre 0 et 1. Connue même à pied.</param>
public sealed record ShipSnapshot(
    string VehicleName = "",
    bool InGame = false,
    bool InVehicle = false,
    bool? LightsOn = null,
    bool? DoorsOpen = null,
    bool? DoorsLocked = null,
    bool? Powerplants = null,
    bool? Engines = null,
    bool? Weapons = null,
    bool? Coolers = null,
    bool? LifeSupport = null,
    bool? ShieldGenerators = null,
    bool? Shields = null,
    Deployment Gear = Deployment.Unknown,
    Deployment Vtol = Deployment.Unknown,
    ShipMasterMode MasterMode = ShipMasterMode.Unknown,
    bool MasterModeSpooled = true,
    bool? Landed = null,
    float? Health = null,
    float? ShieldLevel = null,
    bool QuantumActive = false,
    string? Location = null,
    string? QuantumDestination = null,
    int? QuantumEta = null,
    ShipShape Shape = ShipShape.Multirole,
    ShieldFaces? Faces = null,
    ShipAlerts Alerts = default,
    float? HydrogenFuel = null,
    float? QuantumFuel = null,
    float? Oxygen = null,
    TrackedContract? Contract = null,
    float? PilotHealth = null)
{
    /// <summary>Rien d'observé. Ce que vaut la télémétrie éteinte, ou coupée.</summary>
    public static ShipSnapshot Nothing { get; } = new();

    /// <summary>Le mode de combat, tel que <c>MacroFacts</c> l'entend — SCM.</summary>
    public bool? CombatActive => MasterMode switch
    {
        ShipMasterMode.Scm => true,
        ShipMasterMode.Navigation or ShipMasterMode.Stealth => false,
        _ => null,
    };

    /// <summary>
    /// L'état observé d'une bascule du catalogue, ou <c>null</c> si le jeu ne le rapporte pas.
    ///
    /// <b>Cette table est le seul endroit où un identifiant de commande rencontre un champ de
    /// CIG.</b> Elle est volontairement courte : n'y figurent que les commandes dont la
    /// correspondance ne demande aucune interprétation. <c>ship.flightready</c> en est absente
    /// parce que « prêt au vol » n'est pas un champ mais un faisceau d'indices — l'alimentation,
    /// le train, le mode — et qu'un faisceau se discute. Mieux vaut n'en rien dire que de décider
    /// à la place du pilote ce que « prêt » signifie.
    ///
    /// Ce que l'on ne sait pas rendre, <see cref="Execution.ToggleBelief"/> continue de le
    /// supposer comme avant. Les deux sources cohabitent : la télémétrie ne remplace la croyance
    /// que là où elle a quelque chose à dire.
    /// </summary>
    public bool? Observed(string commandId)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(commandId);

        if (!InVehicle)
        {
            return null;
        }

        return commandId switch
        {
            "ship.lights.toggle" => LightsOn,
            "ship.doors.toggle" => DoorsOpen,
            "ship.doorlocks.toggle" => DoorsLocked,
            "ship.power.toggle" => Powerplants,
            "ship.engines.toggle" => Engines,
            "ship.weapons.toggle" => Weapons,
            "ship.shields.toggle" => ShieldGenerators,

            // Deploying et Retracting sont en mouvement : dire « sorti » pendant que ça sort
            // ferait refuser l'ordre inverse au pire moment, celui ou le pilote se ravise.
            "flight.landing_gear.toggle" => Settled(Gear),
            "flight.vtol.toggle" => Settled(Vtol),

            _ => null,
        };
    }

    /// <summary>
    /// Les commandes que <see cref="Observed"/> sait renseigner. Une ligne ajoutée là-bas doit
    /// l'être ici, sans quoi l'écran et le Stream Deck l'ignoreraient.
    /// </summary>
    private static readonly string[] Observable =
    [
        "ship.lights.toggle", "ship.doors.toggle", "ship.doorlocks.toggle", "ship.power.toggle",
        "ship.engines.toggle", "ship.weapons.toggle", "ship.shields.toggle",
        "flight.landing_gear.toggle", "flight.vtol.toggle",
    ];

    /// <summary>Tout ce que le jeu dit en ce moment, commande par commande. Les muettes sont absentes.</summary>
    public IReadOnlyDictionary<string, bool> Observations()
    {
        Dictionary<string, bool> states = new(StringComparer.Ordinal);

        foreach (string command in Observable)
        {
            if (Observed(command) is bool state)
            {
                states[command] = state;
            }
        }

        return states;
    }

    private static bool? Settled(Deployment state) => state switch
    {
        Deployment.Deployed => true,
        Deployment.Retracted => false,
        _ => null,
    };
}
