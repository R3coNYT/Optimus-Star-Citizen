using Optimus.Core.Shop;
using Optimus.Infrastructure.Shop;

namespace Optimus.Infrastructure.Tests;

/// <summary>Les articles que le pilote a marqués d'une étoile, pour les racheter sans les rechercher.</summary>
public sealed class ShopFavoritesTests : IDisposable
{
    private static readonly ShopArticle Rifle = Article(ShopKind.Item, "P4-AR");
    private static readonly ShopArticle Ship = Article(ShopKind.Vehicle, "Cutlass Black");
    private static readonly ShopArticle Rented = Article(ShopKind.Rental, "Cutlass Black");

    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"optimus-fav-{Guid.NewGuid():N}");

    private string FilePath => Path.Combine(_folder, "favorites.json");

    private static ShopArticle Article(ShopKind kind, string name) =>
        new(kind, name, "", [new(100, null, "Boutique", "Lorville", "Stanton", DateTimeOffset.UnixEpoch)]);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    [Fact]
    public void Un_favori_survit_a_la_fermeture_d_optimus()
    {
        ShopFavorites favorites = new(_folder);
        Assert.True(favorites.Set(Rifle, true));
        Assert.True(favorites.Set(Rifle, true));
        Assert.True(favorites.Set(Ship, true));

        ShopFavorites reopened = new(_folder);
        Assert.Equal(2, reopened.Count);
        Assert.True(reopened.Contains(Rifle));

        // Le même vaisseau à louer est un autre article.
        Assert.False(reopened.Contains(Rented));

        Assert.True(reopened.Set(Rifle, false));
        Assert.False(new ShopFavorites(_folder).Contains(Rifle));
    }

    /// <summary>Une mise à jour des prix refait tous les articles : le favori tient au nom, pas à l'objet.</summary>
    [Fact]
    public void Un_favori_survit_a_une_mise_a_jour_des_prix()
    {
        ShopFavorites favorites = new(_folder);
        favorites.Set(Rifle, true);

        ShopArticle fresh = Article(ShopKind.Item, "P4-AR");

        Assert.Same(fresh, Assert.Single(favorites.In(new ShopCatalog([fresh, Ship], DateTimeOffset.UtcNow))));
    }

    /// <summary>Plus vendu nulle part, il reste dans la liste : disparaître sans un mot serait pire.</summary>
    [Fact]
    public void Un_favori_introuvable_reste_visible_sans_prix()
    {
        ShopFavorites favorites = new(_folder);
        favorites.Set(Rifle, true);

        ShopArticle lost = Assert.Single(favorites.In(new ShopCatalog([Ship], DateTimeOffset.UtcNow)));

        Assert.Equal((ShopKind.Item, "P4-AR", null), (lost.Kind, lost.Name, lost.BestBuy));
        Assert.True(favorites.Contains(lost));
        Assert.Single(favorites.In(null));
    }

    /// <summary>Un fichier abîmé se met de côté : le premier clic ne doit pas effacer ce qui restait à sauver.</summary>
    [Fact]
    public void Un_fichier_illisible_n_est_pas_ecrase()
    {
        Directory.CreateDirectory(_folder);
        File.WriteAllText(FilePath, "{ abîmé");

        ShopFavorites favorites = new(_folder);
        Assert.Equal(0, favorites.Count);
        Assert.True(favorites.Set(Rifle, true));

        Assert.Equal("{ abîmé", File.ReadAllText(FilePath + ".bad"));
        Assert.True(new ShopFavorites(_folder).Contains(Rifle));
    }

    /// <summary>Un fichier tenu par un autre programme n'est pas une liste vide.</summary>
    [Fact]
    public void Un_fichier_occupe_ne_fait_rien_perdre()
    {
        new ShopFavorites(_folder).Set(Rifle, true);

        ShopFavorites favorites;

        using (new FileStream(FilePath, FileMode.Open, FileAccess.Read, FileShare.None))
        {
            favorites = new(_folder);
            Assert.False(favorites.Set(Ship, true));
            Assert.False(favorites.Contains(Ship));
        }

        Assert.True(favorites.Set(Ship, true));
        Assert.Equal(2, new ShopFavorites(_folder).Count);
    }
}
