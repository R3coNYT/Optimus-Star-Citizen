using Optimus.Core.Game;
using Optimus.Infrastructure.Game;

namespace Optimus.Infrastructure.Tests;

/// <summary>
/// Le superviseur du lien et le coffre de la phrase de passe.
///
/// Ces essais tournent <b>sans jeu lancé</b>, et c'est précisément la situation à éprouver : neuf
/// fois sur dix, Star Citizen n'est pas là. Un lien qui jetterait, bloquerait ou mentirait dans ce
/// cas-là coûterait plus cher que l'absence de télémétrie.
/// </summary>
public sealed class TelemetryLinkTests : IDisposable
{
    private readonly string _directory;

    public TelemetryLinkTests()
    {
        _directory = Path.Combine(Path.GetTempPath(), $"optimus-telemetry-{Guid.NewGuid():N}");
        Directory.CreateDirectory(_directory);
    }

    private string Vault => Path.Combine(_directory, "passphrase.dat");

    // --------------------------------------------------------------- le lien

    /// <summary>
    /// Le défaut : éteint, et muet sur tout. Rien ne tourne, rien n'attend, rien n'essaie.
    /// </summary>
    [Fact]
    public async Task Eteint_le_lien_ne_sait_rien()
    {
        await using TelemetryLink link = new();

        await link.ApplyAsync(TelemetrySettings.Disabled, "peu importe");

        Assert.Equal(TelemetryPhase.Off, link.Phase);
        Assert.False(link.IsLive);
        Assert.Null(link.Observe("ship.lights.toggle"));
        Assert.Same(ShipSnapshot.Nothing, link.Snapshot);
    }

    /// <summary>
    /// Demandé sans phrase de passe, le lien le dit au lieu d'essayer : une tentative sans secret
    /// ne peut que se faire refuser, et le .proto prévient qu'une rafale de refus fait ensuite
    /// rejeter jusqu'à la bonne phrase.
    /// </summary>
    [Fact]
    public async Task Sans_phrase_de_passe_le_lien_n_essaie_meme_pas()
    {
        await using TelemetryLink link = new();

        await link.ApplyAsync(new TelemetrySettings(Enabled: true), passphrase: null);

        Assert.Equal(TelemetryPhase.Unconfigured, link.Phase);
        Assert.False(link.IsLive);
        Assert.Null(link.Observe("ship.lights.toggle"));
    }

    [Fact]
    public async Task Une_phrase_de_passe_blanche_vaut_une_absence()
    {
        await using TelemetryLink link = new();

        await link.ApplyAsync(new TelemetrySettings(Enabled: true), "   ");

        Assert.Equal(TelemetryPhase.Unconfigured, link.Phase);
    }

    /// <summary>
    /// <b>L'essai central.</b> Jeu fermé, lien demandé : le superviseur doit attendre sans jeter
    /// et sans rien prétendre savoir du vaisseau. On vise un port improbable pour être certain
    /// que rien n'écoute, même sur une machine où le jeu tournerait.
    /// </summary>
    [Fact]
    public async Task Jeu_ferme_le_lien_attend_sans_jeter()
    {
        await using TelemetryLink link = new();

        await link.ApplyAsync(new TelemetrySettings(Enabled: true, Port: 59_433), "phrase");

        // La poignee de main echoue, puis la boucle se met en attente. On lui laisse le temps
        // d'echouer plutot que de supposer un delai.
        await WaitFor(() => link.Phase == TelemetryPhase.Waiting);

        Assert.Equal(TelemetryPhase.Waiting, link.Phase);
        Assert.False(link.IsLive);
        Assert.Null(link.Observe("ship.lights.toggle"));
        Assert.Same(ShipSnapshot.Nothing, link.Snapshot);
    }

    /// <summary>
    /// Décocher la case en plein vol doit arrêter le lien proprement et sans attendre la fin
    /// d'une temporisation de cinq secondes.
    /// </summary>
    [Fact]
    public async Task Le_lien_s_arrete_a_la_demande()
    {
        await using TelemetryLink link = new();

        await link.ApplyAsync(new TelemetrySettings(Enabled: true, Port: 59_434), "phrase");
        await link.StopAsync();

        Assert.Equal(TelemetryPhase.Off, link.Phase);
        Assert.Null(link.Observe("ship.lights.toggle"));
    }

    /// <summary>Appliquer deux fois de suite ne doit pas laisser deux boucles derrière soi.</summary>
    [Fact]
    public async Task Appliquer_deux_fois_reste_sans_effet_de_bord()
    {
        await using TelemetryLink link = new();

        await link.ApplyAsync(new TelemetrySettings(Enabled: true, Port: 59_435), "une");
        await link.ApplyAsync(new TelemetrySettings(Enabled: true, Port: 59_436), "deux");
        await link.ApplyAsync(TelemetrySettings.Disabled, null);

        Assert.Equal(TelemetryPhase.Off, link.Phase);
    }

    // ------------------------------------------------- vivant, puis plus du tout

    /// <summary>Vivant, le lien rend ce que le jeu rapporte.</summary>
    [Fact]
    public async Task Vivant_le_lien_rend_ce_que_le_jeu_rapporte()
    {
        await using TelemetryLink link = new();

        link.Publish(new ShipSnapshot(
            VehicleName: "RSI Aurora MR", InGame: true, InVehicle: true, LightsOn: true));

        Assert.True(link.IsLive);
        Assert.Equal(TelemetryPhase.Live, link.Phase);
        Assert.True(link.Observe("ship.lights.toggle"));
        Assert.Equal("RSI Aurora MR", link.Snapshot.VehicleName);
    }

    /// <summary>
    /// <b>La promesse centrale.</b> Le lien a été vivant, puis s'arrête : l'état du vaisseau doit
    /// être oublié sur-le-champ. Un instantané périmé servi comme s'il était frais serait pire
    /// que pas de télémétrie du tout — Optimus affirmerait avec aplomb l'état d'un vaisseau qu'il
    /// ne regarde plus.
    /// </summary>
    [Fact]
    public async Task Un_lien_arrete_oublie_le_vaisseau()
    {
        await using TelemetryLink link = new();

        link.Publish(new ShipSnapshot(InGame: true, InVehicle: true, LightsOn: true));
        Assert.True(link.Observe("ship.lights.toggle"));

        await link.StopAsync();

        Assert.False(link.IsLive);
        Assert.Null(link.Observe("ship.lights.toggle"));
        Assert.Same(ShipSnapshot.Nothing, link.Snapshot);
    }

    /// <summary>Décocher la case en plein vol oublie le vaisseau tout autant.</summary>
    [Fact]
    public async Task Decocher_la_case_oublie_le_vaisseau()
    {
        await using TelemetryLink link = new();

        link.Publish(new ShipSnapshot(InGame: true, InVehicle: true, Powerplants: true));
        Assert.True(link.Observe("ship.power.toggle"));

        await link.ApplyAsync(TelemetrySettings.Disabled, "phrase");

        Assert.Equal(TelemetryPhase.Off, link.Phase);
        Assert.Null(link.Observe("ship.power.toggle"));
        Assert.Same(ShipSnapshot.Nothing, link.Snapshot);
    }

    /// <summary>
    /// Retirer la phrase de passe d'un lien vivant l'éteint aussi : le pilote qui vide le champ
    /// ne doit pas rester avec un vaisseau lu par une phrase qu'il vient d'effacer.
    /// </summary>
    [Fact]
    public async Task Retirer_la_phrase_de_passe_oublie_le_vaisseau()
    {
        await using TelemetryLink link = new();

        link.Publish(new ShipSnapshot(InGame: true, InVehicle: true, LightsOn: true));

        await link.ApplyAsync(new TelemetrySettings(Enabled: true), passphrase: null);

        Assert.Equal(TelemetryPhase.Unconfigured, link.Phase);
        Assert.Null(link.Observe("ship.lights.toggle"));
    }

    /// <summary>
    /// Vingt trames identiques par seconde ne doivent produire qu'une notification : l'interface
    /// n'a rien à redessiner tant que rien ne change.
    /// </summary>
    [Fact]
    public async Task Une_trame_identique_ne_signale_rien()
    {
        await using TelemetryLink link = new();

        ShipSnapshot ship = new(InGame: true, InVehicle: true, LightsOn: true);

        Assert.True(link.Publish(ship));
        Assert.False(link.Publish(ship with { }));
        Assert.True(link.Publish(ship with { LightsOn = false }));
    }

    /// <summary>
    /// Deux changements coup sur coup : le second tombe sous la cadence, et était perdu. L'écran
    /// gardait alors un feu allumé jusqu'au changement suivant, qui pouvait ne jamais venir.
    /// </summary>
    [Fact]
    public async Task Un_changement_trop_rapproche_est_signale_en_retard_mais_signale()
    {
        await using TelemetryLink link = new();

        int notified = 0;
        link.Changed += (_, _) => notified++;

        ShipSnapshot ship = new(InGame: true, InVehicle: true, LightsOn: true);

        link.Receive(ship);
        link.Receive(ship with { LightsOn = false });
        Assert.Equal(1, notified);

        // Le jeu continue d'envoyer la meme trame, vingt fois par seconde.
        await Task.Delay(300);
        link.Receive(ship with { LightsOn = false });
        Assert.Equal(2, notified);

        await Task.Delay(300);
        link.Receive(ship with { LightsOn = false });
        Assert.Equal(2, notified);
    }

    /// <summary>Au menu, l'instantané est vide : le lien vient pourtant de s'établir.</summary>
    [Fact]
    public async Task Devenir_vivant_se_signale_meme_sans_vaisseau()
    {
        await using TelemetryLink link = new();

        Assert.True(link.Publish(ShipSnapshot.Nothing));
        Assert.False(link.Publish(ShipSnapshot.Nothing));
    }

    // --------------------------------------------------------------- le coffre

    [Fact]
    public void Le_coffre_rend_ce_qu_on_y_met()
    {
        TelemetryVault.Save("phrase-de-passe-du-jeu", Vault);

        Assert.Equal("phrase-de-passe-du-jeu", TelemetryVault.Load(Vault));
    }

    [Fact]
    public void Un_coffre_absent_ne_rend_rien()
    {
        Assert.Null(TelemetryVault.Load(Vault));
    }

    /// <summary>
    /// Vider le champ dans l'interface doit effacer le fichier, pas y laisser un secret vide : le
    /// pilote qui retire sa phrase de passe veut qu'il n'en reste rien sur le disque.
    /// </summary>
    [Fact]
    public void Vider_la_phrase_efface_le_fichier()
    {
        TelemetryVault.Save("quelque-chose", Vault);
        Assert.True(File.Exists(Vault));

        TelemetryVault.Save("", Vault);

        Assert.False(File.Exists(Vault));
        Assert.Null(TelemetryVault.Load(Vault));
    }

    [Fact]
    public void Le_coffre_ignore_les_espaces_autour()
    {
        TelemetryVault.Save("  phrase  ", Vault);

        Assert.Equal("phrase", TelemetryVault.Load(Vault));
    }

    /// <summary>
    /// <b>La phrase de passe ne doit jamais traîner en clair</b> — c'est la même exigence que pour
    /// les jetons de l'API (D68), pour la même raison : <c>%APPDATA%\Optimus</c> part sur clé USB.
    /// </summary>
    [Fact]
    public void La_phrase_n_apparait_pas_en_clair_sur_le_disque()
    {
        const string secret = "phrase-tres-reconnaissable-42";

        TelemetryVault.Save(secret, Vault);

        byte[] raw = File.ReadAllBytes(Vault);
        string asText = System.Text.Encoding.UTF8.GetString(raw);

        Assert.DoesNotContain(secret, asText, StringComparison.Ordinal);
        Assert.DoesNotContain(secret, Convert.ToBase64String(raw), StringComparison.Ordinal);
    }

    /// <summary>Un fichier illisible n'est pas une panne : il n'y a simplement pas de phrase.</summary>
    [Fact]
    public void Un_coffre_illisible_ne_fait_pas_tomber_Optimus()
    {
        Directory.CreateDirectory(Path.GetDirectoryName(Vault)!);
        File.WriteAllBytes(Vault, [0x00, 0x01, 0x02, 0x03, 0x04]);

        Assert.Null(TelemetryVault.Load(Vault));
    }

    /// <summary>
    /// Attend qu'une condition se réalise, plutôt que de parier sur un délai : une machine
    /// chargée mettrait un essai minuté en échec sans qu'aucun code ne soit en cause.
    /// </summary>
    private static async Task WaitFor(Func<bool> condition, int seconds = 15)
    {
        DateTime limit = DateTime.UtcNow.AddSeconds(seconds);

        while (DateTime.UtcNow < limit && !condition())
        {
            await Task.Delay(50);
        }
    }

    public void Dispose()
    {
        try
        {
            Directory.Delete(_directory, recursive: true);
        }
        catch (IOException)
        {
            // Un repertoire temporaire qui resiste n'est pas l'objet de ces essais.
        }
    }
}
