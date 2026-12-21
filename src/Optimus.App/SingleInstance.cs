using System.Runtime.InteropServices;

namespace Optimus.App;

/// <summary>
/// Une seule instance d'Optimus à la fois, et le second lancement réveille la première.
///
/// <b>Pourquoi c'est devenu nécessaire.</b> Depuis que fermer la fenêtre ne ferme plus Optimus,
/// le pilote qui veut le retrouver rouvre naturellement le raccourci — et obtenait un deuxième
/// processus. Deux copilotes à l'écoute du même micro, deux jeux de touches prêtes à partir, et
/// le second perdait l'API locale au passage : le port 8731 est déjà pris, et c'est ce que le
/// journal du 2026-12-21 montre à 19:08:42. Une application qui vit dans la zone de notification
/// doit se laisser rappeler, pas se laisser cloner.
///
/// <b>Le mutex plutôt qu'une recherche de processus.</b> Énumérer les processus homonymes
/// paraîtrait plus simple, mais la réponse arrive trop tard : deux lancements simultanés — un
/// double-clic nerveux suffit — ne se verraient pas l'un l'autre. Un mutex nommé tranche cette
/// course dans le noyau, qui est le seul endroit où elle puisse l'être.
///
/// <b>Portée <c>Local\</c>, et c'est délibéré.</b> Le nom est préfixé par la session Windows, de
/// sorte que deux utilisateurs connectés en même temps aient chacun son Optimus. Ils ont chacun
/// leurs touches, leurs macros et leur <c>%APPDATA%</c> (§81-83) ; leur imposer un processus
/// commun contredirait toute l'isolation par pilote. <c>Global\</c> aurait aussi demandé des
/// droits qu'une installation sans UAC n'a pas.
///
/// <b>Le réveil passe par une diffusion.</b> La première instance garde une fenêtre principale
/// bien réelle, seulement masquée : <c>HWND_BROADCAST</c> l'atteint donc, là où il n'atteindrait
/// pas la fenêtre <c>HWND_MESSAGE</c> de l'icône du plateau. L'identifiant du message vient de
/// <c>RegisterWindowMessage</c>, qui rend la même valeur dans les deux processus — c'est son
/// unique raison d'être.
/// </summary>
public static class SingleInstance
{
    /// <summary>
    /// Nom du mutex. Porte un numéro de version : si un jour le protocole de réveil change, deux
    /// versions installées côte à côte ne doivent pas se croire compatibles.
    /// </summary>
    private const string MutexName = @"Local\Optimus.Copilot.Instance.v1";

    /// <summary>Nom du message de réveil, résolu en identifiant par Windows.</summary>
    private const string RestoreMessageName = "Optimus.Copilot.RestoreWindow.v1";

    private const int HwndBroadcast = 0xFFFF;

    /// <summary>
    /// Le mutex, gardé en vie pour toute la durée du processus.
    ///
    /// Statique et non local : un <see cref="Mutex"/> ramassé par le collecteur libère son
    /// verrou dans son finaliseur, et une deuxième instance pourrait alors démarrer sans
    /// prévenir, des minutes après la première. Le champ est ce qui l'en empêche.
    /// </summary>
    private static Mutex? _held;

    /// <summary>Identifiant du message de réveil, ou 0 si Windows a refusé de l'enregistrer.</summary>
    public static uint RestoreMessage { get; } = RegisterWindowMessageW(RestoreMessageName);

    /// <summary>
    /// Prend la place, ou rend faux après avoir réveillé celle qui l'occupe.
    ///
    /// Rendre faux veut dire « cette instance-ci n'a rien à faire » : l'appelant doit s'arrêter
    /// sans ouvrir de fenêtre ni toucher au moindre réglage.
    /// </summary>
    public static bool TryClaim()
    {
        // createdNew distingue les deux cas sans course : c'est le noyau qui tranche, pas nous.
        Mutex mutex = new(initiallyOwned: true, MutexName, out bool mine);

        if (mine)
        {
            _held = mutex;
            return true;
        }

        mutex.Dispose();
        Wake();

        return false;
    }

    /// <summary>
    /// Demande à l'instance en place de se montrer.
    ///
    /// Une diffusion plutôt qu'un envoi ciblé : trouver le bon handle supposerait de parcourir
    /// les fenêtres et de reconnaître la nôtre, alors que le message enregistré ne veut rien dire
    /// pour quiconque ne l'attend pas. <c>PostMessage</c> et non <c>SendMessage</c>, pour ne pas
    /// rester suspendu si une autre application traite ses messages avec lenteur.
    /// </summary>
    private static void Wake()
    {
        if (RestoreMessage != 0)
        {
            PostMessageW((nint)HwndBroadcast, RestoreMessage, nint.Zero, nint.Zero);
        }
    }

    /// <summary>Rend le verrou. Appelé à la fermeture voulue, jamais au repli dans le plateau.</summary>
    public static void Release()
    {
        if (_held is null)
        {
            return;
        }

        try
        {
            _held.ReleaseMutex();
        }
        catch (ApplicationException)
        {
            // Relache depuis un autre fil que celui qui l'a pris : sans importance, le Dispose
            // qui suit et la fin du processus liberent de toute facon.
        }

        _held.Dispose();
        _held = null;
    }

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    private static extern uint RegisterWindowMessageW(string name);

    [DllImport("user32.dll", CharSet = CharSet.Unicode)]
    [return: MarshalAs(UnmanagedType.Bool)]
    private static extern bool PostMessageW(nint window, uint message, nint wParam, nint lParam);
}
