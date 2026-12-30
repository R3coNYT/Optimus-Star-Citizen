namespace Optimus.Infrastructure.Tablet;

/// <summary>
/// Ce que la page de la tablette montre et demande. Le serveur ne connaît rien d'autre d'Optimus : il
/// s'éprouve ainsi sans moteur, et ne peut pas servir plus que ceci.
/// </summary>
public interface ITabletHost
{
    /// <summary>Les mots de la page. Servis avant l'appairage : rien de personnel ici.</summary>
    object Texts();

    /// <summary>Les boutons.</summary>
    object Buttons();

    /// <summary>Les favoris de la boutique.</summary>
    Task<object> FavoritesAsync();

    /// <summary>L'état du moment. Relu quatre fois par seconde.</summary>
    object State();

    /// <summary>Appuie. Rend <c>null</c> si cette commande n'a pas de bouton.</summary>
    Task<object?> PressAsync(string command);

    /// <summary>Arrêt d'urgence. Se coupe d'ici, ne se rétablit que sur le PC.</summary>
    void Stop();
}
