namespace Optimus.Core.Shop;

/// <summary>Ce qu'on cherche à la boutique.</summary>
public enum ShopKind
{
    /// <summary>Armes, armures, composants, consommables…</summary>
    Item,

    /// <summary>Vaisseau ou véhicule à acheter.</summary>
    Vehicle,

    /// <summary>Vaisseau ou véhicule à louer.</summary>
    Rental,

    /// <summary>Marchandise, au prix du SCU.</summary>
    Commodity,
}

/// <summary>Un prix relevé dans une boutique.</summary>
/// <param name="Buy">Ce que le pilote paie, ou <c>null</c> si on n'y vend pas l'article.</param>
/// <param name="Sell">Ce que le pilote touche en l'y revendant, ou <c>null</c> si on n'y reprend rien.</param>
/// <param name="Shop">Nom de la boutique.</param>
/// <param name="Place">Où elle se trouve, du plus précis au plus large, sans le système.</param>
/// <param name="System">Le système stellaire.</param>
/// <param name="ReportedAt">Quand un joueur a relevé ce prix.</param>
public sealed record ShopOffer(
    long? Buy, long? Sell, string Shop, string Place, string System, DateTimeOffset ReportedAt)
{
    /// <summary>Au-delà, le jeu a pu changer ses prix : l'âge s'affiche en alerte.</summary>
    public const int OldAfterDays = 30;

    public int AgeInDays(DateTimeOffset now) => Math.Max(0, (int)(now - ReportedAt).TotalDays);

    /// <summary>
    /// Le lieu suivi de son système. Les portes de saut portent déjà le leur dans leur nom —
    /// « Pyro Gateway (Stanton) » — et l'écrire deux fois ferait croire à deux endroits.
    /// </summary>
    public string Location =>
        Place.Length == 0 ? System
        : System.Length == 0 || Place.EndsWith($"({System})", StringComparison.OrdinalIgnoreCase) ? Place
        : $"{Place} ({System})";
}

/// <summary>Un article, et tous les endroits où on l'achète ou le revend.</summary>
public sealed class ShopArticle
{
    public ShopArticle(ShopKind kind, string name, string category, IReadOnlyList<ShopOffer> offers)
    {
        Kind = kind;
        Name = name;
        Category = category;

        // Où l'acheter d'abord, au moins cher ; puis où le revendre, au mieux payé. C'est la
        // réponse à la question posée, dans l'ordre où elle se pose.
        Offers = offers
            .OrderBy(o => o.Buy ?? long.MaxValue)
            .ThenByDescending(o => o.Sell ?? 0)
            .ThenBy(o => o.Shop, StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    public ShopKind Kind { get; }

    public string Name { get; }

    public string Category { get; }

    public IReadOnlyList<ShopOffer> Offers { get; }

    public long? BestBuy => Offers.Min(o => o.Buy);

    public long? BestSell => Offers.Max(o => o.Sell);
}

/// <summary>Tous les articles connus, à la date où ils ont été demandés.</summary>
public sealed class ShopCatalog
{
    private static readonly TimeSpan Freshness = TimeSpan.FromDays(1);

    private readonly Entry[] _entries;

    public ShopCatalog(IReadOnlyList<ShopArticle> articles, DateTimeOffset fetchedAt)
    {
        ArgumentNullException.ThrowIfNull(articles);

        Articles = articles;
        FetchedAt = fetchedAt;
        _entries = articles
            .OrderBy(a => a.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(a => new Entry(a, SearchText.Simplify(a.Name), SearchText.Simplify(a.Category)))
            .ToArray();
    }

    public IReadOnlyList<ShopArticle> Articles { get; }

    public DateTimeOffset FetchedAt { get; }

    /// <summary>
    /// Ces prix ont-ils plus d'un jour ? Une date dans le futur compte comme périmée : une
    /// horloge corrigée figerait sinon la boutique jusqu'à ce que la date soit rattrapée.
    /// </summary>
    public bool IsStale(DateTimeOffset now) => now - FetchedAt > Freshness || FetchedAt > now;

    /// <summary>
    /// Les articles qui portent tous les mots cherchés, le plus probable d'abord.
    ///
    /// Les traits d'union et les accents ne comptent pas : « p4 ar », « p4ar » et « P4-AR »
    /// désignent la même arme, et personne ne tape le macron de « Hyūn ».
    /// </summary>
    public IReadOnlyList<ShopArticle> Search(string? text, ShopKind? kind = null)
    {
        IEnumerable<Entry> pool = kind is ShopKind wanted
            ? _entries.Where(e => e.Article.Kind == wanted)
            : _entries;

        if (string.IsNullOrWhiteSpace(text))
        {
            return pool.Select(e => e.Article).ToArray();
        }

        string query = SearchText.Simplify(text);
        string[] words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        if (words.Length == 0)
        {
            return [];
        }

        // OrderBy est stable : à rang égal, l'ordre alphabétique de la réserve est conservé.
        return pool
            .Select(e => (e.Article, Rank: Rank(e, query, words)))
            .Where(x => x.Rank is not null)
            .OrderBy(x => x.Rank)
            .Select(x => x.Article)
            .ToArray();
    }

    /// <summary>
    /// Les boutiques connues à cet endroit précis, par ordre alphabétique.
    ///
    /// La carte et les prix viennent de deux sources qui n'écrivent pas pareil : « Area18 » et
    /// « Area 18 », « Checkmate » et « Checkmate Station ».
    /// </summary>
    public IReadOnlyList<string> ShopsAt(string place, string system)
    {
        string wanted = Tight(place);

        return Articles
            .SelectMany(a => a.Offers)
            .Where(o => o.System.Equals(system, StringComparison.OrdinalIgnoreCase))
            .Select(o => (o.Shop, o.Place))
            .Distinct()
            .Where(o => Tight(o.Place.Split(',')[0]) is string at && (at == wanted || at == wanted + "station"))
            .Select(o => WithoutPlace(o.Shop, o.Place.Split(',')[0]))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .Order(StringComparer.CurrentCultureIgnoreCase)
            .ToArray();
    }

    /// <summary>UEX écrit « Pharmacy - Lorville » ; quand on regarde déjà Lorville, la fin n'apprend rien.</summary>
    internal static string WithoutPlace(string shop, string place) =>
        shop.LastIndexOf(" - ", StringComparison.Ordinal) is > 0 and int dash
        && place.StartsWith(shop[(dash + 3)..], StringComparison.OrdinalIgnoreCase) ? shop[..dash] : shop;

    private static string Tight(string name) =>
        SearchText.Simplify(name).Replace(" ", string.Empty, StringComparison.Ordinal);

    private static int? Rank(Entry entry, string query, string[] words)
    {
        if (entry.Name == query)
        {
            return 0;
        }

        if (entry.Name.StartsWith(query, StringComparison.Ordinal))
        {
            return 1;
        }

        if (words.All(w => entry.Name.Contains(w, StringComparison.Ordinal)))
        {
            return 2;
        }

        return words.All(w => entry.Name.Contains(w, StringComparison.Ordinal)
                              || entry.Category.Contains(w, StringComparison.Ordinal))
            ? 3
            : null;
    }

    private sealed record Entry(ShopArticle Article, string Name, string Category);
}
