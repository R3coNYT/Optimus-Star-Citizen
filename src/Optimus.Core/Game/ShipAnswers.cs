using Optimus.Core.Localization;

namespace Optimus.Core.Game;

/// <summary>Le contrat que le pilote suit.</summary>
/// <param name="Title">Son titre, ou vide tant que le jeu ne l'a pas envoyé.</param>
/// <param name="Objective">L'objectif du moment, tel que le jeu l'écrit.</param>
/// <param name="EndsAt">Quand il expire, ou <c>null</c> s'il n'a pas de délai.</param>
public sealed record TrackedContract(
    string Title = "", string? Objective = null, int Completed = 0, int Total = 0, DateTimeOffset? EndsAt = null);

/// <summary>
/// Répond aux questions du pilote avec ce que le jeu a mesuré.
///
/// <b>Rien n'est arrondi vers le rassurant, rien n'est deviné.</b> Ce que le jeu ne dit pas, Optimus
/// dit qu'il ne le sait pas.
///
/// Ces phrases évitent « boucliers » et « quantum » : le micro entend les haut-parleurs, et ces
/// mots-là sont des ordres. Voir <see cref="GeneratedPhrases.ForAlarm"/>.
/// </summary>
public static class ShipAnswers
{
    /// <summary>La réponse, ou <c>null</c> si ce n'est pas une question à laquelle le jeu répond.</summary>
    /// <param name="enabled">Le pilote a demandé la télémétrie.</param>
    /// <param name="live">Les trames arrivent.</param>
    public static string? To(
        string commandId, ShipSnapshot ship, bool enabled, bool live, DateTimeOffset now, string? language)
    {
        ArgumentNullException.ThrowIfNull(ship);

        bool english = Language.Resolve(language) == Language.English;
        string Say(string french, string translated) => english ? translated : french;

        Func<string>? answer = commandId switch
        {
            "ship.ask.fuel" => Fuel,
            "ship.ask.arrival" => Arrival,
            "ship.ask.location" => Place,
            "ship.ask.contract" => Contract,

            // Le rapport existait avant la télémétrie : sans elle, il garde ses répliques.
            "system.status" when live => Report,
            _ => null,
        };

        if (answer is null)
        {
            return null;
        }

        if (!live)
        {
            return enabled
                ? Say("Je ne reçois rien du jeu.", "I am getting nothing from the game.")
                : Say("Je ne peux pas le savoir : la télémétrie est éteinte.", "I cannot tell: telemetry is off.");
        }

        return ship.InGame ? answer() : Say("Vous n'êtes pas en jeu.", "You are not in the game.");

        string Fuel()
        {
            if (!ship.InVehicle)
            {
                return Say("Vous n'êtes pas dans un vaisseau.", "You are not in a ship.");
            }

            string levels = string.Join(", ", Tanks());

            return levels.Length > 0
                ? Sentence(levels)
                : Say("Le jeu ne donne pas le carburant de ce véhicule.", "The game does not report this vehicle's fuel.");
        }

        IEnumerable<string> Tanks()
        {
            // Un véhicule au sol n'a pas de réservoir, et le jeu rend alors zéro.
            bool none = ship.Shape is ShipShape.Ground or ShipShape.Bike && ship.HydrogenFuel is null or 0;

            return Levels(
                (Say("hydrogène", "hydrogen"), none ? null : ship.HydrogenFuel),
                (Say("réserve de saut", "jump fuel"), ship.QuantumFuel));
        }

        string Arrival()
        {
            if (!ship.QuantumActive)
            {
                return Say("Aucun saut en cours.", "No jump under way.");
            }

            if (ship.QuantumEta is int eta)
            {
                string where = ship.QuantumDestination is string to ? Say($" : {to}", $": {to}") : string.Empty;
                return Say($"Arrivée dans {Span(eta, english)}{where}.", $"Arriving in {Span(eta, english)}{where}.");
            }

            return ship.QuantumDestination is string target
                ? Say($"Pas encore partis. Destination : {target}.", $"Not under way yet. Destination: {target}.")
                : Say("Le jeu ne donne pas l'heure d'arrivée.", "The game does not give an arrival time.");
        }

        string Place()
        {
            if (ship.Location is not string path)
            {
                return Say("Le jeu ne donne pas notre position.", "The game does not give our position.");
            }

            string near = string.Join(", ", path.Split(StarMap.StarMapCatalog.PathSeparator).Reverse());
            return Say($"Position : {near}.", $"Position: {near}.");
        }

        string Contract()
        {
            if (ship.Contract is not TrackedContract contract)
            {
                return Say("Aucun contrat suivi.", "No contract tracked.");
            }

            if (contract.Title.Length == 0)
            {
                return Say("Le jeu n'a pas encore donné le détail du contrat.", "The game has not sent the contract details yet.");
            }

            List<string> parts = [Say("Contrat : ", "Contract: ") + Bare(contract.Title)];

            if (contract.Objective is string objective)
            {
                parts.Add(Say("Objectif : ", "Objective: ") + Bare(objective));
            }

            if (contract.Total > 1)
            {
                parts.Add(Say($"{contract.Completed} sur {contract.Total} terminé", $"{contract.Completed} of {contract.Total} done"));
            }

            if (contract.EndsAt is DateTimeOffset end)
            {
                int left = (int)Math.Clamp((end - now).TotalSeconds, 0, int.MaxValue);
                parts.Add(left == 0
                    ? Say("Le délai est dépassé", "Time is up")
                    : Say("Temps restant : ", "Time left: ") + Span(left, english, roundUp: false));
            }

            return string.Join(". ", parts) + ".";
        }

        string Report()
        {
            if (!ship.InVehicle)
            {
                string breath = string.Join(", ", Levels((Say("oxygène", "oxygen"), ship.Oxygen)));
                string walking = Say("Vous êtes à pied.", "You are on foot.");
                return breath.Length > 0 ? $"{walking} {Sentence(breath)}" : walking;
            }

            string levels = string.Join(", ", Levels(
                (Say("coque", "hull"), ship.Health),
                (Say("protection", "protection"), ship.ShieldLevel)).Concat(Tanks()));

            int lamps = ship.Alerts.Count;
            string warning = lamps > 0
                ? Say($"Voyants d'alerte allumés : {lamps}.", $"Warning lamps lit: {lamps}.")
                : string.Empty;

            string report = $"{(levels.Length > 0 ? Sentence(levels) : string.Empty)} {warning}".Trim();

            return report.Length > 0
                ? report
                : Say("Ce vaisseau ne donne aucun relevé.", "This ship reports nothing.");
        }

        IEnumerable<string> Levels(params (string Name, float? Ratio)[] gauges) => gauges
            .Where(g => g.Ratio is not null)
            .Select(g => Say($"{g.Name} à {ShipReadout.ToPercent(g.Ratio)} %", $"{g.Name} at {ShipReadout.ToPercent(g.Ratio)}%"));
    }

    private static string Sentence(string text) => char.ToUpperInvariant(text[0]) + text[1..] + ".";

    private static string Bare(string text) => text.Trim().TrimEnd('.');

    /// <summary>
    /// Une durée qui s'écoute : les secondes ne comptent plus au-delà de dix minutes. Un délai
    /// s'arrondit vers le bas, pour ne pas promettre une minute qui n'existe pas.
    /// </summary>
    private static string Span(int seconds, bool english, bool roundUp = true)
    {
        if (seconds < 60)
        {
            return Unit(seconds, "seconde", "second");
        }

        if (seconds < 600)
        {
            return Pair(Unit(seconds / 60, "minute", "minute"), seconds % 60, "seconde", "second");
        }

        int minutes = (seconds + (roundUp ? 30 : 0)) / 60;

        return minutes < 60
            ? Unit(minutes, "minute", "minute")
            : Pair(Unit(minutes / 60, "heure", "hour"), minutes % 60, "minute", "minute");

        string Unit(int count, string french, string translated) =>
            $"{count} {(english ? translated : french)}{(count > 1 || (english && count == 0) ? "s" : string.Empty)}";

        string Pair(string first, int rest, string french, string translated) =>
            rest == 0 ? first : $"{first} {(english ? "and" : "et")} {Unit(rest, french, translated)}";
    }
}
