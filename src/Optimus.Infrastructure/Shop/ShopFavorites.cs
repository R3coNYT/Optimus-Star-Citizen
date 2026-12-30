using System.Text.Json;
using Optimus.Core.Diagnostics;
using Optimus.Core.Shop;

namespace Optimus.Infrastructure.Shop;

/// <summary>
/// Les articles que le pilote suit, gardés sur le disque à côté des prix.
///
/// Un favori est un genre et un nom, jamais un prix : chaque mise à jour refait tous les articles, et
/// le même vaisseau s'achète et se loue. Le fichier reste sur cette machine et n'est envoyé nulle part.
/// </summary>
public sealed class ShopFavorites
{
    private readonly string _path;
    private HashSet<Saved>? _items;

    internal ShopFavorites(string folder) => _path = Path.Combine(folder, "favorites.json");

    public int Count => Load()?.Count ?? 0;

    public bool Contains(ShopArticle article) => Load()?.Contains(KeyOf(article)) ?? false;

    /// <summary>Ajoute ou retire. Rend <c>false</c>, sans rien changer, si le disque ne suit pas.</summary>
    public bool Set(ShopArticle article, bool wanted)
    {
        if (Load() is not HashSet<Saved> items)
        {
            return false;
        }

        HashSet<Saved> changed = [.. items];

        if (!(wanted ? changed.Add(KeyOf(article)) : changed.Remove(KeyOf(article))))
        {
            return true;
        }

        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            File.WriteAllBytes(_path + ".tmp", JsonSerializer.SerializeToUtf8Bytes(changed));
            File.Move(_path + ".tmp", _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            DiagnosticLog.Warn("shop: favourites not saved", e.Message);
            return false;
        }

        _items = changed;
        return true;
    }

    /// <summary>
    /// Les favoris, avec leurs prix du moment. Celui qui n'est plus vendu nulle part reste dans la
    /// liste, sans prix : le voir disparaître sans un mot serait pire.
    /// </summary>
    public IReadOnlyList<ShopArticle> In(ShopCatalog? catalog)
    {
        HashSet<Saved> items = Load() ?? [];
        ShopArticle[] found = catalog?.Articles.Where(a => items.Contains(KeyOf(a))).ToArray() ?? [];

        return [.. found, .. items.Except(found.Select(KeyOf)).Select(i => new ShopArticle(i.Kind, i.Name, "", []))];
    }

    /// <summary>
    /// Lit le fichier une fois. Rend <c>null</c> s'il existe mais qu'on n'a pas pu l'ouvrir : le
    /// prendre pour une liste vide l'effacerait au clic suivant.
    /// </summary>
    private HashSet<Saved>? Load()
    {
        if (_items is not null)
        {
            return _items;
        }

        try
        {
            return _items = File.Exists(_path)
                ? [.. (JsonSerializer.Deserialize<Saved?[]>(File.ReadAllBytes(_path)) ?? [])
                    .OfType<Saved>().Where(i => !string.IsNullOrEmpty(i.Name))]
                : [];
        }
        catch (JsonException e)
        {
            DiagnosticLog.Warn("shop: unreadable favourites, set aside", e.Message);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            DiagnosticLog.Warn("shop: favourites not read", e.Message);
            return null;
        }

        try
        {
            File.Move(_path, _path + ".bad", overwrite: true);
            return _items = [];
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            return null;
        }
    }

    private static Saved KeyOf(ShopArticle article) => new(article.Kind, article.Name);

    private sealed record Saved(ShopKind Kind, string Name);
}
