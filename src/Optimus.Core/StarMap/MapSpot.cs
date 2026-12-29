namespace Optimus.Core.StarMap;

/// <summary>Ce qu'on trouve sur la carte. Les astres et points de l'espace d'abord, les lieux ensuite.</summary>
public enum MapKind
{
    Star,
    Planet,
    Moon,
    Lagrange,
    Jump,

    City,
    Station,
    Settlement,
    Outpost,
    Facility,
    Bunker,
    Shelter,
    Landmark,
    Comm,
    Asteroids,
}

/// <summary>Un point de l'espace, en kilomètres. L'axe Z est celui des pôles.</summary>
public readonly record struct MapPoint(double X, double Y, double Z)
{
    public double Length => Math.Sqrt((X * X) + (Y * Y) + (Z * Z));

    public static MapPoint operator +(MapPoint a, MapPoint b) => new(a.X + b.X, a.Y + b.Y, a.Z + b.Z);

    public static MapPoint operator -(MapPoint a, MapPoint b) => new(a.X - b.X, a.Y - b.Y, a.Z - b.Z);

    public static MapPoint operator *(MapPoint a, double k) => new(a.X * k, a.Y * k, a.Z * k);

    /// <summary>Direction donnée par une longitude et une latitude, en degrés.</summary>
    public static MapPoint Toward(double longitude, double latitude)
    {
        double lon = longitude * Math.PI / 180;
        double lat = latitude * Math.PI / 180;

        return new MapPoint(Math.Cos(lat) * Math.Cos(lon), Math.Cos(lat) * Math.Sin(lon), Math.Sin(lat));
    }
}

/// <summary>
/// Un astre ou un lieu.
///
/// <b>Deux repères, comme dans le jeu.</b> Un astre donne sa position dans son système. Un lieu la
/// donne par rapport à son parent, et sur une planète ce repère tourne avec elle : Lorville ne
/// bouge pas du sol de Hurston, c'est le soleil qui passe au-dessus.
/// </summary>
public sealed class MapSpot(string name, MapKind kind, string system, MapSpot? parent, MapPoint at)
{
    public string Name { get; } = name;

    public MapKind Kind { get; } = kind;

    public string System { get; } = system;

    /// <summary>L'astre autour duquel, ou sur lequel, ce point se trouve. <c>null</c> pour l'étoile.</summary>
    public MapSpot? Parent { get; } = parent;

    public MapPoint At { get; } = at;

    /// <summary>Rayon en kilomètres, ou zéro pour un simple point.</summary>
    public double Radius { get; init; }

    /// <summary>Durée réelle d'un tour, en heures ; <c>null</c> si l'astre ne tourne pas ou qu'on l'ignore.</summary>
    public double? DayHours { get; init; }

    /// <summary>Décalage de la rotation, en degrés, mesuré par les joueurs.</summary>
    public double DayOffset { get; init; }

    /// <summary>Teinte de l'astre, en RVB hexadécimal.</summary>
    public string? Color { get; init; }

    /// <summary>Bords intérieur et extérieur de l'anneau, en kilomètres.</summary>
    public (double Inner, double Outer)? Ring { get; init; }

    /// <summary>Astre ou point de l'espace, par opposition à un lieu où l'on se pose.</summary>
    public bool IsBody => Kind <= MapKind.Jump;

    /// <summary>A-t-il une surface qu'on peut regarder de près ?</summary>
    public bool IsGlobe => Kind is MapKind.Planet or MapKind.Moon;

    /// <summary>
    /// Position dans le système. Pour un lieu au sol elle ignore la rotation de l'astre : l'erreur
    /// vaut au plus son diamètre, invisible à l'échelle où l'on s'en sert.
    /// </summary>
    public MapPoint InSystem => IsBody || Parent is null ? At : Parent.InSystem + At;
}
