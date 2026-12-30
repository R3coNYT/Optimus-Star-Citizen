using System.Net;
using System.Net.NetworkInformation;
using System.Net.Sockets;
using System.Text;
using System.Text.Json;
using Optimus.Core.Api;
using Optimus.Core.Diagnostics;
using Optimus.Core.Tablet;
using Optimus.Infrastructure.Api;

namespace Optimus.Infrastructure.Tablet;

/// <summary>
/// La page pour tablette, servie sur le réseau de la maison.
///
/// <b>C'est la seule porte d'Optimus qui donne sur le réseau</b>, et elle n'est pas l'API locale, qui
/// reste sur <c>127.0.0.1</c>. Elle ne s'ouvre que si le pilote l'a demandée, et ne laisse entrer que :
/// une machine du réseau privé ; une tablette appairée par un code lu sur l'écran du PC ; la page
/// d'Optimus elle-même, et non un autre site ouvert sur cette tablette.
///
/// <b>Le trafic n'est pas chiffré.</b> Un certificat qu'Optimus se fabriquerait ferait afficher à la
/// tablette un avertissement de sécurité, et apprendre au pilote à passer outre serait pire. D'où
/// deux limites : les réglages le disent, et aucun bouton dangereux n'existe ici
/// (<see cref="TabletButtons"/>).
/// </summary>
public sealed class TabletServer : IAsyncDisposable
{
    private const string Cookie = "optimus_tablet";

    /// <summary>Connexions simultanées. Une tablette en tient une ou deux.</summary>
    private const int MostConnections = 24;

    private const int PressesPerMinute = 120;

    /// <summary>Le temps de dire ce qu'on veut, ou d'avaler une réponse. Au-delà, on raccroche.</summary>
    private static readonly TimeSpan Patience = TimeSpan.FromSeconds(5);

    /// <summary>Quatre fois par seconde, comme la télémétrie elle-même.</summary>
    private static readonly TimeSpan Beat = TimeSpan.FromMilliseconds(250);

    /// <summary>Sans rien à dire, un battement prouve que la ligne vit encore.</summary>
    private static readonly TimeSpan Quiet = TimeSpan.FromSeconds(10);

    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
    };

    private static readonly Dictionary<string, (string Type, byte[] Content)> Files = new(StringComparer.Ordinal)
    {
        ["/"] = ("text/html; charset=utf-8", Embedded("tablet.html")),
        ["/tablet.css"] = ("text/css; charset=utf-8", Embedded("tablet.css")),
        ["/tablet.js"] = ("text/javascript; charset=utf-8", Embedded("tablet.js")),
        ["/icon.png"] = ("image/png", Embedded("icon.png")),
    };

    private readonly ITabletHost _host;
    private readonly PairedTablets _tablets;
    private readonly IPAddress _address;
    private readonly ApiRateLimiter _limiter = new(PressesPerMinute);
    private readonly SemaphoreSlim _places = new(MostConnections);
    private readonly CancellationTokenSource _stopping = new();

    private TcpListener? _listener;

    /// <param name="address">Où écouter. Par défaut, toutes les cartes réseau ; les essais s'en tiennent à la boucle locale.</param>
    public TabletServer(ITabletHost host, PairedTablets tablets, int port, IPAddress? address = null)
    {
        _host = host;
        _tablets = tablets;
        _address = address ?? IPAddress.Any;
        Port = port;
    }

    public int Port { get; private set; }

    public PairingDesk Pairing { get; } = new();

    public bool IsRunning => _listener is not null;

    /// <summary>Les adresses de ce PC à taper sur la tablette. Vide sans réseau.</summary>
    public static IReadOnlyList<string> HomeAddresses()
    {
        try
        {
            // La passerelle ecarte les cartes virtuelles, qu'aucune tablette ne peut joindre.
            return NetworkInterface.GetAllNetworkInterfaces()
                .Where(n => n.OperationalStatus == OperationalStatus.Up)
                .Select(n => n.GetIPProperties())
                .Where(p => p.GatewayAddresses.Any(g => g.Address.AddressFamily == AddressFamily.InterNetwork))
                .SelectMany(p => p.UnicastAddresses)
                .Select(a => a.Address)
                .Where(a => a.AddressFamily == AddressFamily.InterNetwork && IsHome(a) && !IPAddress.IsLoopback(a))
                .Select(a => a.ToString())
                .Distinct()
                .ToArray();
        }
        catch (NetworkInformationException)
        {
            return [];
        }
    }

    /// <summary>Ouvre la porte. Rend <c>false</c> si Windows refuse, sans rien faire tomber.</summary>
    public bool Start()
    {
        TcpListener listener = new(_address, Port) { ExclusiveAddressUse = true };

        try
        {
            listener.Start();
        }
        catch (SocketException e)
        {
            DiagnosticLog.Warn($"tablet page unavailable on port {Port}", e.Message);
            return false;
        }

        _listener = listener;
        Port = ((IPEndPoint)listener.LocalEndpoint).Port;
        _ = Task.Run(() => AcceptAsync(listener, _stopping.Token));
        DiagnosticLog.Info("tablet page open", $"port {Port} · {_tablets.Count} paired");
        return true;
    }

    public ValueTask DisposeAsync()
    {
        if (_listener is TcpListener listener)
        {
            _listener = null;
            _stopping.Cancel();
            listener.Stop();
            DiagnosticLog.Info("tablet page closed");
        }

        return ValueTask.CompletedTask;
    }

    /// <summary>Une adresse privée ? Même si le pilote redirige un port de sa box, Internet n'entre pas.</summary>
    internal static bool IsHome(IPAddress address)
    {
        if (address.AddressFamily != AddressFamily.InterNetwork)
        {
            return false;
        }

        byte[] b = address.GetAddressBytes();

        return b[0] is 10 or 127
            || (b[0] == 172 && b[1] is >= 16 and <= 31)
            || (b[0] == 192 && b[1] == 168)
            || (b[0] == 169 && b[1] == 254);
    }

    private async Task AcceptAsync(TcpListener listener, CancellationToken stopping)
    {
        while (!stopping.IsCancellationRequested)
        {
            TcpClient client;

            try
            {
                client = await listener.AcceptTcpClientAsync(stopping).ConfigureAwait(false);
            }
            catch (SocketException) when (!stopping.IsCancellationRequested)
            {
                // Un client qui raccroche avant qu'on decroche : le suivant n'y est pour rien.
                continue;
            }
            catch (Exception e) when (e is OperationCanceledException or ObjectDisposedException or SocketException)
            {
                return;
            }

            if (client.Client.RemoteEndPoint is not IPEndPoint { Address: IPAddress from } || !IsHome(from)
                || !_places.Wait(0, CancellationToken.None))
            {
                client.Dispose();
                continue;
            }

            _ = Task.Run(() => ServeAsync(client, stopping), CancellationToken.None);
        }
    }

    private async Task ServeAsync(TcpClient client, CancellationToken stopping)
    {
        try
        {
            using (client)
            {
                client.NoDelay = true;
                NetworkStream stream = client.GetStream();

                try
                {
                    using CancellationTokenSource patience = CancellationTokenSource.CreateLinkedTokenSource(stopping);
                    patience.CancelAfter(Patience);

                    if (await TabletRequest.ReadAsync(stream, patience.Token).ConfigureAwait(false) is TabletRequest request)
                    {
                        await RouteAsync(stream, request, stopping).ConfigureAwait(false);
                    }
                }
                catch (TabletRefusal refusal)
                {
                    await AnswerAsync(stream, refusal.Status, stopping).ConfigureAwait(false);
                }
                catch (JsonException)
                {
                    await AnswerAsync(stream, HttpStatusCode.BadRequest, stopping).ConfigureAwait(false);
                }
            }
        }
        catch (Exception e) when (e is IOException or SocketException or OperationCanceledException or ObjectDisposedException)
        {
            // La tablette s'est endormie, ou a change de page : rien d'anormal.
        }
        catch (Exception e)
        {
            DiagnosticLog.Error("tablet request failed", e);
        }
        finally
        {
            _places.Release();
        }
    }

    private async Task RouteAsync(Stream stream, TabletRequest request, CancellationToken stopping)
    {
        // Un nom de domaine etranger qui pointerait sur ce PC servirait de deguisement a un autre site.
        if (request["Host"] is not string host || !Uri.TryCreate($"http://{host}/", UriKind.Absolute, out Uri? self)
            || !(IPAddress.TryParse(self.Host, out _) || self.Host == "localhost"))
        {
            throw new TabletRefusal(HttpStatusCode.Forbidden);
        }

        if (request.Method == "POST")
        {
            if (request["Origin"] is string origin && origin != $"http://{host}")
            {
                throw new TabletRefusal(HttpStatusCode.Forbidden);
            }

            // Un formulaire d'un autre site part sans demander ; du JSON, jamais.
            if (request["Content-Type"]?.Split(';')[0].Trim() != "application/json")
            {
                throw new TabletRefusal(HttpStatusCode.UnsupportedMediaType);
            }
        }

        switch (request.Method, request.Path)
        {
            case ("GET", _) when Files.TryGetValue(request.Path, out (string Type, byte[] Content) file):
                await AnswerAsync(stream, HttpStatusCode.OK, stopping, file.Content, file.Type).ConfigureAwait(false);
                return;

            case ("GET", "/texts"):
                await AnswerAsync(stream, _host.Texts(), stopping).ConfigureAwait(false);
                return;

            case ("POST", "/pair"):
                await PairAsync(stream, Field(request, "code"), stopping).ConfigureAwait(false);
                return;

            case ("GET", "/buttons"):
                Paired(request);
                await AnswerAsync(stream, _host.Buttons(), stopping).ConfigureAwait(false);
                return;

            case ("GET", "/favorites"):
                Paired(request);
                await AnswerAsync(stream, await _host.FavoritesAsync().ConfigureAwait(false), stopping).ConfigureAwait(false);
                return;

            case ("GET", "/events"):
                await FollowAsync(stream, Paired(request), stopping).ConfigureAwait(false);
                return;

            case ("POST", "/press"):
                ApiToken tablet = Paired(request);
                string command = Field(request, "command");

                if (!_limiter.Allow(tablet.Name))
                {
                    throw new TabletRefusal(HttpStatusCode.TooManyRequests);
                }

                object pressed = await _host.PressAsync(command).ConfigureAwait(false)
                    ?? throw new TabletRefusal(HttpStatusCode.NotFound);
                await AnswerAsync(stream, pressed, stopping).ConfigureAwait(false);
                return;

            case ("POST", "/stop"):
                Paired(request);
                _host.Stop();
                await AnswerAsync(stream, HttpStatusCode.NoContent, stopping).ConfigureAwait(false);
                return;

            default:
                throw new TabletRefusal(HttpStatusCode.NotFound);
        }
    }

    private async Task PairAsync(Stream stream, string code, CancellationToken stopping)
    {
        if (!Pairing.Redeem(code))
        {
            DiagnosticLog.Warn("tablet pairing refused", null);
            throw new TabletRefusal(HttpStatusCode.Forbidden);
        }

        await AnswerAsync(stream, HttpStatusCode.NoContent, stopping, extra:
            $"Set-Cookie: {Cookie}={_tablets.Add().Secret}; Path=/; Max-Age=31536000; HttpOnly; SameSite=Strict\r\n")
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Pousse l'état à chaque changement, tant que la tablette reste appairée.
    ///
    /// On relit et on compare, au lieu de s'abonner : quatre petites lectures par seconde ne coûtent
    /// rien, et il n'y a ni ordre d'arrivée à garantir, ni abonnement à défaire.
    /// </summary>
    private async Task FollowAsync(Stream stream, ApiToken tablet, CancellationToken stopping)
    {
        await SendAsync(stream, Head(HttpStatusCode.OK, "text/event-stream", null, null), stopping).ConfigureAwait(false);

        byte[] last = [];
        long spoken = Environment.TickCount64;

        while (_tablets.Find(tablet.Secret) is not null)
        {
            byte[] now = JsonSerializer.SerializeToUtf8Bytes(_host.State(), Json);

            if (!now.AsSpan().SequenceEqual(last))
            {
                last = now;
                spoken = Environment.TickCount64;
                await SendAsync(stream, [.. "data: "u8, .. now, .. "\n\n"u8], stopping).ConfigureAwait(false);
            }
            else if (Environment.TickCount64 - spoken > Quiet.TotalMilliseconds)
            {
                spoken = Environment.TickCount64;
                await SendAsync(stream, ":\n\n"u8.ToArray(), stopping).ConfigureAwait(false);
            }

            await Task.Delay(Beat, stopping).ConfigureAwait(false);
        }
    }

    private ApiToken Paired(TabletRequest request) =>
        _tablets.Find(request["Cookie"]?.Split(';')
            .Select(c => c.Trim())
            .FirstOrDefault(c => c.StartsWith(Cookie + "=", StringComparison.Ordinal))?[(Cookie.Length + 1)..])
        ?? throw new TabletRefusal(HttpStatusCode.Unauthorized);

    private static string Field(TabletRequest request, string name)
    {
        using JsonDocument body = JsonDocument.Parse(request.Body);

        return body.RootElement.ValueKind == JsonValueKind.Object
            && body.RootElement.TryGetProperty(name, out JsonElement value)
            && value.ValueKind == JsonValueKind.String
                ? value.GetString()!
                : throw new TabletRefusal(HttpStatusCode.BadRequest);
    }

    private static Task AnswerAsync(Stream stream, object payload, CancellationToken stopping) =>
        AnswerAsync(stream, HttpStatusCode.OK, stopping,
            JsonSerializer.SerializeToUtf8Bytes(payload, Json), "application/json; charset=utf-8");

    private static Task AnswerAsync(
        Stream stream, HttpStatusCode status, CancellationToken stopping,
        byte[]? content = null, string? type = null, string? extra = null) =>
        SendAsync(stream, [.. Head(status, type, content?.Length ?? 0, extra), .. content ?? []], stopping);

    private static byte[] Head(HttpStatusCode status, string? type, int? length, string? extra) =>
        Encoding.ASCII.GetBytes(
            $"HTTP/1.1 {(int)status} {status}\r\n"
            + "Connection: close\r\nCache-Control: no-store\r\n"
            + "X-Content-Type-Options: nosniff\r\nReferrer-Policy: no-referrer\r\n"
            + "Content-Security-Policy: default-src 'none'; script-src 'self'; style-src 'self'; img-src 'self'; "
            + "connect-src 'self'; frame-ancestors 'none'; base-uri 'none'; form-action 'none'\r\n"
            + (type is null ? string.Empty : $"Content-Type: {type}\r\n")
            + (length is null ? string.Empty : $"Content-Length: {length}\r\n")
            + extra + "\r\n");

    /// <summary>Une tablette endormie ne lit plus : on ne l'attend pas indéfiniment.</summary>
    private static async Task SendAsync(Stream stream, byte[] bytes, CancellationToken stopping)
    {
        using CancellationTokenSource patience = CancellationTokenSource.CreateLinkedTokenSource(stopping);
        patience.CancelAfter(Patience);
        await stream.WriteAsync(bytes, patience.Token).ConfigureAwait(false);
    }

    private static byte[] Embedded(string name)
    {
        using Stream file = typeof(TabletServer).Assembly.GetManifestResourceStream("tablet/" + name)!;
        using MemoryStream copy = new();
        file.CopyTo(copy);
        return copy.ToArray();
    }
}
