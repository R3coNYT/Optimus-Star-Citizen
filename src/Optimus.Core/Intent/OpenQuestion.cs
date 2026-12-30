using Optimus.Core.Domain.Commands;
using Optimus.Core.Localization;

namespace Optimus.Core.Intent;

/// <summary>
/// Les questions dont la fin est libre : « où acheter » et un article, « signature » et un nombre.
///
/// Leurs débuts sont des formulations ordinaires du catalogue, que le pilote peut compléter comme
/// les autres. Aucune n'appuie sur une touche.
/// </summary>
public static class OpenQuestion
{
    public const string Buy = "shop.ask.buy";
    public const string Sell = "shop.ask.sell";
    public const string Mineral = "mining.ask.signature";

    private static readonly string[] All = [Buy, Sell, Mineral];

    private static readonly string[] French = ["un", "une", "du", "des", "de la", "le", "la", "les"];
    private static readonly string[] English = ["a", "an", "the", "some"];

    /// <summary>Ce qui peut se glisser entre la question et le nom.</summary>
    public static IReadOnlyList<string> Articles(string? language) =>
        Language.Resolve(language) == Language.English ? English : French;

    /// <summary>
    /// Sépare la question de ce qu'elle cherche, ou rend <c>null</c> si ce n'en est pas une.
    /// Le sujet est vide quand le pilote s'est arrêté à « où acheter ».
    /// </summary>
    public static (CommandDefinition Question, string Subject)? Parse(
        CommandCatalog catalog, string utterance, string wakeWord)
    {
        ArgumentNullException.ThrowIfNull(catalog);
        ArgumentNullException.ThrowIfNull(utterance);

        string[] words = utterance.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);

        Dictionary<string, CommandDefinition> openings = catalog.Commands
            .Where(c => All.Contains(c.Id, StringComparer.Ordinal))
            .SelectMany(c => c.VoicePhrases.Select(p => (Opening: TextNormalizer.Normalize(p), Command: c)))
            .Where(o => o.Opening.Length > 0)
            .DistinctBy(o => o.Opening)
            .ToDictionary(o => o.Opening, o => o.Command, StringComparer.Ordinal);

        // Du plus long au plus court : « quel minerai pour » avant un « quel minerai » ajoute par le pilote.
        for (int count = words.Length; count > 0; count--)
        {
            string head = TextNormalizer.StripWakeWord(
                TextNormalizer.Normalize(string.Join(' ', words[..count])), wakeWord);

            if (openings.TryGetValue(head, out CommandDefinition? question))
            {
                return (question, Bare(string.Join(' ', words[count..])));
            }
        }

        return null;
    }

    /// <summary>« de l'Arrowhead ? » → « Arrowhead ».</summary>
    private static string Bare(string subject)
    {
        string bare = subject.Trim(' ', '?', '!', '.', ',', ':', '"', '«', '»', '\u00A0').Replace('’', '\'');

        while (true)
        {
            string? article = French.Concat(English).Append("de").Select(a => a + ' ').Concat(["l'", "d'"])
                .FirstOrDefault(a => bare.StartsWith(a, StringComparison.OrdinalIgnoreCase));

            if (article is null)
            {
                return bare;
            }

            bare = bare[article.Length..].TrimStart();
        }
    }
}
