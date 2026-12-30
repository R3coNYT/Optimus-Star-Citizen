using System.Speech.Recognition;
using Optimus.Core.Intent;
using Optimus.Infrastructure.Speech;

namespace Optimus.Infrastructure.Tests;

/// <summary>Les questions ouvertes s'ajoutent aux commandes sans les remplacer.</summary>
public sealed class OpenGrammarTests
{
    [Fact]
    public void Chaque_question_ouverte_a_sa_grammaire()
    {
        VoiceGrammar grammar = new(["Optimus feux"], new Dictionary<string, GrammarTarget>(), true)
        {
            Slots =
            [
                new VoiceSlot(["Optimus où acheter"], new SpokenSubjects("shop", ["un"], ["P4-AR"])),
                new VoiceSlot(["Optimus signature"], new SpokenSubjects("mining", [], ["trois mille"])),
            ],
        };

        Grammar[] loaded = WindowsGrammarListener.GrammarsFor(grammar, "fr-FR");

        Assert.Equal(["optimus", "shop", "mining"], loaded.Select(g => g.Name));
        Assert.All(loaded, g => Assert.True(g.Enabled));
    }
}
