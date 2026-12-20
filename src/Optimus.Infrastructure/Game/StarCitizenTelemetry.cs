using Grpc.Core;
using Grpc.Net.Client;
using Optimus.Core.Diagnostics;
using Sc.Game.Telemetry.V1;

namespace Optimus.Infrastructure.Game;

/// <summary>Pourquoi la télémétrie n'est pas là, dit dans les termes du pilote.</summary>
public enum TelemetryFault
{
    /// <summary>Tout va bien.</summary>
    None,

    /// <summary>Rien n'écoute sur le port : le jeu est fermé, ou la télémétrie est éteinte.</summary>
    Unreachable,

    /// <summary>Le jeu répond mais refuse la phrase de passe.</summary>
    Rejected,

    /// <summary>Trop de phrases de passe fausses coup sur coup : le jeu fait patienter.</summary>
    Throttled,

    /// <summary>Le jeu n'a pas encore de phrase de passe à donner.</summary>
    NoPassphrase,

    /// <summary>Autre chose. Le message porte le détail.</summary>
    Failed,
}

/// <summary>Issue d'une tentative, avec de quoi l'expliquer sans deviner.</summary>
/// <param name="Fault">La cause, ou <see cref="TelemetryFault.None"/>.</param>
/// <param name="Message">Ce que le jeu a répondu, quand il a répondu.</param>
public sealed record TelemetryOutcome(TelemetryFault Fault, string? Message = null)
{
    public static TelemetryOutcome Ok { get; } = new(TelemetryFault.None);

    public bool Succeeded => Fault == TelemetryFault.None;
}

/// <summary>
/// La télémétrie officielle de Star Citizen, telle que CIG l'expose depuis la version 5.0.
///
/// <b>Ce que cela change.</b> Jusqu'ici Optimus ne savait du vaisseau que ce qu'il avait
/// lui-même commuté — c'est la décision D32, et toute la prudence de <c>ToggleBelief</c> en
/// découlait. Le jeu rapporte maintenant ses propres états : les feux, les portes, les
/// boucliers, l'alimentation, le master mode, le quantum. Ce qui était supposé devient su.
///
/// <b>Le protocole.</b> gRPC sur Protocol Buffers, servi par le client du jeu lui-même sur
/// <c>127.0.0.1:2942</c>. Chaque appel porte la métadonnée <c>authorization: Bearer …</c>,
/// avec la phrase de passe que le jeu affiche dans ses options. « Bearer » est sensible à la
/// casse, et CIG le dit en toutes lettres dans le .proto.
///
/// <b>En clair, et c'est voulu.</b> Le service ne chiffre rien ; il n'écoute que la boucle
/// locale. C'est exactement la promesse des §81-83, cette fois tenue par le jeu : rien ne
/// traverse le réseau, et la phrase de passe ne vaut que sur cette machine.
///
/// <b>Rien n'est garanti.</b> CIG prévient que l'API peut changer sans compatibilité ascendante
/// d'une version du jeu à l'autre. D'où l'enveloppe : aucune exception gRPC ne traverse cette
/// classe, et une télémétrie absente ne doit jamais être pire qu'une télémétrie inexistante —
/// c'est-à-dire l'état d'Optimus avant aujourd'hui.
/// </summary>
public sealed class StarCitizenTelemetry : IAsyncDisposable
{
    /// <summary>Le port que le jeu ouvre. Il vient du .proto de CIG, pas d'une mesure.</summary>
    public const int DefaultPort = 2942;

    private readonly GrpcChannel _channel;
    private readonly GameTelemetryService.GameTelemetryServiceClient _client;
    private readonly Metadata _authorization;

    private bool _disposed;

    public StarCitizenTelemetry(string passphrase, int port = DefaultPort)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(passphrase);

        Port = port;

        // http:// et non https:// : le service est en clair sur la boucle locale. .NET 8 sait
        // parler h2c sans reglage particulier, ce qui n'etait pas vrai des versions precedentes.
        _channel = GrpcChannel.ForAddress($"http://127.0.0.1:{port}");
        _client = new GameTelemetryService.GameTelemetryServiceClient(_channel);

        // « Bearer » avec sa majuscule : le .proto precise que la casse compte.
        _authorization = new Metadata { { "authorization", $"Bearer {passphrase.Trim()}" } };
    }

    /// <summary>Port effectivement visé.</summary>
    public int Port { get; }

    /// <summary>
    /// Demande la liste des actions que le jeu accepte de déclencher.
    ///
    /// C'est aussi le moyen le plus court de savoir si tout est en place : elle échoue
    /// exactement comme le reste, et sans rien changer dans le jeu.
    /// </summary>
    public async Task<(TelemetryOutcome Outcome, IReadOnlyList<TriggerableAction> Actions)>
        ListActionsAsync(CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        try
        {
            ListTriggerableActionsResponse response = await _client
                .ListTriggerableActionsAsync(
                    new ListTriggerableActionsRequest(),
                    _authorization,
                    deadline: DateTime.UtcNow.AddSeconds(5),
                    cancellationToken: cancellationToken)
                .ResponseAsync
                .ConfigureAwait(false);

            return (TelemetryOutcome.Ok, response.Actions);
        }
        catch (RpcException failure)
        {
            return (Explain(failure), Array.Empty<TriggerableAction>());
        }
    }

    /// <summary>
    /// Suit le flux de trames jusqu'à ce qu'on l'arrête.
    ///
    /// Le jeu pousse environ vingt trames par seconde. Rendre un <c>IAsyncEnumerable</c> plutôt
    /// qu'un événement laisse l'appelant décider du rythme auquel il consomme : une interface
    /// qui redessine à 20 Hz n'a rien à y gagner, et le moteur encore moins.
    /// </summary>
    public async IAsyncEnumerable<TelemetryStreamResponse> StreamAsync(
        [System.Runtime.CompilerServices.EnumeratorCancellation]
        CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);

        using AsyncServerStreamingCall<TelemetryStreamResponse> call =
            _client.TelemetryStream(
                new TelemetryStreamRequest(),
                _authorization,
                cancellationToken: cancellationToken);

        while (true)
        {
            TelemetryStreamResponse? frame;

            // Le try ne peut pas entourer le yield : on capture donc le mouvement, et on rend
            // la trame en dehors. C'est la seule facon d'avoir les deux - une enumeration qui
            // ne jette pas, et une qui rend des trames.
            try
            {
                if (!await call.ResponseStream.MoveNext(cancellationToken).ConfigureAwait(false))
                {
                    yield break;
                }

                frame = call.ResponseStream.Current;
            }
            catch (RpcException failure)
            {
                // UNAUTHENTICATED en cours de route n'est pas une panne : c'est le pilote qui
                // vient de regenerer sa phrase de passe, et le .proto l'annonce.
                DiagnosticLog.Warn(
                    "telemetry stream closed",
                    $"{failure.StatusCode} · {failure.Status.Detail}");

                yield break;
            }
            catch (OperationCanceledException)
            {
                yield break;
            }

            yield return frame;
        }
    }

    /// <summary>
    /// Demande au jeu de déclencher une action.
    ///
    /// <b>À lire avant de s'en servir.</b> Cette route n'envoie pas de touche : elle demande au
    /// jeu de jouer l'action telle que le pilote l'a liée, ce qui tient la promesse du §72 mieux
    /// qu'aucun scancode ne le pourra jamais. Mais les conditions de CIG interdisent d'automatiser
    /// le jeu, et recommandent de déclencher « en réponse à un geste du joueur, pas en boucle ni
    /// sur une minuterie ». Une macro qui enchaîne six actions avec des attentes n'est pas
    /// évidemment du bon côté de cette phrase.
    ///
    /// D'où le choix de ne pas la brancher sur l'exécuteur pour l'instant : elle existe, elle est
    /// éprouvable, et son emploi reste une décision à prendre plutôt qu'un défaut à subir.
    /// </summary>
    public async Task<(TelemetryOutcome Outcome, TriggerGameActionStatus Status, string Message)>
        TriggerAsync(string actionName, uint holdMs = 0, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        ArgumentException.ThrowIfNullOrWhiteSpace(actionName);

        TriggerGameActionRequest request = new() { ActionName = actionName };

        if (holdMs > 0)
        {
            request.HoldMs = holdMs;
        }

        try
        {
            TriggerGameActionResponse response = await _client
                .TriggerGameActionAsync(
                    request,
                    _authorization,
                    deadline: DateTime.UtcNow.AddSeconds(5),
                    cancellationToken: cancellationToken)
                .ResponseAsync
                .ConfigureAwait(false);

            return (TelemetryOutcome.Ok, response.Status, response.Message);
        }
        catch (RpcException failure)
        {
            return (Explain(failure), TriggerGameActionStatus.Unspecified, failure.Status.Detail);
        }
    }

    /// <summary>
    /// Traduit un échec gRPC en une cause que le pilote peut corriger.
    ///
    /// Les quatre premiers cas viennent du .proto de CIG, qui dit précisément ce que chacun
    /// signifie. Les rendre tels quels — « UNAVAILABLE » — enverrait chercher une panne réseau
    /// là où il n'y a qu'une case à cocher dans les options du jeu.
    /// </summary>
    internal static TelemetryOutcome Explain(RpcException failure)
    {
        ArgumentNullException.ThrowIfNull(failure);

        string detail = failure.Status.Detail;

        return failure.StatusCode switch
        {
            // Le jeu n'ecoute pas : ferme, ou telemetrie desactivee dans les options.
            StatusCode.Unavailable => new TelemetryOutcome(TelemetryFault.Unreachable, detail),

            // Repondu, mais la phrase de passe ne vaut rien.
            StatusCode.Unauthenticated => new TelemetryOutcome(TelemetryFault.Rejected, detail),

            // Rafale de phrases fausses : le jeu refuse tout pendant une seconde, meme la bonne.
            StatusCode.ResourceExhausted => new TelemetryOutcome(TelemetryFault.Throttled, detail),

            StatusCode.Cancelled => TelemetryOutcome.Ok,

            _ => new TelemetryOutcome(TelemetryFault.Failed, $"{failure.StatusCode} · {detail}"),
        };
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        await _channel.ShutdownAsync().ConfigureAwait(false);
        _channel.Dispose();
    }
}
