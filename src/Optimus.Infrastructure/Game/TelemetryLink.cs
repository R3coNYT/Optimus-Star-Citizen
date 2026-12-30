using Optimus.Core.Diagnostics;
using Optimus.Core.Game;

namespace Optimus.Infrastructure.Game;

/// <summary>Où en est le lien avec la télémétrie du jeu.</summary>
public enum TelemetryPhase
{
    /// <summary>Le pilote n'en veut pas. C'est le défaut.</summary>
    Off,

    /// <summary>Demandée, mais sans phrase de passe à présenter.</summary>
    Unconfigured,

    /// <summary>On essaie, ou l'on attend de réessayer.</summary>
    Waiting,

    /// <summary>Les trames arrivent.</summary>
    Live,

    /// <summary>Le jeu a refusé la phrase de passe. On n'insiste pas.</summary>
    Refused,
}

/// <summary>
/// Le lien avec la télémétrie du jeu, et tout ce qui peut lui arriver.
///
/// <b>La raison d'être de cette classe est l'optionalité.</b> <see cref="StarCitizenTelemetry"/>
/// sait parler à un jeu qui répond ; elle ne sait rien d'un jeu fermé, d'une case décochée dans les
/// options, d'une phrase de passe régénérée en cours de partie ou d'un pilote qui n'a jamais voulu
/// de tout cela. Ce superviseur-ci tient la promesse qui compte : <b>quoi qu'il arrive au lien,
/// Optimus se comporte exactement comme avant la télémétrie</b> — les croyances reprennent la main,
/// rien ne bloque, rien n'attend. La télémétrie ajoute de la certitude quand elle est là ; elle
/// n'enlève jamais rien quand elle n'y est pas.
///
/// <b>Trois échecs, trois conduites, et la distinction n'est pas cosmétique.</b> Un jeu fermé est
/// la situation normale neuf fois sur dix : on réessaie indéfiniment, sans bruit, car le pilote
/// lancera son jeu quand il voudra. Une phrase de passe refusée est une erreur du pilote que seul
/// le pilote peut corriger : on s'arrête et on le dit, d'autant que le .proto prévient qu'une
/// rafale de phrases fausses fait refuser jusqu'à la bonne pendant un moment. Un étranglement est
/// un contretemps : on attend plus longtemps, puis on retente.
/// </summary>
public sealed class TelemetryLink : IAsyncDisposable
{
    /// <summary>
    /// Attente entre deux tentatives quand le jeu ne répond pas.
    ///
    /// Cinq secondes : assez court pour que la télémétrie soit là peu après le chargement du jeu,
    /// assez long pour qu'une journée Optimus ouvert et Star Citizen fermé ne consiste pas à
    /// frapper une porte close. Un connecteur gRPC qui échoue ne coûte presque rien, mais
    /// « presque rien » dix-sept mille fois par jour finit par se voir dans un journal.
    /// </summary>
    private static readonly TimeSpan RetryDelay = TimeSpan.FromSeconds(5);

    /// <summary>Après un étranglement, le .proto demande de laisser passer une seconde pleine.</summary>
    private static readonly TimeSpan ThrottledDelay = TimeSpan.FromSeconds(3);

    /// <summary>
    /// Cadence maximale des notifications vers l'interface.
    ///
    /// Le jeu pousse vingt trames par seconde. Redessiner vingt fois par seconde l'état d'une
    /// porte n'apporte rien et réveille l'interface en permanence ; quatre fois suffit largement
    /// à ce qu'un changement paraisse instantané.
    /// </summary>
    private static readonly TimeSpan NotifyInterval = TimeSpan.FromMilliseconds(250);

    private readonly SemaphoreSlim _transition = new(1, 1);

    private CancellationTokenSource? _stopping;
    private Task? _pump;
    private ShipSnapshot _snapshot = ShipSnapshot.Nothing;
    // Range en int : Volatile.Read exige un type reference pour sa surcharge generique, et une
    // enumeration n'en est pas un. Le cast est le prix d'une lecture sans verrou.
    private int _phase = (int)TelemetryPhase.Off;
    private string? _detail;
    private DateTimeOffset _notifiedAt = DateTimeOffset.MinValue;
    private bool _owed;
    private bool _disposed;

    /// <summary>Le lien a changé d'état, ou le vaisseau a changé d'état.</summary>
    public event EventHandler? Changed;

    /// <summary>Où en est le lien.</summary>
    public TelemetryPhase Phase => (TelemetryPhase)Volatile.Read(ref _phase);

    /// <summary>Les trames arrivent-elles ?</summary>
    public bool IsLive => Phase == TelemetryPhase.Live;

    /// <summary>Ce que le jeu a répondu, quand il a répondu quelque chose d'utile.</summary>
    public string? Detail => Volatile.Read(ref _detail);

    /// <summary>
    /// Le dernier état connu du vaisseau.
    ///
    /// <see cref="ShipSnapshot.Nothing"/> dès que le lien n'est pas vivant, et c'est la garantie
    /// centrale : un lien coupé ne laisse pas derrière lui un état périmé dont Optimus se
    /// servirait comme s'il était frais. Mieux vaut ne rien savoir que croire savoir.
    /// </summary>
    public ShipSnapshot Snapshot => Volatile.Read(ref _snapshot);

    /// <summary>
    /// La source de vérité à brancher sur <see cref="Core.Execution.ToggleBelief.Observer"/>.
    ///
    /// Rend toujours <c>null</c> tant que le lien n'est pas vivant, de sorte que la mémoire des
    /// commutations reprenne la main d'elle-même, sans que personne ait à la prévenir.
    ///
    /// Le test de <see cref="IsLive"/> est un second verrou sur la même porte : c'est
    /// <see cref="Settle"/> qui porte réellement la garantie, en ramenant l'instantané à
    /// <see cref="ShipSnapshot.Nothing"/> dès que le lien cesse d'être vivant — et c'est lui que
    /// les essais éprouvent. Le verrou est gardé parce qu'il rend cette méthode juste à la seule
    /// lecture, sans avoir à remonter jusqu'à <c>Settle</c> pour s'en convaincre.
    /// </summary>
    public bool? Observe(string commandId) =>
        IsLive ? Snapshot.Observed(commandId) : null;

    /// <summary>
    /// Met le lien dans l'état demandé : arrêté, ou à l'écoute.
    ///
    /// Idempotent et appelable à tout moment — le pilote peut décocher la case en plein vol, et
    /// changer de phrase de passe sans redémarrer Optimus.
    /// </summary>
    public async Task ApplyAsync(TelemetrySettings settings, string? passphrase)
    {
        ArgumentNullException.ThrowIfNull(settings);
        ObjectDisposedException.ThrowIf(_disposed, this);

        await _transition.WaitAsync().ConfigureAwait(false);

        try
        {
            await HaltAsync().ConfigureAwait(false);

            if (!settings.Enabled)
            {
                Settle(TelemetryPhase.Off, null);
                return;
            }

            if (string.IsNullOrWhiteSpace(passphrase))
            {
                Settle(TelemetryPhase.Unconfigured, null);
                return;
            }

            Settle(TelemetryPhase.Waiting, null);

            _stopping = new CancellationTokenSource();
            _pump = PumpAsync(settings.Port, passphrase, _stopping.Token);
        }
        finally
        {
            _transition.Release();
        }
    }

    /// <summary>Arrête le lien et oublie l'état du vaisseau.</summary>
    public async Task StopAsync()
    {
        if (_disposed)
        {
            return;
        }

        await _transition.WaitAsync().ConfigureAwait(false);

        try
        {
            await HaltAsync().ConfigureAwait(false);
            Settle(TelemetryPhase.Off, null);
        }
        finally
        {
            _transition.Release();
        }
    }

    /// <summary>
    /// Boucle de vie du lien : connecter, suivre, attendre, recommencer.
    ///
    /// Rien ne sort d'ici sous forme d'exception. Une télémétrie qui ferait tomber Optimus serait
    /// pire que pas de télémétrie du tout, et c'est précisément ce qu'on a promis d'éviter.
    /// </summary>
    private async Task PumpAsync(int port, string passphrase, CancellationToken stopping)
    {
        while (!stopping.IsCancellationRequested)
        {
            TimeSpan wait = RetryDelay;

            try
            {
                await using StarCitizenTelemetry telemetry = new(passphrase, port);

                // La liste des actions sert de poignee de main : elle echoue exactement comme le
                // flux, sans rien changer dans le jeu, et distingue « ferme » de « refuse » avant
                // qu'on ne s'installe dans un flux qui tomberait aussitot.
                (TelemetryOutcome outcome, _) = await telemetry
                    .ListActionsAsync(stopping)
                    .ConfigureAwait(false);

                if (outcome.Succeeded)
                {
                    await FollowAsync(telemetry, stopping).ConfigureAwait(false);
                }
                else if (outcome.Fault == TelemetryFault.Rejected)
                {
                    // Le pilote doit agir. Reessayer ne ferait que declencher l'etranglement que
                    // le .proto annonce, et la bonne phrase de passe serait refusee a son tour.
                    Settle(TelemetryPhase.Refused, outcome.Message);

                    DiagnosticLog.Warn(
                        "telemetry passphrase refused",
                        "the game answered but rejected the passphrase; retries are suspended");

                    return;
                }
                else
                {
                    Settle(TelemetryPhase.Waiting, outcome.Message);

                    if (outcome.Fault == TelemetryFault.Throttled)
                    {
                        wait = ThrottledDelay;
                    }
                }
            }
            catch (OperationCanceledException)
            {
                return;
            }
            catch (Exception exception)
            {
                // Tout le reste : un port pris par autre chose, un gRPC qui n'aime pas la
                // machine, une trame que la traduction ne comprend pas. On le note une fois et
                // l'on repart, car aucune de ces pannes n'est le probleme du pilote.
                Settle(TelemetryPhase.Waiting, exception.Message);

                DiagnosticLog.Warn("telemetry link failed", exception.Message);
            }

            try
            {
                await Task.Delay(wait, stopping).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    /// <summary>Suit le flux jusqu'à ce qu'il se taise, en publiant ce qui change.</summary>
    private async Task FollowAsync(StarCitizenTelemetry telemetry, CancellationToken stopping)
    {
        bool announced = false;
        ContractMemory contracts = new();

        await foreach (Sc.Game.Telemetry.V1.TelemetryStreamResponse frame
            in telemetry.StreamAsync(stopping).ConfigureAwait(false))
        {
            if (!announced)
            {
                announced = true;

                DiagnosticLog.Info(
                    "telemetry live",
                    $"127.0.0.1:{telemetry.Port} · the ship now reports its own state");
            }

            Receive(TelemetryMapping.Read(frame, contracts));
        }

        // Le flux s'est tari : jeu ferme, telemetrie decochee, ou phrase de passe regeneree. On
        // oublie le vaisseau — un etat perime serait pire qu'une absence d'etat — et la boucle
        // appelante reessaiera.
        Volatile.Write(ref _snapshot, ShipSnapshot.Nothing);
        Settle(TelemetryPhase.Waiting, null);
    }

    /// <summary>
    /// Reçoit une trame, et prévient si quelque chose a changé depuis le dernier avis.
    ///
    /// Un changement tombé trop tôt après le précédent n'est pas perdu : il reste dû, et la trame
    /// suivante — il en vient vingt par seconde — le signale dès que la cadence le permet.
    /// </summary>
    internal void Receive(ShipSnapshot fresh)
    {
        _owed |= Publish(fresh);

        if (_owed && Notify())
        {
            _owed = false;
        }
    }

    /// <summary>
    /// Publie une trame : le lien devient vivant, et le vaisseau prend l'état rapporté.
    ///
    /// Rend vrai lorsque quelque chose a changé, et c'est <see cref="Receive"/> qui décide
    /// d'en avertir. L'égalité structurelle des records fait ici tout le travail : vingt trames
    /// identiques par seconde ne produisent aucune notification.
    ///
    /// Interne plutôt que privée pour que les essais puissent amener le lien là où seul un jeu
    /// lancé le mènerait — vivant, avec un vaisseau connu — et vérifier ce qu'il advient ensuite
    /// de cet état quand le lien retombe. C'est la promesse centrale de toute cette affaire, et
    /// elle ne se prouve pas autrement sans un faux serveur gRPC.
    /// </summary>
    internal bool Publish(ShipSnapshot fresh)
    {
        ArgumentNullException.ThrowIfNull(fresh);

        ShipSnapshot previous = Volatile.Read(ref _snapshot);
        bool wasLive = IsLive;

        Volatile.Write(ref _snapshot, fresh);
        Volatile.Write(ref _phase, (int)TelemetryPhase.Live);
        Volatile.Write(ref _detail, null);

        return !wasLive || !fresh.Equals(previous);
    }

    /// <summary>Fixe l'état du lien, oublie le vaisseau s'il n'est plus vivant, et prévient.</summary>
    private void Settle(TelemetryPhase phase, string? detail)
    {
        if (phase != TelemetryPhase.Live)
        {
            Volatile.Write(ref _snapshot, ShipSnapshot.Nothing);
        }

        TelemetryPhase before = Phase;

        Volatile.Write(ref _phase, (int)phase);
        Volatile.Write(ref _detail, detail);

        if (before != phase)
        {
            _notifiedAt = DateTimeOffset.MinValue;
            _owed = false;
            Notify();
        }
    }

    /// <summary>Prévient l'interface, sauf si c'est trop tôt : rend faux, et l'avis reste dû.</summary>
    private bool Notify()
    {
        DateTimeOffset now = DateTimeOffset.UtcNow;

        if (now - _notifiedAt < NotifyInterval)
        {
            return false;
        }

        _notifiedAt = now;

        try
        {
            Changed?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception exception)
        {
            // Un abonne qui jette ne doit pas emporter la boucle avec lui.
            DiagnosticLog.Warn("telemetry listener threw", exception.Message);
        }

        return true;
    }

    /// <summary>Arrête la boucle et attend qu'elle ait rendu la main. Doit être appelé sous verrou.</summary>
    private async Task HaltAsync()
    {
        if (_stopping is null)
        {
            return;
        }

        await _stopping.CancelAsync().ConfigureAwait(false);

        if (_pump is not null)
        {
            try
            {
                await _pump.ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                // Attendu.
            }
        }

        _stopping.Dispose();
        _stopping = null;
        _pump = null;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
        {
            return;
        }

        _disposed = true;

        await _transition.WaitAsync().ConfigureAwait(false);

        try
        {
            await HaltAsync().ConfigureAwait(false);
        }
        finally
        {
            _transition.Release();
            _transition.Dispose();
        }
    }
}
