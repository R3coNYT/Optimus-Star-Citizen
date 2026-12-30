using System.Net;
using System.Text.Json;
using Optimus.Core.Diagnostics;
using Optimus.Core.Shop;

namespace Optimus.Infrastructure.Shop;

/// <summary>
/// Les prix d'UEX, gardés sur le disque.
///
/// <b>Deux portes, et une seule donne sur le réseau.</b> <see cref="LoadCachedAsync"/> relit ce qui
/// est déjà là ; <see cref="RefreshAsync"/> demande à UEX, et personne ne l'appelle sans que le
/// pilote l'ait voulu. La requête ne porte ni clé, ni identité, ni rien de ce qu'il cherche : on
/// télécharge les listes entières et la recherche se fait ici.
///
/// Un échec ne coûte jamais les prix déjà chargés : ceux d'hier valent mieux qu'un écran vide.
/// </summary>
public sealed class ShopService : IDisposable
{
    /// <summary>Les listes pèsent une dizaine de Mo décompressées ; au-delà, ce n'est plus UEX.</summary>
    private const long LargestAnswer = 64 * 1024 * 1024;

    private readonly string _path;
    private readonly HttpClient _http;
    private readonly object _gate = new();
    private Task<bool>? _running;

    public ShopService() : this(DefaultFolder, null)
    {
    }

    internal ShopService(string folder, HttpMessageHandler? handler)
    {
        _path = Path.Combine(folder, "catalog.json");
        Favorites = new ShopFavorites(folder);
        _http = new HttpClient(handler ?? new SocketsHttpHandler
        {
            AutomaticDecompression = DecompressionMethods.All,
            ConnectTimeout = TimeSpan.FromSeconds(10),
            UseCookies = false,
        })
        {
            BaseAddress = UexFeed.Root,
            Timeout = TimeSpan.FromSeconds(60),
            MaxResponseContentBufferSize = LargestAnswer,
        };
    }

    private static string DefaultFolder => Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Optimus", "shop");

    /// <summary>Les derniers prix connus, ou <c>null</c> si rien n'a jamais été chargé.</summary>
    public ShopCatalog? Catalog { get; private set; }

    public ShopFavorites Favorites { get; }

    /// <summary>Relit les prix gardés sur le disque. Ne touche pas au réseau.</summary>
    public async Task LoadCachedAsync()
    {
        if (Catalog is not null || !File.Exists(_path))
        {
            return;
        }

        try
        {
            Catalog = await Task.Run(() =>
            {
                Saved? saved = JsonSerializer.Deserialize<Saved>(File.ReadAllBytes(_path));

                return saved?.Articles is { Count: > 0 } articles
                    ? new ShopCatalog(
                        articles
                            .Where(a => a is { Name: not null, Category: not null, Offers: not null })
                            .Select(a => new ShopArticle(a.Kind, a.Name, a.Category, a.Offers))
                            .ToArray(),
                        saved.FetchedAt)
                    : null;
            }).ConfigureAwait(false);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException or JsonException)
        {
            // Un cache illisible vaut un cache absent : le pilote recharge d'un clic.
            DiagnosticLog.Warn("shop: unreadable cache", e.Message);
        }
    }

    /// <summary>
    /// Demande les prix à UEX. Rend <c>false</c> en cas d'échec, les anciens restant en place.
    /// Deux demandes simultanées n'en font qu'une.
    /// </summary>
    public Task<bool> RefreshAsync()
    {
        lock (_gate)
        {
            return _running is { IsCompleted: false } running ? running : _running = Task.Run(DownloadAsync);
        }
    }

    private async Task<bool> DownloadAsync()
    {
        Dictionary<string, JsonDocument> lists = [];

        try
        {
            (string Name, Task<JsonDocument> Answer)[] pending =
                UexFeed.Lists.Select(name => (name, GetAsync(name))).ToArray();

            // Toutes attendues avant d'en lire une : un échec au milieu laisserait sinon les
            // suivantes lever dans le vide.
            await Task.WhenAll(pending.Select(p => p.Answer)).ConfigureAwait(false);

            foreach ((string name, Task<JsonDocument> answer) in pending)
            {
                lists[name] = await answer.ConfigureAwait(false);
            }

            ShopCatalog fresh = UexFeed.Read(lists, DateTimeOffset.UtcNow);
            Catalog = fresh;
            Save(fresh);
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or OperationCanceledException
            or JsonException or InvalidDataException or IOException)
        {
            DiagnosticLog.Warn("shop: UEX unreachable", e.Message);
            return false;
        }
        finally
        {
            foreach (JsonDocument list in lists.Values)
            {
                list.Dispose();
            }
        }
    }

    private async Task<JsonDocument> GetAsync(string list) =>
        JsonDocument.Parse(await _http.GetByteArrayAsync(list + "/").ConfigureAwait(false));

    /// <summary>
    /// Écrit à côté puis remplace, comme les réglages. Un disque plein n'enlève rien à la session :
    /// les prix sont déjà à l'écran, ils seront seulement à redemander demain.
    /// </summary>
    private void Save(ShopCatalog catalog)
    {
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(_path)!);
            string draft = _path + ".tmp";

            File.WriteAllBytes(draft, JsonSerializer.SerializeToUtf8Bytes(new Saved(
                catalog.FetchedAt,
                catalog.Articles.Select(a => new SavedArticle(a.Kind, a.Name, a.Category, a.Offers)).ToArray())));

            File.Move(draft, _path, overwrite: true);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException)
        {
            DiagnosticLog.Warn("shop: cache not saved", e.Message);
        }
    }

    public void Dispose() => _http.Dispose();

    private sealed record Saved(DateTimeOffset FetchedAt, IReadOnlyList<SavedArticle> Articles);

    private sealed record SavedArticle(
        ShopKind Kind, string Name, string Category, IReadOnlyList<ShopOffer> Offers);
}
