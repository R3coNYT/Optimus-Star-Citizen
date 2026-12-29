using System.Text.Json;
using Optimus.Core.Shop;

namespace Optimus.Infrastructure.Shop;

/// <summary>
/// Traduit les listes publiques d'UEX en <see cref="ShopCatalog"/>.
///
/// <b>Le seul endroit qui connaît la forme d'UEX.</b> Leur documentation prévient qu'elle peut
/// changer ; une liste renommée ne doit casser que ce fichier.
///
/// Ces données viennent d'un service tiers, rempli à la main par des joueurs : une ligne abîmée
/// se saute, elle ne fait pas perdre les vingt mille autres.
/// </summary>
internal static class UexFeed
{
    public static readonly Uri Root = new("https://api.uexcorp.uk/2.0/");

    /// <summary>Les listes à demander. Aucune ne réclame de clé ni de paramètre.</summary>
    public static readonly string[] Lists =
    [
        "categories", "terminals", "items_prices_all",
        "vehicles_purchases_prices_all", "vehicles_rentals_prices_all", "commodities_prices_all",
    ];

    /// <exception cref="InvalidDataException">Une liste manque, est vide, ou n'a pas la forme attendue.</exception>
    public static ShopCatalog Read(IReadOnlyDictionary<string, JsonDocument> lists, DateTimeOffset now)
    {
        Dictionary<long, string> categories = Rows(lists, "categories")
            .Select(r => (Id: Number(r, "id"), Label: Join(" / ", Text(r, "section"), Text(r, "name"))))
            .Where(c => c.Id is not null)
            .GroupBy(c => c.Id!.Value)
            .ToDictionary(g => g.Key, g => g.First().Label);

        Dictionary<long, Terminal> terminals = Rows(lists, "terminals")
            .Where(r => Number(r, "is_available_live") == 1)
            .Select(r => (Id: Number(r, "id"), Terminal: ReadTerminal(r)))
            .Where(t => t.Id is not null)
            .GroupBy(t => t.Id!.Value)
            .ToDictionary(g => g.Key, g => g.First().Terminal);

        List<ShopArticle> articles = [];

        articles.AddRange(Articles(Rows(lists, "items_prices_all"), terminals, ShopKind.Item,
            "id_item", "item_name", "price_buy", "price_sell",
            r => Number(r, "id_category") is long id ? categories.GetValueOrDefault(id, "") : ""));

        articles.AddRange(Articles(Rows(lists, "vehicles_purchases_prices_all"), terminals, ShopKind.Vehicle,
            "id_vehicle", "vehicle_name", "price_buy", null, _ => ""));

        articles.AddRange(Articles(Rows(lists, "vehicles_rentals_prices_all"), terminals, ShopKind.Rental,
            "id_vehicle", "vehicle_name", "price_rent", null, _ => ""));

        articles.AddRange(Articles(Rows(lists, "commodities_prices_all"), terminals, ShopKind.Commodity,
            "id_commodity", "commodity_name", "price_buy", "price_sell", _ => ""));

        return articles.Count > 0
            ? new ShopCatalog(articles, now)
            : throw new InvalidDataException("UEX returned no usable price.");
    }

    private static IEnumerable<ShopArticle> Articles(
        IEnumerable<JsonElement> rows, Dictionary<long, Terminal> terminals, ShopKind kind,
        string idField, string nameField, string buyField, string? sellField,
        Func<JsonElement, string> category)
    {
        Dictionary<long, (string Name, string Category, List<ShopOffer> Offers)> found = [];

        foreach (JsonElement row in rows)
        {
            long? buy = Price(row, buyField);
            long? sell = sellField is null ? null : Price(row, sellField);

            if (Number(row, idField) is not long id
                || Text(row, nameField) is not string name
                || Number(row, "id_terminal") is not long where
                || !terminals.TryGetValue(where, out Terminal? terminal)
                || (buy is null && sell is null))
            {
                continue;
            }

            if (!found.TryGetValue(id, out (string Name, string Category, List<ShopOffer> Offers) article))
            {
                found[id] = article = (name, category(row), []);
            }

            article.Offers.Add(new ShopOffer(
                buy, sell, terminal.Name, terminal.Place, terminal.System, Date(row, "date_modified")));
        }

        return found.Values.Select(a => new ShopArticle(kind, a.Name, a.Category, a.Offers));
    }

    private static Terminal ReadTerminal(JsonElement row)
    {
        string? spot = Text(row, "city_name") ?? Text(row, "space_station_name") ?? Text(row, "outpost_name");

        // « orbit_name » ne sert qu'à défaut de planète : pour une station de porte de saut, il
        // répète la station avec une parenthèse en plus.
        string? world = Text(row, "planet_name") ?? (spot is null ? Text(row, "orbit_name") : null);

        return new Terminal(
            Text(row, "name") ?? "",
            Join(", ", spot, Text(row, "moon_name"), world),
            Text(row, "star_system_name") ?? "");
    }

    private static IEnumerable<JsonElement> Rows(IReadOnlyDictionary<string, JsonDocument> lists, string name)
    {
        JsonElement root = lists[name].RootElement;

        if (root.ValueKind != JsonValueKind.Object
            || Text(root, "status") != "ok"
            || !root.TryGetProperty("data", out JsonElement data)
            || data.ValueKind != JsonValueKind.Array
            || data.GetArrayLength() == 0)
        {
            throw new InvalidDataException($"UEX list “{name}” is empty or malformed.");
        }

        return data.EnumerateArray().Where(r => r.ValueKind == JsonValueKind.Object);
    }

    private static string Join(string separator, params string?[] parts) =>
        string.Join(separator, parts.Where(p => p is not null).Distinct(StringComparer.OrdinalIgnoreCase));

    private static string? Text(JsonElement row, string field) =>
        row.TryGetProperty(field, out JsonElement value)
        && value.ValueKind == JsonValueKind.String
        && value.GetString() is string text
        && !string.IsNullOrWhiteSpace(text)
            ? text.Trim()
            : null;

    private static long? Number(JsonElement row, string field) =>
        row.TryGetProperty(field, out JsonElement value)
        && value.ValueKind == JsonValueKind.Number
        && value.TryGetDouble(out double number)
        && Math.Abs(number) < 1e15
            ? (long)Math.Round(number)
            : null;

    /// <summary>Zéro veut dire « pas vendu ici », jamais « gratuit ».</summary>
    private static long? Price(JsonElement row, string field) =>
        Number(row, field) is long price && price > 0 ? price : null;

    private static DateTimeOffset Date(JsonElement row, string field) =>
        Number(row, field) is long seconds && seconds is > 0 and < 253402300799
            ? DateTimeOffset.FromUnixTimeSeconds(seconds)
            : DateTimeOffset.UnixEpoch;

    private sealed record Terminal(string Name, string Place, string System);
}
