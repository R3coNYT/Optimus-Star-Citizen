namespace Optimus.Core.Game;

/// <summary>
/// Réglages de la télémétrie officielle du jeu.
///
/// <b>Éteinte par défaut, et ce n'est pas une précaution de façade.</b> La télémétrie demande au
/// pilote d'aller cocher une case dans les options de Star Citizen puis de recopier une phrase de
/// passe dans Optimus. Un copilote qui exigerait cela pour fonctionner serait un copilote
/// différent de celui qui a été promis : tout doit marcher sans, exactement comme avant — c'est
/// la même règle que pour le modèle de langage (§84), appliquée à la même frontière.
///
/// La phrase de passe ne figure volontairement <b>pas</b> ici. C'est un secret, et les secrets ne
/// vivent pas dans <c>data/profiles/default.json</c> : ce fichier voyage sur clé USB d'une machine
/// à l'autre (D49). Elle est chiffrée à part, au compte Windows courant, comme les jetons de l'API
/// locale (D68).
/// </summary>
/// <param name="Enabled">
/// Le pilote a-t-il demandé la télémétrie ? Faux par défaut.
/// </param>
/// <param name="Port">
/// Port du service, sur la boucle locale. 2942 est celui qu'annonce le .proto de CIG ; le réglage
/// existe parce que rien ne garantit qu'il ne bougera pas, pas parce qu'on s'attend à en changer.
/// </param>
public sealed record TelemetrySettings(bool Enabled = false, int Port = 2942)
{
    /// <summary>Le défaut : Optimus tel qu'il était avant la télémétrie.</summary>
    public static TelemetrySettings Disabled { get; } = new();
}
