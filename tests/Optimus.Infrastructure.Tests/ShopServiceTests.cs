using System.Net;
using Optimus.Core.Shop;
using Optimus.Infrastructure.Shop;

namespace Optimus.Infrastructure.Tests;

/// <summary>
/// Le téléchargement des prix, sans réseau : un faux UEX répond avec la forme exacte relevée sur
/// le vrai le 2026-12-30.
/// </summary>
public sealed class ShopServiceTests : IDisposable
{
    private readonly string _folder = Path.Combine(Path.GetTempPath(), $"optimus-shop-{Guid.NewGuid():N}");

    private sealed class FakeUex : HttpMessageHandler
    {
        public Dictionary<string, string> Answers { get; } = new(StringComparer.Ordinal)
        {
            ["categories"] = """{"status":"ok","data":[{"id":21,"type":"item","section":"Systems","name":"Coolers"},{"id":6,"type":"item","section":"Flair","name":"Flair"}]}""",
            ["terminals"] = """
                {"status":"ok","data":[
                 {"id":1,"name":"Platinum Bay - Orison","is_available_live":1,"city_name":"Orison","space_station_name":null,"outpost_name":null,"moon_name":null,"planet_name":"Crusader","orbit_name":"Crusader","star_system_name":"Stanton"},
                 {"id":2,"name":"Fermée","is_available_live":0,"star_system_name":"Stanton"},
                 {"id":3,"name":"Stanton Gateway Shop","is_available_live":1,"space_station_name":"Stanton Gateway (Pyro)","planet_name":null,"orbit_name":"Stanton Gateway (Pyro system)","star_system_name":"Pyro"},
                 {"id":4,"name":"Hydrofarm","is_available_live":1,"outpost_name":"Terra Mills","moon_name":"Cellin","planet_name":"Crusader","orbit_name":"Crusader","star_system_name":"Stanton"}]}
                """,
            ["items_prices_all"] = """
                {"status":"ok","data":[
                 {"id_item":140,"id_category":21,"id_terminal":1,"price_buy":242000,"price_sell":0,"date_modified":1798498146,"item_name":"LumaCore"},
                 {"id_item":140,"id_category":21,"id_terminal":3,"price_buy":250000,"price_sell":null,"date_modified":1798498146,"item_name":"LumaCore"},
                 {"id_item":140,"id_category":21,"id_terminal":2,"price_buy":1,"price_sell":0,"date_modified":1798498146,"item_name":"LumaCore"},
                 {"id_item":141,"id_category":6,"id_terminal":2,"price_buy":5,"price_sell":0,"date_modified":1798498146,"item_name":"Introuvable"},
                 {"id_item":142,"id_category":999,"id_terminal":77,"price_buy":5,"price_sell":0,"date_modified":1798498146,"item_name":"Boutique inconnue"}]}
                """,
            ["vehicles_purchases_prices_all"] = """{"status":"ok","data":[{"id_vehicle":34,"id_terminal":1,"price_buy":1663200,"date_modified":1798326313,"vehicle_name":"Buccaneer"}]}""",
            ["vehicles_rentals_prices_all"] = """{"status":"ok","data":[{"id_vehicle":34,"id_terminal":1,"price_rent":23441,"date_modified":1797691780,"vehicle_name":"Buccaneer"}]}""",
            ["commodities_prices_all"] = """{"status":"ok","data":[{"id_commodity":92,"id_terminal":4,"price_buy":0,"price_sell":32000,"date_modified":1798400500,"commodity_name":"Kopion Horn"}]}""",
        };

        public List<HttpRequestMessage> Requests { get; } = [];

        public TaskCompletionSource? Gate { get; set; }

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken cancellationToken)
        {
            lock (Requests)
            {
                Requests.Add(request);
            }

            if (Gate is TaskCompletionSource gate)
            {
                await gate.Task.WaitAsync(cancellationToken);
            }

            string name = request.RequestUri!.Segments[^1].Trim('/');

            return Answers.TryGetValue(name, out string? body)
                ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StringContent(body) }
                : new HttpResponseMessage(HttpStatusCode.InternalServerError);
        }
    }

    private ShopService Service(FakeUex uex) => new(_folder, uex);

    public void Dispose()
    {
        if (Directory.Exists(_folder))
        {
            Directory.Delete(_folder, recursive: true);
        }
    }

    private static ShopArticle Find(ShopCatalog? catalog, string name, ShopKind kind) =>
        Assert.Single(catalog!.Articles, a => a.Name == name && a.Kind == kind);

    [Fact]
    public async Task Rien_ne_part_sur_le_reseau_tant_qu_on_ne_le_demande_pas()
    {
        FakeUex uex = new();
        using ShopService shop = Service(uex);

        await shop.LoadCachedAsync();

        Assert.Null(shop.Catalog);
        Assert.Empty(uex.Requests);
    }

    [Fact]
    public async Task Les_quatre_genres_de_prix_arrivent_ranges()
    {
        using ShopService shop = Service(new FakeUex());

        Assert.True(await shop.RefreshAsync());

        ShopArticle core = Find(shop.Catalog, "LumaCore", ShopKind.Item);
        Assert.Equal("Systems / Coolers", core.Category);
        Assert.Equal(242000, core.BestBuy);
        Assert.Null(core.BestSell);

        Assert.Equal(1663200, Find(shop.Catalog, "Buccaneer", ShopKind.Vehicle).BestBuy);
        Assert.Equal(23441, Find(shop.Catalog, "Buccaneer", ShopKind.Rental).BestBuy);

        ShopArticle horn = Find(shop.Catalog, "Kopion Horn", ShopKind.Commodity);
        Assert.Null(horn.BestBuy);
        Assert.Equal(32000, horn.BestSell);
    }

    [Fact]
    public async Task Le_lieu_se_lit_du_plus_precis_au_plus_large_sans_repetition()
    {
        using ShopService shop = Service(new FakeUex());
        await shop.RefreshAsync();

        ShopArticle core = Find(shop.Catalog, "LumaCore", ShopKind.Item);

        Assert.Equal(["Orison, Crusader", "Stanton Gateway (Pyro)"], core.Offers.Select(o => o.Place));
        Assert.Equal(["Stanton", "Pyro"], core.Offers.Select(o => o.System));
        Assert.Equal(
            "Terra Mills, Cellin, Crusader",
            Find(shop.Catalog, "Kopion Horn", ShopKind.Commodity).Offers.Single().Place);
    }

    [Fact]
    public async Task Une_boutique_fermee_ou_inconnue_n_est_pas_proposee()
    {
        using ShopService shop = Service(new FakeUex());
        await shop.RefreshAsync();

        Assert.DoesNotContain(shop.Catalog!.Articles, a => a.Name is "Introuvable" or "Boutique inconnue");
        Assert.DoesNotContain(shop.Catalog.Articles.SelectMany(a => a.Offers), o => o.Shop == "Fermée");
    }

    [Fact]
    public async Task Une_categorie_qui_se_repete_ne_s_ecrit_qu_une_fois()
    {
        FakeUex uex = new();
        uex.Answers["items_prices_all"] = uex.Answers["items_prices_all"].Replace("\"id_category\":21", "\"id_category\":6");
        using ShopService shop = Service(uex);
        await shop.RefreshAsync();

        Assert.Equal("Flair", Find(shop.Catalog, "LumaCore", ShopKind.Item).Category);
    }

    [Fact]
    public async Task Les_prix_survivent_a_un_redemarrage_sans_reseau()
    {
        using (ShopService first = Service(new FakeUex()))
        {
            await first.RefreshAsync();
        }

        FakeUex silent = new();
        using ShopService second = Service(silent);
        await second.LoadCachedAsync();

        ShopArticle core = Find(second.Catalog, "LumaCore", ShopKind.Item);
        Assert.Equal(242000, core.BestBuy);
        Assert.Equal(DateTimeOffset.FromUnixTimeSeconds(1798498146), core.Offers[0].ReportedAt);
        Assert.Empty(silent.Requests);
    }

    [Theory]
    [InlineData("""{"status":"requests_limit_reached","data":[]}""")]
    [InlineData("""{"status":"ok","data":[]}""")]
    [InlineData("<html>maintenance</html>")]
    [InlineData("""{"status":"ok","data":{"surprise":1}}""")]
    [InlineData("""["ok"]""")]
    [InlineData(null)]
    public async Task Une_panne_d_uex_garde_les_prix_deja_charges(string? answer)
    {
        FakeUex uex = new();
        using ShopService shop = Service(uex);
        await shop.RefreshAsync();
        ShopCatalog before = shop.Catalog!;

        if (answer is null)
        {
            uex.Answers.Remove("items_prices_all");
        }
        else
        {
            uex.Answers["items_prices_all"] = answer;
        }

        Assert.False(await shop.RefreshAsync());
        Assert.Same(before, shop.Catalog);

        using ShopService restarted = Service(uex);
        await restarted.LoadCachedAsync();
        Assert.NotEmpty(restarted.Catalog!.Articles);
    }

    [Fact]
    public async Task Une_ligne_abimee_ne_fait_pas_perdre_les_autres()
    {
        FakeUex uex = new();
        uex.Answers["items_prices_all"] = uex.Answers["items_prices_all"]
            .Replace("\"data\":[", "\"data\":[{\"id_item\":\"abc\",\"id_terminal\":1,\"price_buy\":3,\"item_name\":\"Tordu\"},{\"item_name\":null},7,");
        using ShopService shop = Service(uex);

        Assert.True(await shop.RefreshAsync());
        Assert.Equal(242000, Find(shop.Catalog, "LumaCore", ShopKind.Item).BestBuy);
    }

    [Fact]
    public async Task Un_fichier_abime_vaut_pas_de_prix()
    {
        Directory.CreateDirectory(_folder);
        await File.WriteAllTextAsync(Path.Combine(_folder, "catalog.json"), "{ tronqu");
        using ShopService shop = Service(new FakeUex());

        await shop.LoadCachedAsync();

        Assert.Null(shop.Catalog);
    }

    [Fact]
    public async Task Deux_demandes_en_meme_temps_n_en_font_qu_une()
    {
        FakeUex uex = new() { Gate = new TaskCompletionSource() };
        using ShopService shop = Service(uex);

        Task<bool> first = shop.RefreshAsync();
        Task<bool> second = shop.RefreshAsync();
        uex.Gate.SetResult();

        Assert.True(await first);
        Assert.True(await second);
        Assert.Equal(6, uex.Requests.Count);
    }

    [Fact]
    public async Task La_demande_ne_dit_rien_du_pilote()
    {
        FakeUex uex = new();
        using ShopService shop = Service(uex);
        await shop.RefreshAsync();

        Assert.All(uex.Requests, request =>
        {
            Assert.Equal("https", request.RequestUri!.Scheme);
            Assert.Equal("api.uexcorp.uk", request.RequestUri.Host);
            Assert.Empty(request.RequestUri.Query);
            Assert.Null(request.Headers.Authorization);
            Assert.DoesNotContain(request.Headers, h => h.Key.Equals("Cookie", StringComparison.OrdinalIgnoreCase));
        });
    }
}
