using Optimus.Core.Domain.Commands;
using Optimus.Core.Game;
using Optimus.Core.Intent;
using Optimus.Core.Loading;
using Optimus.Core.Localization;
using Optimus.Core.Speech;

namespace Optimus.Core.Tests;

/// <summary>
/// Les questions posées à voix haute. Une seule exigence : Optimus dit ce que le jeu a dit, ou dit
/// qu'il ne sait pas. Un chiffre inventé avec assurance vaut moins que le silence.
/// </summary>
public sealed class ShipAnswersTests
{
    private const string Fuel = "ship.ask.fuel";
    private const string Arrival = "ship.ask.arrival";
    private const string Location = "ship.ask.location";
    private const string Contract = "ship.ask.contract";
    private const string Status = "system.status";

    private static readonly DateTimeOffset Now = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

    private static readonly ShipSnapshot Flying = new(
        VehicleName: "Titan", InGame: true, InVehicle: true, Health: 0.98f, ShieldLevel: 0.6f,
        HydrogenFuel: 0.7f, QuantumFuel: 0.25f, Location: "Stanton › Hurston › Lorville", Oxygen: 1f);

    private static string? Ask(string question, ShipSnapshot ship, string language = "fr-FR") =>
        ShipAnswers.To(question, ship, enabled: true, live: true, Now, language);

    [Fact]
    public void Le_carburant()
    {
        Assert.Equal("Hydrogène à 70 %, réserve de saut à 25 %.", Ask(Fuel, Flying));
        Assert.Equal("Hydrogen at 70%, jump fuel at 25%.", Ask(Fuel, Flying, "en-US"));
        Assert.Equal("Hydrogène à 70 %.", Ask(Fuel, Flying with { QuantumFuel = null }));
        Assert.Equal("Vous n'êtes pas dans un vaisseau.", Ask(Fuel, ShipSnapshot.Nothing with { InGame = true }));
    }

    /// <summary>Le jeu rend zéro pour un véhicule sans réservoir : ce n'est pas une panne sèche.</summary>
    [Fact]
    public void Un_vehicule_sans_reservoir_ne_dit_pas_zero()
    {
        ShipSnapshot rover = Flying with { Shape = ShipShape.Ground, HydrogenFuel = 0f, QuantumFuel = null };

        Assert.Equal("Le jeu ne donne pas le carburant de ce véhicule.", Ask(Fuel, rover));
        Assert.Equal("Hydrogène à 0 %.", Ask(Fuel, rover with { Shape = ShipShape.Fighter }));
    }

    [Theory]
    [InlineData(1, "Arrivée dans 1 seconde : Port Tressler.")]
    [InlineData(45, "Arrivée dans 45 secondes : Port Tressler.")]
    [InlineData(60, "Arrivée dans 1 minute : Port Tressler.")]
    [InlineData(135, "Arrivée dans 2 minutes et 15 secondes : Port Tressler.")]
    [InlineData(1230, "Arrivée dans 21 minutes : Port Tressler.")]
    [InlineData(3599, "Arrivée dans 1 heure : Port Tressler.")]
    [InlineData(4320, "Arrivée dans 1 heure et 12 minutes : Port Tressler.")]
    public void L_arrivee(int eta, string expected) => Assert.Equal(expected, Ask(Arrival, Flying with
    {
        QuantumActive = true, QuantumEta = eta, QuantumDestination = "Port Tressler",
    }));

    [Fact]
    public void Sans_heure_d_arrivee_on_le_dit()
    {
        ShipSnapshot aligning = Flying with { QuantumActive = true, QuantumDestination = "Port Tressler" };

        Assert.Equal("Aucun saut en cours.", Ask(Arrival, Flying));
        Assert.Equal("Pas encore partis. Destination : Port Tressler.", Ask(Arrival, aligning));
        Assert.Equal("Le jeu ne donne pas l'heure d'arrivée.", Ask(Arrival, aligning with { QuantumDestination = null }));
        Assert.Equal("Arrivée dans 45 secondes.", Ask(Arrival, aligning with { QuantumDestination = null, QuantumEta = 45 }));
        Assert.Equal("Arriving in 2 minutes and 1 second.", Ask(Arrival, aligning with { QuantumDestination = null, QuantumEta = 121 }, "en-US"));
    }

    [Fact]
    public void La_position_va_du_plus_proche_au_plus_loin()
    {
        Assert.Equal("Position : Lorville, Hurston, Stanton.", Ask(Location, Flying));
        Assert.Equal("Position : Stanton.", Ask(Location, ShipSnapshot.Nothing with { InGame = true, Location = "Stanton" }));
        Assert.Equal("Le jeu ne donne pas notre position.", Ask(Location, Flying with { Location = null }));
    }

    [Fact]
    public void Le_contrat()
    {
        TrackedContract contract = new("Livraison express", "Deliver 3/5 boxes", 1, 4, Now.AddMinutes(12.5));

        Assert.Equal(
            "Contrat : Livraison express. Objectif : Deliver 3/5 boxes. 1 sur 4 terminé. Temps restant : 12 minutes.",
            Ask(Contract, Flying with { Contract = contract }));
        Assert.Equal("Contrat : Livraison express.",
            Ask(Contract, Flying with { Contract = new("Livraison express") }));
        Assert.Equal("Contrat : Livraison express. Le délai est dépassé.",
            Ask(Contract, Flying with { Contract = new("Livraison express", EndsAt: Now.AddSeconds(-3)) }));
        Assert.Equal("Aucun contrat suivi.", Ask(Contract, Flying));
        Assert.Equal("Le jeu n'a pas encore donné le détail du contrat.", Ask(Contract, Flying with { Contract = new() }));

        // Un objectif qui finit déjà par un point n'en gagne pas un second.
        Assert.Equal("Contrat : A. Objectif : Go.", Ask(Contract, Flying with { Contract = new("A.", "Go.") }));
    }

    [Fact]
    public void Le_rapport_ne_dit_que_des_mesures()
    {
        Assert.Equal("Coque à 98 %, protection à 60 %, hydrogène à 70 %, réserve de saut à 25 %.", Ask(Status, Flying));
        Assert.Equal("Coque à 98 %. Voyants d'alerte allumés : 2.", Ask(Status, new ShipSnapshot(
            InGame: true, InVehicle: true, Health: 0.98f,
            Alerts: new ShipAlerts(Radar: ShipAlert.Minor, Cooling: ShipAlert.Major))));
        Assert.Equal("Ce vaisseau ne donne aucun relevé.", Ask(Status, new ShipSnapshot(InGame: true, InVehicle: true)));
        Assert.Equal("Vous êtes à pied. Oxygène à 90 %.", Ask(Status, ShipSnapshot.Nothing with { InGame = true, Oxygen = 0.9f }));
        Assert.Equal("Vous êtes à pied.", Ask(Status, ShipSnapshot.Nothing with { InGame = true }));
    }

    [Fact]
    public void Sans_telemetrie_optimus_l_avoue()
    {
        foreach (string question in (string[])[Fuel, Arrival, Location, Contract])
        {
            Assert.Equal("Je ne peux pas le savoir : la télémétrie est éteinte.",
                ShipAnswers.To(question, ShipSnapshot.Nothing, enabled: false, live: false, Now, "fr-FR"));
            Assert.Equal("Je ne reçois rien du jeu.",
                ShipAnswers.To(question, ShipSnapshot.Nothing, enabled: true, live: false, Now, "fr-FR"));
            Assert.Equal("Vous n'êtes pas en jeu.", Ask(question, ShipSnapshot.Nothing));
        }

        // Le rapport existait avant la télémétrie : sans elle, il garde ses répliques.
        Assert.Null(ShipAnswers.To(Status, ShipSnapshot.Nothing, enabled: false, live: false, Now, "fr-FR"));
        Assert.Null(ShipAnswers.To(Status, ShipSnapshot.Nothing, enabled: true, live: false, Now, "fr-FR"));
        Assert.Null(Ask("ship.lights.toggle", Flying));
    }

    // ------------------------------------------------------------------ poser la question

    private static CommandCatalog Catalog(string language) => JsonCatalogLoader.LoadCatalog(Path.Combine(
        TestData.RepositoryRoot, "data", "commands",
        Language.Resolve(language) == Language.English ? "starcitizen.core.en.json" : "starcitizen.core.json")).Value;

    [Theory]
    [InlineData("fr-FR", "Optimus, combien de carburant ?", Fuel)]
    [InlineData("fr-FR", "Optimus, on arrive quand ?", Arrival)]
    [InlineData("fr-FR", "Optimus, où sommes-nous ?", Location)]
    [InlineData("fr-FR", "Optimus, c'est quoi mon contrat ?", Contract)]
    [InlineData("en-US", "Optimus, how much fuel is left?", Fuel)]
    [InlineData("en-US", "Optimus, when do we arrive?", Arrival)]
    [InlineData("en-US", "Optimus, where are we?", Location)]
    [InlineData("en-US", "Optimus, what is my contract?", Contract)]
    public void La_question_se_comprend(string language, string utterance, string expected)
    {
        IntentResolution heard = new FastIntentMatcher(Catalog(language)).Resolve(utterance, "Optimus");

        Assert.Equal((expected, IntentDecision.Execute), (heard.Best?.Command.Id, heard.Decision));
    }

    /// <summary>Une question n'appuie sur rien, et aucune de ses phrases ne ressemble à un ordre.</summary>
    [Theory]
    [InlineData("fr-FR")]
    [InlineData("en-US")]
    public void Une_question_ne_peut_rien_declencher(string language)
    {
        CommandCatalog catalog = Catalog(language);
        FastIntentMatcher matcher = new(catalog);
        CommandDefinition[] questions = catalog.Commands.Where(c => c.Id.StartsWith("ship.ask.", StringComparison.Ordinal)).ToArray();

        Assert.Equal(4, questions.Length);
        Assert.All(questions, q => Assert.True(q.IsPassive));

        foreach (string phrase in questions.SelectMany(q => q.VoicePhrases))
        {
            IntentResolution heard = matcher.Resolve(phrase);
            Assert.True(
                heard.Decision == IntentDecision.Execute && heard.Best!.Command.IsPassive
                && heard.Candidates.Where(c => !c.Command.IsPassive).All(c => c.Score < FastIntentMatcher.ConfirmThreshold),
                $"« {phrase} » : {string.Join(" | ", heard.Candidates.Take(3))}");
        }

        ShipSnapshot jump = Flying with { QuantumActive = true, QuantumEta = 45 };
        string?[] answers =
        [
            Ask(Fuel, Flying, language), Ask(Fuel, ShipSnapshot.Nothing with { InGame = true }, language),
            Ask(Fuel, Flying with { Shape = ShipShape.Ground, HydrogenFuel = 0f, QuantumFuel = null }, language),
            Ask(Arrival, Flying, language), Ask(Arrival, jump, language), Ask(Arrival, jump with { QuantumEta = null }, language),
            Ask(Location, Flying, language), Ask(Location, Flying with { Location = null }, language),
            Ask(Contract, Flying, language), Ask(Contract, Flying with { Contract = new() }, language),
            Ask(Status, Flying, language), Ask(Status, Flying with { Alerts = new ShipAlerts(ShipAlert.Major) }, language),
            Ask(Status, ShipSnapshot.Nothing with { InGame = true, Oxygen = 1f }, language),
            Ask(Fuel, ShipSnapshot.Nothing, language),
            ShipAnswers.To(Fuel, ShipSnapshot.Nothing, false, false, Now, language),
            ShipAnswers.To(Fuel, ShipSnapshot.Nothing, true, false, Now, language),
        ];

        foreach (string? answer in answers)
        {
            IntentCandidate? order = matcher.Resolve(answer!).Candidates.FirstOrDefault(c => !c.Command.IsPassive);
            Assert.True((order?.Score ?? 0) < FastIntentMatcher.ConfirmThreshold, $"« {answer} » ressemble à {order}");
        }
    }

    // ------------------------------------------------------------------ le micro qui s'entend

    /// <summary>
    /// Un nom de contrat ou de lieu vient du jeu : on ne peut pas en choisir les mots. Si le micro
    /// reprend « boucliers » dans la voix d'Optimus, ce n'est pas un ordre du pilote.
    /// </summary>
    [Fact]
    public void Ce_qu_optimus_vient_de_dire_n_est_pas_un_ordre()
    {
        EchoGuard echo = new();
        Assert.False(echo.IsEcho("boucliers", Now));

        echo.Speaking("Contrat : Livrer les Boucliers.");
        Assert.True(echo.IsEcho("boucliers", Now.AddSeconds(20)));
        Assert.True(echo.IsEcho("livrer les boucliers", Now));

        // Le pilote, lui, reste entendu : autre chose, ou le mot d'éveil.
        Assert.False(echo.IsEcho("leurres", Now));
        Assert.False(echo.IsEcho("Optimus, boucliers", Now));
        Assert.False(echo.IsEcho("bouclier", Now));
        Assert.False(echo.IsEcho("", Now));

        echo.Finished(Now.AddSeconds(30));
        Assert.True(echo.IsEcho("boucliers", Now.AddSeconds(31)));
        Assert.False(echo.IsEcho("boucliers", Now.AddSeconds(33)));
    }
}
