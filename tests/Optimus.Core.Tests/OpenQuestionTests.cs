using Optimus.Core.Domain.Commands;
using Optimus.Core.Domain.Profiles;
using Optimus.Core.Intent;
using Optimus.Core.Loading;
using Optimus.Core.Mining;
using Optimus.Core.Shop;

namespace Optimus.Core.Tests;

/// <summary>Les questions dont la fin est libre : « où acheter » et un article, « signature » et un nombre.</summary>
public sealed class OpenQuestionTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

    private static readonly CommandCatalog French = Load("starcitizen.core.json");
    private static readonly CommandCatalog English = Load("starcitizen.core.en.json");

    private static readonly MiningCatalog Mining =
        MiningCatalog.Load(Path.Combine(TestData.RepositoryRoot, "data", "mining", "signatures.json"));

    private static CommandCatalog Load(string file) =>
        JsonCatalogLoader.LoadCatalog(Path.Combine(TestData.RepositoryRoot, "data", "commands", file)).Value;

    // ------------------------------------------------------------------ comprendre la question

    [Theory]
    [InlineData("Optimus, où acheter un P4-AR ?", OpenQuestion.Buy, "P4-AR")]
    [InlineData("optimus ou est-ce que je peux acheter l'Arrowhead", OpenQuestion.Buy, "Arrowhead")]
    [InlineData("où acheter", OpenQuestion.Buy, "")]
    [InlineData("Où vendre de l'or", OpenQuestion.Sell, "or")]
    [InlineData("Optimus signature dix-sept mille deux cents", OpenQuestion.Mineral, "dix-sept mille deux cents")]
    [InlineData("Optimus, quel minerai pour 17 200 ?", OpenQuestion.Mineral, "17 200")]
    public void La_question_se_separe_de_ce_qu_elle_cherche(string utterance, string id, string subject) =>
        Assert.Equal((id, subject), Ask(French, utterance));

    [Theory]
    [InlineData("Optimus, where can I buy a P4-AR?", OpenQuestion.Buy, "P4-AR")]
    [InlineData("where can I sell some gold", OpenQuestion.Sell, "gold")]
    [InlineData("Optimus signature seventeen two hundred", OpenQuestion.Mineral, "seventeen two hundred")]
    public void En_anglais_aussi(string utterance, string id, string subject) =>
        Assert.Equal((id, subject), Ask(English, utterance));

    [Theory]
    [InlineData("Optimus, où est-ce qu'on est")]
    [InlineData("scanner")]
    [InlineData("mode minage")]
    [InlineData("")]
    [InlineData("Optimus")]
    public void Un_ordre_n_est_pas_une_question_ouverte(string utterance) =>
        Assert.Null(OpenQuestion.Parse(French, utterance, "Optimus"));

    /// <summary>Une question n'appuie sur aucune touche, et ne se confond avec aucun ordre.</summary>
    [Fact]
    public void Poser_la_question_ne_peut_rien_declencher()
    {
        foreach (CommandCatalog catalog in new[] { French, English })
        {
            FastIntentMatcher matcher = new(catalog);

            foreach (string id in new[] { OpenQuestion.Buy, OpenQuestion.Sell, OpenQuestion.Mineral })
            {
                Assert.True(catalog.TryGet(id, out CommandDefinition? question), id);
                Assert.True(question!.IsPassive);

                // Le delai entre deux ordres protege les touches : ici, il ferait taire la seconde question.
                Assert.Equal(0, question.CooldownMs);

                foreach (string phrase in question.VoicePhrases)
                {
                    IntentCandidate? order = matcher.Resolve(phrase).Candidates.FirstOrDefault(c => !c.Command.IsPassive);
                    Assert.True((order?.Score ?? 0) < FastIntentMatcher.ConfirmThreshold, $"« {phrase} » ressemble à {order}");
                }
            }
        }
    }

    private static (string, string)? Ask(CommandCatalog catalog, string utterance) =>
        OpenQuestion.Parse(catalog, utterance, "Optimus") is { } heard ? (heard.Question.Id, heard.Subject) : null;

    // ------------------------------------------------------------------ l'entendre

    [Fact]
    public void La_grammaire_attend_un_article_apres_la_question()
    {
        SpokenSubjects subjects = new(OpenQuestion.Buy, ["un"], ["P4-AR"]);
        VoiceGrammar always = VoiceGrammarBuilder.Build(French, "Optimus", new VoiceInputSettings(), [subjects]);
        VoiceSlot slot = Assert.Single(always.Slots);

        Assert.All(slot.Openers, o => Assert.StartsWith("Optimus ", o));
        Assert.Equal(OpenQuestion.Buy, always.Resolve("Optimus où acheter un P4-AR"));
        Assert.Null(always.Resolve("où acheter un P4-AR"));

        VoiceGrammar held = VoiceGrammarBuilder.Build(
            French, "Optimus", new VoiceInputSettings(ListeningMode.PushToTalk), [subjects]);
        Assert.Equal(OpenQuestion.Buy, held.Resolve("où acheter P4-AR"));
        Assert.Contains("où acheter", held.Slots[0].Openers);
    }

    [Fact]
    public void Sans_article_connu_la_grammaire_ne_change_pas() =>
        Assert.Empty(VoiceGrammarBuilder.Build(
            French, "Optimus", new VoiceInputSettings(), [new SpokenSubjects(OpenQuestion.Buy, [], [])]).Slots);

    /// <summary>
    /// « Optimus », puis une hésitation : faute de mieux, le moteur choisissait « Optimus feux » à
    /// 0,96 et basculait les phares (mesuré le 2026-12-30). Le nom seul a maintenant sa place, vide.
    /// </summary>
    [Fact]
    public void Le_nom_seul_s_entend_et_ne_commande_rien()
    {
        VoiceGrammar grammar = VoiceGrammarBuilder.Build(French, "Optimus", new VoiceInputSettings());

        Assert.Contains("Optimus", grammar.Alternatives);
        Assert.Null(grammar.Resolve("Optimus"));
    }

    // ------------------------------------------------------------------ la boutique

    private static ShopOffer Offer(long? buy, long? sell, string shop, int days = 1) =>
        new(buy, sell, shop, "Area 18, ArcCorp", "Stanton", Now.AddDays(-days));

    private static readonly ShopArticle Starred =
        new(ShopKind.Item, "Venture Jacket Red", "Clothing / Jackets", [Offer(300, null, "Casaba Outlet")]);

    private static readonly ShopCatalog Shop = new(
        [
            new(ShopKind.Item, "P4-AR \"Warhawk\" Rifle", "Personal Weapons", [Offer(9000, null, "CenterMass")]),
            new(ShopKind.Item, "P4-AR Rifle", "Personal Weapons",
                [Offer(4500, null, "CenterMass - Area 18"), Offer(4700, null, "Cubby Blast"), Offer(null, 900, "Rust")]),
            new(ShopKind.Item, "P4-AR Magazine (40 Cap)", "Personal Weapons / Attachments", [Offer(20, null, "CenterMass")]),
            new(ShopKind.Item, "Gallant Rifle Battery (45 Cap)", "Personal Weapons / Attachments", [Offer(20, null, "CenterMass")]),
            new(ShopKind.Item, "Morozov-SH Core Redshift", "Armor / Torso", [Offer(5000, null, "Cubby Blast", days: 45)]),
            new(ShopKind.Commodity, "Gold", "", [Offer(null, 6500, "TDD"), Offer(null, 6900, "Admin")]),
            new(ShopKind.Item, "Golden Medmon", "Miscellaneous", [Offer(3, null, "Bar")]),
            new(ShopKind.Vehicle, "Cutter", "", [Offer(750000, null, "New Deal")]),
            new(ShopKind.Rental, "Cutter", "", [Offer(9000, null, "Vantage Rentals")]),
            new(ShopKind.Vehicle, "Idris-P", "", []),
            new(ShopKind.Item, "'Dragon' IV Missile", "Vehicle Weapons / Missiles", [Offer(300, null, "CenterMass")]),
            new(ShopKind.Item, "Koa'e Radar", "Avionics / Radar",
                [new ShopOffer(300, null, "Guns - Checkmate", "Checkmate Station, Monox", "Pyro", Now)]),
            Starred,
        ], Now);

    [Theory]
    [InlineData("P4-AR", "P4-AR Rifle")]
    [InlineData("p4 ar", "P4-AR Rifle")]
    [InlineData("P4-AR Warhawk Rifle", "P4-AR \"Warhawk\" Rifle")]
    [InlineData("P4-AR magazine", "P4-AR Magazine (40 Cap)")]
    [InlineData("Morozov-SH Core", "Morozov-SH Core Redshift")]
    [InlineData("gold", "Gold")]
    [InlineData("Morosov-SH core", "Morozov-SH Core Redshift")]
    [InlineData("galant", "Gallant Rifle Battery (45 Cap)")]
    [InlineData("Banane plantain", null)]
    [InlineData("x", null)]
    [InlineData("", null)]
    public void Le_nom_entendu_mene_a_l_article(string heard, string? expected) =>
        Assert.Equal(expected, ShopVoice.Find(Shop, heard)?.Name);

    [Fact]
    public void Un_vaisseau_s_achete_et_ne_se_confond_pas_avec_sa_location() =>
        Assert.Equal(ShopKind.Vehicle, ShopVoice.Find(Shop, "Cutter")!.Kind);

    [Fact]
    public void Le_micro_n_attend_que_des_noms_utiles_et_prononcables()
    {
        IReadOnlyList<string> names = ShopVoice.Names(Shop, []);

        Assert.Contains("P4-AR Warhawk Rifle", names);
        Assert.Contains("P4-AR", names);
        Assert.Contains("Morozov-SH Core", names);
        Assert.Contains("Dragon IV Missile", names);
        Assert.Contains("Koa'e Radar", names);
        Assert.DoesNotContain(names, n => n.Contains("Redshift", StringComparison.Ordinal) || n.Contains('(') || n.Contains('"'));
        Assert.DoesNotContain("Venture Jacket Red", names);
        Assert.Equal(names.Count, names.Distinct(StringComparer.OrdinalIgnoreCase).Count());

        Assert.Contains("Venture Jacket Red", ShopVoice.Names(Shop, [Starred]));
        Assert.Empty(ShopVoice.Names(null, []));
    }

    [Theory]
    [InlineData("P4-AR", true, "P4-AR Rifle : 4500 crédits, CenterMass, Area 18, ArcCorp (Stanton). En vente aussi dans 1 autre boutique.")]
    [InlineData("P4-AR", false, "P4-AR Rifle : repris 900 crédits, Rust, Area 18, ArcCorp (Stanton).")]
    [InlineData("Gold", false, "Gold : repris 6900 crédits le SCU, Admin, Area 18, ArcCorp (Stanton). Repris aussi dans 1 autre boutique.")]
    [InlineData("Gold", true, "Gold : aucune boutique connue n'en vend.")]
    [InlineData("Idris-P", false, "Idris-P : aucune boutique connue n'en reprend.")]
    [InlineData("Morozov-SH Core", true, "Morozov-SH Core Redshift : 5000 crédits, Cubby Blast, Area 18, ArcCorp (Stanton). Ce prix date de 45 jours.")]
    [InlineData("Koa'e Radar", true, "Koa'e Radar : 300 crédits, Guns, Checkmate Station, Monox (Pyro).")]
    [InlineData("Banane", true, "Je ne trouve pas « Banane » dans la boutique.")]
    [InlineData("", true, "Dites aussi le nom de l'article.")]
    public void La_reponse_nomme_l_article_le_prix_et_le_lieu(string heard, bool buying, string expected) =>
        Assert.Equal(expected, ShopVoice.Answer(Shop, heard, buying, Now, "fr-FR"));

    [Fact]
    public void En_anglais_et_sans_prix()
    {
        Assert.Equal(
            "P4-AR Rifle: 4500 credits, CenterMass, Area 18, ArcCorp (Stanton). Also sold in 1 other shop.",
            ShopVoice.Answer(Shop, "P4-AR", true, Now, "en-US"));
        Assert.Equal(
            "Je n'ai pas encore les prix. Chargez-les dans l'onglet Boutique.",
            ShopVoice.Answer(null, "P4-AR", true, Now, "fr-FR"));
    }

    // ------------------------------------------------------------------ le minage

    [Theory]
    [InlineData("17 200", "17200 : glace, 4 rochers.")]
    [InlineData("dix-sept mille deux cents", "17200 : glace, 4 rochers.")]
    [InlineData("3585", "3585 : or, 1 rocher.")]
    [InlineData("19200", "19200 : Aslarite, 5 rochers.")]
    [InlineData("12000", "12000 : gemmes à ramasser à la main, 4 rochers, ou gemmes à miner en véhicule, 3 rochers.")]
    [InlineData("9510", "9510 : Quantainium, 3 rochers.")]
    [InlineData("17201", "17201 : aucun minerai connu ne donne ce nombre.")]
    [InlineData("quatre", "Je n'ai pas compris le nombre.")]
    [InlineData("99999999999999", "Je n'ai pas compris le nombre.")]
    [InlineData("", "Dites aussi le nombre affiché par le scan.")]
    public void Le_nombre_du_scan_donne_le_minerai(string heard, string expected) =>
        Assert.Equal(expected, Mining.Answer(heard, "fr-FR"));

    [Theory]
    [InlineData("seventeen thousand two hundred")]
    [InlineData("seventeen two hundred")]
    [InlineData("17,200")]
    public void The_scan_number_gives_the_mineral(string heard) =>
        Assert.Equal("17200: Ice, 4 rocks.", Mining.Answer(heard, "en-US"));

    /// <summary>Le micro n'attend que des nombres qui existent, et chacun doit revenir au bon.</summary>
    [Theory]
    [InlineData("fr-FR")]
    [InlineData("en-US")]
    public void Chaque_nombre_prononce_se_relit(string language)
    {
        IReadOnlyList<string> numbers = Mining.SpokenNumbers(language);

        Assert.InRange(numbers.Count, 150, 500);
        Assert.All(numbers, n => Assert.Matches(@"^\d+ ?: (?!aucun|no )", Mining.Answer(n, language)));
    }

    [Theory]
    [InlineData(3170, "trois mille cent soixante-dix", "three thousand one hundred seventy")]
    [InlineData(4180, "quatre mille cent quatre-vingts", "four thousand one hundred eighty")]
    [InlineData(21200, "vingt et un mille deux cents", "twenty-one thousand two hundred")]
    [InlineData(15471, "quinze mille quatre cent soixante et onze", "fifteen thousand four hundred seventy-one")]
    [InlineData(80095, "quatre-vingt mille quatre-vingt-quinze", "eighty thousand ninety-five")]
    [InlineData(1000, "mille", "one thousand")]
    [InlineData(100081, "cent mille quatre-vingt-un", "one hundred thousand eighty-one")]
    public void Les_nombres_s_ecrivent_comme_ils_se_disent(int number, string french, string english)
    {
        Assert.Equal(french, SpokenNumber.InWords(number, english: false));
        Assert.Equal(english, SpokenNumber.InWords(number, english: true));
    }
}
