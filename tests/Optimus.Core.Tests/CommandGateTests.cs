using System.Collections.Concurrent;
using Optimus.Core.Abstractions;
using Optimus.Core.Domain.Bindings;
using Optimus.Core.Domain.Commands;
using Optimus.Core.Execution;

namespace Optimus.Core.Tests;

/// <summary>Deux boutons pressés ensemble, et l'arrêt d'urgence en pleine macro.</summary>
public sealed class CommandGateTests
{
    /// <summary>Retient ce qui part, dans l'ordre, et ce qui reste enfoncé.</summary>
    private sealed class Keyboard : IInputEngine
    {
        public ConcurrentQueue<string> Sent { get; } = new();

        public ConcurrentDictionary<string, bool> Down { get; } = new();

        public bool IsReal => true;

        public ValueTask PressAsync(InputSpec input, CancellationToken cancellationToken = default)
        {
            Sent.Enqueue(input.Key);
            Down[input.Key] = true;
            return ValueTask.CompletedTask;
        }

        public ValueTask ReleaseAsync(InputSpec input, CancellationToken cancellationToken = default)
        {
            Down.TryRemove(input.Key, out _);
            return ValueTask.CompletedTask;
        }

        public ValueTask ReleaseAllAsync(CancellationToken cancellationToken = default)
        {
            Down.Clear();
            return ValueTask.CompletedTask;
        }

        public void Dispose()
        {
        }
    }

    private static readonly CommandDefinition Macro = new(
        "macro", CommandKind.Macro, "macro", "macro", [],
        [ActionStep.Game("a"), ActionStep.Wait(300), ActionStep.Game("b"), ActionStep.Wait(300), ActionStep.Game("c")]);

    private static readonly CommandDefinition Lights = new(
        "feux", CommandKind.Action, "feux", "ship", [], [ActionStep.Game("l")]);

    private readonly Keyboard _keyboard = new();
    private readonly CommandGate _gate = new();
    private readonly CommandExecutor _executor;
    private volatile bool _stopped;

    public CommandGateTests() => _executor = new CommandExecutor(
        new CommandCatalog("essai", "essai", [Macro, Lights]),
        new BindingProfile("essai", "essai", "4.9", null,
            [.. "abcl".Select(k => new Binding(k.ToString(), InputSpec.Simple(k.ToString().ToUpperInvariant())))], []),
        _keyboard);

    private Task<ExecutionResult> Press(CommandDefinition command) => _gate.RunAsync(token =>
        _executor.ExecuteCommandAsync(
            command, new ExecutionEnvironment(KillSwitchEngaged: _stopped), cancellationToken: token));

    private async Task FirstKeyAsync()
    {
        for (int i = 0; i < 500 && _keyboard.Sent.IsEmpty; i++)
        {
            await Task.Delay(5);
        }
    }

    [Fact]
    public async Task Un_bouton_attend_la_fin_de_la_macro()
    {
        Task<ExecutionResult> macro = Press(Macro);
        await FirstKeyAsync();
        ExecutionResult lights = await Press(Lights);

        Assert.True((await macro).Succeeded);
        Assert.True(lights.Succeeded);
        Assert.Equal("ABCL", string.Concat(_keyboard.Sent));
    }

    /// <summary>Ni la suite de la macro, ni le bouton qui attendait derrière elle.</summary>
    [Fact]
    public async Task L_arret_d_urgence_coupe_la_macro_et_ce_qui_attend()
    {
        Task<ExecutionResult> macro = Press(Macro);
        await FirstKeyAsync();
        Task<ExecutionResult> lights = Press(Lights);

        _stopped = true;
        _gate.Interrupt();

        Assert.False((await macro).Succeeded);
        Assert.Equal(GuardVerdict.KillSwitch, (await lights).Guard?.Verdict);
        Assert.Equal("A", string.Concat(_keyboard.Sent));
        Assert.Empty(_keyboard.Down);
    }

    /// <summary>L'interruption vaut pour ce qui tourne, pas pour ce qu'on demandera plus tard.</summary>
    [Fact]
    public async Task Une_fois_l_arret_leve_les_commandes_repartent()
    {
        _gate.Interrupt();
        Assert.True((await Press(Lights)).Succeeded);

        await Assert.ThrowsAsync<InvalidOperationException>(() =>
            _gate.RunAsync<int>(_ => throw new InvalidOperationException()));
        Assert.True((await Press(Macro).WaitAsync(TimeSpan.FromSeconds(5))).Succeeded);
    }
}
