using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;
using Optimus.Infrastructure.Tablet;

namespace Optimus.Infrastructure.Tests;

/// <summary>
/// La seule porte d'Optimus qui donne sur le réseau. Éprouvée par de vraies connexions, sur la boucle
/// locale pour ne rien ouvrir pendant les essais.
/// </summary>
public sealed class TabletServerTests : IAsyncLifetime
{
    private sealed class FakeHost : ITabletHost
    {
        public volatile int Fuel = 70;

        public List<string> Pressed { get; } = [];

        public int Stops { get; private set; }

        public object Texts() => new { title = "Optimus" };

        public object Buttons() => new { buttons = new[] { "feux" } };

        public Task<object> FavoritesAsync() => Task.FromResult<object>(new { favorites = new[] { "P4-AR" } });

        public object State() => new { fuel = Fuel };

        public Task<object?> PressAsync(string command)
        {
            if (command != "feux")
            {
                return Task.FromResult<object?>(null);
            }

            Pressed.Add(command);
            return Task.FromResult<object?>(new { ok = true });
        }

        public void Stop() => Stops++;
    }

    private readonly string _file = Path.Combine(Path.GetTempPath(), $"optimus-tablet-{Guid.NewGuid():N}", "paired.dat");
    private readonly FakeHost _host = new();
    private PairedTablets _tablets = null!;
    private TabletServer _server = null!;
    private HttpClient _http = null!;

    public Task InitializeAsync()
    {
        _tablets = new PairedTablets(_file);
        _server = new TabletServer(_host, _tablets, 0, IPAddress.Loopback);
        Assert.True(_server.Start());
        _http = Client();
        return Task.CompletedTask;
    }

    public async Task DisposeAsync()
    {
        _http?.Dispose();
        await _server.DisposeAsync();

        if (Directory.Exists(Path.GetDirectoryName(_file)))
        {
            Directory.Delete(Path.GetDirectoryName(_file)!, recursive: true);
        }
    }

    private HttpClient Client() => new(new SocketsHttpHandler { UseCookies = true, AllowAutoRedirect = false })
    {
        BaseAddress = new Uri($"http://127.0.0.1:{_server.Port}/"),
        Timeout = TimeSpan.FromSeconds(10),
    };

    /// <summary>Du JSON d'un seul tenant, comme l'envoie un navigateur.</summary>
    private static StringContent Body(object value) =>
        new(JsonSerializer.Serialize(value), Encoding.UTF8, "application/json");

    private static Task<HttpResponseMessage> PostAsync(HttpClient http, string path, object value) =>
        http.PostAsync(path, Body(value));

    private async Task PairAsync(HttpClient http)
    {
        using HttpResponseMessage answer = await PostAsync(http, "pair", new { code = _server.Pairing.Open() });
        Assert.Equal(HttpStatusCode.NoContent, answer.StatusCode);
    }

    /// <summary>Envoie des octets tels quels, comme le ferait un client qui ne joue pas le jeu.</summary>
    private async Task<string> RawAsync(string request)
    {
        using TcpClient client = new();
        await client.ConnectAsync(IPAddress.Loopback, _server.Port);
        NetworkStream stream = client.GetStream();

        try
        {
            await stream.WriteAsync(Encoding.ASCII.GetBytes(request));
            using StreamReader reader = new(stream);
            return await reader.ReadToEndAsync().WaitAsync(TimeSpan.FromSeconds(10));
        }
        catch (IOException)
        {
            return string.Empty;
        }
    }

    [Fact]
    public async Task Sans_appairage_la_tablette_ne_voit_que_la_page()
    {
        foreach (string open in (string[])["", "tablet.js", "tablet.css", "texts"])
        {
            Assert.Equal(HttpStatusCode.OK, (await _http.GetAsync(open)).StatusCode);
        }

        foreach (string closed in (string[])["buttons", "favorites", "events"])
        {
            Assert.Equal(HttpStatusCode.Unauthorized, (await _http.GetAsync(closed)).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Unauthorized, (await PostAsync(_http, "press", new { command = "feux" })).StatusCode);
        Assert.Equal(HttpStatusCode.Unauthorized, (await PostAsync(_http, "stop", new { })).StatusCode);
        Assert.Empty(_host.Pressed);
        Assert.Equal(0, _host.Stops);
        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("api/status")).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await _http.GetAsync("../../secret")).StatusCode);
    }

    /// <summary>L'icône de l'onglet, et celle de l'écran d'accueil. La page interdit tout par défaut : sans l'autorisation, le navigateur la bloque en silence.</summary>
    [Theory]
    [InlineData("icon")]
    [InlineData("apple-touch-icon")]
    public async Task La_page_porte_le_logo(string rel)
    {
        using HttpResponseMessage page = await _http.GetAsync("");
        Match link = Regex.Match(await page.Content.ReadAsStringAsync(), $"<link rel=\"{rel}\"[^>]* href=\"/([^\"]+)\"");
        Assert.True(link.Success);
        Assert.Contains("img-src 'self';", page.Headers.GetValues("Content-Security-Policy").Single(), StringComparison.Ordinal);

        using HttpResponseMessage logo = await _http.GetAsync(link.Groups[1].Value);
        Assert.Equal(HttpStatusCode.OK, logo.StatusCode);
        Assert.Equal("image/png", logo.Content.Headers.ContentType?.MediaType);
        Assert.Equal([0x89, (byte)'P', (byte)'N', (byte)'G'], (await logo.Content.ReadAsByteArrayAsync())[..4]);
    }

    [Fact]
    public async Task Le_code_ouvre_la_page_et_le_reste_apres_un_redemarrage()
    {
        using HttpResponseMessage paired = await PostAsync(_http, "pair", new { code = _server.Pairing.Open() });
        string cookie = Assert.Single(paired.Headers.GetValues("Set-Cookie"));

        // Ni lisible par un script, ni joint à une requête venue d'un autre site.
        Assert.Contains("HttpOnly", cookie, StringComparison.Ordinal);
        Assert.Contains("SameSite=Strict", cookie, StringComparison.Ordinal);

        Assert.Equal(HttpStatusCode.OK, (await _http.GetAsync("buttons")).StatusCode);
        Assert.Contains("P4-AR", await _http.GetStringAsync("favorites"), StringComparison.Ordinal);

        // Le secret n'est jamais en clair sur le disque, et survit à un redémarrage.
        string secret = cookie.Split('=', 2)[1].Split(';')[0];
        Assert.DoesNotContain(secret, Encoding.Latin1.GetString(File.ReadAllBytes(_file)), StringComparison.Ordinal);
        Assert.NotNull(new PairedTablets(_file).Find(secret));
        Assert.Null(new PairedTablets(_file).Find(secret + "x"));
    }

    [Fact]
    public async Task Un_mauvais_code_n_ouvre_rien_et_cinq_l_annulent()
    {
        string code = _server.Pairing.Open();
        string wrong = code == "111111" ? "222222" : "111111";

        for (int i = 0; i < 5; i++)
        {
            Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(_http, "pair", new { code = wrong })).StatusCode);
        }

        Assert.Equal(HttpStatusCode.Forbidden, (await PostAsync(_http, "pair", new { code })).StatusCode);
        Assert.Equal(0, _tablets.Count);
    }

    [Fact]
    public async Task Un_bouton_appuie_et_rien_d_autre_ne_le_peut()
    {
        await PairAsync(_http);

        Assert.Equal(HttpStatusCode.OK, (await PostAsync(_http, "press", new { command = "feux" })).StatusCode);
        Assert.Equal(HttpStatusCode.NotFound, (await PostAsync(_http, "press", new { command = "ship.eject" })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest, (await PostAsync(_http, "press", new { command = 3 })).StatusCode);
        Assert.Equal(HttpStatusCode.BadRequest,
            (await _http.PostAsync("press", new StringContent("{", Encoding.UTF8, "application/json"))).StatusCode);
        Assert.Equal("feux", Assert.Single(_host.Pressed));

        Assert.Equal(HttpStatusCode.NoContent, (await PostAsync(_http, "stop", new { })).StatusCode);
        Assert.Equal(1, _host.Stops);
    }

    /// <summary>
    /// Une page piégée ouverte sur la tablette ne doit pas pouvoir appuyer à la place du pilote, ni un
    /// nom de domaine trompeur se faire passer pour Optimus.
    /// </summary>
    [Fact]
    public async Task Un_autre_site_ne_peut_pas_appuyer()
    {
        await PairAsync(_http);

        HttpRequestMessage foreign = new(HttpMethod.Post, "press") { Content = Body(new { command = "feux" }) };
        foreign.Headers.Add("Origin", "http://piege.example");
        Assert.Equal(HttpStatusCode.Forbidden, (await _http.SendAsync(foreign)).StatusCode);

        HttpRequestMessage own = new(HttpMethod.Post, "press") { Content = Body(new { command = "feux" }) };
        own.Headers.Add("Origin", $"http://127.0.0.1:{_server.Port}");
        Assert.Equal(HttpStatusCode.OK, (await _http.SendAsync(own)).StatusCode);

        // Un formulaire s'envoie sans demander la permission au navigateur : refusé d'office.
        Assert.Equal(HttpStatusCode.UnsupportedMediaType,
            (await _http.PostAsync("press", new StringContent("""{"command":"feux"}"""))).StatusCode);

        HttpRequestMessage renamed = new(HttpMethod.Get, "buttons");
        renamed.Headers.Host = "piege.example";
        Assert.Equal(HttpStatusCode.Forbidden, (await _http.SendAsync(renamed)).StatusCode);

        Assert.Single(_host.Pressed);
    }

    [Theory]
    [InlineData("127.0.0.1", true)]
    [InlineData("192.168.1.20", true)]
    [InlineData("10.0.0.4", true)]
    [InlineData("172.16.0.1", true)]
    [InlineData("172.31.255.1", true)]
    [InlineData("169.254.3.3", true)]
    [InlineData("172.32.0.1", false)]
    [InlineData("192.169.1.1", false)]
    [InlineData("8.8.8.8", false)]
    [InlineData("100.64.0.1", false)]
    [InlineData("2001:db8::1", false)]
    public void Seul_le_reseau_de_la_maison_entre(string address, bool home) =>
        Assert.Equal(home, TabletServer.IsHome(IPAddress.Parse(address)));

    [Fact]
    public async Task Une_requete_abimee_ne_fait_pas_tomber_le_serveur()
    {
        string host = $"Host: 127.0.0.1:{_server.Port}\r\n";

        Assert.Contains("400", await RawAsync("n'importe quoi\r\n\r\n"), StringComparison.Ordinal);
        Assert.Contains("400", await RawAsync($"POST /pair HTTP/1.1\r\n{host}Content-Type: application/json\r\nContent-Length: -4\r\n\r\n"), StringComparison.Ordinal);
        Assert.Contains("400", await RawAsync($"POST /pair HTTP/1.1\r\n{host}Content-Type: application/json\r\nTransfer-Encoding: chunked\r\n\r\n0\r\n\r\n"), StringComparison.Ordinal);
        Assert.Contains("413", await RawAsync($"POST /pair HTTP/1.1\r\n{host}Content-Type: application/json\r\nContent-Length: 999999999\r\n\r\n"), StringComparison.Ordinal);
        await RawAsync($"GET / HTTP/1.1\r\n{host}X: {new string('a', 40_000)}\r\n\r\n");

        Assert.Equal(HttpStatusCode.OK, (await _http.GetAsync("")).StatusCode);
    }

    /// <summary>Des connexions muettes ne doivent pas prendre toutes les places pour toujours.</summary>
    [Fact]
    public async Task Des_connexions_muettes_finissent_par_rendre_leur_place()
    {
        List<TcpClient> mute = [];

        try
        {
            for (int i = 0; i < 40; i++)
            {
                TcpClient client = new();
                await client.ConnectAsync(IPAddress.Loopback, _server.Port);
                mute.Add(client);
            }

            HttpStatusCode? answer = null;

            for (int i = 0; i < 40 && answer is null; i++)
            {
                await Task.Delay(250);

                try
                {
                    answer = (await _http.GetAsync("")).StatusCode;
                }
                catch (HttpRequestException)
                {
                }
            }

            Assert.Equal(HttpStatusCode.OK, answer);
        }
        finally
        {
            mute.ForEach(c => c.Dispose());
        }
    }

    [Fact]
    public async Task L_etat_suit_en_direct_et_l_oubli_coupe_la_page()
    {
        await PairAsync(_http);

        using HttpResponseMessage events = await _http.GetAsync("events", HttpCompletionOption.ResponseHeadersRead);
        Assert.Equal("text/event-stream", events.Content.Headers.ContentType?.MediaType);
        using StreamReader reader = new(await events.Content.ReadAsStreamAsync());

        Assert.Equal(70, await NextAsync(reader));

        // Rien ne part tant que rien ne change : la trame suivante est bien la nouvelle valeur.
        await Task.Delay(600);
        _host.Fuel = 69;
        Assert.Equal(69, await NextAsync(reader));

        _tablets.Clear();
        Assert.Null(await NextAsync(reader));
        Assert.Equal(HttpStatusCode.Unauthorized, (await _http.GetAsync("buttons")).StatusCode);
        Assert.Equal(0, new PairedTablets(_file).Count);
    }

    private static async Task<int?> NextAsync(StreamReader reader)
    {
        while (await reader.ReadLineAsync().WaitAsync(TimeSpan.FromSeconds(10)) is string line)
        {
            if (line.StartsWith("data: ", StringComparison.Ordinal))
            {
                using JsonDocument frame = JsonDocument.Parse(line["data: ".Length..]);
                return frame.RootElement.GetProperty("fuel").GetInt32();
            }
        }

        return null;
    }

    [Fact]
    public async Task Ferme_il_ne_repond_plus_meme_avec_une_page_ouverte()
    {
        await PairAsync(_http);
        using HttpResponseMessage events = await _http.GetAsync("events", HttpCompletionOption.ResponseHeadersRead);

        await _server.DisposeAsync().AsTask().WaitAsync(TimeSpan.FromSeconds(5));

        Assert.False(_server.IsRunning);
        await Assert.ThrowsAsync<HttpRequestException>(() => _http.GetAsync(""));
    }
}
