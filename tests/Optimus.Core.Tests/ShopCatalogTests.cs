using Optimus.Core.Shop;

namespace Optimus.Core.Tests;

/// <summary>La boutique : retrouver un article comme on l'écrit, et trier où l'acheter.</summary>
public sealed class ShopCatalogTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

    private static ShopOffer Offer(long? buy, long? sell = null, string shop = "Shop") =>
        new(buy, sell, shop, "Lorville, Hurston", "Stanton", Now);

    private static ShopArticle Article(string name, ShopKind kind = ShopKind.Item, string category = "Guns") =>
        new(kind, name, category, [Offer(100)]);

    private static ShopCatalog Catalog(params ShopArticle[] articles) => new(articles, Now);

    private static string[] Names(IEnumerable<ShopArticle> found) => found.Select(a => a.Name).ToArray();

    [Theory]
    [InlineData("P4-AR Rifle")]
    [InlineData("p4 ar")]
    [InlineData("p4ar")]
    [InlineData("rifle p4")]
    [InlineData("  P4-ar  ")]
    public void Un_article_se_trouve_comme_on_l_ecrit(string query)
    {
        ShopCatalog catalog = Catalog(Article("P4-AR Rifle"), Article("S71 Rifle"));

        Assert.Equal(["P4-AR Rifle"], Names(catalog.Search(query)));
    }

    [Fact]
    public void Les_accents_ne_comptent_pas()
    {
        Assert.Equal(["Hyūn"], Names(Catalog(Article("Hyūn"), Article("Golem")).Search("hyun")));
    }

    [Fact]
    public void Le_nom_qui_commence_par_la_recherche_passe_devant()
    {
        ShopCatalog catalog = Catalog(
            Article("Big Atlas Poster"), Article("Atlas Mount"), Article("Atlas"));

        Assert.Equal(["Atlas", "Atlas Mount", "Big Atlas Poster"], Names(catalog.Search("atlas")));
    }

    [Fact]
    public void La_categorie_se_cherche_aussi_mais_passe_apres_le_nom()
    {
        ShopCatalog catalog = Catalog(
            Article("ADP Core", category: "Armor / Helmets"), Article("Helmet Stand", category: "Flair"));

        Assert.Equal(["Helmet Stand", "ADP Core"], Names(catalog.Search("helmet")));
    }

    [Fact]
    public void Une_recherche_vide_rend_tout_et_le_genre_filtre()
    {
        ShopCatalog catalog = Catalog(Article("Zeus", ShopKind.Vehicle), Article("Arrow", ShopKind.Vehicle), Article("Atlas"));

        Assert.Equal(["Arrow", "Atlas", "Zeus"], Names(catalog.Search("  ")));
        Assert.Equal(["Arrow", "Zeus"], Names(catalog.Search(null, ShopKind.Vehicle)));
    }

    [Fact]
    public void Une_recherche_faite_de_signes_ne_rend_pas_tout()
    {
        Assert.Empty(Catalog(Article("Atlas")).Search("???"));
    }

    [Fact]
    public void Les_offres_vont_du_moins_cher_au_plus_cher_puis_les_reprises_de_la_meilleure()
    {
        ShopArticle article = new(ShopKind.Commodity, "Gold", "Metal",
        [
            Offer(null, 20, "Reprise faible"), Offer(300, shop: "Cher"),
            Offer(null, 50, "Reprise forte"), Offer(100, shop: "Bon marché"),
        ]);

        Assert.Equal(
            ["Bon marché", "Cher", "Reprise forte", "Reprise faible"],
            article.Offers.Select(o => o.Shop));
        Assert.Equal(100, article.BestBuy);
        Assert.Equal(50, article.BestSell);
    }

    [Fact]
    public void Un_article_que_personne_ne_vend_n_a_pas_de_prix_d_achat()
    {
        ShopArticle article = new(ShopKind.Commodity, "Kopion Horn", "", [Offer(null, 32000)]);

        Assert.Null(article.BestBuy);
        Assert.Equal(32000, article.BestSell);
    }

    [Theory]
    [InlineData("Lorville, Hurston", "Stanton", "Lorville, Hurston (Stanton)")]
    [InlineData("Pyro Gateway (Stanton)", "Stanton", "Pyro Gateway (Stanton)")]
    [InlineData("", "Pyro", "Pyro")]
    [InlineData("Orbituary", "", "Orbituary")]
    public void Le_systeme_ne_s_ecrit_pas_deux_fois(string place, string system, string location)
    {
        Assert.Equal(location, new ShopOffer(1, null, "Shop", place, system, Now).Location);
    }

    [Theory]
    [InlineData(1, false)]
    [InlineData(23, false)]
    [InlineData(25, true)]
    [InlineData(-48, true)]   // horloge reculée : un catalogue « du futur » ne doit pas rester à vie
    public void Les_prix_se_periment_en_un_jour(int hoursAgo, bool stale)
    {
        Assert.Equal(stale, new ShopCatalog([], Now.AddHours(-hoursAgo)).IsStale(Now));
    }

    /// <summary>La carte et UEX n'écrivent pas les lieux pareil ; un voisin, lui, n'est pas confondu.</summary>
    [Theory]
    [InlineData("Area18", "Alpha", "Beta")]
    [InlineData("Checkmate", "Gamma")]
    [InlineData("ArcCorp")]
    [InlineData("Area1")]
    public void On_sait_quelles_boutiques_tiennent_a_un_endroit(string place, params string[] shops)
    {
        ShopOffer At(string shop, string where, string system = "Stanton") =>
            new(1, null, shop, where, system, DateTimeOffset.UnixEpoch);

        ShopCatalog catalog = new(
            [
                new ShopArticle(ShopKind.Item, "A", "", [At("Beta - Area 18", "Area 18, ArcCorp"), At("Alpha", "Area 18, ArcCorp")]),
                new ShopArticle(ShopKind.Item, "B", "",
                    [At("Alpha", "Area 18, ArcCorp"), At("Gamma", "Checkmate Station, Monox"), At("Loin", "Area 18", "Pyro")]),
            ],
            DateTimeOffset.UnixEpoch);

        Assert.Equal(shops, catalog.ShopsAt(place, "Stanton"));
    }
}
