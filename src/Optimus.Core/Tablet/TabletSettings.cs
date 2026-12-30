namespace Optimus.Core.Tablet;

/// <summary>
/// Réglages de la page pour tablette.
///
/// C'est la seule chose dans Optimus qui écoute le réseau de la maison. Elle est donc éteinte par
/// défaut, et n'accepte que les tablettes appairées.
/// </summary>
/// <param name="ShowShip">
/// Montrer aussi ce que mesure le jeu. À part, parce que la licence de CIG demande de garder la
/// télémétrie sur l'appareil du joueur et ses périphériques locaux : c'est au pilote de juger que sa
/// tablette en est un.
/// </param>
public sealed record TabletSettings(bool Enabled = false, int Port = 8732, bool ShowShip = false)
{
    public static TabletSettings Disabled { get; } = new();
}
