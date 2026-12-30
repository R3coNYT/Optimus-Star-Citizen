using System.Text.Json;
using Optimus.Core.Domain.Bindings;
using Optimus.Core.Domain.Commands;
using Optimus.Core.Loading;
using Optimus.Core.Tablet;

namespace Optimus.Core.Tests;

public sealed class TabletTests
{
    private sealed class Clock : TimeProvider
    {
        public DateTimeOffset Now { get; set; } = new(2026, 12, 30, 12, 0, 0, TimeSpan.Zero);

        public override DateTimeOffset GetUtcNow() => Now;
    }

    // ------------------------------------------------------------------ le code d'appairage

    [Fact]
    public void Un_code_ne_sert_qu_une_fois()
    {
        PairingDesk desk = new(new Clock());
        string code = desk.Open();

        Assert.Matches("^[0-9]{6}$", code);
        Assert.Equal(code, desk.Current);
        Assert.True(desk.Redeem($" {code[..3]} {code[3..]} "));
        Assert.False(desk.Redeem(code));
        Assert.Null(desk.Current);
    }

    [Fact]
    public void Sans_demande_du_pilote_aucun_code_ne_vaut()
    {
        PairingDesk desk = new(new Clock());

        Assert.Null(desk.Current);
        Assert.False(desk.Redeem(null));
        Assert.False(desk.Redeem(""));
        Assert.False(desk.Redeem("000000"));
    }

    [Fact]
    public void Un_code_expire_au_bout_de_cinq_minutes()
    {
        Clock clock = new();
        PairingDesk desk = new(clock);
        string code = desk.Open();

        clock.Now += TimeSpan.FromMinutes(5);

        Assert.Null(desk.Current);
        Assert.False(desk.Redeem(code));
    }

    /// <summary>Six chiffres se devinent si l'on peut essayer longtemps : cinq erreurs et le code tombe.</summary>
    [Fact]
    public void Cinq_erreurs_annulent_le_code()
    {
        PairingDesk desk = new(new Clock());
        string code = desk.Open();
        string wrong = code == "111111" ? "222222" : "111111";

        for (int i = 0; i < 4; i++)
        {
            Assert.False(desk.Redeem(wrong));
        }

        Assert.NotNull(desk.Current);
        Assert.False(desk.Redeem(wrong));
        Assert.Null(desk.Current);
        Assert.False(desk.Redeem(code));

        // Un nouveau code repart avec ses cinq essais.
        string next = desk.Open();
        Assert.True(desk.Redeem(next));
    }

    // ------------------------------------------------------------------ les boutons

    private static CommandDefinition Command(
        string id, CommandKind kind = CommandKind.Action, bool dangerous = false, params ActionStep[] steps) =>
        new(id, kind, id, "ship", [], steps, Dangerous: dangerous);

    private static BindingProfile Bound(params string[] actions) =>
        new("essai", "essai", "4.9", null, actions.Select(a => new Binding(a, new InputSpec("K", []))), []);

    [Fact]
    public void Une_commande_dangereuse_n_a_pas_de_bouton_meme_cachee_dans_une_macro()
    {
        CommandCatalog catalog = new("essai", "essai",
        [
            Command("feux", steps: ActionStep.Game("a_feux")),
            Command("ejection", dangerous: true, steps: ActionStep.Game("a_ejection")),
            Command("bonne", CommandKind.Macro, steps: [ActionStep.Call("feux"), ActionStep.Wait(100)]),
            Command("directe", CommandKind.Macro, steps: ActionStep.Call("ejection")),

            // Dangereuse parce que le pilote le dit, sans aucune action du jeu a reconnaitre.
            Command("jugee", CommandKind.Macro, dangerous: true, steps: ActionStep.Wait(100)),
            Command("appelle_jugee", CommandKind.Macro, steps: ActionStep.Call("jugee")),
            Command("meme_action", CommandKind.Macro, steps: ActionStep.Game("a_ejection")),
            Command("imbriquee", CommandKind.Macro, steps: ActionStep.Loop(2, [ActionStep.Call("directe")])),
            Command("sinon", CommandKind.Macro,
                steps: new ActionStep(ActionStepType.If, Then: [], Else: [ActionStep.Call("ejection")])),
            Command("sans_fin", CommandKind.Macro, steps: ActionStep.Call("sans_fin")),
            Command("inconnue", CommandKind.Macro, steps: ActionStep.Call("partie")),
        ]);

        Assert.Equal(["feux", "bonne"],
            TabletButtons.From(catalog, Bound("a_feux", "a_ejection")).Select(c => c.Id));
    }

    [Fact]
    public void Un_bouton_sans_touche_ou_sans_effet_ne_se_montre_pas()
    {
        CommandCatalog catalog = new("essai", "essai",
        [
            Command("feux", steps: ActionStep.Game("a_feux")),
            Command("sans_touche", steps: ActionStep.Game("a_rien")),
            Command("question", CommandKind.Query),
            Command("replique", CommandKind.Dialogue),
        ]);

        Assert.Equal("feux", Assert.Single(TabletButtons.From(catalog, Bound("a_feux"))).Id);
    }

    [Fact]
    public void Le_vrai_catalogue_donne_des_boutons_sans_danger()
    {
        CommandCatalog catalog = JsonCatalogLoader.LoadCatalog(Path.Combine(
            TestData.RepositoryRoot, "data", "commands", "starcitizen.core.json")).Value;
        BindingProfile all = Bound(catalog.Commands.SelectMany(c => c.AllReferencedActionIds).Distinct().ToArray());

        string[] ids = TabletButtons.From(catalog, all).Select(c => c.Id).ToArray();

        Assert.Contains("flight.landing_gear.toggle", ids);
        Assert.Contains("macro.landing", ids);
        Assert.DoesNotContain("ship.self_destruct", ids);
        Assert.DoesNotContain("ship.eject", ids);
        Assert.DoesNotContain("ship.emergency_exit", ids);
        Assert.DoesNotContain("system.simulation.toggle", ids);
    }

    // ------------------------------------------------------------------ les réglages

    [Fact]
    public void La_tablette_est_eteinte_tant_qu_on_ne_l_a_pas_demandee()
    {
        string path = Path.Combine(Path.GetTempPath(), $"optimus-tablet-{Guid.NewGuid():N}.json");

        try
        {
            File.WriteAllText(path, """{ "id": "nu", "telemetry": { "enabled": true } }""");
            Assert.Equal(TabletSettings.Disabled, ProfileLoader.Load(path).Value.Tablet);
            Assert.Equal((false, false), (TabletSettings.Disabled.Enabled, TabletSettings.Disabled.ShowShip));

            TabletSettings chosen = new(true, 9000, true);
            SettingsWriter.SaveTablet(path, chosen);

            Assert.Equal(chosen, ProfileLoader.Load(path).Value.Tablet);
            Assert.True(ProfileLoader.Load(path).Value.Telemetry!.Enabled);
        }
        finally
        {
            File.Delete(path);
        }
    }
}
