namespace Optimus.Core.Execution;

/// <summary>
/// Une seule commande envoie des touches à la fois, d'où qu'elle vienne : voix, écran, tablette,
/// Stream Deck. Deux séquences mêlées donneraient au jeu des combinaisons que personne n'a
/// demandées, et la première terminée relâcherait les touches que l'autre tient encore.
///
/// La suivante <b>attend</b> son tour au lieu d'être perdue : un appui sans effet se
/// recommencerait. La réplique finale n'est pas comprise, seules les touches le sont.
/// </summary>
public sealed class CommandGate
{
    private readonly SemaphoreSlim _turn = new(1, 1);
    private readonly object _lock = new();
    private CancellationTokenSource? _running;

    /// <param name="send">
    /// Observe la situation <b>elle-même</b>, une fois son tour venu : le jeu a pu perdre le focus,
    /// ou l'arrêt d'urgence s'engager, pendant l'attente.
    /// </param>
    public async Task<T> RunAsync<T>(
        Func<CancellationToken, Task<T>> send, CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(send);

        await _turn.WaitAsync(cancellationToken).ConfigureAwait(false);

        try
        {
            CancellationTokenSource running = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);

            // Avant d'observer quoi que ce soit : un arret d'urgence engage juste apres
            // l'observation doit trouver quelque chose a couper.
            lock (_lock)
            {
                _running = running;
            }

            try
            {
                return await send(running.Token).ConfigureAwait(false);
            }
            finally
            {
                lock (_lock)
                {
                    _running = null;
                    running.Dispose();
                }
            }
        }
        finally
        {
            _turn.Release();
        }
    }

    /// <summary>Coupe la commande en cours. Ses touches se relâchent, la suite ne part pas.</summary>
    public void Interrupt()
    {
        lock (_lock)
        {
            // Asynchrone : la suite de la commande ne doit pas se derouler ici, sous le verrou.
            _ = _running?.CancelAsync();
        }
    }
}
