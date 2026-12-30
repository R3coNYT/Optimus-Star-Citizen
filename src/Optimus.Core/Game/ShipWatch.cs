using Optimus.Core.Diagnostics;

namespace Optimus.Core.Game;

/// <summary>Ce qui fait parler Optimus de lui-même. De la plus urgente à la moins urgente.</summary>
[Flags]
public enum ShipAlarm
{
    None = 0,
    Missile = 1,
    Shields = 2,
    Hull = 4,
    Oxygen = 8,
    Hydrogen = 16,
    Quantum = 32,
}

/// <summary>Une alerte à dire.</summary>
/// <param name="Percent">La valeur mesurée, quand elle aide le pilote à décider.</param>
public readonly record struct ShipCall(ShipAlarm Alarm, int? Percent = null);

/// <summary>
/// Compare les états successifs du vaisseau et relève ce qui mérite d'être dit.
///
/// <b>Une alerte parle, elle n'agit pas.</b> La licence de CIG laisse un affichage suivre la
/// télémétrie, jamais une action de jeu : cette classe ne connaît donc que des mots.
///
/// Chaque danger se dit une fois, puis se tait jusqu'à ce qu'il soit vraiment passé. Le seuil de
/// guérison est plus haut que le seuil d'alerte, sans quoi une valeur qui tremble ferait une sirène.
/// </summary>
public sealed class ShipWatch
{
    /// <summary>Un voyant de missile clignote ; les autres dangers évoluent lentement.</summary>
    private static readonly TimeSpan MissileGap = TimeSpan.FromSeconds(5);
    private static readonly TimeSpan OtherGap = TimeSpan.FromMinutes(1);

    /// <summary>En dessous, il ne reste rien du bouclier.</summary>
    private const float ShieldsLost = 0.02f;

    /// <summary>Au-dessus, il y a de nouveau quelque chose à perdre.</summary>
    private const float ShieldsBack = 0.25f;

    private readonly Dictionary<ShipAlarm, DateTimeOffset> _said = [];
    private ShipAlarm _raised;
    private string? _vehicle;
    private bool _shielded;

    /// <summary>Ce que cet état apporte de nouveau, le plus urgent d'abord.</summary>
    public IReadOnlyList<ShipCall> See(ShipSnapshot ship, DateTimeOffset now)
    {
        ArgumentNullException.ThrowIfNull(ship);

        List<ShipCall> calls = [];

        if (ship.InVehicle)
        {
            Board(ship.VehicleName);

            Judge(ShipAlarm.Missile, ship.Alerts.Missile != ShipAlert.None, ship.Alerts.Missile == ShipAlert.None);
            JudgeShields(ship);
            JudgeLevel(ShipAlarm.Hull, ship.Health, low: 29, healed: 40);
        }

        JudgeLevel(ShipAlarm.Oxygen, ship.Oxygen, low: 49, healed: 70);

        if (ship.InVehicle)
        {
            JudgeLevel(ShipAlarm.Hydrogen, ship.HydrogenFuel, low: 20, healed: 30);
            JudgeLevel(ShipAlarm.Quantum, ship.QuantumFuel, low: 20, healed: 30);
        }

        return calls;

        void JudgeLevel(ShipAlarm alarm, float? ratio, int low, int healed)
        {
            // Zéro tout rond, c'est un véhicule sans réservoir, une épave ou un pilote mort. Une
            // vraie baisse passe par les valeurs d'avant, et l'alerte est alors déjà dite.
            if (ShipReadout.ToPercent(ratio) is int percent and > 0)
            {
                Judge(alarm, percent <= low, percent >= healed, percent);
            }
        }

        void JudgeShields(ShipSnapshot seen)
        {
            // Le jeu coupe lui-même les boucliers en navigation, et le pilote peut le faire aussi.
            // Seul un bouclier allumé, qu'on a vu chargé, peut être perdu.
            bool watched = seen.ShieldGenerators != false
                && seen.Powerplants != false
                && seen.MasterMode != ShipMasterMode.Navigation
                && seen.MasterModeSpooled
                && !seen.QuantumActive;

            if (!watched || seen.ShieldLevel is not float level)
            {
                _shielded = false;
                return;
            }

            _shielded |= level >= ShieldsBack;
            Judge(ShipAlarm.Shields, _shielded && level <= ShieldsLost, level >= ShieldsBack);
        }

        void Judge(ShipAlarm alarm, bool danger, bool over, int? percent = null)
        {
            if (over)
            {
                _raised &= ~alarm;
            }

            if (!danger || _raised.HasFlag(alarm))
            {
                return;
            }

            _raised |= alarm;
            TimeSpan gap = alarm == ShipAlarm.Missile ? MissileGap : OtherGap;

            if (!_said.TryGetValue(alarm, out DateTimeOffset last) || now - last >= gap)
            {
                _said[alarm] = now;
                calls.Add(new ShipCall(alarm, percent));
            }
        }
    }

    /// <summary>Un autre vaisseau repart de zéro. L'oxygène suit le pilote, pas le vaisseau.</summary>
    private void Board(string vehicle)
    {
        if (vehicle == _vehicle)
        {
            return;
        }

        _vehicle = vehicle;
        _shielded = false;
        _raised &= ShipAlarm.Oxygen;

        foreach (ShipAlarm alarm in _said.Keys.Where(a => a != ShipAlarm.Oxygen).ToArray())
        {
            _said.Remove(alarm);
        }
    }
}

/// <summary>
/// Dit les alertes une par une, la plus urgente d'abord.
///
/// Une alerte qui a trop attendu son tour est oubliée : « Missile ! » dix secondes après le
/// missile n'informe plus, il trompe.
/// </summary>
/// <param name="speak">Prononce une alerte, et rend la main quand elle est dite.</param>
public sealed class AlertAnnouncer(Func<ShipCall, Task> speak, TimeProvider? clock = null)
{
    private static readonly TimeSpan Stale = TimeSpan.FromSeconds(8);

    private readonly TimeProvider _clock = clock ?? TimeProvider.System;
    private readonly List<(ShipCall Call, DateTimeOffset At)> _waiting = [];
    private bool _speaking;

    /// <summary>
    /// Met les alertes en file. La tâche rendue s'achève quand la file est vide, ou aussitôt si
    /// une autre annonce est en cours : c'est elle qui s'en chargera.
    /// </summary>
    public async Task Announce(IEnumerable<ShipCall> calls)
    {
        ArgumentNullException.ThrowIfNull(calls);

        lock (_waiting)
        {
            DateTimeOffset now = _clock.GetUtcNow();
            _waiting.AddRange(calls.Select(c => (c, now)));

            if (_speaking || _waiting.Count == 0)
            {
                return;
            }

            _speaking = true;
        }

        while (Next() is ShipCall call)
        {
            try
            {
                await speak(call).ConfigureAwait(false);
            }
            catch (Exception exception)
            {
                // Une voix qui tombe ne doit pas emporter l'alerte d'après.
                DiagnosticLog.Warn($"could not speak the {call.Alarm} alert", exception.Message);
            }
        }
    }

    private ShipCall? Next()
    {
        lock (_waiting)
        {
            DateTimeOffset now = _clock.GetUtcNow();
            _waiting.RemoveAll(w => now - w.At > Stale);

            if (_waiting.Count == 0)
            {
                _speaking = false;
                return null;
            }

            (ShipCall Call, DateTimeOffset At) next = _waiting.MinBy(w => w.Call.Alarm);
            _waiting.Remove(next);
            return next.Call;
        }
    }
}
