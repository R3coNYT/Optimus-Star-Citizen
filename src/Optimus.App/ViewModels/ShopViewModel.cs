using System.Globalization;
using System.IO;
using Optimus.App.Localization;
using Optimus.App.Mvvm;
using Optimus.Core.Diagnostics;
using Optimus.Core.Loading;
using Optimus.Core.Shop;
using Optimus.Infrastructure.Hosting;

namespace Optimus.App.ViewModels;

/// <summary>Un article dans la liste de gauche.</summary>
/// <param name="detail">Sa catégorie ou, dans les favoris, où il est le moins cher.</param>
/// <param name="mark">Enregistre l'étoile ; rend <c>false</c> si le disque n'a pas suivi.</param>
public sealed class ShopArticleRow(
    ShopArticle article, string detail, string price, bool favorite, Func<ShopArticle, bool, bool> mark)
    : ObservableObject
{
    private bool _favorite = favorite;

    public ShopArticle Article => article;

    public string Name => article.Name;

    public string Detail => detail;

    public string Price => price;

    public bool IsFavorite
    {
        get => _favorite;
        set
        {
            if (value != _favorite && mark(article, value))
            {
                _favorite = value;
            }

            // Même sur un échec : l'étoile à l'écran a déjà basculé, il faut la ramener.
            Raise();
        }
    }
}

/// <summary>Un point de vente dans la liste de droite.</summary>
public sealed record ShopOfferRow(string Buy, string Sell, string Shop, string Place, string Age, bool IsOld);

/// <summary>
/// La boutique : combien coûte un article, et où le trouver.
///
/// <b>Consulter n'est pas acheter.</b> Rien ici ne touche au jeu ni au clavier ; l'écran lit des
/// prix relevés par des joueurs, et montre leur âge parce qu'un vieux prix peut être faux.
/// </summary>
public sealed class ShopViewModel : ObservableObject
{
    private readonly OptimusRuntime _runtime;

    private string _query = string.Empty;
    private int _kindIndex;
    private ShopArticleRow? _selected;
    private bool _isOpen;
    private bool _busy;
    private bool _failed;
    private bool _dailyUpdate;
    private bool _onlyFavorites;

    public ShopViewModel(OptimusRuntime runtime)
    {
        _runtime = runtime;
        _dailyUpdate = runtime.User.Shop?.DailyUpdate ?? false;
        UpdateCommand = new AsyncRelayCommand(UpdateAsync, () => !_busy);
    }

    public AsyncRelayCommand UpdateCommand { get; }

    public IReadOnlyList<ShopArticleRow> Articles { get; private set; } = [];

    public IReadOnlyList<ShopOfferRow> Offers { get; private set; } = [];

    public string Query
    {
        get => _query;
        set
        {
            if (Set(ref _query, value))
            {
                Search();
            }
        }
    }

    /// <summary>0 = tout, puis les genres dans l'ordre de <see cref="ShopKind"/>.</summary>
    public int KindIndex
    {
        get => _kindIndex;
        set
        {
            if (Set(ref _kindIndex, value))
            {
                Search();
            }
        }
    }

    /// <summary>
    /// Ne montrer que les favoris. Un article dont on retire l'étoile reste affiché jusqu'à la
    /// recherche suivante : un clic malheureux se rattrape d'un second.
    /// </summary>
    public bool OnlyFavorites
    {
        get => _onlyFavorites;
        set
        {
            if (Set(ref _onlyFavorites, value))
            {
                Search();
            }
        }
    }

    public string FavoritesLabel => Localizer.T("Shop.Favorites", _runtime.Shop.Favorites.Count);

    public ShopArticleRow? Selected
    {
        get => _selected;
        set
        {
            if (Set(ref _selected, value))
            {
                ShowOffers();
            }
        }
    }

    /// <summary>
    /// L'onglet est-il ouvert ? Poussé par l'écran.
    ///
    /// C'est ici, et non au démarrage, que les prix se relisent : qui n'ouvre jamais la boutique ne
    /// paie ni la lecture du fichier, ni, s'il a coché la mise à jour quotidienne, un appel réseau.
    /// </summary>
    public bool IsOpen
    {
        get => _isOpen;
        set
        {
            if (Set(ref _isOpen, value) && value)
            {
                _ = OpenAsync();
            }
        }
    }

    public bool DailyUpdate
    {
        get => _dailyUpdate;
        set
        {
            if (!Set(ref _dailyUpdate, value))
            {
                return;
            }

            try
            {
                SettingsWriter.SaveShop(_runtime.ProfilePath, new ShopSettings(value));
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException)
            {
                DiagnosticLog.Error("shop: setting not saved", e);
            }
        }
    }

    public string UpdateLabel => Localizer.T(_runtime.Shop.Catalog is null ? "Shop.Load" : "Shop.Update");

    public string State
    {
        get
        {
            if (_busy)
            {
                return Localizer.T("Shop.Loading");
            }

            if (OnlyFavorites && _runtime.Shop.Favorites.Count == 0)
            {
                return Localizer.T("Shop.NoFavorite");
            }

            if (_runtime.Shop.Catalog is not ShopCatalog catalog)
            {
                return Localizer.T(_failed ? "Shop.FailedEmpty" : "Shop.Empty");
            }

            string date = catalog.FetchedAt.ToLocalTime().ToString("g", Culture);

            return _failed
                ? Localizer.T("Shop.FailedKept", date)
                : Localizer.T("Shop.Loaded", Articles.Count.ToString("N0", Culture), date);
        }
    }

    public string OffersTitle => Selected is null ? Localizer.T("Shop.PickOne") : Selected.Name;

    private static CultureInfo Culture => CultureInfo.GetCultureInfo(Localizer.Current);

    /// <summary>Recompose ce qui dépend de la langue.</summary>
    public void Refresh() => Search();

    private async Task OpenAsync()
    {
        await _runtime.Shop.LoadCachedAsync();
        Search();

        // Jamais de premier chargement ici : tant que le pilote n'a pas cliqué, rien ne sort.
        if (DailyUpdate && _runtime.Shop.Catalog?.IsStale(DateTimeOffset.UtcNow) == true)
        {
            await UpdateAsync();
        }
    }

    private async Task UpdateAsync()
    {
        _busy = true;
        Raise(nameof(State));

        try
        {
            _failed = !await _runtime.Shop.RefreshAsync();
            _ = _runtime.RefreshShopVoiceAsync();
        }
        finally
        {
            _busy = false;
        }

        Search();
    }

    private void Search()
    {
        ShopKind? kind = KindIndex > 0 ? (ShopKind)(KindIndex - 1) : null;
        ShopArticle? kept = Selected?.Article;

        ShopCatalog? catalog = _runtime.Shop.Catalog;

        if (OnlyFavorites)
        {
            catalog = new ShopCatalog(_runtime.Shop.Favorites.In(catalog), catalog?.FetchedAt ?? default);
        }

        Articles = catalog?.Search(Query, kind).Select(Row).ToArray() ?? [];
        Raise(nameof(Articles));
        Raise(nameof(FavoritesLabel));

        // Après une mise à jour les articles sont d'autres objets : on retrouve le choix du pilote
        // par son nom plutôt que de le lui faire recommencer.
        _selected = kept is null
            ? null
            : Articles.FirstOrDefault(r => r.Article.Kind == kept.Kind && r.Name == kept.Name);

        // Une recherche qui n'a plus qu'une réponse n'a pas besoin d'un clic de plus.
        _selected ??= Articles.Count == 1 ? Articles[0] : null;

        Raise(nameof(Selected));
        ShowOffers();
        Raise(nameof(State));
        Raise(nameof(UpdateLabel));
    }

    private void ShowOffers()
    {
        Offers = Selected?.Article.Offers.Select(Row).ToArray() ?? [];
        Raise(nameof(Offers));
        Raise(nameof(OffersTitle));
    }

    private bool Mark(ShopArticle article, bool favorite)
    {
        bool done = _runtime.Shop.Favorites.Set(article, favorite);
        _ = _runtime.RefreshShopVoiceAsync();
        Raise(nameof(FavoritesLabel));
        return done;
    }

    private ShopArticleRow Row(ShopArticle article) => new(
        article,
        OnlyFavorites && article.BestBuy is not null ? $"{article.Offers[0].Location} · {article.Offers[0].Shop}"
        : article.Category.Length > 0 ? article.Category
        : Localizer.T(article.Kind switch
        {
            ShopKind.Vehicle => "Shop.KindVehicle",
            ShopKind.Rental => "Shop.KindRental",
            ShopKind.Commodity => "Shop.KindCommodity",
            _ => "Shop.KindItem",
        }),
        Price(article.BestBuy),
        _runtime.Shop.Favorites.Contains(article),
        Mark);

    private static ShopOfferRow Row(ShopOffer offer)
    {
        int days = offer.AgeInDays(DateTimeOffset.UtcNow);

        return new ShopOfferRow(
            Price(offer.Buy),
            Price(offer.Sell),
            offer.Shop,
            offer.Location,
            days == 0 ? Localizer.T("Shop.Today") : Localizer.T("Shop.DaysAgo", days),
            days > ShopOffer.OldAfterDays);
    }

    private static string Price(long? price) => price?.ToString("N0", Culture) ?? "—";
}
