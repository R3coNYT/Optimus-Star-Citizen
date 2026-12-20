using Optimus.Core.Diagnostics;

namespace Optimus.Infrastructure.Game;

/// <summary>
/// La phrase de passe de la télémétrie, sur disque.
///
/// <b>Chiffrée par DPAPI, pour la raison exacte des jetons de l'API</b> (D68) : le pilote copie
/// <c>%APPDATA%\Optimus</c> d'une machine à l'autre, et <c>data/profiles/default.json</c> part sur
/// clé USB avec ses touches et ses macros (D49). Une phrase de passe posée dans ce fichier
/// voyagerait avec lui. Chiffrée au compte Windows courant, le fichier copié ailleurs ne vaut rien.
///
/// Ce qu'elle protège est modeste, et autant le dire : elle n'ouvre qu'un flux en lecture sur la
/// boucle locale de la machine où tourne le jeu. Mais elle ouvre aussi
/// <c>TriggerGameAction</c> — de quoi agir dans le vaisseau — et le jeu la régénère à la demande.
/// Un secret qui se change en deux clics et qui donne prise sur une partie en cours mérite le même
/// soin qu'un jeton d'API, pas moins.
/// </summary>
public static class TelemetryVault
{
    /// <summary>Emplacement du fichier.</summary>
    public static string DefaultPath(string? root = null) =>
        Path.Combine(
            root ?? Path.Combine(
                Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Optimus"),
            "telemetry",
            "passphrase.dat");

    /// <summary>
    /// Lit la phrase de passe, ou <c>null</c>.
    ///
    /// Un fichier illisible — venu d'une autre machine, tronqué — n'est pas une panne : il n'y a
    /// pas de phrase de passe, le pilote la ressaisira. Refuser de démarrer pour un réglage
    /// facultatif serait hors de proportion.
    /// </summary>
    public static string? Load(string? path = null)
    {
        string file = path ?? DefaultPath();

        if (!File.Exists(file))
        {
            return null;
        }

        try
        {
            string passphrase = System.Text.Encoding.UTF8.GetString(
                Unprotect(File.ReadAllBytes(file)));

            return string.IsNullOrWhiteSpace(passphrase) ? null : passphrase;
        }
        catch (Exception exception)
        {
            DiagnosticLog.Warn(
                "telemetry passphrase unreadable",
                $"{Path.GetFileName(file)} : {exception.Message}");

            return null;
        }
    }

    /// <summary>
    /// Écrit la phrase de passe, chiffrée. Une valeur vide efface le fichier plutôt que d'y
    /// laisser un secret vide : le pilote qui vide le champ veut qu'il n'en reste rien.
    /// </summary>
    public static void Save(string? passphrase, string? path = null)
    {
        string file = path ?? DefaultPath();

        if (string.IsNullOrWhiteSpace(passphrase))
        {
            Clear(file);
            return;
        }

        string? directory = Path.GetDirectoryName(file);

        if (!string.IsNullOrEmpty(directory))
        {
            Directory.CreateDirectory(directory);
        }

        File.WriteAllBytes(
            file,
            Protect(System.Text.Encoding.UTF8.GetBytes(passphrase.Trim())));
    }

    /// <summary>Efface la phrase de passe. Sans effet si elle n'existe pas.</summary>
    public static void Clear(string? path = null)
    {
        string file = path ?? DefaultPath();

        if (File.Exists(file))
        {
            File.Delete(file);
        }
    }

    // ------------------------------------------------------------------------------ DPAPI

    /// <summary>
    /// Entropie propre à cet usage, pour qu'un fichier chiffré par une autre partie d'Optimus
    /// — les jetons de l'API — ne se déchiffre pas ici par accident.
    /// </summary>
    private static readonly byte[] Entropy = "Optimus.Telemetry.Passphrase.v1"u8.ToArray();

    private static byte[] Protect(byte[] plain) =>
        OperatingSystem.IsWindows()
            ? System.Security.Cryptography.ProtectedData.Protect(
                plain, Entropy, System.Security.Cryptography.DataProtectionScope.CurrentUser)
            : plain;

    private static byte[] Unprotect(byte[] cipher) =>
        OperatingSystem.IsWindows()
            ? System.Security.Cryptography.ProtectedData.Unprotect(
                cipher, Entropy, System.Security.Cryptography.DataProtectionScope.CurrentUser)
            : cipher;
}
