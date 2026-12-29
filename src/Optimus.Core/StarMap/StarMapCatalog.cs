using System.Text.Json;

namespace Optimus.Core.StarMap;

/// <summary>Un système stellaire et tout ce qu'on y connaît.</summary>
public sealed record MapSystem(string Name, IReadOnlyList<MapSpot> Spots)
{
    public MapSpot Star => Spots[0];

    public IEnumerable<MapSpot> ChildrenOf(MapSpot parent) => Spots.Where(s => s.Parent == parent);
}

/// <summary>La carte : les systèmes, leurs astres, leurs lieux.</summary>
public sealed class StarMapCatalog
{
    /// <summary>Ce qui sépare les étages d'un chemin, du système au lieu précis.</summary>
    public const string PathSeparator = " › ";

    private readonly (MapSpot Spot, string Name, string Bare)[] _index;

    public StarMapCatalog(IReadOnlyList<MapSystem> systems)
    {
        ArgumentNullException.ThrowIfNull(systems);

        Systems = systems;
        _index = systems
            .SelectMany(system => system.Spots)
            .Select(spot => (spot, SearchText.Simplify(spot.Name), SearchText.Simplify(Bare(spot))))
            .ToArray();
    }

    public IReadOnlyList<MapSystem> Systems { get; }

    /// <summary>
    /// Lit la carte livrée avec Optimus.
    /// </summary>
    /// <exception cref="InvalidDataException">Le fichier ne décrit pas une carte.</exception>
    public static StarMapCatalog Load(string path)
    {
        using FileStream stream = File.OpenRead(path);

        try
        {
            using JsonDocument document = JsonDocument.Parse(stream);

            return new StarMapCatalog(document.RootElement.GetProperty("systems")
                .EnumerateArray().Select(ReadSystem).ToArray());
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException
                                      or FormatException or ArgumentException or IndexOutOfRangeException)
        {
            throw new InvalidDataException($"{path} : carte illisible ({e.Message}).", e);
        }
    }

    public MapSystem SystemOf(MapSpot spot) => Systems.First(s => s.Name == spot.System);

    /// <summary>Les points dont le nom porte tous les mots cherchés, le plus probable d'abord.</summary>
    public IReadOnlyList<MapSpot> Search(string? text)
    {
        string query = SearchText.Simplify(text ?? string.Empty);
        string[] words = query.Split(' ', StringSplitOptions.RemoveEmptyEntries);

        if (words.Length == 0)
        {
            return [];
        }

        return _index
            .Where(e => words.All(w => e.Name.Contains(w, StringComparison.Ordinal)))
            .OrderBy(e => e.Name == query ? 0 : e.Name.StartsWith(query, StringComparison.Ordinal) ? 1 : 2)
            .ThenBy(e => e.Spot.Kind)
            .ThenBy(e => e.Spot.Name, StringComparer.CurrentCultureIgnoreCase)
            .Select(e => e.Spot)
            .ToArray();
    }

    /// <summary>
    /// Retrouve l'endroit que le jeu nomme, du système au lieu précis.
    ///
    /// Le jeu ne donne que des noms, et la carte ne les connaît pas tous : on rend alors l'étage
    /// au-dessus — « quelque part sur Hurston » — plutôt que rien, et jamais un lieu voisin deviné.
    /// </summary>
    public MapSpot? Locate(string? path)
    {
        string[] names = (path ?? string.Empty)
            .Split(PathSeparator, StringSplitOptions.RemoveEmptyEntries)
            .Select(SearchText.Simplify)
            .Where(n => n.Length > 0)
            .ToArray();

        // « Stanton Gateway » existe des deux côtés : c'est le système annoncé en tête qui tranche.
        // Le nom doit être entier : « Pyro Gateway » n'est pas « dans Pyro ».
        string? system = names.Length == 0 ? null : Systems
            .Select(s => SearchText.Simplify(s.Name))
            .FirstOrDefault(s => names[0] == s || names[0] == s + " system");

        for (int i = names.Length - 1; i >= 0; i--)
        {
            MapSpot[] found = _index
                .Where(e => e.Name == names[i] || e.Bare == names[i])
                .Select(e => e.Spot)
                .Where(s => system is null || SearchText.Simplify(s.System) == system)
                .ToArray();

            if (found.Length == 1)
            {
                return found[0];
            }
        }

        return system is null ? null : Systems.First(s => SearchText.Simplify(s.Name) == system).Star;
    }

    /// <summary>
    /// Distance entre deux points, en kilomètres, ou <c>null</c> s'ils ne sont pas dans le même système.
    /// Sur un même astre elle suit la surface : on ne traverse pas une planète.
    /// </summary>
    public static double? Distance(MapSpot a, MapSpot b)
    {
        ArgumentNullException.ThrowIfNull(a);
        ArgumentNullException.ThrowIfNull(b);

        if (a.System != b.System)
        {
            return null;
        }

        if (!a.IsBody && !b.IsBody && a.Parent == b.Parent && a.Parent is { IsGlobe: true } globe)
        {
            double cosine = ((a.At.X * b.At.X) + (a.At.Y * b.At.Y) + (a.At.Z * b.At.Z))
                            / (a.At.Length * b.At.Length);

            return Math.Acos(Math.Clamp(cosine, -1, 1)) * globe.Radius;
        }

        return (a.InSystem - b.InSystem).Length;
    }

    /// <summary>« Pyro Gateway (Stanton) » porte son système dans son nom ; le jeu, lui, ne le dit pas.</summary>
    private static string Bare(MapSpot spot) =>
        spot.Name.EndsWith($" ({spot.System})", StringComparison.Ordinal)
            ? spot.Name[..^(spot.System.Length + 3)]
            : spot.Name;

    private static MapSystem ReadSystem(JsonElement json)
    {
        string system = json.GetProperty("name").GetString()!;
        List<MapSpot> spots = [];
        Dictionary<string, MapSpot> known = new(StringComparer.Ordinal);

        // Un parent est toujours écrit avant ses enfants : une seule lecture suffit.
        foreach (JsonElement spot in json.GetProperty("spots").EnumerateArray())
        {
            JsonElement at = spot.GetProperty("at");

            MapSpot read = new(
                spot.GetProperty("name").GetString()!,
                Enum.Parse<MapKind>(spot.GetProperty("kind").GetString()!, ignoreCase: true),
                system,
                spot.TryGetProperty("parent", out JsonElement parent) ? known[parent.GetString()!] : null,
                new MapPoint(at[0].GetDouble(), at[1].GetDouble(), at[2].GetDouble()))
            {
                Radius = spot.TryGetProperty("radius", out JsonElement radius) ? radius.GetDouble() : 0,
                DayHours = spot.TryGetProperty("day_hours", out JsonElement hours) ? hours.GetDouble() : null,
                DayOffset = spot.TryGetProperty("day_offset", out JsonElement offset) ? offset.GetDouble() : 0,
                Color = spot.TryGetProperty("color", out JsonElement color) ? color.GetString() : null,
                Ring = spot.TryGetProperty("ring", out JsonElement ring)
                    ? (ring[0].GetDouble(), ring[1].GetDouble())
                    : null,
            };

            spots.Add(read);
            known.Add(read.Name, read);
        }

        return spots is [{ Kind: MapKind.Star }, ..]
            ? new MapSystem(system, spots)
            : throw new InvalidDataException($"Le système {system} ne commence pas par son étoile.");
    }
}
