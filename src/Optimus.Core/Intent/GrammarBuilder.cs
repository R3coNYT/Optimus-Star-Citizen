using Optimus.Core.Domain.Commands;
using Optimus.Core.Domain.Profiles;

namespace Optimus.Core.Intent;

/// <summary>Ce qui peut suivre une question ouverte : ses articles et ses noms.</summary>
public sealed record SpokenSubjects(string CommandId, IReadOnlyList<string> Articles, IReadOnlyList<string> Names);

/// <summary>Une question ouverte, telle que le moteur l'attend : un début, parfois un article, un nom.</summary>
public sealed record VoiceSlot(IReadOnlyList<string> Openers, SpokenSubjects Subjects);

/// <summary>Grammaire prête à être chargée dans un moteur de reconnaissance.</summary>
/// <param name="Alternatives">Toutes les phrases que le moteur a le droit de reconnaître.</param>
/// <param name="PhraseToCommand">Correspondance phrase → commande et sens demandé.</param>
/// <param name="WakeWordRequired">Le mot d'éveil est-il exigé en tête.</param>
public sealed record VoiceGrammar(
    IReadOnlyList<string> Alternatives,
    IReadOnlyDictionary<string, GrammarTarget> PhraseToCommand,
    bool WakeWordRequired)
{
    /// <summary>Les questions ouvertes. Vide tant que ni prix ni minerais ne sont connus.</summary>
    public IReadOnlyList<VoiceSlot> Slots { get; init; } = [];

    public int Count => Alternatives.Count;

    /// <summary>Commande désignée par une phrase reconnue, ou null si elle n'appartient pas à la grammaire.</summary>
    public string? Resolve(string recognizedText) => ResolveTarget(recognizedText)?.CommandId;

    /// <summary>Commande <b>et sens</b> désignés par une phrase reconnue.</summary>
    public GrammarTarget? ResolveTarget(string recognizedText)
    {
        string normalized = TextNormalizer.Normalize(recognizedText);

        if (PhraseToCommand.TryGetValue(normalized, out GrammarTarget target))
        {
            return target;
        }

        VoiceSlot? slot = Slots.FirstOrDefault(s => s.Openers.Any(
            o => normalized.StartsWith(TextNormalizer.Normalize(o) + ' ', StringComparison.Ordinal)));

        return slot is null ? null : new GrammarTarget(slot.Subjects.CommandId, CommandPolarity.Neutral);
    }
}

/// <summary>
/// Ce qu'une phrase de la grammaire désigne.
///
/// La commande ne suffit pas : « allume les lumières » et « éteins les lumières » mènent à la
/// même, et c'est le sens qui les distingue.
/// </summary>
public readonly record struct GrammarTarget(string CommandId, CommandPolarity Polarity);

/// <summary>
/// Assemble la grammaire d'un copilote à partir du catalogue.
///
/// C'est ici que se joue la sécurité de l'écoute permanente. Un moteur à grammaire ne peut
/// produire qu'une des alternatives qu'on lui donne : en exigeant le mot d'éveil en tête,
/// une conversation ordinaire ne correspond à rien et se trouve rejetée <b>par construction</b>,
/// sans même avoir été transcrite. C'est ce qui rend l'écoute permanente plus sûre ici qu'elle
/// ne l'aurait été avec un transcripteur libre (décision D30).
///
/// En push-to-talk, la touche joue ce rôle de déclencheur : les deux formes sont acceptées,
/// car répéter « Optimus » alors qu'on tient déjà la touche n'ajoute qu'une syllabe de latence.
/// </summary>
public static class VoiceGrammarBuilder
{
    /// <summary>Construit la grammaire pour un catalogue, un mot d'éveil et un mode d'écoute.</summary>
    /// <param name="subjects">Ce que les questions ouvertes savent chercher.</param>
    public static VoiceGrammar Build(
        CommandCatalog catalog, string wakeWord, VoiceInputSettings settings,
        IReadOnlyList<SpokenSubjects>? subjects = null)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentException.ThrowIfNullOrWhiteSpace(wakeWord);

        string normalizedWake = TextNormalizer.Normalize(wakeWord);
        bool wakeRequired = settings.WakeWordRequired;

        List<string> alternatives = new();
        Dictionary<string, GrammarTarget> mapping = new(StringComparer.Ordinal);

        foreach (CommandDefinition command in catalog.Commands)
        {
            foreach ((string phrase, CommandPolarity polarity) in Sensed(command))
            {
                string normalized = TextNormalizer.Normalize(phrase);
                if (normalized.Length == 0)
                {
                    continue;
                }

                // Le moteur reçoit la phrase ACCENTUÉE, la table de correspondance garde la
                // forme normalisée.
                //
                // Un moteur à grammaire dérive la prononciation attendue du texte qu'on lui
                // donne : « prepare le decollage » se modélise « pre-pare le de-collage », deux
                // syllabes fausses en français. Mesuré sur le poste de jeu — 0,41 à 0,67 de
                // confiance, contre 0,87 et plus pour les commandes dont les accents comptent
                // moins. Le rapprochement, lui, reste insensible aux accents : c'est la
                // normalisation qui s'en charge, et elle intervient après la reconnaissance.
                string spoken = phrase.Trim();

                Add($"{wakeWord} {spoken}", $"{normalizedWake} {normalized}", command.Id, polarity);

                // Sans mot d'éveil : uniquement quand la touche sert de déclencheur.
                if (!wakeRequired)
                {
                    Add(spoken, normalized, command.Id, polarity);
                }
            }
        }

        // Le nom seul, qui ne commande rien. Sans lui, « Optimus » suivi d'une hesitation etait
        // force vers la phrase la plus proche : « Optimus feux », a 0,96.
        alternatives.Add(wakeWord);

        return new VoiceGrammar(alternatives, mapping, wakeRequired)
        {
            Slots = (subjects ?? [])
                .Where(s => s.Names.Count > 0)
                .Select(s => new VoiceSlot(OpenersOf(s.CommandId), s))
                .Where(s => s.Openers.Count > 0)
                .ToArray(),
        };

        string[] OpenersOf(string id) => catalog.TryGet(id, out CommandDefinition? question) && question is not null
            ? question.VoicePhrases
                .Select(p => p.Trim())
                .Where(p => p.Length > 0)
                .SelectMany(p => wakeRequired ? new[] { $"{wakeWord} {p}" } : [$"{wakeWord} {p}", p])
                .ToArray()
            : [];

        static IEnumerable<(string Phrase, CommandPolarity Polarity)> Sensed(CommandDefinition command)
        {
            foreach (string phrase in command.VoicePhrases)
            {
                yield return (phrase, CommandPolarity.Neutral);
            }

            foreach (string phrase in command.PhrasesOn)
            {
                yield return (phrase, CommandPolarity.On);
            }

            foreach (string phrase in command.PhrasesOff)
            {
                yield return (phrase, CommandPolarity.Off);
            }
        }

        void Add(string spoken, string key, string commandId, CommandPolarity polarity)
        {
            // Une phrase partagée par deux commandes est déjà signalée par le validateur de
            // catalogue ; ici la première l'emporte, sans quoi la grammaire serait ambiguë.
            if (mapping.ContainsKey(key))
            {
                return;
            }

            mapping[key] = new GrammarTarget(commandId, polarity);
            alternatives.Add(spoken);
        }
    }
}
