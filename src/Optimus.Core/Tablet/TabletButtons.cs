using Optimus.Core.Domain.Bindings;
using Optimus.Core.Domain.Commands;

namespace Optimus.Core.Tablet;

/// <summary>
/// Les commandes qui ont droit à un bouton sur la tablette.
///
/// <b>Aucune commande dangereuse, même au fond d'une macro.</b> Un doigt posé au mauvais endroit, ou
/// quelqu'un d'autre sur le Wi-Fi, ne doit pas pouvoir éjecter le pilote. La voix demande une
/// confirmation ; un bouton n'en demande pas, donc il n'existe pas.
/// </summary>
public static class TabletButtons
{
    /// <summary>Au-delà, une macro s'appelle elle-même.</summary>
    private const int DeepestCall = 8;

    public static IReadOnlyList<CommandDefinition> From(CommandCatalog catalog, BindingProfile bindings)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(bindings);

        // L'action elle-même, et pas seulement la commande : une macro peut l'appeler directement.
        HashSet<string> deadly = catalog.Commands
            .Where(c => c.Dangerous)
            .SelectMany(Steps)
            .Where(s => s.Type == ActionStepType.GameAction)
            .Select(s => s.ActionId)
            .OfType<string>()
            .ToHashSet(StringComparer.Ordinal);

        return catalog.Commands
            .Where(c => c.Kind is CommandKind.Action or CommandKind.Macro
                && !c.IsPassive
                && c.ReferencedActionIds.All(id => bindings.Resolve(id, out _) == BindingLookup.Bound)
                && IsSafe(c, 0))
            .ToArray();

        bool IsSafe(CommandDefinition command, int depth) =>
            !command.Dangerous
            && depth < DeepestCall
            && Steps(command).All(s => s.Type switch
            {
                ActionStepType.GameAction => s.ActionId is null || !deadly.Contains(s.ActionId),
                ActionStepType.Command => s.CommandId is not null
                    && catalog.TryGet(s.CommandId, out CommandDefinition? called)
                    && called is not null
                    && IsSafe(called, depth + 1),
                _ => true,
            });
    }

    private static IEnumerable<ActionStep> Steps(CommandDefinition command) =>
        command.Actions.Concat(command.ActionsOn).Concat(command.ActionsOff).SelectMany(Unfold);

    private static IEnumerable<ActionStep> Unfold(ActionStep step) =>
        step.Block.Concat(step.Alternative).SelectMany(Unfold).Prepend(step);
}
