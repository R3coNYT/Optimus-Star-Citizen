namespace Optimus.Core.Shop;

/// <summary>
/// Réglages de la boutique.
///
/// <b>Rien ne se télécharge sans qu'on l'ait demandé.</b> Optimus fonctionne hors ligne, et sa
/// politique de confidentialité le promet : le premier chargement vient d'un clic, les suivants
/// aussi, sauf si le pilote coche la mise à jour quotidienne.
/// </summary>
/// <param name="DailyUpdate">Redemander les prix à l'ouverture de l'onglet, s'ils ont plus d'un jour.</param>
public sealed record ShopSettings(bool DailyUpdate = false)
{
    public static ShopSettings Default { get; } = new();
}
