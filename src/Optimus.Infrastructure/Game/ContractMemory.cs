using Optimus.Core.Game;
using Sc.Game.Telemetry.V1;

namespace Optimus.Infrastructure.Game;

/// <summary>
/// Retient le contrat suivi d'une trame à l'autre : le jeu n'en envoie le détail qu'une fois par
/// changement, puis seulement un numéro. Une mémoire par connexion, car il renvoie tout à la suivante.
/// </summary>
internal sealed class ContractMemory
{
    private TrackedContract? _last;

    public TrackedContract? Read(ActorContract? tracked)
    {
        if (tracked is null)
        {
            return _last = null;
        }

        if (tracked.Details is { } details)
        {
            _last = new TrackedContract(
                details.Title,
                string.IsNullOrWhiteSpace(details.CurrentObjective?.Text) ? null : details.CurrentObjective.Text,
                (int)details.ObjectivesCompleted,
                (int)details.ObjectivesTotal,
                details.HasEndsAtUnixMs ? DateTimeOffset.FromUnixTimeMilliseconds(details.EndsAtUnixMs) : null);
        }

        return _last ??= new TrackedContract();
    }
}
