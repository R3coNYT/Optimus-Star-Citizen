using System.Net;
using System.Net.WebSockets;
using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Threading.Channels;
using Optimus.Core.Api;
using Optimus.Core.Diagnostics;
using Optimus.Core.Domain.Commands;
using Optimus.Core.Abstractions;
using Optimus.Core.Execution;
using Optimus.Core.Intent;
using Optimus.Infrastructure.Game;
using Optimus.Infrastructure.Hosting;

namespace Optimus.Infrastructure.Api;

/// <summary>
/// Une requête que le client a mal formée : champ absent, commande inconnue.
///
/// Distinguée d'une panne du serveur parce que le remède n'est pas le même : sur un 500 on
/// cherche un défaut dans Optimus, sur un 400 on relit sa requête. Confondre les deux enverrait
/// tous les auteurs de clients chercher au mauvais endroit.
/// </summary>
public sealed class ApiRequestException(string message) : Exception(message);

/// <summary>
/// L'API locale d'Optimus.
///
/// <b>Elle n'écoute que <c>127.0.0.1</c>, et Windows le garantit mieux que nous.</b> Mesuré le
/// 2026-08-27 : <c>HttpListener</c> accepte <c>http://127.0.0.1:port/</c> sans aucun privilège,
/// mais refuse <c>http://+:port/</c> — écoute sur toutes les interfaces — à qui n'est pas
/// administrateur. Optimus s'installant par utilisateur, sans UAC, il ne peut donc <i>pas</i>
/// s'exposer au réseau local, même par erreur de programmation. La promesse §81-83 est portée
/// par le système, pas seulement par une ligne de code qu'un jour quelqu'un modifierait.
///
/// <b>Elle transporte des intentions, jamais des touches.</b> Aucune route ne prend un code de
/// touche : on désigne une commande du catalogue, exactement comme le fait l'étage
/// conversationnel (verrou 2 de docs/07.5). Ce qui s'exécute repasse par
/// <see cref="ExecutionGuard"/> — simulation, arrêt d'urgence, jeu au premier plan,
/// confirmation des commandes dangereuses. Il n'existe pas de voie réservée.
///
/// <c>HttpListener</c> plutôt que Kestrel : une poignée de routes sur la boucle locale ne
/// justifie pas d'embarquer ASP.NET Core dans une publication autonome déjà à 76 Mo.
/// </summary>
public sealed class LocalApiServer : IAsyncDisposable
{
    private static readonly JsonSerializerOptions Json = new()
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new JsonStringEnumConverter(JsonNamingPolicy.SnakeCaseLower) },
    };

    private readonly OptimusRuntime _runtime;
    private readonly TelemetryLink _telemetry;
    private readonly ApiSettings _settings;
    private readonly IReadOnlyList<ApiToken> _tokens;
    private readonly ApiRateLimiter _limiter;

    /// <summary>
    /// Les flux ouverts, protégés par un <c>lock</c> sur la liste elle-même.
    ///
    /// C'était un <c>SemaphoreSlim</c>, qu'il fallait détruire en fermant alors que des flux
    /// finissaient encore de s'en servir : d'où un « API request failed » dans le journal du
    /// pilote, corrigé à moitié le 2026-12-21 et revu le 2026-12-29. Un <c>lock</c> ne se détruit
    /// pas, et la course disparaît avec lui.
    /// </summary>
    private readonly List<WebSocket> _sockets = new();

    /// <summary>Temps laissé aux clients pour répondre à l'adieu, avant de s'en passer.</summary>
    private static readonly TimeSpan FarewellDelay = TimeSpan.FromSeconds(1);

    /// <summary>Au-delà, un client ne lit plus : on cesse de l'attendre.</summary>
    private static readonly TimeSpan SendPatience = TimeSpan.FromSeconds(2);

    /// <summary>
    /// Les trames à pousser, dans l'ordre, une à la fois.
    ///
    /// Une WebSocket n'accepte qu'un envoi en cours : un second jette, et le client était alors
    /// débranché. C'était rare avec deux évènements par minute, ce ne le serait plus avec un
    /// vaisseau qui change d'état.
    /// </summary>
    private Channel<(byte[] Frame, bool Logged)>? _outbox;

    private readonly object _shipLock = new();
    private byte[]? _lastShip;

    private HttpListener? _listener;
    private CancellationTokenSource? _stopping;
    private Task? _loop;

    public LocalApiServer(
        OptimusRuntime runtime,
        TelemetryLink telemetry,
        ApiSettings settings,
        IReadOnlyList<ApiToken> tokens)
    {
        ArgumentNullException.ThrowIfNull(runtime);
        ArgumentNullException.ThrowIfNull(telemetry);
        ArgumentNullException.ThrowIfNull(settings);
        ArgumentNullException.ThrowIfNull(tokens);

        _runtime = runtime;
        _telemetry = telemetry;
        _settings = settings;
        _tokens = tokens;
        _limiter = new ApiRateLimiter(settings.ExecutionsPerMinute);
    }

    /// <summary>Vrai tant que le serveur accepte des requêtes.</summary>
    public bool IsRunning => _listener?.IsListening ?? false;

    /// <summary>Adresse d'écoute.</summary>
    public string Prefix => _settings.Prefix;

    /// <summary>Démarre l'écoute. Ne lève pas : une API qui ne monte pas ne tue pas Optimus.</summary>
    public Task<bool> StartAsync()
    {
        if (IsRunning)
        {
            return Task.FromResult(true);
        }

        try
        {
            HttpListener listener = new();
            listener.Prefixes.Add(_settings.Prefix);
            listener.Start();

            _listener = listener;
            _stopping = new CancellationTokenSource();
            _loop = Task.Run(() => AcceptAsync(_stopping.Token));

            Channel<(byte[], bool)> outbox = Channel.CreateUnbounded<(byte[], bool)>(
                new UnboundedChannelOptions { SingleReader = true });
            _outbox = outbox;
            _ = Task.Run(() => PushAsync(outbox.Reader));

            _runtime.Activity += OnActivity;
            _runtime.StateChanged += OnStateChanged;
            _telemetry.Changed += OnShipChanged;

            DiagnosticLog.Info(
                "local API started",
                $"{_settings.Prefix} · {_tokens.Count} jeton(s) · "
                + $"{_settings.ExecutionsPerMinute} executions/min");

            return Task.FromResult(true);
        }
        catch (Exception exception)
        {
            // Port deja pris, pare-feu, politique d'entreprise : Optimus continue sans son API.
            DiagnosticLog.Warn(
                $"local API unavailable on {_settings.Prefix}", exception.Message);

            return Task.FromResult(false);
        }
    }

    public async Task StopAsync()
    {
        if (_listener is null)
        {
            return;
        }

        _runtime.Activity -= OnActivity;
        _runtime.StateChanged -= OnStateChanged;
        _telemetry.Changed -= OnShipChanged;
        _outbox?.Writer.TryComplete();

        try
        {
            _stopping?.Cancel();
            _listener.Stop();
            _listener.Close();
        }
        catch (Exception)
        {
            // Un serveur qu'on arrete n'a plus rien a promettre.
        }

        _listener = null;

        if (_loop is not null)
        {
            try
            {
                await _loop.ConfigureAwait(false);
            }
            catch (Exception)
            {
                // La boucle se termine par une exception quand l'ecoute est coupee : normal.
            }

            _loop = null;
        }

        await CloseSocketsAsync().ConfigureAwait(false);

        DiagnosticLog.Info("local API stopped", null);
    }

    // ------------------------------------------------------------------------ la boucle

    private async Task AcceptAsync(CancellationToken cancellationToken)
    {
        while (!cancellationToken.IsCancellationRequested && _listener is { IsListening: true })
        {
            HttpListenerContext context;

            try
            {
                context = await _listener.GetContextAsync().ConfigureAwait(false);
            }
            catch (Exception)
            {
                // L'ecoute a ete coupee : c'est la sortie normale de cette boucle.
                return;
            }

            // Chaque requete sur son propre fil : une synthese vocale ou une macro longue ne doit
            // pas bloquer les suivantes, ni le flux d'evenements.
            _ = Task.Run(() => HandleAsync(context), CancellationToken.None);
        }
    }

    private async Task HandleAsync(HttpListenerContext context)
    {
        try
        {
            // Les en-tetes CORS d'abord, pour qu'ils soient poses meme sur un refus : sans eux,
            // le navigateur montre une erreur reseau au lieu du 401, et le client cherche un
            // probleme de connexion la ou il n'a qu'un jeton perime.
            //
            // Jamais sur une requete WebSocket : la poignee de main ecrit sa propre reponse 101,
            // et des en-tetes surnumeraires n'y ont rien a faire.
            if (!context.Request.IsWebSocketRequest)
            {
                AllowBrowsers(context.Response);
            }

            if (string.Equals(context.Request.HttpMethod, "OPTIONS", StringComparison.OrdinalIgnoreCase))
            {
                // Le prevol d'un navigateur ne porte JAMAIS l'en-tete Authorization : la norme
                // l'interdit. Le refuser pour jeton absent rendrait l'API inatteignable depuis
                // une page sans rien proteger de plus - le prevol ne lit aucune donnee.
                context.Response.StatusCode = (int)HttpStatusCode.NoContent;
                context.Response.Close();
                return;
            }

            ApiToken? token = Authenticate(context.Request);

            if (token is null)
            {
                await RefuseAsync(context, HttpStatusCode.Unauthorized, "Missing or invalid token.")
                    .ConfigureAwait(false);

                return;
            }

            string path = context.Request.Url?.AbsolutePath.TrimEnd('/') ?? string.Empty;
            string method = context.Request.HttpMethod.ToUpperInvariant();

            if (context.Request.IsWebSocketRequest)
            {
                await EventsAsync(context, token, path).ConfigureAwait(false);
                return;
            }

            await RouteAsync(context, token, method, path).ConfigureAwait(false);
        }
        catch (ApiRequestException refusal)
        {
            await RefuseAsync(context, HttpStatusCode.BadRequest, refusal.Message)
                .ConfigureAwait(false);
        }
        catch (Speech.MissingRecognizerException missing)
        {
            // 503 et non 500 : le service est indisponible, le client n'a rien fait de mal.
            // Le message porte deja la langue attendue et la marche a suivre.
            await RefuseAsync(context, HttpStatusCode.ServiceUnavailable, missing.Message)
                .ConfigureAwait(false);
        }
        catch (JsonException malformed)
        {
            await RefuseAsync(context, HttpStatusCode.BadRequest, $"Unreadable JSON: {malformed.Message}")
                .ConfigureAwait(false);
        }
        catch (Exception exception)
        {
            DiagnosticLog.Error("API request failed", exception);

            try
            {
                await RefuseAsync(context, HttpStatusCode.InternalServerError, exception.Message)
                    .ConfigureAwait(false);
            }
            catch (Exception)
            {
                // La reponse est peut-etre deja partie : plus rien a dire au client.
            }
        }
    }

    // ------------------------------------------------------------------------ les routes

    private async Task RouteAsync(
        HttpListenerContext context, ApiToken token, string method, string path)
    {
        switch (method, path)
        {
            case ("GET", "/api/status"):
                await AnswerAsync(context, token, ApiScope.Read, Status).ConfigureAwait(false);
                return;

            case ("GET", "/api/commands"):
                await AnswerAsync(context, token, ApiScope.Read, Commands).ConfigureAwait(false);
                return;

            case ("POST", "/api/intents/resolve"):
                await AnswerAsync(context, token, ApiScope.Read, ResolveAsync).ConfigureAwait(false);
                return;

            case ("POST", "/api/utterance"):
                await AnswerAsync(context, token, ApiScope.Execute, UtteranceAsync).ConfigureAwait(false);
                return;

            case ("POST", "/api/say"):
                await AnswerAsync(context, token, ApiScope.Write, SayAsync).ConfigureAwait(false);
                return;

            case ("POST", "/api/system/killswitch"):
                await AnswerAsync(context, token, ApiScope.Write, KillSwitchAsync).ConfigureAwait(false);
                return;

            case ("POST", "/api/system/simulation"):
                await AnswerAsync(context, token, ApiScope.Write, SimulationAsync).ConfigureAwait(false);
                return;

            case ("POST", "/api/system/listening"):
                await AnswerAsync(context, token, ApiScope.Write, ListeningAsync).ConfigureAwait(false);
                return;
        }

        if (method == "POST" && path.StartsWith("/api/commands/", StringComparison.Ordinal)
            && path.EndsWith("/execute", StringComparison.Ordinal))
        {
            string id = path["/api/commands/".Length..^"/execute".Length];

            await AnswerAsync(context, token, ApiScope.Execute, body => ExecuteAsync(id, body))
                .ConfigureAwait(false);

            return;
        }

        await RefuseAsync(context, HttpStatusCode.NotFound, $"No route “{method} {path}”.")
            .ConfigureAwait(false);
    }

    /// <summary>
    /// Vérifie la portée, lit le corps, écrit la réponse.
    ///
    /// Le contrôle de portée est ici et non dans chaque gestionnaire : un point unique ne peut
    /// pas être oublié dans une route ajoutée plus tard, ce qui est exactement ainsi qu'une
    /// route se retrouve ouverte sans que personne ne l'ait voulu.
    /// </summary>
    private async Task AnswerAsync(
        HttpListenerContext context,
        ApiToken token,
        ApiScope required,
        Func<JsonElement, Task<object>> handler)
    {
        if (!token.Scopes.HasFlag(required))
        {
            await RefuseAsync(
                context,
                HttpStatusCode.Forbidden,
                $"Token “{token.Name}” does not have the “{required}” scope.").ConfigureAwait(false);

            return;
        }

        if (required == ApiScope.Execute && !_limiter.Allow(token.Name))
        {
            await RefuseAsync(
                context,
                HttpStatusCode.TooManyRequests,
                $"Rate limit reached: {_settings.ExecutionsPerMinute} executions per minute.")
                .ConfigureAwait(false);

            return;
        }

        JsonElement body = await ReadBodyAsync(context.Request).ConfigureAwait(false);
        object payload = await handler(body).ConfigureAwait(false);

        await WriteAsync(context, HttpStatusCode.OK, payload).ConfigureAwait(false);
    }

    private Task<object> Status(JsonElement _)
    {
        GameStatus game = _runtime.Detector.Detect();

        return Task.FromResult<object>(new
        {
            copilot = _runtime.Copilot.Name,
            voice = _runtime.Copilot.Voice.VoiceId,
            speech = _runtime.Speech.Id,
            listening = _runtime.IsListening,
            simulation = _runtime.SimulationMode,
            kill_switch = _runtime.KillSwitch,
            combat = _runtime.CombatActive,
            binding_profile = _runtime.BindingProfileName,
            commands = _runtime.Catalog.Count,
            bound_actions = _runtime.Bindings.BoundCount,
            conversation = _runtime.HasConversation,
            game = new
            {
                running = game.IsRunning,
                foreground = game.IsForeground,
            },
            ship = ShipFrame.From(_telemetry),
        });
    }

    private Task<object> Commands(JsonElement _) =>
        Task.FromResult<object>(new
        {
            catalog = _runtime.Catalog.Id,
            count = _runtime.Catalog.Count,
            commands = _runtime.Catalog.Commands.Select(c => new
            {
                id = c.Id,
                name = c.Name,
                category = c.Category,
                kind = c.Kind.ToString().ToLowerInvariant(),
                dangerous = c.Dangerous,
                has_polarity = c.HasPolarity,
                phrases = c.AllPhrases.ToArray(),
            }).ToArray(),
        });

    /// <summary>
    /// Résout un énoncé <b>sans rien exécuter</b>.
    ///
    /// C'est la route qui rend l'API sûre à explorer : un client peut éprouver une formulation,
    /// voir ce qu'Optimus en aurait fait et ce qui arrivait second, sans qu'une seule touche ne
    /// parte. Elle n'exige donc que la portée de lecture.
    /// </summary>
    private Task<object> ResolveAsync(JsonElement body)
    {
        string text = Text(body, "text");

        IntentResolution resolution = new FastIntentMatcher(_runtime.Catalog)
            .Resolve(text, _runtime.Copilot.WakeWord);

        return Task.FromResult<object>(new
        {
            text,
            normalized = resolution.NormalizedText,
            decision = resolution.Decision.ToString().ToLowerInvariant(),
            command = resolution.Best?.Command.Id,
            name = resolution.Best?.Command.Name,
            score = Math.Round(resolution.Best?.Score ?? 0, 3),
            polarity = (resolution.Best?.Polarity ?? CommandPolarity.Neutral)
                .ToString().ToLowerInvariant(),
            candidates = resolution.Candidates.Take(3).Select(c => new
            {
                command = c.Command.Id,
                score = Math.Round(c.Score, 3),
                kind = c.Kind.ToString().ToLowerInvariant(),
            }).ToArray(),
        });
    }

    private async Task<object> UtteranceAsync(JsonElement body)
    {
        string text = Text(body, "text");

        await _runtime.HandleUtteranceAsync(text).ConfigureAwait(false);

        return new { accepted = true, text };
    }

    private async Task<object> ExecuteAsync(string id, JsonElement body)
    {
        if (!_runtime.Catalog.TryGet(id, out CommandDefinition? command) || command is null)
        {
            throw new ApiRequestException($"No command “{id}” in the catalogue.");
        }

        CommandPolarity polarity = Text(body, "polarity", required: false).ToLowerInvariant() switch
        {
            "on" => CommandPolarity.On,
            "off" => CommandPolarity.Off,
            _ => CommandPolarity.Neutral,
        };

        ExecutionResult result = await _runtime.RunCommandAsync(command, polarity)
            .ConfigureAwait(false);

        return new
        {
            trace = result.TraceId,
            status = result.Status.ToString().ToLowerInvariant(),
            command = command.Id,
            polarity = polarity.ToString().ToLowerInvariant(),
            message = result.Message,
            elapsed_ms = Math.Round(result.TotalMs, 1),
        };
    }

    private async Task<object> SayAsync(JsonElement body)
    {
        string text = Text(body, "text");

        await _runtime.Speech.SpeakAsync(new Core.Abstractions.SpeechRequest(
            text,
            _runtime.Copilot.Voice.VoiceId,
            _runtime.Copilot.EffectiveRate,
            _runtime.Copilot.Voice.Volume,

            // La langue, comme partout ailleurs : sans elle le moteur prend la voix par defaut
            // de Windows, donc celle de la langue d'AFFICHAGE du systeme. Ce site avait ete
            // oublie le 2026-08-29 quand les trois autres ont ete corriges.
            _runtime.Copilot.Language)).ConfigureAwait(false);

        return new { spoken = text };
    }

    private Task<object> KillSwitchAsync(JsonElement body)
    {
        bool engaged = Flag(body, "engaged");

        _runtime.SetKillSwitch(engaged);

        return Task.FromResult<object>(new { kill_switch = _runtime.KillSwitch });
    }

    private Task<object> SimulationAsync(JsonElement body)
    {
        _runtime.SetSimulation(Flag(body, "simulation"));

        return Task.FromResult<object>(new { simulation = _runtime.SimulationMode });
    }

    /// <summary>
    /// Ouvre ou ferme le micro.
    ///
    /// <c>{ "listening": true }</c> impose l'état ; un corps qui ne dit rien <b>bascule</b>.
    /// Les deux formes existent pour une raison matérielle : une touche de Stream Deck est un
    /// bouton unique, et sans plugin elle ne peut pas lire l'état courant pour décider quoi
    /// envoyer. La bascule lui suffit, l'imposition sert aux clients qui savent.
    ///
    /// C'est la seule route qui bascule ; <c>killswitch</c> et <c>simulation</c> gardent leur
    /// sémantique d'affectation. La différence est assumée : couper les commandes par erreur
    /// est sans gravité, les rouvrir par erreur ne l'est pas.
    ///
    /// L'état de retour est relu du moteur, jamais deviné : démarrer l'écoute peut échouer.
    /// </summary>
    private async Task<object> ListeningAsync(JsonElement body)
    {
        bool wanted = Flag(body, "listening", fallback: !_runtime.IsListening);

        if (wanted == _runtime.IsListening)
        {
            return new { listening = _runtime.IsListening };
        }

        if (wanted)
        {
            await _runtime.StartListeningAsync().ConfigureAwait(false);
        }
        else
        {
            await _runtime.StopListeningAsync().ConfigureAwait(false);
        }

        // StartListeningAsync et StopListeningAsync emettent tous deux StateChanged : la trame
        // « state » part donc d'elle-meme sur /ws/events, et le voyant du bouton suit sans que
        // cette route ait rien a diffuser.
        return new { listening = _runtime.IsListening };
    }

    // ------------------------------------------------------------------- le flux d'evenements

    private async Task EventsAsync(HttpListenerContext context, ApiToken token, string path)
    {
        if (path != "/ws/events" || !token.Scopes.HasFlag(ApiScope.Read))
        {
            context.Response.StatusCode = (int)HttpStatusCode.Forbidden;
            context.Response.Close();
            return;
        }

        // Un navigateur ROMPT la poignee de main si le serveur ne lui renvoie pas l'un des
        // sous-protocoles annonces. On lui rend donc le notre - jamais le secret, qui n'a rien
        // a faire dans une reponse.
        string? offered = context.Request.Headers["Sec-WebSocket-Protocol"];

        string? agreed =
            offered is not null
            && offered.Split(',').Any(p => string.Equals(p.Trim(), Subprotocol, StringComparison.Ordinal))
                ? Subprotocol
                : null;

        HttpListenerWebSocketContext socket =
            await context.AcceptWebSocketAsync(agreed).ConfigureAwait(false);

        lock (_sockets)
        {
            _sockets.Add(socket.WebSocket);
        }

        DiagnosticLog.Debug($"event stream opened · {token.Name}", null);

        // Le flux ne pousse que des CHANGEMENTS : sans cet envoi, un client branche en plein vol
        // ignorerait le vaisseau jusqu'au prochain. Par la meme file, donc dans l'ordre.
        SendShip(evenIfSame: true);

        // On ne lit rien du client : ce flux ne sert qu'a pousser. Lire quand meme est ce qui
        // permet de detecter sa fermeture, sans quoi la liste enflerait de sockets mortes.
        byte[] scratch = new byte[256];

        try
        {
            while (socket.WebSocket.State == WebSocketState.Open)
            {
                WebSocketReceiveResult received = await socket.WebSocket
                    .ReceiveAsync(scratch, CancellationToken.None)
                    .ConfigureAwait(false);

                if (received.MessageType == WebSocketMessageType.Close)
                {
                    break;
                }
            }
        }
        catch (Exception)
        {
            // Client parti sans ceremonie : rien d'anormal.
        }
        finally
        {
            Forget(socket.WebSocket);
        }
    }

    private void OnActivity(object? sender, SessionActivity activity) =>
        Broadcast(new
        {
            type = "activity",
            heard = activity.Recognition?.Text,
            confidence = activity.Recognition?.Confidence,
            command = activity.Result?.Command?.Id,
            status = activity.Result?.Status.ToString().ToLowerInvariant(),
            spoken = activity.Spoken,
        });

    private void OnStateChanged(object? sender, EventArgs e) =>
        Broadcast(new
        {
            type = "state",
            listening = _runtime.IsListening,
            simulation = _runtime.SimulationMode,
            kill_switch = _runtime.KillSwitch,
            binding_profile = _runtime.BindingProfileName,
        });

    private void OnShipChanged(object? sender, EventArgs e) => SendShip(evenIfSame: false);

    /// <summary>
    /// Pousse l'état du vaisseau, s'il a changé pour qui le regarde.
    ///
    /// On compare ce qui part, et non l'instantané : la charge des boucliers frémit sans cesse, et
    /// un client qui affiche des pourcentages entiers n'a que faire du millième.
    /// </summary>
    private void SendShip(bool evenIfSame)
    {
        lock (_shipLock)
        {
            byte[] frame = JsonSerializer.SerializeToUtf8Bytes(ShipFrame.From(_telemetry), Json);

            if (!evenIfSame && _lastShip is not null && frame.AsSpan().SequenceEqual(_lastShip))
            {
                return;
            }

            _lastShip = frame;

            // Hors du journal : en combat, quatre lignes par seconde noieraient tout le reste.
            _outbox?.Writer.TryWrite((frame, false));
        }
    }

    /// <summary>Met une trame en file. Ne bloque jamais : une commande n'attend pas une socket.</summary>
    internal void Broadcast(object payload)
    {
        try
        {
            _outbox?.Writer.TryWrite((JsonSerializer.SerializeToUtf8Bytes(payload, Json), true));
        }
        catch (Exception exception)
        {
            // Cet appel vient du fil du moteur vocal : une trame illisible ne doit pas l'arreter.
            DiagnosticLog.Warn("API event not serialisable", exception.Message);
        }
    }

    private async Task PushAsync(ChannelReader<(byte[] Frame, bool Logged)> outbox)
    {
        await foreach ((byte[] frame, bool logged) in outbox.ReadAllAsync().ConfigureAwait(false))
        {
            List<WebSocket> targets;

            lock (_sockets)
            {
                targets = [.. _sockets];
            }

            if (logged)
            {
                DiagnosticLog.Debug($"broadcast to {targets.Count} streams", $"{frame.Length} bytes");
            }

            foreach (WebSocket socket in targets)
            {
                try
                {
                    if (socket.State == WebSocketState.Open)
                    {
                        using CancellationTokenSource patience = new(SendPatience);

                        await socket.SendAsync(
                            frame, WebSocketMessageType.Text, true, patience.Token)
                            .ConfigureAwait(false);
                    }
                }
                catch (Exception exception)
                {
                    DiagnosticLog.Debug("event stream broken", exception.Message);
                    Forget(socket);
                }
            }
        }
    }

    /// <summary>
    /// Retire un flux de la liste, et le libère. Sans danger sur un serveur déjà fermé : le
    /// <c>finally</c> d'<see cref="EventsAsync"/> s'exécute aussi, et surtout, à ce moment-là.
    /// </summary>
    private void Forget(WebSocket socket)
    {
        lock (_sockets)
        {
            _sockets.Remove(socket);
        }

        socket.Dispose();
    }

    private async Task CloseSocketsAsync()
    {
        List<WebSocket> targets;

        lock (_sockets)
        {
            targets = [.. _sockets];
            _sockets.Clear();
        }

        if (targets.Count == 0)
        {
            return;
        }

        // Dire au revoir est une politesse, pas une condition pour s'arreter. Mesure le 2026-12-29 :
        // si un client disparait pendant l'adieu, CloseAsync peut BLOQUER le fil appelant, dans
        // .NET et sans que le jeton d'annulation y change rien. « Quitter » et « Enregistrer »
        // figeaient avec lui. D'ou un fil a part pour chacun, et une patience bornee.
        using CancellationTokenSource patience = new(FarewellDelay);
        CancellationToken expired = patience.Token;

        Task farewells = Task.WhenAll(
            targets.Select(socket => Task.Run(() => DismissAsync(socket, expired), CancellationToken.None)));

        await Task.WhenAny(farewells, Task.Delay(FarewellDelay * 2)).ConfigureAwait(false);
    }

    private static async Task DismissAsync(WebSocket socket, CancellationToken patience)
    {
        try
        {
            await socket.CloseAsync(
                WebSocketCloseStatus.NormalClosure, "Optimus is shutting down", patience)
                .ConfigureAwait(false);
        }
        catch (Exception)
        {
            // Deja tombee, ou restee sans reponse.
        }

        socket.Dispose();
    }

    // ------------------------------------------------------------------------ le plomberie

    private ApiToken? Authenticate(HttpListenerRequest request)
    {
        foreach (string candidate in Presented(
            request.Headers["Authorization"],
            request.IsWebSocketRequest ? request.Headers["Sec-WebSocket-Protocol"] : null))
        {
            ApiToken? found = _tokens.FirstOrDefault(t => t.Matches(candidate));

            if (found is not null)
            {
                return found;
            }
        }

        return null;
    }

    /// <summary>Sous-protocole que le client annonce, et que le serveur lui renvoie.</summary>
    internal const string Subprotocol = "optimus.v1";

    /// <summary>
    /// Les secrets qu’une requête présente, dans l’ordre où les essayer.
    ///
    /// L’en-tête <c>Authorization</c> d’abord, comme toujours. Puis, <b>pour une WebSocket
    /// seulement</b>, les sous-protocoles annoncés : <c>new WebSocket(url, protocols)</c> est la
    /// seule voie qu’un navigateur laisse pour porter un secret, l’API JavaScript n’ayant aucun
    /// moyen de poser un en-tête sur cette poignée de main.
    ///
    /// Le secret y voyage tel quel : il est émis en base64url sans remplissage, donc en
    /// <c>A-Za-z0-9-_</c> uniquement, et ce sont des caractères que la RFC 6455 admet dans un nom
    /// de sous-protocole. Aucun réencodage, donc aucune occasion de se tromper.
    ///
    /// Le nom du protocole lui-même est écarté : il annonce la version, il n’authentifie rien.
    /// </summary>
    internal static IReadOnlyList<string> Presented(string? authorization, string? subprotocols)
    {
        List<string> candidates = new(2);

        if (!string.IsNullOrWhiteSpace(authorization)
            && authorization.StartsWith("Bearer ", StringComparison.OrdinalIgnoreCase))
        {
            candidates.Add(authorization["Bearer ".Length..].Trim());
        }

        if (string.IsNullOrWhiteSpace(subprotocols))
        {
            return candidates;
        }

        foreach (string offered in subprotocols.Split(','))
        {
            string clean = offered.Trim();

            if (clean.Length > 0 && !string.Equals(clean, Subprotocol, StringComparison.Ordinal))
            {
                candidates.Add(clean);
            }
        }

        return candidates;
    }

    /// <summary>
    /// Ouvre l’API aux pages, sans rien céder sur ce qui la garde.
    ///
    /// <b>Ce n’est pas CORS qui protège cette API, c’est le jeton.</b> CORS empêche une page de
    /// LIRE une réponse ; il ne l’empêche pas de l’émettre. La défense qui compte contre une page
    /// malveillante est qu’elle ignore un secret de 256 bits, et cela ne dépend d’aucune origine.
    ///
    /// D’où <c>*</c> plutôt qu’une liste : un plugin Stream Deck se charge depuis un fichier
    /// local et présente donc l’origine <c>null</c>, qu’aucune liste n’aurait couverte.
    ///
    /// <b>Jamais <c>Allow-Credentials</c></b>, et c’est la ligne à ne pas franchir : Optimus
    /// n’authentifie par aucun cookie, donc aucune page ne peut forger une requête authentifiée
    /// à l’insu du pilote. L’ajouter créerait la faille que son absence rend impossible.
    /// </summary>
    private static void AllowBrowsers(HttpListenerResponse response)
    {
        response.AddHeader("Access-Control-Allow-Origin", "*");
        response.AddHeader("Access-Control-Allow-Methods", "GET, POST, OPTIONS");
        response.AddHeader("Access-Control-Allow-Headers", "Authorization, Content-Type");
        response.AddHeader("Access-Control-Max-Age", "600");
    }

    private static async Task<JsonElement> ReadBodyAsync(HttpListenerRequest request)
    {
        if (!request.HasEntityBody)
        {
            return default;
        }

        using StreamReader reader = new(request.InputStream, request.ContentEncoding);
        string raw = await reader.ReadToEndAsync().ConfigureAwait(false);

        if (string.IsNullOrWhiteSpace(raw))
        {
            return default;
        }

        using JsonDocument document = JsonDocument.Parse(raw);

        return document.RootElement.Clone();
    }

    private static string Text(JsonElement body, string property, bool required = true)
    {
        if (body.ValueKind == JsonValueKind.Object
            && body.TryGetProperty(property, out JsonElement value)
            && value.ValueKind == JsonValueKind.String
            && value.GetString() is string text
            && !string.IsNullOrWhiteSpace(text))
        {
            return text;
        }

        return required
            ? throw new ApiRequestException($"The field “{property}” is required.")
            : string.Empty;
    }

    private static bool Flag(JsonElement body, string property) =>
        body.ValueKind == JsonValueKind.Object
        && body.TryGetProperty(property, out JsonElement value)
        && value.ValueKind == JsonValueKind.True;

    /// <summary>
    /// Le même drapeau, mais qui distingue « absent » de « faux ».
    ///
    /// <see cref="Flag(JsonElement, string)"/> rend <c>false</c> dans les deux cas, ce qui
    /// convient pour imposer un état mais interdit toute bascule : un corps vide vaudrait
    /// « éteins ».
    /// </summary>
    internal static bool Flag(JsonElement body, string property, bool fallback)
    {
        if (body.ValueKind != JsonValueKind.Object
            || !body.TryGetProperty(property, out JsonElement value))
        {
            return fallback;
        }

        return value.ValueKind switch
        {
            JsonValueKind.True => true,
            JsonValueKind.False => false,
            _ => fallback,
        };
    }

    private static Task WriteAsync(HttpListenerContext context, HttpStatusCode status, object payload)
    {
        byte[] bytes = JsonSerializer.SerializeToUtf8Bytes(payload, Json);

        context.Response.StatusCode = (int)status;
        context.Response.ContentType = "application/json; charset=utf-8";
        context.Response.ContentLength64 = bytes.Length;

        return WriteBodyAsync(context, bytes);
    }

    private static async Task WriteBodyAsync(HttpListenerContext context, byte[] bytes)
    {
        try
        {
            await context.Response.OutputStream.WriteAsync(bytes).ConfigureAwait(false);
        }
        finally
        {
            context.Response.Close();
        }
    }

    private static Task RefuseAsync(HttpListenerContext context, HttpStatusCode status, string reason)
    {
        // Le motif est dit en clair : une API muette sur ses refus se debogue a l'aveugle, et
        // celle-ci n'ecoute que la machine du pilote.
        if (status == HttpStatusCode.Unauthorized)
        {
            context.Response.AddHeader("WWW-Authenticate", "Bearer");
        }

        return WriteAsync(context, status, new { error = reason });
    }

    public async ValueTask DisposeAsync() => await StopAsync().ConfigureAwait(false);
}
