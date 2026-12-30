namespace Optimus.Core.Game;

/// <summary>
/// La charge des boucliers, face par face, entre 0 et 1.
///
/// Un vaisseau en a une (une bulle), deux (avant, arrière) ou quatre : <paramref name="Count"/> le
/// dit. Avec moins de quatre faces, les côtés ne veulent rien dire et ne se dessinent pas.
/// </summary>
public readonly record struct ShieldFaces(int Count, float Front, float Back, float Left, float Right)
{
    /// <summary>
    /// Lit la liste du jeu. Un nombre de faces qu'il n'annonce pas rend <c>null</c> : mieux vaut ne
    /// rien dessiner que de peindre la mauvaise face.
    /// </summary>
    public static ShieldFaces? From(IReadOnlyList<float> faces) => faces.Count switch
    {
        1 => new(1, faces[0], faces[0], faces[0], faces[0]),
        2 => new(2, faces[0], faces[1], faces[0], faces[1]),
        4 => new(4, faces[0], faces[1], faces[2], faces[3]),
        _ => null,
    };
}

/// <summary>Ce que dit un voyant du tableau de bord. Du plus calme au plus grave.</summary>
public enum ShipAlert
{
    None,
    Minor,
    Major,
}

/// <summary>Les voyants d'alerte, système par système.</summary>
public readonly record struct ShipAlerts(
    ShipAlert Power = ShipAlert.None,
    ShipAlert Weapons = ShipAlert.None,
    ShipAlert Thrusters = ShipAlert.None,
    ShipAlert Shields = ShipAlert.None,
    ShipAlert Cooling = ShipAlert.None,
    ShipAlert Quantum = ShipAlert.None,
    ShipAlert Radar = ShipAlert.None,
    ShipAlert Missile = ShipAlert.None)
{
    /// <summary>Combien de voyants sont allumés.</summary>
    public int Count => new[] { Power, Weapons, Thrusters, Shields, Cooling, Quantum, Radar, Missile }
        .Count(a => a != ShipAlert.None);
}
