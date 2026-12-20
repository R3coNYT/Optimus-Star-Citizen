using Grpc.Core;
using Optimus.Infrastructure.Game;

namespace Optimus.Infrastructure.Tests;

/// <summary>
/// La télémétrie officielle de Star Citizen, côté Optimus.
///
/// Ce qui est éprouvé ici n'est pas gRPC — il fonctionne — mais la seule chose qu'Optimus ajoute
/// et qui peut être fausse : la traduction d'un échec en quelque chose que le pilote peut
/// corriger. Rendre « UNAVAILABLE » tel quel enverrait chercher une panne réseau là où il n'y a
/// qu'une case à cocher dans les options du jeu.
///
/// Les quatre correspondances viennent du .proto de CIG, qui dit précisément ce que chaque code
/// signifie pour ce service. Elles sont donc figées ici : si une version du jeu en change le
/// sens, c'est cet essai qui doit tomber en premier.
/// </summary>
public sealed class TelemetryTests
{
    private static RpcException Failure(StatusCode code, string detail = "") =>
        new(new Status(code, detail));

    [Theory]
    [InlineData(StatusCode.Unavailable, TelemetryFault.Unreachable)]
    [InlineData(StatusCode.Unauthenticated, TelemetryFault.Rejected)]
    [InlineData(StatusCode.ResourceExhausted, TelemetryFault.Throttled)]
    [InlineData(StatusCode.Internal, TelemetryFault.Failed)]
    [InlineData(StatusCode.DeadlineExceeded, TelemetryFault.Failed)]
    [InlineData(StatusCode.PermissionDenied, TelemetryFault.Failed)]
    public void Chaque_echec_designe_une_cause_corrigeable(StatusCode code, TelemetryFault expected)
    {
        Assert.Equal(expected, StarCitizenTelemetry.Explain(Failure(code)).Fault);
    }

    /// <summary>
    /// Une annulation n'est pas un échec.
    ///
    /// C'est le pilote qui ferme la sonde, ou Optimus qui s'arrête. Le compter comme une panne
    /// afficherait un message d'erreur à chaque fermeture propre.
    /// </summary>
    [Fact]
    public void Une_annulation_ne_vaut_pas_panne()
    {
        TelemetryOutcome outcome = StarCitizenTelemetry.Explain(Failure(StatusCode.Cancelled));

        Assert.True(outcome.Succeeded);
        Assert.Equal(TelemetryFault.None, outcome.Fault);
    }

    /// <summary>Le détail du jeu est conservé : c'est souvent la seule piste.</summary>
    [Fact]
    public void Le_message_du_jeu_est_conserve()
    {
        TelemetryOutcome outcome =
            StarCitizenTelemetry.Explain(Failure(StatusCode.Unauthenticated, "bad passphrase"));

        Assert.Contains("bad passphrase", outcome.Message, StringComparison.Ordinal);
    }

    /// <summary>
    /// Le port n'est pas un réglage : il vient du .proto de CIG.
    ///
    /// L'essai existe pour qu'une main future qui voudrait « le rendre configurable » se heurte
    /// à un refus explicite, et aille d'abord relire la documentation du SDK.
    /// </summary>
    [Fact]
    public void Le_port_est_celui_que_le_jeu_ouvre()
    {
        Assert.Equal(2942, StarCitizenTelemetry.DefaultPort);
    }

    /// <summary>Une phrase de passe vide n'ouvre rien : le dire tout de suite.</summary>
    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData(null)]
    public void Une_phrase_de_passe_vide_est_refusee_sur_le_champ(string? passphrase)
    {
        Assert.ThrowsAny<ArgumentException>(() => new StarCitizenTelemetry(passphrase!));
    }
}
