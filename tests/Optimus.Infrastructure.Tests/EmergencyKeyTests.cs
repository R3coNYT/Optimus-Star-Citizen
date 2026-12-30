using System.Runtime.InteropServices;
using Optimus.Core.Domain.Bindings;
using Optimus.Infrastructure.Input;

namespace Optimus.Infrastructure.Tests;

/// <summary>
/// Le raccourci d'arrêt d'urgence, sur un clavier simulé qui se comporte comme celui mesuré le
/// 2026-12-30 : avec Ctrl, la touche Pause devient « Attn » (0x03), et elle se relâche dans
/// l'instant — sur 40 appuis, son état « enfoncée » n'a jamais été vu.
/// </summary>
public sealed class EmergencyKeyTests
{
    private const int Shift = 0x10, Ctrl = 0x11, Alt = 0x12, Pause = 0x13, Break = 0x03, F12 = 0x7B;

    private readonly HashSet<int> _held = [];
    private readonly HashSet<int> _tapped = [];
    private int _stops;

    /// <summary>Comme GetAsyncKeyState : bit haut si enfoncée, bit bas si pressée depuis la dernière lecture.</summary>
    private short Read(int key) =>
        unchecked((short)((_held.Contains(key) ? 0x8000 : 0) | (_tapped.Remove(key) ? 1 : 0)));

    private EmergencyKey Watch(string shortcut)
    {
        Assert.True(EmergencyKey.TryCreate(shortcut, () => _stops++, out EmergencyKey? key, Read));
        key!.Poll();
        return key;
    }

    private void Hold(params int[] keys)
    {
        _held.Clear();
        _held.UnionWith(keys);
    }

    [Theory]
    [InlineData(Break)]
    [InlineData(Pause)]
    public void Ctrl_Alt_Pause_arrete_meme_sans_jamais_paraitre_enfoncee(int seen)
    {
        using EmergencyKey key = Watch("CTRL+ALT+PAUSE");

        Hold(Ctrl, Alt);
        key.Poll();
        _tapped.Add(seen);
        key.Poll();
        key.Poll();

        Assert.Equal(1, _stops);
    }

    [Fact]
    public void Relacher_les_doigts_aussitot_n_y_change_rien()
    {
        using EmergencyKey key = Watch("CTRL+ALT+PAUSE");

        Hold(Ctrl, Alt);
        key.Poll();
        _tapped.Add(Break);
        Hold();
        key.Poll();

        Assert.Equal(1, _stops);
    }

    [Theory]
    [InlineData(new int[0])]
    [InlineData(new[] { Ctrl })]
    [InlineData(new[] { Alt, Shift })]
    public void Sans_tous_les_modificateurs_rien_ne_s_arrete(int[] held)
    {
        using EmergencyKey key = Watch("CTRL+ALT+PAUSE");

        Hold(held);
        key.Poll();
        _tapped.UnionWith([Break, Pause]);
        key.Poll();

        // Cet appui-la est passe : poser les modificateurs ensuite ne doit pas le ressortir.
        Hold(Ctrl, Alt);
        key.Poll();
        key.Poll();

        Assert.Equal(0, _stops);
    }

    [Fact]
    public void Un_appui_d_avant_le_demarrage_ne_compte_pas()
    {
        Hold(Ctrl, Alt);
        _tapped.Add(Break);

        using EmergencyKey key = Watch("CTRL+ALT+PAUSE");
        key.Poll();

        Assert.Equal(0, _stops);
    }

    [Fact]
    public void Une_touche_maintenue_n_arrete_qu_une_fois()
    {
        using EmergencyKey key = Watch("ctrl + F12");

        Hold(Ctrl, F12);
        key.Poll();
        key.Poll();
        key.Poll();

        Assert.Equal(1, _stops);
    }

    [Theory]
    [InlineData("")]
    [InlineData("CTRL+ALT+")]
    [InlineData("CTRL+BANANE")]
    [InlineData("CTRL+ALT")]
    public void Un_raccourci_illisible_est_refuse(string shortcut) =>
        Assert.False(EmergencyKey.TryCreate(shortcut, () => { }, out _, Read));

    [Fact]
    public void Le_raccourci_se_lit_comme_sur_le_clavier()
    {
        using EmergencyKey key = Watch("CTRL+ALT+PAUSE");

        Assert.Equal("Ctrl+Alt+Pause", key.Label);
    }

    // ------------------------------------------------------------------ choisi dans les Réglages

    /// <summary>Le pilote presse Ctrl à gauche ; il pourra ensuite arrêter avec celui de droite.</summary>
    [Theory]
    [InlineData("PAUSE", new[] { "LCTRL", "LALT" }, "CTRL+ALT+PAUSE")]
    [InlineData("F12", new[] { "RSHIFT", "RCTRL" }, "CTRL+SHIFT+F12")]
    [InlineData("END", new[] { "RALT" }, "ALT+END")]
    [InlineData("PAUSE", new string[0], "PAUSE")]
    public void La_touche_pressee_devient_un_raccourci(string key, string[] modifiers, string expected) =>
        Assert.Equal(expected, EmergencyKey.ShortcutOf(new InputSpec(key, modifiers)));

    /// <summary>« F » arrêterait tout à chaque porte ouverte, « Maj+F » à chaque majuscule du chat.</summary>
    [Theory]
    [InlineData("F", new string[0])]
    [InlineData("F12", new string[0])]
    [InlineData("F", new[] { "LSHIFT" })]
    [InlineData("NP_5", new[] { "LCTRL" })]
    public void Une_touche_du_jeu_ou_illisible_n_est_pas_un_raccourci(string key, string[] modifiers) =>
        Assert.Null(EmergencyKey.ShortcutOf(new InputSpec(key, modifiers)));

    /// <summary>
    /// Optimus voit aussi les touches qu'il envoie : un raccourci déjà pris par le jeu le ferait
    /// s'arrêter lui-même.
    /// </summary>
    [Theory]
    [InlineData("ALT+F", "open")]
    [InlineData("CTRL+ALT+F", null)]
    [InlineData("CTRL+F", null)]
    [InlineData("CTRL+K", "both")]
    [InlineData("CTRL+ALT+PAUSE", null)]
    public void Un_raccourci_deja_pris_par_le_jeu_se_voit(string shortcut, string? action)
    {
        BindingProfile game = new("t", "t", "4.9", null,
            [
                new Binding("open", new InputSpec("f", ["LALT"])),
                new Binding("both", new InputSpec("K", ["LSHIFT", "RCTRL"])),
                new Binding("plain", new InputSpec("PAUSE", [])),
            ], []);

        Assert.Equal(action, EmergencyKey.ClashIn(game, shortcut));
    }

    /// <summary>
    /// Les noms d'Optimus sont des positions du clavier américain : sur un clavier français, « A »
    /// est la touche marquée Q. Surveiller la lettre écoutait la touche d'à côté (2026-12-30).
    /// </summary>
    [Theory]
    [InlineData("A", 0x1E)]
    [InlineData("Q", 0x10)]
    [InlineData("M", 0x32)]
    [InlineData("1", 0x02)]
    public void Une_lettre_se_surveille_a_sa_place_sur_ce_clavier(string name, uint scanCode)
    {
        Assert.True(PushToTalkWatcher.TryResolve(name, out ushort watched));
        Assert.Equal(MapVirtualKey(scanCode, 3), (uint)watched);
    }

    [DllImport("user32.dll", EntryPoint = "MapVirtualKeyW")]
    private static extern uint MapVirtualKey(uint code, uint mapType);
}
