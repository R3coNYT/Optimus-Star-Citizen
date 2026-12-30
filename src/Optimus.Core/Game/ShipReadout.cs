using System.Globalization;

namespace Optimus.Core.Game;

/// <summary>Ce que la couleur d'un indicateur veut dire. Une couleur, un sens.</summary>
public enum ReadoutTone
{
    Idle,
    Active,
    Nominal,
    Attention,
    Critical,
}

/// <summary>
/// Un indicateur du Cockpit.
///
/// Porte des clés de traduction et non des textes : l'écran change de langue sans que le vaisseau
/// ait bougé.
/// </summary>
/// <param name="LabelKey">Ce qui est mesuré.</param>
/// <param name="ValueKey">L'état, en clé de traduction. Nul pour un pourcentage.</param>
/// <param name="Percent">La valeur, de 0 à 100. Nulle pour un état.</param>
/// <param name="Seconds">Une durée, en secondes. Nulle pour tout le reste.</param>
public sealed record ShipReadout(
    string LabelKey, string? ValueKey, int? Percent, ReadoutTone Tone, int? Seconds = null)
{
    /// <summary>
    /// Les indicateurs à montrer, dans l'ordre de lecture.
    ///
    /// <b>Ce que le jeu n'a pas dit n'y figure pas</b> : un vaisseau sans VTOL n'a pas de case
    /// « VTOL : rentré ».
    /// </summary>
    public static IReadOnlyList<ShipReadout> From(ShipSnapshot ship)
    {
        ArgumentNullException.ThrowIfNull(ship);

        List<ShipReadout> readouts = [];

        if (!ship.InVehicle)
        {
            Pilot();
            return readouts;
        }

        // Ce qui va mal d'abord : c'est la seule case qu'on lit en plein combat.
        Alert("Ship.Missile", ship.Alerts.Missile, "Ship.Incoming", "Ship.Incoming");
        Alert("Ship.Power", ship.Alerts.Power);
        Alert("Ship.Weapons", ship.Alerts.Weapons);
        Alert("Ship.Thrusters", ship.Alerts.Thrusters);
        Alert("Ship.Shields", ship.Alerts.Shields);
        Alert("Ship.Cooling", ship.Alerts.Cooling);
        Alert("Ship.Quantum", ship.Alerts.Quantum);
        Alert("Ship.Radar", ship.Alerts.Radar);

        Level("Ship.Health", ship.Health);
        Level("Ship.ShieldLevel", ship.ShieldLevel);
        Level("Ship.Hydrogen", HydrogenOf(ship));
        Level("Ship.JumpFuel", ship.QuantumFuel);

        switch (ship.MasterMode)
        {
            case ShipMasterMode.Navigation: Show("Ship.Mode", "Ship.Navigation", ReadoutTone.Idle); break;
            case ShipMasterMode.Scm: Show("Ship.Mode", "Ship.Scm", ReadoutTone.Attention); break;
            case ShipMasterMode.Stealth: Show("Ship.Mode", "Ship.Stealth", ReadoutTone.Active); break;
        }

        if (ship.QuantumActive)
        {
            Show("Ship.Quantum", "Ship.Engaged", ReadoutTone.Active);

            if (ship.QuantumEta is int eta)
            {
                readouts.Add(new ShipReadout("Ship.Arrival", null, null, ReadoutTone.Active, eta));
            }
        }

        Switch("Ship.Power", ship.Powerplants);
        Switch("Ship.Engines", ship.Engines);
        Switch("Ship.Shields", ship.ShieldGenerators);
        Switch("Ship.Weapons", ship.Weapons);
        Switch("Ship.Lights", ship.LightsOn);
        Switch("Ship.Doors", ship.DoorsOpen, "Ship.Open", "Ship.Closed");
        Switch("Ship.Locks", ship.DoorsLocked, "Ship.Locked", "Ship.Unlocked");
        Moving("Ship.Gear", ship.Gear);
        Moving("Ship.Vtol", ship.Vtol);
        Pilot();

        return readouts;

        // Ces deux-là suivent le pilote : ils valent à pied comme aux commandes.
        void Pilot()
        {
            Level("Ship.PilotHealth", ship.PilotHealth);
            Level("Ship.Oxygen", ship.Oxygen);
        }

        void Show(string label, string value, ReadoutTone tone) =>
            readouts.Add(new ShipReadout(label, value, null, tone));

        void Alert(string label, ShipAlert alert, string minor = "Ship.AlertMinor", string major = "Ship.AlertMajor")
        {
            if (alert != ShipAlert.None)
            {
                Show(
                    label,
                    alert == ShipAlert.Major ? major : minor,
                    alert == ShipAlert.Major ? ReadoutTone.Critical : ReadoutTone.Attention);
            }
        }

        void Switch(string label, bool? state, string on = "Ship.On", string off = "Ship.Off")
        {
            if (state is bool known)
            {
                Show(label, known ? on : off, known ? ReadoutTone.Active : ReadoutTone.Idle);
            }
        }

        void Moving(string label, Deployment state)
        {
            switch (state)
            {
                case Deployment.Deployed: Show(label, "Ship.Deployed", ReadoutTone.Active); break;
                case Deployment.Retracted: Show(label, "Ship.Retracted", ReadoutTone.Idle); break;
                case Deployment.Deploying or Deployment.Retracting:
                    Show(label, "Ship.Moving", ReadoutTone.Attention);
                    break;
            }
        }

        void Level(string label, float? ratio)
        {
            if (ToPercent(ratio) is int percent)
            {
                readouts.Add(new ShipReadout(label, null, percent, ToneOf(percent)));
            }
        }
    }

    /// <summary>La valeur telle qu'elle se lit, au Cockpit comme sur la tablette.</summary>
    public string Text(Func<string, string> translate) => this switch
    {
        { ValueKey: string key } => translate(key),
        { Seconds: int seconds } => string.Create(CultureInfo.InvariantCulture, $"{seconds / 60}:{seconds % 60:00}"),
        _ => string.Create(CultureInfo.InvariantCulture, $"{Percent} %"),
    };

    /// <summary>
    /// L'hydrogène, ou <c>null</c> si le véhicule n'a pas de réservoir : le jeu rend alors zéro, ce
    /// qui passerait pour une panne sèche.
    /// </summary>
    public static float? HydrogenOf(ShipSnapshot ship) =>
        ship.Shape is ShipShape.Ground or ShipShape.Bike && ship.HydrogenFuel is null or 0
            ? null
            : ship.HydrogenFuel;

    /// <summary>La couleur d'une jauge, la même dans les cases et sur la silhouette.</summary>
    public static ReadoutTone ToneOf(int percent) => percent switch
    {
        >= 60 => ReadoutTone.Nominal,
        >= 30 => ReadoutTone.Attention,
        _ => ReadoutTone.Critical,
    };

    /// <summary>Un taux en pourcentage entier. Zéro veut dire zéro : un reste s'affiche « 1 ».</summary>
    public static int? ToPercent(float? ratio) => ratio switch
    {
        null => null,
        float value when float.IsNaN(value) => null,
        <= 0 => 0,
        float value => Math.Clamp((int)MathF.Round(value * 100), 1, 100),
    };
}
