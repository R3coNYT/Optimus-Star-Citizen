using System.Collections.Concurrent;
using System.Net;
using System.Net.Sockets;
using System.Net.WebSockets;
using System.Runtime.CompilerServices;
using System.Runtime.ExceptionServices;
using Optimus.Core.Api;
using Optimus.Infrastructure.Api;
using Optimus.Infrastructure.Hosting;

namespace Optimus.Infrastructure.Tests;

/// <summary>
/// Fermer l'API pendant qu'un Stream Deck y est branché est un évènement normal.
///
/// Le journal du pilote portait pourtant « API request failed · ObjectDisposedException :
/// SemaphoreSlim » le 2026-12-21, puis de nouveau le 2026-12-29 en enregistrant les réglages :
/// la première correction gardait l'attente du verrou, pas sa libération.
/// </summary>
public sealed class ApiShutdownTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), $"optimus-api-{Guid.NewGuid():N}");

    public ApiShutdownTests() => Directory.CreateDirectory(_root);

    public void Dispose()
    {
        try
        {
            Directory.Delete(_root, recursive: true);
        }
        catch (IOException)
        {
            // Un dossier temporaire qui survit n'est pas un echec d'essai.
        }
    }

    [Fact]
    public async Task Fermer_l_api_avec_des_flux_ouverts_ne_leve_rien()
    {
        IReadOnlyList<ApiToken> tokens = ApiTokenStore.Ensure(Path.Combine(_root, "tokens.dat"));

        // Le serveur ne touche au moteur que pour s'abonner a ses evenements : une coquille vide
        // suffit, et construire le vrai ecrirait dans les donnees du pilote.
        OptimusRuntime runtime =
            (OptimusRuntime)RuntimeHelpers.GetUninitializedObject(typeof(OptimusRuntime));

        ConcurrentQueue<string> faults = new();

        void Watch(object? sender, FirstChanceExceptionEventArgs e)
        {
            if (e.Exception is ObjectDisposedException { ObjectName: "System.Threading.SemaphoreSlim" })
            {
                string trace = e.Exception.StackTrace ?? string.Empty;

                if (trace.Contains(nameof(LocalApiServer), StringComparison.Ordinal))
                {
                    faults.Enqueue(trace);
                }
            }
        }

        AppDomain.CurrentDomain.FirstChanceException += Watch;

        try
        {
            // C'est une course : on la rejoue assez de fois pour qu'elle se montre.
            for (int round = 0; round < 10; round++)
            {
                LocalApiServer server = new(runtime, new ApiSettings(true, FreePort()), tokens);
                Assert.True(await server.StartAsync());

                ClientWebSocket[] clients = await Task.WhenAll(
                        Enumerable.Range(0, 12).Select(_ => ConnectAsync(server.Prefix, tokens[0].Secret)))
                    .WaitAsync(TimeSpan.FromSeconds(10));

                Task closing = server.DisposeAsync().AsTask();

                foreach (ClientWebSocket client in clients)
                {
                    client.Abort();
                    client.Dispose();
                }

                // Un delai plutot qu'une attente nue : une fermeture bloquee doit echouer, pas figer.
                await closing.WaitAsync(TimeSpan.FromSeconds(10));
                await Task.Delay(20);
            }
        }
        finally
        {
            AppDomain.CurrentDomain.FirstChanceException -= Watch;
        }

        Assert.Empty(faults);
    }

    private static async Task<ClientWebSocket> ConnectAsync(string prefix, string secret)
    {
        ClientWebSocket client = new();
        client.Options.SetRequestHeader("Authorization", $"Bearer {secret}");

        UriBuilder address = new(prefix) { Scheme = "ws", Path = "/ws/events" };
        await client.ConnectAsync(address.Uri, CancellationToken.None);

        return client;
    }

    private static int FreePort()
    {
        using TcpListener probe = new(IPAddress.Loopback, 0);
        probe.Start();

        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }
}
