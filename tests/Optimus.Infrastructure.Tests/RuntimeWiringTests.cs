using Optimus.Core.Tests;

namespace Optimus.Infrastructure.Tests;

/// <summary>
/// Garde-fous sur le branchement d'<c>OptimusRuntime</c>, lus dans sa source.
///
/// <b>Pourquoi des essais qui lisent du code au lieu de l'exécuter.</b> Parce que la seule chose
/// qui éprouve aujourd'hui les quinze cents lignes d'<c>OptimusRuntime</c>, c'est de les relire :
/// aucun essai n'en construit un. Monter un vrai runtime demanderait un dossier de données, un
/// moteur de parole, et surtout d'écrire dans le <c>%APPDATA%</c> du pilote — ses macros, son
/// journal de compréhension. Tant que ces chemins ne sont pas injectables, l'alternative honnête
/// n'est pas « un bel essai » mais « rien du tout ».
///
/// <b>Ce que cette lacune a coûté.</b> Le 2026-12-21, un <c>Telemetry.DisposeAsync()</c> destiné à
/// <c>DisposeAsync</c> a atterri dans <c>ApplyApiSettingsAsync</c> : le texte d'ancrage utilisé
/// pour l'insérer existait dans les deux méthodes. Chaque démarrage détruisait donc le lien de
/// télémétrie une fraction de seconde avant de l'allumer, et le pilote était accueilli par une
/// boîte de plantage. Quatre cent un essais au vert, et pas un n'a bronché.
///
/// Ces lectures de source sont un pis-aller assumé, pas un modèle à étendre. Elles tiennent
/// exactement les invariants que leur absence a laissé casser, jusqu'à ce que le runtime devienne
/// éprouvable pour de bon.
/// </summary>
public sealed class RuntimeWiringTests
{
    private static string Source => File.ReadAllText(Path.Combine(
        TestData.RepositoryRoot, "src", "Optimus.Infrastructure", "Hosting", "OptimusRuntime.cs"));

    /// <summary>
    /// Le lien de télémétrie ne se détruit qu'à la fermeture d'Optimus.
    ///
    /// Une seule occurrence, et dans <c>DisposeAsync</c> : tout le reste du cycle de vie passe par
    /// <c>TelemetryLink.ApplyAsync</c>, qui sait s'arrêter et repartir sans qu'on jette l'objet.
    /// </summary>
    [Fact]
    public void Le_lien_de_telemetrie_ne_se_detruit_qu_a_la_fermeture()
    {
        string[] lines = Source.Split('\n');

        int[] disposals = lines
            .Select((line, index) => (line, index))
            .Where(entry => entry.line.Contains("Telemetry.DisposeAsync", StringComparison.Ordinal))
            .Select(entry => entry.index)
            .ToArray();

        Assert.Single(disposals);

        // La methode englobante : on remonte jusqu'a la premiere signature au-dessus.
        string owner = lines
            .Take(disposals[0])
            .Reverse()
            .First(line => line.StartsWith("    public ", StringComparison.Ordinal)
                           || line.StartsWith("    private ", StringComparison.Ordinal));

        Assert.Contains("DisposeAsync", owner, StringComparison.Ordinal);
    }

    /// <summary>
    /// Appliquer les réglages de télémétrie ne doit jamais faire tomber Optimus.
    ///
    /// C'est ce que la documentation de la méthode promet, et c'est la promesse de l'optionalité
    /// tout entière : une télémétrie facultative qui empêche le démarrage est une contradiction.
    /// L'enveloppe est donc exigée ici, faute de pouvoir l'éprouver autrement.
    /// </summary>
    [Fact]
    public void Appliquer_la_telemetrie_rattrape_ses_propres_pannes()
    {
        string source = Source;
        int start = source.IndexOf("public async Task ApplyTelemetrySettingsAsync", StringComparison.Ordinal);

        Assert.True(start > 0, "ApplyTelemetrySettingsAsync est introuvable.");

        // Le corps s'arrete a la signature suivante : assez pour voir si le catch est dedans.
        int next = source.IndexOf("\n    public ", start + 1, StringComparison.Ordinal);
        string body = next > 0 ? source[start..next] : source[start..];

        Assert.Contains("catch (Exception", body, StringComparison.Ordinal);
        Assert.Contains("DiagnosticLog.Warn", body, StringComparison.Ordinal);
    }

    /// <summary>
    /// Toute commande passe par le verrou, et l'arrêt d'urgence le coupe.
    ///
    /// La voix avait sa propre protection ; la tablette, le Stream Deck et l'écran n'en avaient
    /// aucune (2026-12-30). Un quatrième chemin ajouté sans le verrou les remélangerait.
    /// </summary>
    [Fact]
    public void Aucune_commande_n_evite_le_verrou()
    {
        string flat = string.Concat(Source.Where(c => !char.IsWhiteSpace(c)));

        int sends = flat.Split("_executor.Execute").Length - 1;
        int gated = flat.Split("InTurnAsync(token=>_executor.Execute").Length - 1;

        Assert.True(sends >= 3, $"{sends} envois trouvés : cet essai ne regarde plus au bon endroit.");
        Assert.Equal(sends, gated);
        Assert.Contains("KillSwitch=engaged;if(engaged){_gate.Interrupt();}", flat, StringComparison.Ordinal);
    }
}
