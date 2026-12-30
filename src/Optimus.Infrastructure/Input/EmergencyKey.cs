using System.Globalization;
using System.Runtime.InteropServices;
using Optimus.Core.Domain.Bindings;

namespace Optimus.Infrastructure.Input;

/// <summary>
/// Le raccourci clavier de l'arrêt d'urgence, valable jeu au premier plan compris.
///
/// Comme pour le push-to-talk, on demande à Windows l'état de quelques touches nommées, sans lire
/// le reste du clavier ni s'interposer : un hook a déjà fait bloquer Optimus par Smart App Control
/// (R16), et le raccourci global de Windows n'a rien délivré en jeu (S0-3).
///
/// <b>Pause ne se surveille pas comme une autre touche.</b> Avec Ctrl, le clavier envoie « Attn » à
/// sa place, et l'appui se relâche dans l'instant : sur 40 essais (2026-12-30), l'état « enfoncée »
/// n'a jamais été vu, alors que le témoin « pressée depuis la dernière lecture » l'a été 40 fois.
/// D'où la lecture des deux bits.
/// </summary>
public sealed partial class EmergencyKey : IDisposable
{
    private const ushort Pause = 0x13;
    private const ushort Break = 0x03;

    private static readonly TimeSpan Interval = TimeSpan.FromMilliseconds(15);

    private readonly ushort[] _modifiers;
    private readonly ushort[] _keys;
    private readonly Action _pressed;
    private readonly Func<int, short> _read;
    private readonly ManualResetEventSlim _stopping = new();

    private Thread? _thread;
    private bool _primed;
    private bool _wasReady;
    private bool _wasDown;

    private EmergencyKey(string label, ushort[] modifiers, ushort key, Action pressed, Func<int, short> read)
    {
        Label = label;
        _modifiers = modifiers;
        _keys = key == Pause ? [Pause, Break] : [key];
        _pressed = pressed;
        _read = read;
    }

    /// <summary>Le raccourci tel qu'on le lit sur le clavier : « Ctrl+Alt+Pause ».</summary>
    public string Label { get; }

    /// <summary>Lit un raccourci du profil. Rend <c>false</c> s'il est illisible, sans lever.</summary>
    public static bool TryCreate(
        string shortcut, Action pressed, out EmergencyKey? key, Func<int, short>? read = null)
    {
        key = null;
        string[] names = shortcut.Split('+', StringSplitOptions.TrimEntries);
        List<ushort> modifiers = [];

        foreach (string name in names[..^1])
        {
            if (Modifier(name) is not ushort modifier)
            {
                return false;
            }

            modifiers.Add(modifier);
        }

        if (Modifier(names[^1]) is not null || !PushToTalkWatcher.TryResolve(names[^1], out ushort main))
        {
            return false;
        }

        // Une lettre se montre telle qu'elle est gravee sur ce clavier, pas sous son nom de position.
        string engraved = names[^1].Length == 1 && char.IsAsciiLetterOrDigit((char)main) ? ((char)main).ToString() : names[^1];
        string label = string.Join('+', names[..^1].Append(engraved).Select(
            n => CultureInfo.InvariantCulture.TextInfo.ToTitleCase(n.ToLowerInvariant())));
        key = new EmergencyKey(label, [.. modifiers], main, pressed, read ?? (k => GetAsyncKeyState(k)));
        return true;
    }

    /// <summary>
    /// Le raccourci que désigne une touche pressée dans les Réglages, ou <c>null</c> si elle ne
    /// convient pas.
    ///
    /// Il faut Ctrl ou Alt : une touche seule, ou avec Maj, sert au jeu ou au chat, et chaque appui
    /// arrêterait tout. Pause et Arrêt défil, que rien n'emploie, passent seules.
    /// </summary>
    public static string? ShortcutOf(InputSpec pressed)
    {
        string[] modifiers = Families(pressed.Modifiers);
        bool safe = modifiers.Any(m => m is "CTRL" or "ALT") || pressed.Key is "PAUSE" or "SCROLLLOCK";
        string shortcut = string.Join('+', modifiers.Append(pressed.Key));

        return safe && TryCreate(shortcut, () => { }, out _) ? shortcut : null;
    }

    /// <summary>
    /// L'action du jeu qui appuierait sur ce raccourci, ou <c>null</c>. Windows ne distingue pas une
    /// touche envoyée par Optimus d'une touche pressée : il se couperait lui-même.
    /// </summary>
    public static string? ClashIn(BindingProfile game, string shortcut)
    {
        string[] names = shortcut.ToUpperInvariant().Split('+', StringSplitOptions.TrimEntries);

        return game.Bindings.FirstOrDefault(b =>
            b.Input.Key.Equals(names[^1], StringComparison.OrdinalIgnoreCase)
            && names[..^1].All(Families(b.Input.Modifiers).Contains))?.ActionId;
    }

    /// <summary>« LCTRL » et « RCTRL » sont « CTRL » : l'une ou l'autre main doit pouvoir arrêter.</summary>
    private static string[] Families(IEnumerable<string> modifiers)
    {
        string[] held = modifiers.Select(m => m.ToUpperInvariant()).ToArray();
        return new[] { "CTRL", "ALT", "SHIFT" }.Where(f => held.Any(m => m.EndsWith(f, StringComparison.Ordinal))).ToArray();
    }

    /// <summary>Un fil à lui : l'arrêt d'urgence n'attend ni l'écran, ni une transcription en cours.</summary>
    public void Start()
    {
        if (_thread is not null)
        {
            return;
        }

        _thread = new Thread(Watch)
        {
            IsBackground = true,
            Name = "Optimus emergency key",
            Priority = ThreadPriority.AboveNormal,
        };
        _thread.Start();
    }

    /// <summary>Une lecture du clavier.</summary>
    internal void Poll()
    {
        bool ready = _modifiers.All(m => (_read(m) & 0x8000) != 0);
        bool down = false;
        bool tapped = false;

        // Toutes les touches sont lues a chaque tour : lire, c'est aussi effacer un vieil appui.
        foreach (ushort key in _keys)
        {
            short state = _read(key);
            down |= (state & 0x8000) != 0;
            tapped |= (state & 1) != 0;
        }

        // Les doigts ont pu se lever entre l'appui et cette lecture : la precedente compte aussi.
        bool pressed = (tapped || down) && !_wasDown && (ready || _wasReady);

        _wasReady = ready;
        _wasDown = down;

        // Le premier tour ne fait qu'oublier ce qui a ete presse avant l'ouverture.
        if (_primed && pressed)
        {
            _pressed();
        }

        _primed = true;
    }

    private void Watch()
    {
        do
        {
            Poll();
        }
        while (!_stopping.Wait(Interval));
    }

    private static ushort? Modifier(string name) => name.ToUpperInvariant() switch
    {
        "CTRL" => 0x11,
        "ALT" => 0x12,
        "SHIFT" => 0x10,
        "LCTRL" or "RCTRL" or "LALT" or "RALT" or "LSHIFT" or "RSHIFT"
            when PushToTalkWatcher.TryResolve(name, out ushort key) => key,
        _ => null,
    };

    public void Dispose()
    {
        _stopping.Set();

        if (_thread is null || _thread.Join(500))
        {
            _stopping.Dispose();
        }
    }

    [LibraryImport("user32.dll")]
    private static partial short GetAsyncKeyState(int virtualKey);
}
