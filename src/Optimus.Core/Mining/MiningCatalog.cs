using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using Optimus.Core.Intent;
using Optimus.Core.Localization;

namespace Optimus.Core.Mining;

/// <summary>Un minerai et le nombre que donne un seul rocher.</summary>
/// <param name="MaxRocks">Le plus grand amas que le jeu fait apparaître.</param>
public sealed record Mineral(
    [property: JsonPropertyName("name")] string Name,
    [property: JsonPropertyName("fr")] string French,
    [property: JsonPropertyName("signature")] int Signature,
    [property: JsonPropertyName("max")] int MaxRocks);

/// <summary>
/// Quel minerai derrière un nombre du scan.
///
/// Chaque minerai a le sien, et un amas le multiplie par ses rochers. <c>tools/build-mining.py</c>
/// refait la liste à chaque mise à jour du jeu.
/// </summary>
public sealed class MiningCatalog
{
    /// <summary>Deux amas voisins se lisent ensemble : on accepte des rochers de plus que l'amas normal.</summary>
    private const int UsualRocks = 6;

    private readonly IReadOnlyList<Mineral> _minerals;
    private readonly Dictionary<string, int>[] _words;

    public MiningCatalog(IReadOnlyList<Mineral> minerals)
    {
        ArgumentNullException.ThrowIfNull(minerals);

        _minerals = minerals;
        _words = [Words(english: false), Words(english: true)];
    }

    public static MiningCatalog Empty { get; } = new([]);

    /// <exception cref="InvalidDataException">Le fichier ne décrit pas des minerais.</exception>
    public static MiningCatalog Load(string path)
    {
        try
        {
            using JsonDocument document = JsonDocument.Parse(File.ReadAllBytes(path));
            Mineral[] minerals = document.RootElement.GetProperty("minerals").Deserialize<Mineral[]>() ?? [];

            return minerals.All(m => m is { Name.Length: > 0, French.Length: > 0, Signature: > 0, MaxRocks: > 0 })
                ? new MiningCatalog(minerals)
                : throw new InvalidDataException($"{path} : minerai incomplet.");
        }
        catch (Exception e) when (e is JsonException or KeyNotFoundException or InvalidOperationException)
        {
            throw new InvalidDataException($"{path} : minerais illisibles ({e.Message}).", e);
        }
    }

    /// <summary>
    /// Les nombres que le micro attend. Seulement ceux qui existent : parmi tous les nombres
    /// possibles, il n'en reconnaîtrait aucun.
    /// </summary>
    public IReadOnlyList<string> SpokenNumbers(string? language)
    {
        bool english = Language.Resolve(language) == Language.English;
        return [.. Numbers().SelectMany(n => Ways(n, english))];
    }

    /// <summary>
    /// « 17200 : glace, 4 rochers. » Le nombre est redit : mal entendu, il donnerait un autre minerai.
    /// </summary>
    public string Answer(string heard, string? language)
    {
        ArgumentNullException.ThrowIfNull(heard);

        bool english = Language.Resolve(language) == Language.English;

        if (heard.Length == 0)
        {
            return english ? "Say the number shown by the scan too." : "Dites aussi le nombre affiché par le scan.";
        }

        if (Read(heard, english) is not int number)
        {
            return english ? "I did not get the number." : "Je n'ai pas compris le nombre.";
        }

        string[] found = At(number)
            .Select(f => $"{(english ? f.Mineral.Name : f.Mineral.French)}, {f.Rocks} " + (english ? "rock" : "rocher") + (f.Rocks > 1 ? "s" : ""))
            .ToArray();

        return found.Length == 0
            ? english ? $"{number}: no known mineral gives that number." : $"{number} : aucun minerai connu ne donne ce nombre."
            : english ? $"{number}: {string.Join(", or ", found)}." : $"{number} : {string.Join(", ou ", found)}.";
    }

    /// <summary>Un amas que le jeu ne fait jamais aussi gros ne compte que s'il n'y a rien d'autre.</summary>
    private (Mineral Mineral, int Rocks)[] At(int number)
    {
        (Mineral Mineral, int Rocks)[] all = _minerals
            .Where(m => number % m.Signature == 0 && number / m.Signature <= Most(m))
            .Select(m => (m, number / m.Signature))
            .ToArray();

        (Mineral Mineral, int Rocks)[] usual = all.Where(f => f.Rocks <= f.Mineral.MaxRocks).ToArray();
        return usual.Length > 0 ? usual : all;
    }

    private int? Read(string heard, bool english)
    {
        string digits = string.Concat(heard.Where(char.IsAsciiDigit));

        return heard.Any(char.IsLetter)
            ? _words[english ? 1 : 0].TryGetValue(TextNormalizer.Normalize(heard), out int said) ? said : null
            : int.TryParse(digits, NumberStyles.None, CultureInfo.InvariantCulture, out int typed) ? typed : null;
    }

    private Dictionary<string, int> Words(bool english) => Numbers()
        .SelectMany(n => Ways(n, english).Select(w => (Key: TextNormalizer.Normalize(w), Number: n)))
        .DistinctBy(w => w.Key)
        .ToDictionary(w => w.Key, w => w.Number, StringComparer.Ordinal);

    private IEnumerable<int> Numbers() => _minerals
        .SelectMany(m => Enumerable.Range(1, Most(m)).Select(rocks => rocks * m.Signature))
        .Distinct();

    private static int Most(Mineral mineral) => Math.Max(UsualRocks, mineral.MaxRocks);

    private static IEnumerable<string> Ways(int number, bool english)
    {
        yield return SpokenNumber.InWords(number, english);

        if (english && SpokenNumber.InEnglishShort(number) is string shorter)
        {
            yield return shorter;
        }
    }
}
