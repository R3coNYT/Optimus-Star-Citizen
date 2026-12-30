using System.Text;
using System.Text.RegularExpressions;
using Optimus.Core.Intent;
using Optimus.Core.Localization;

namespace Optimus.Core.Shop;

/// <summary>
/// La boutique à la voix : quels noms le micro attend, quel article ils désignent, et la réponse.
///
/// <b>La réponse redit toujours le nom complet.</b> Des noms anglais dits à la française se
/// confondent, une fois sur quatre environ (mesuré le 2026-12-30) : c'est ainsi que le pilote entend
/// qu'Optimus a compris autre chose.
/// </summary>
public static partial class ShopVoice
{
    private static readonly string[] Silent =
        ["Clothing", "Miscellaneous", "Liveries", "Technology", "Decorations", "Flair"];

    private static readonly string[] ArmorParts = ["Helmet", "Core", "Arms", "Legs", "Backpack", "Undersuit"];

    [GeneratedRegex(@"\([^)]*\)|[""/]|(?<!\w)'|'(?!\w)|\s+")]
    private static partial Regex Unspoken();

    /// <summary>
    /// Les noms que le micro attend : un tiers des articles.
    ///
    /// Vêtements, nourriture et décorations n'y sont pas, et une armure s'y dit sans sa couleur. Avec
    /// tous les noms, l'écoute démarrait plus lentement et se trompait autant. Un favori y figure toujours.
    /// </summary>
    public static IReadOnlyList<string> Names(ShopCatalog? catalog, IReadOnlyList<ShopArticle> favorites)
    {
        ArgumentNullException.ThrowIfNull(favorites);

        if (catalog is null)
        {
            return [];
        }

        HashSet<string> names = new(StringComparer.OrdinalIgnoreCase);

        foreach (ShopArticle article in catalog.Articles)
        {
            string[] words = Spoken(article.Name).Split(' ');

            if (article.Category.StartsWith("Armor", StringComparison.Ordinal)
                || article.Category.StartsWith("Undersuit", StringComparison.Ordinal))
            {
                int part = Array.FindIndex(words, w => ArmorParts.Contains(w));

                if (part > 0)
                {
                    names.Add(string.Join(' ', words[..(part + 1)]));
                }

                continue;
            }

            if (Silent.Any(s => article.Category.StartsWith(s, StringComparison.Ordinal))
                && !article.Category.EndsWith("Consumables", StringComparison.Ordinal))
            {
                continue;
            }

            names.Add(string.Join(' ', words));

            // « un Gallant », « un P4-AR » : on dit rarement le reste.
            if (words.Length > 1 && (words[0].Length >= 4 || words[0].Any(char.IsDigit)))
            {
                names.Add(words[0]);
            }
        }

        names.UnionWith(favorites.Select(f => Spoken(f.Name)));
        names.Remove(string.Empty);
        return [.. names];
    }

    /// <summary>
    /// L'article que désigne un nom entendu ou tapé, ou <c>null</c>.
    ///
    /// Dans l'ordre : le nom exact, son début, tous ses mots, puis un nom à une lettre près. Entre
    /// deux candidats égaux, l'arme plutôt que son chargeur, puis le nom le plus court.
    /// </summary>
    public static ShopArticle? Find(ShopCatalog catalog, string heard)
    {
        ArgumentNullException.ThrowIfNull(catalog);

        string[] wanted = Words(heard);
        string whole = string.Concat(wanted);

        if (whole.Length < 2)
        {
            return null;
        }

        int tolerance = whole.Length < 4 ? 0 : Math.Max(1, whole.Length / 6);

        return catalog.Articles
            .Where(a => a.Kind != ShopKind.Rental)
            .Select(a => (Article: a, Rank: Rank(Words(a.Name), wanted, whole, tolerance)))
            .Where(x => x.Rank is not null)
            .OrderBy(x => x.Rank)
            .ThenBy(x => x.Article.Category.EndsWith("Attachments", StringComparison.Ordinal))
            .ThenBy(x => x.Article.Name.Length)
            .ThenBy(x => x.Article.Name, StringComparer.Ordinal)
            .Select(x => x.Article)
            .FirstOrDefault();
    }

    /// <summary>Où l'acheter au moins cher, ou le revendre au mieux.</summary>
    public static string Answer(ShopCatalog? catalog, string heard, bool buying, DateTimeOffset now, string? language)
    {
        ArgumentNullException.ThrowIfNull(heard);

        bool english = Language.Resolve(language) == Language.English;
        string Say(string french, string translated) => english ? translated : french;

        if (catalog is null)
        {
            return Say(
                "Je n'ai pas encore les prix. Chargez-les dans l'onglet Boutique.",
                "I do not have the prices yet. Load them in the Shop tab.");
        }

        if (heard.Length == 0)
        {
            return Say("Dites aussi le nom de l'article.", "Say the name of the item too.");
        }

        if (Find(catalog, heard) is not ShopArticle article)
        {
            return Say($"Je ne trouve pas « {heard} » dans la boutique.", $"I cannot find “{heard}” in the shop.");
        }

        ShopOffer[] offers = article.Offers.Where(o => (buying ? o.Buy : o.Sell) is not null).ToArray();

        if (offers.Length == 0)
        {
            return buying
                ? Say($"{article.Name} : aucune boutique connue n'en vend.", $"{article.Name}: no known shop sells it.")
                : Say($"{article.Name} : aucune boutique connue n'en reprend.", $"{article.Name}: no known shop buys it.");
        }

        ShopOffer best = buying ? offers.MinBy(o => o.Buy)! : offers.MaxBy(o => o.Sell)!;
        long price = (buying ? best.Buy : best.Sell)!.Value;
        string unit = article.Kind == ShopKind.Commodity ? Say(" le SCU", " per SCU") : string.Empty;
        string shop = ShopCatalog.WithoutPlace(best.Shop, best.Place.Split(',')[0]);

        // Sans separateur de milliers : la voix lit « 4 500 » comme deux nombres.
        StringBuilder answer = new(Say(
            $"{article.Name} : {(buying ? "" : "repris ")}{price} crédits{unit}, {shop}, {best.Location}.",
            $"{article.Name}: {(buying ? "" : "bought at ")}{price} credits{unit}, {shop}, {best.Location}."));

        if (offers.Length - 1 is > 0 and int others)
        {
            string shops = others == 1 ? Say("1 autre boutique", "1 other shop") : Say($"{others} autres boutiques", $"{others} other shops");
            answer.Append(buying
                ? Say($" En vente aussi dans {shops}.", $" Also sold in {shops}.")
                : Say($" Repris aussi dans {shops}.", $" Also bought in {shops}."));
        }

        if (best.AgeInDays(now) is > ShopOffer.OldAfterDays and int days)
        {
            answer.Append(Say($" Ce prix date de {days} jours.", $" That price is {days} days old."));
        }

        return answer.ToString();
    }

    /// <summary>« P4-AR "Warhawk" Rifle » se dit sans guillemets, et « (40 Cap) » ne se dit pas.</summary>
    private static string Spoken(string name) =>
        Unspoken().Replace(Unspoken().Replace(name, " "), " ").Trim();

    private static string[] Words(string name) => Spoken(name).Split([' ', '-'], StringSplitOptions.RemoveEmptyEntries)
        .Select(SearchText.Simplify).Where(w => w.Length > 0).ToArray();

    private static int? Rank(string[] name, string[] wanted, string whole, int tolerance)
    {
        if (string.Concat(name) == whole)
        {
            return 0;
        }

        // « p4ar », « p4 ar » et « P4-AR » : on compare sans espaces, mais jamais en coupant un mot.
        string[] openings = Enumerable.Range(1, name.Length).Select(count => string.Concat(name[..count])).ToArray();

        if (openings.Contains(whole))
        {
            return 1;
        }

        if (wanted.All(w => name.Contains(w)))
        {
            return 2;
        }

        int distance = openings
            .Where(o => Math.Abs(o.Length - whole.Length) <= tolerance)
            .Select(o => TextNormalizer.LevenshteinDistance(o, whole))
            .DefaultIfEmpty(int.MaxValue).Min();

        return distance <= tolerance ? 2 + distance : null;
    }
}
