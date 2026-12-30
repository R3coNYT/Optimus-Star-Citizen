using Optimus.Core.Domain.Commands;
using Optimus.Core.Game;
using Optimus.Core.Intent;
using Optimus.Core.Loading;
using Optimus.Core.Localization;

namespace Optimus.Core.Tests;

/// <summary>
/// Quand Optimus prend la parole de lui-même.
///
/// Une alerte manquée est grave, une alerte de trop l'est presque autant : le pilote finit par
/// tout couper. La moitié de ces essais vérifie donc qu'Optimus se tait.
/// </summary>
public sealed class ShipWatchTests
{
    private static readonly DateTimeOffset Start = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

    private static readonly ShipSnapshot Flying = new(
        VehicleName: "Gladius", InGame: true, InVehicle: true,
        Powerplants: true, ShieldGenerators: true, MasterMode: ShipMasterMode.Scm,
        Health: 1f, ShieldLevel: 1f, HydrogenFuel: 1f, QuantumFuel: 1f, Oxygen: 1f);

    private readonly ShipWatch _watch = new();
    private DateTimeOffset _now = Start;

    /// <summary>Montre un état, deux minutes après le précédent : hors de tout délai de répétition.</summary>
    private ShipAlarm See(ShipSnapshot ship, double seconds = 120)
    {
        _now += TimeSpan.FromSeconds(seconds);
        return _watch.See(ship, _now).Aggregate(ShipAlarm.None, (all, call) => all | call.Alarm);
    }

    private static readonly ShipSnapshot Missile = Flying with { Alerts = new ShipAlerts(Missile: ShipAlert.Major) };

    [Fact]
    public void Un_vaisseau_en_forme_ne_dit_rien()
    {
        Assert.Equal(ShipAlarm.None, See(Flying));
        Assert.Equal(ShipAlarm.None, See(ShipSnapshot.Nothing));
        Assert.Equal(ShipAlarm.None, See(Flying with { Health = 0.5f, ShieldLevel = 0.3f, QuantumFuel = 0.4f }));
    }

    [Fact]
    public void Chaque_danger_a_son_alerte()
    {
        See(Flying);

        Assert.Equal(ShipAlarm.Missile, See(Missile));
        Assert.Equal(ShipAlarm.Shields, See(Flying with { ShieldLevel = 0f }));
        Assert.Equal(ShipAlarm.Hull, See(Flying with { Health = 0.29f }));
        Assert.Equal(ShipAlarm.Oxygen, See(Flying with { Oxygen = 0.49f }));
        Assert.Equal(ShipAlarm.Hydrogen, See(Flying with { HydrogenFuel = 0.2f }));
        Assert.Equal(ShipAlarm.Quantum, See(Flying with { QuantumFuel = 0.2f }));
    }

    [Fact]
    public void Une_alerte_se_dit_une_fois_tant_que_le_danger_dure()
    {
        See(Flying);

        Assert.Equal(ShipAlarm.Missile, See(Missile));
        Assert.Equal(ShipAlarm.None, See(Missile));

        Assert.Equal(ShipAlarm.Hull, See(Flying with { Health = 0.25f }));
        Assert.Equal(ShipAlarm.None, See(Flying with { Health = 0.2f }));

        // Une valeur qui frémit autour du seuil ne compte pas pour une guérison.
        Assert.Equal(ShipAlarm.None, See(Flying with { Health = 0.32f }));
        Assert.Equal(ShipAlarm.None, See(Flying with { Health = 0.28f }));
    }

    [Fact]
    public void Un_danger_revenu_apres_guerison_se_redit()
    {
        See(Flying);
        See(Missile);
        See(Flying with { ShieldLevel = 0f });
        See(Flying);

        Assert.Equal(ShipAlarm.Missile, See(Missile));
        Assert.Equal(ShipAlarm.Shields, See(Flying with { ShieldLevel = 0f }));
    }

    /// <summary>Un voyant qui clignote vite ne doit pas transformer Optimus en sirène.</summary>
    [Fact]
    public void Un_voyant_qui_clignote_ne_se_repete_pas()
    {
        See(Flying);

        Assert.Equal(ShipAlarm.Missile, See(Missile));
        See(Flying, 0.3);
        Assert.Equal(ShipAlarm.None, See(Missile, 0.3));
        See(Flying, 0.3);
        Assert.Equal(ShipAlarm.Missile, See(Missile, 10));
    }

    /// <summary>
    /// En navigation, le jeu coupe les boucliers de lui-même. Les annoncer « à terre » à chaque
    /// saut serait la fausse alerte qui fait tout couper.
    /// </summary>
    [Fact]
    public void Des_boucliers_coupes_ne_sont_pas_des_boucliers_perdus()
    {
        ShipSnapshot down = Flying with { ShieldLevel = 0f };

        foreach (ShipSnapshot off in (ShipSnapshot[])[
            down with { MasterMode = ShipMasterMode.Navigation },
            down with { MasterModeSpooled = false },
            down with { QuantumActive = true },
            down with { ShieldGenerators = false },
            down with { Powerplants = false }])
        {
            See(Flying);
            Assert.Equal(ShipAlarm.None, See(off));

            // Rallumés, ils repartent de zéro : ce n'est toujours pas une perte.
            Assert.Equal(ShipAlarm.None, See(down));
        }

        See(Flying);
        Assert.Equal(ShipAlarm.Shields, See(down));
    }

    [Fact]
    public void Monter_dans_un_vaisseau_aux_boucliers_vides_n_alerte_pas()
    {
        Assert.Equal(ShipAlarm.None, See(Flying with { ShieldLevel = 0f }));

        See(Flying);
        Assert.Equal(ShipAlarm.None, See(Flying with { VehicleName = "Aurora", ShieldLevel = 0f }));
    }

    /// <summary>Un réservoir presque vide, lui, intéresse le pilote dès qu'il s'assoit.</summary>
    [Fact]
    public void Monter_dans_un_vaisseau_presque_a_sec_se_dit()
    {
        See(Flying with { QuantumFuel = 0.1f });

        Assert.Equal(ShipAlarm.Quantum, See(Flying with { VehicleName = "Aurora", QuantumFuel = 0.1f }));
        Assert.Equal(ShipAlarm.None, See(ShipSnapshot.Nothing with { InGame = true, Oxygen = 1f }));
        Assert.Equal(ShipAlarm.None, See(Flying with { VehicleName = "Aurora", QuantumFuel = 0.1f }));
    }

    /// <summary>Le jeu rend zéro pour un véhicule sans réservoir, et pour un pilote mort.</summary>
    [Fact]
    public void Zero_tout_rond_veut_dire_inconnu()
    {
        Assert.Equal(ShipAlarm.None, See(Flying with { HydrogenFuel = 0f, QuantumFuel = 0f, Oxygen = 0f, Health = 0f }));
        Assert.Equal(ShipAlarm.None, See(new ShipSnapshot(InGame: true, InVehicle: true)));
    }

    [Fact]
    public void L_oxygene_se_surveille_aussi_a_pied()
    {
        ShipSnapshot walking = ShipSnapshot.Nothing with { InGame = true, Oxygen = 0.4f };

        Assert.Equal(ShipAlarm.Oxygen, See(walking));
        Assert.Equal(ShipAlarm.None, See(Flying with { Oxygen = 0.4f }));
    }

    [Fact]
    public void Le_plus_urgent_passe_devant()
    {
        See(Flying);

        Assert.Equal(
            [new(ShipAlarm.Missile), new(ShipAlarm.Shields), new(ShipAlarm.Hull, 12), new(ShipAlarm.Quantum, 9)],
            _watch.See(Missile with { ShieldLevel = 0f, Health = 0.12f, QuantumFuel = 0.09f }, _now.AddSeconds(1)));
    }

    // ------------------------------------------------------------------ ce qui se prononce

    public static TheoryData<string> Languages => new() { "fr-FR", "en-US" };

    /// <summary>
    /// <b>Une alerte ne déclenche jamais une action.</b> La licence de CIG l'interdit, et le micro
    /// entend les haut-parleurs : aucune phrase ne doit donc ressembler à une commande.
    /// </summary>
    [Theory]
    [MemberData(nameof(Languages))]
    public void Aucune_alerte_ne_peut_passer_pour_un_ordre(string language)
    {
        string file = Language.Resolve(language) == Language.English
            ? "starcitizen.core.en.json" : "starcitizen.core.json";
        CommandCatalog catalog = JsonCatalogLoader
            .LoadCatalog(Path.Combine(TestData.RepositoryRoot, "data", "commands", file)).Value;
        FastIntentMatcher matcher = new(catalog);

        foreach (ShipAlarm alarm in Enum.GetValues<ShipAlarm>().Where(a => a != ShipAlarm.None))
        {
            string said = GeneratedPhrases.ForAlarm(new ShipCall(alarm, 12), language);

            Assert.DoesNotContain("optimus", said, StringComparison.OrdinalIgnoreCase);
            Assert.InRange(said.Split(' ').Length, 1, 6);

            IntentResolution heard = matcher.Resolve(said);
            Assert.True(
                (heard.Best?.Score ?? 0) < FastIntentMatcher.ConfirmThreshold,
                $"« {said} » ressemble à {heard.Best}");
        }
    }
}

/// <summary>L'ordre dans lequel les alertes se disent.</summary>
public sealed class AlertAnnouncerTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    private readonly Clock _clock = new();
    private readonly List<ShipAlarm> _said = [];
    private readonly Queue<TaskCompletionSource> _talking = new();

    private AlertAnnouncer Announcer() => new(call =>
    {
        _said.Add(call.Alarm);
        TaskCompletionSource speech = new();
        _talking.Enqueue(speech);
        return speech.Task;
    }, _clock);

    /// <summary>Attend que la n-ième alerte se dise, puis fait taire la voix.</summary>
    private async Task Finish(int nth, Exception? failure = null)
    {
        for (int i = 0; i < 200 && _said.Count < nth; i++)
        {
            await Task.Delay(10);
        }

        Assert.Equal(nth, _said.Count);

        if (failure is null)
        {
            _talking.Dequeue().SetResult();
        }
        else
        {
            _talking.Dequeue().SetException(failure);
        }
    }

    [Fact]
    public async Task Une_seule_a_la_fois_et_la_plus_urgente_d_abord()
    {
        AlertAnnouncer announcer = Announcer();

        Task done = announcer.Announce([new(ShipAlarm.Hull, 20)]);
        _ = announcer.Announce([new(ShipAlarm.Quantum, 10)]);
        _ = announcer.Announce([new(ShipAlarm.Missile)]);

        await Finish(1);
        await Finish(2);
        await Finish(3);
        await done.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal([ShipAlarm.Hull, ShipAlarm.Missile, ShipAlarm.Quantum], _said);
    }

    /// <summary>« Missile ! » dix secondes après, c'est un mensonge.</summary>
    [Fact]
    public async Task Une_alerte_qui_a_trop_attendu_se_tait()
    {
        AlertAnnouncer announcer = Announcer();

        Task done = announcer.Announce([new(ShipAlarm.Hull, 20)]);
        _ = announcer.Announce([new(ShipAlarm.Missile)]);
        _clock.Now += TimeSpan.FromSeconds(10);
        await Finish(1);
        await done.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal([ShipAlarm.Hull], _said);
    }

    [Fact]
    public async Task Une_voix_en_panne_n_empeche_pas_la_suivante()
    {
        AlertAnnouncer announcer = Announcer();

        Task done = announcer.Announce([new(ShipAlarm.Hull, 20), new(ShipAlarm.Quantum, 10)]);
        await Finish(1, new InvalidOperationException("muet"));
        await Finish(2);
        await done.WaitAsync(TimeSpan.FromSeconds(5));

        Assert.Equal([ShipAlarm.Hull, ShipAlarm.Quantum], _said);
    }
}
