using System.Net;
using System.Net.Sockets;
using System.Runtime.CompilerServices;
using Optimus.Core.Api;
using Optimus.Infrastructure.Api;
using Optimus.Infrastructure.Game;
using Optimus.Infrastructure.Hosting;

namespace Optimus.Infrastructure.Tests;

/// <summary>Un vrai serveur d'API, sur un port libre, sans le moteur derrière.</summary>
internal static class ApiFixture
{
    public static async Task<LocalApiServer> StartAsync(TelemetryLink link, IReadOnlyList<ApiToken> tokens)
    {
        // Une coquille vide : le flux ne touche au moteur que pour s'y abonner, et construire le
        // vrai ecrirait dans les donnees du pilote.
        OptimusRuntime runtime =
            (OptimusRuntime)RuntimeHelpers.GetUninitializedObject(typeof(OptimusRuntime));

        // Un port libre peut etre pris l'instant d'apres par un autre essai : on en change.
        for (int attempt = 0; attempt < 5; attempt++)
        {
            LocalApiServer server = new(runtime, link, new ApiSettings(true, FreePort()), tokens);

            if (await server.StartAsync())
            {
                return server;
            }
        }

        throw new InvalidOperationException("aucun port libre en cinq essais");
    }

    private static int FreePort()
    {
        using TcpListener probe = new(IPAddress.Loopback, 0);
        probe.Start();

        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }
}
