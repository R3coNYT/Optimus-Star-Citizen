using Optimus.Core.Domain.Bindings;
using Optimus.Core.Domain.Commands;
using Optimus.Core.Execution;
using Optimus.Core.Game;
using Optimus.Core.Loading;

namespace Optimus.Core.Tests;

/// <summary>
/// <b>La télémétrie doit être facultative, et « facultative » a un sens vérifiable.</b>
///
/// Le pilote qui ne l'active pas doit obtenir exactement le copilote d'avant : pas une version
/// dégradée de celui d'après, pas un copilote qui hésite parce qu'il lui manque une source. Et le
/// pilote qui l'active doit pouvoir la perdre en plein vol — jeu qui tombe, case décochée, phrase
/// de passe régénérée — sans qu'Optimus se retrouve plus bête qu'il ne l'était.
///
/// Ces essais tiennent les deux bouts : le défaut est inchangé, et la chute est propre.
/// </summary>
public sealed class TelemetryOptionalityTests
{
    private const string Lights = "ship.lights.toggle";

    // --------------------------------------------------------------- le défaut, inchangé

    /// <summary>
    /// Sans source branchée, la mémoire des commutations est la seule voix — le comportement
    /// d'avant la télémétrie, mot pour mot.
    /// </summary>
    [Fact]
    public void Sans_telemetrie_la_memoire_reste_la_seule_source()
    {
        ToggleBelief belief = new();

        Assert.Null(belief.Believed(Lights));
        Assert.False(belief.IsObserved(Lights));

        belief.RecordApplied(Lights, CommandPolarity.On);

        Assert.True(belief.Believed(Lights));
        Assert.True(belief.IsRedundant(Lights, CommandPolarity.On));
    }

    /// <summary>
    /// Une source branchée mais muette sur cette commande ne doit rien changer du tout. C'est le
    /// cas de loin le plus fréquent une fois la télémétrie active : le jeu ne rapporte qu'une
    /// poignée des cinquante commandes du catalogue.
    /// </summary>
    [Fact]
    public void Une_source_muette_vaut_une_absence_de_source()
    {
        ToggleBelief belief = new() { Observer = _ => null };

        belief.RecordApplied(Lights, CommandPolarity.On);

        Assert.True(belief.Believed(Lights));
        Assert.False(belief.IsObserved(Lights));
        Assert.True(belief.IsRedundant(Lights, CommandPolarity.On));
    }

    /// <summary>
    /// Un instantané vide ne prétend rien savoir. C'est ce que rend le lien dès qu'il n'est pas
    /// vivant, et il ne faut surtout pas que « rien » se lise « tout est éteint ».
    /// </summary>
    [Fact]
    public void L_instantane_vide_ne_pretend_rien_savoir()
    {
        Assert.Null(ShipSnapshot.Nothing.Observed(Lights));
        Assert.Null(ShipSnapshot.Nothing.Observed("ship.power.toggle"));
        Assert.Null(ShipSnapshot.Nothing.CombatActive);
    }

    // --------------------------------------------------------------- la mesure l'emporte

    /// <summary>
    /// Le jeu passe devant la mémoire. C'est la raison d'être de toute l'affaire : le pilote a
    /// éteint ses feux au clavier, la mémoire dit encore « allumés », et seule l'observation peut
    /// la contredire.
    /// </summary>
    [Fact]
    public void La_mesure_contredit_la_memoire()
    {
        ShipSnapshot ship = new(InGame: true, InVehicle: true, LightsOn: false);
        ToggleBelief belief = new() { Observer = ship.Observed };

        belief.RecordApplied(Lights, CommandPolarity.On);

        Assert.False(belief.Believed(Lights));
        Assert.True(belief.IsObserved(Lights));

        // « Allume » cesse d'etre redondant, alors que la memoire seule l'aurait refuse : c'est
        // exactement le tour de clavier que la telemetrie rattrape.
        Assert.False(belief.IsRedundant(Lights, CommandPolarity.On));

        // Et « eteins » devient un refus juste au lieu d'un pari : le jeu l'affirme.
        Assert.True(belief.IsRedundant(Lights, CommandPolarity.Off));
    }

    /// <summary>
    /// Ce que le jeu rapporte rend la redondance exacte au lieu d'être un pari — mais la porte de
    /// sortie survit : un pilote qui insiste reste obéi, parce qu'une table de correspondance
    /// peut se tromper le jour où CIG renomme un champ.
    /// </summary>
    [Fact]
    public void La_porte_de_sortie_survit_a_la_telemetrie()
    {
        ShipSnapshot ship = new(InGame: true, InVehicle: true, LightsOn: true);
        ToggleBelief belief = new() { Observer = ship.Observed };

        Assert.True(belief.IsRedundant(Lights, CommandPolarity.On));
        Assert.False(belief.IsRedundant(Lights, CommandPolarity.On));
    }

    // --------------------------------------------------------------- la chute, propre

    /// <summary>
    /// <b>L'essai qui compte le plus.</b> La télémétrie décroche en vol : la mémoire doit
    /// reprendre la main d'elle-même, sans que personne ait à la prévenir, et sans que l'état
    /// périmé du vaisseau continue d'être servi comme s'il était frais.
    /// </summary>
    [Fact]
    public void Quand_la_telemetrie_decroche_la_memoire_reprend_la_main()
    {
        ShipSnapshot ship = new(InGame: true, InVehicle: true, LightsOn: false);
        ToggleBelief belief = new() { Observer = ship.Observed };

        belief.RecordApplied(Lights, CommandPolarity.On);
        Assert.False(belief.Believed(Lights));

        // Le lien tombe : plus de source.
        belief.Observer = null;

        Assert.True(belief.Believed(Lights));
        Assert.False(belief.IsObserved(Lights));
        Assert.True(belief.IsRedundant(Lights, CommandPolarity.On));
    }

    /// <summary>
    /// À pied, la trame ne porte aucun vaisseau : il n'y a rien à observer, et le dire est plus
    /// honnête que de rendre un vaisseau dont tous les champs seraient faux.
    /// </summary>
    [Fact]
    public void A_pied_rien_n_est_observe()
    {
        ShipSnapshot ship = new(InGame: true, InVehicle: false, LightsOn: true);

        Assert.Null(ship.Observed(Lights));
    }

    // --------------------------------------------------------------- la table de correspondance

    [Theory]
    [InlineData("ship.lights.toggle", true)]
    [InlineData("ship.doors.toggle", true)]
    [InlineData("ship.power.toggle", true)]
    [InlineData("ship.engines.toggle", true)]
    [InlineData("ship.weapons.toggle", true)]
    [InlineData("ship.shields.toggle", true)]
    public void Les_commandes_de_la_table_sont_observees(string commandId, bool expected)
    {
        ShipSnapshot ship = new(
            InGame: true,
            InVehicle: true,
            LightsOn: true,
            DoorsOpen: true,
            Powerplants: true,
            Engines: true,
            Weapons: true,
            ShieldGenerators: true);

        Assert.Equal(expected, ship.Observed(commandId));
    }

    /// <summary>
    /// Ce qui n'est pas dans la table reste supposé. <c>ship.flightready</c> en est le cas
    /// d'école : « prêt au vol » n'est pas un champ mais un faisceau d'indices, et un faisceau se
    /// discute.
    /// </summary>
    [Theory]
    [InlineData("ship.flightready")]
    [InlineData("quantum.engage")]
    [InlineData("system.simulation.toggle")]
    public void Hors_de_la_table_rien_n_est_observe(string commandId)
    {
        ShipSnapshot ship = new(InGame: true, InVehicle: true, LightsOn: true);

        Assert.Null(ship.Observed(commandId));
    }

    /// <summary>
    /// Un train en mouvement n'est ni sorti ni rentré. Dire « sorti » pendant qu'il sort ferait
    /// refuser l'ordre inverse au pire moment : celui où le pilote se ravise.
    /// </summary>
    [Theory]
    [InlineData(Deployment.Deployed, true)]
    [InlineData(Deployment.Retracted, false)]
    [InlineData(Deployment.Deploying, null)]
    [InlineData(Deployment.Retracting, null)]
    [InlineData(Deployment.Unknown, null)]
    public void Un_organe_en_mouvement_n_est_pas_tranche(Deployment state, bool? expected)
    {
        ShipSnapshot ship = new(InGame: true, InVehicle: true, Gear: state);

        Assert.Equal(expected, ship.Observed("flight.landing_gear.toggle"));
    }

    [Theory]
    [InlineData(ShipMasterMode.Scm, true)]
    [InlineData(ShipMasterMode.Navigation, false)]
    [InlineData(ShipMasterMode.Stealth, false)]
    [InlineData(ShipMasterMode.Unknown, null)]
    public void Le_mode_principal_decide_du_mode_de_combat(ShipMasterMode mode, bool? expected)
    {
        Assert.Equal(expected, new ShipSnapshot(MasterMode: mode).CombatActive);
    }

    /// <summary>Le défaut du réglage est l'extinction, et le port vient du .proto de CIG.</summary>
    [Fact]
    public void Le_reglage_est_eteint_par_defaut()
    {
        Assert.False(TelemetrySettings.Disabled.Enabled);
        Assert.Equal(2942, TelemetrySettings.Disabled.Port);
    }

    // ------------------------------------------------------- les touches dédiées, et la mesure

    /// <summary>
    /// Signalé le 2026-12-29 : feux allumés, le pilote redemande « allume les lumières », et
    /// Optimus rappuie au lieu de dire que c'est déjà fait.
    ///
    /// Une touche dédiée échappait à toute vérification, parce que la renvoyer est sans danger.
    /// Mais quand le jeu <b>mesure</b> l'état, répondre « déjà fait » n'est plus un pari.
    /// </summary>
    [Fact]
    public async Task Une_touche_dediee_ne_part_pas_si_le_jeu_dit_que_c_est_deja_fait()
    {
        (CommandExecutor executor, SimulatedInputEngine engine, _) = WithDirectedLights();
        executor.Belief.Observer = new ShipSnapshot(InGame: true, InVehicle: true, LightsOn: true).Observed;

        ExecutionResult result = await AskForLights(executor);

        Assert.Equal(ExecutionStatus.NoChangeNeeded, result.Status);
        Assert.Empty(engine.Events);
    }

    /// <summary>Le pilote qui insiste est obéi : la mesure peut se tromper, pas l'enfermer.</summary>
    [Fact]
    public async Task Insister_envoie_la_touche_dediee_malgre_la_mesure()
    {
        (CommandExecutor executor, SimulatedInputEngine engine, ManualClock clock) = WithDirectedLights();
        executor.Belief.Observer = new ShipSnapshot(InGame: true, InVehicle: true, LightsOn: true).Observed;

        Assert.Equal(ExecutionStatus.NoChangeNeeded, (await AskForLights(executor)).Status);
        clock.Advance(TimeSpan.FromSeconds(5));

        Assert.Equal(ExecutionStatus.Simulated, (await AskForLights(executor)).Status);
        Assert.NotEmpty(engine.Events);
    }

    /// <summary>
    /// Sans mesure, rien ne change : la mémoire seule ne suffit pas à retenir une touche dédiée,
    /// que l'on peut toujours renvoyer sans risque.
    /// </summary>
    [Fact]
    public async Task Sans_mesure_une_touche_dediee_part_toujours()
    {
        (CommandExecutor executor, SimulatedInputEngine engine, ManualClock clock) = WithDirectedLights();

        await AskForLights(executor);
        clock.Advance(TimeSpan.FromSeconds(5));
        engine.Reset();

        Assert.Equal(ExecutionStatus.Simulated, (await AskForLights(executor)).Status);
        Assert.NotEmpty(engine.Events);
    }

    private static readonly CommandCatalog Catalog = JsonCatalogLoader.LoadCatalog(
        Path.Combine(TestData.RepositoryRoot, "data", "commands", "starcitizen.core.json")).Value;

    private static (CommandExecutor, SimulatedInputEngine, ManualClock) WithDirectedLights()
    {
        string root = TestData.RepositoryRoot;
        BindingProfile bindings = JsonCatalogLoader.LoadBindingProfile(
            Path.Combine(root, "data", "bindings", "starcitizen", "defaults-4.9.json")).Value
            .WithOverrides([new Binding("lights_controller/v_lights_on", InputSpec.Simple("F13"))]);

        SimulatedInputEngine engine = new();
        ManualClock clock = new();

        return (new CommandExecutor(Catalog, bindings, engine, guard: new ExecutionGuard(clock)), engine, clock);
    }

    private static Task<ExecutionResult> AskForLights(CommandExecutor executor)
    {
        Assert.True(Catalog.TryGet(Lights, out CommandDefinition? lights));

        return executor.ExecuteCommandAsync(
            lights!, ExecutionEnvironment.Sandbox, SequenceOptions.Instant, polarity: CommandPolarity.On);
    }
}
