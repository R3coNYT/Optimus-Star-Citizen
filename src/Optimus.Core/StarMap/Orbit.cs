namespace Optimus.Core.StarMap;

/// <summary>
/// La caméra : elle tourne autour d'un point, et dit où chaque chose tombe à l'écran.
///
/// Le calcul vit ici et non dans l'écran, parce que la 3D et les étiquettes posées dessus doivent
/// s'accorder au pixel près : un seul calcul, deux usages, et on peut l'éprouver sans fenêtre.
/// </summary>
public sealed class Orbit
{
    /// <summary>Champ de vision horizontal, en degrés.</summary>
    public const double FieldOfView = 45;

    private const double SteepestPitch = 85;

    private static readonly double HalfWidth = Math.Tan(FieldOfView * Math.PI / 360);

    public double Yaw { get; private set; }

    public double Pitch { get; private set; }

    public double Distance { get; private set; } = 10;

    public double Nearest { get; private set; } = 1;

    public double Farthest { get; private set; } = 100;

    public MapPoint Target { get; private set; }

    /// <summary>Où est l'œil.</summary>
    public MapPoint Eye => Target + (Back * Distance);

    /// <summary>Direction du regard.</summary>
    public MapPoint Look => Back * -1;

    private MapPoint Back => MapPoint.Toward(Yaw, Pitch);

    private MapPoint Right => MapPoint.Toward(Yaw + 90, 0);

    private MapPoint Up => MapPoint.Toward(Yaw + 180, 90 - Pitch);

    /// <summary>Repart d'une vue neuve sur une scène.</summary>
    public void Frame(double yaw, double pitch, double distance, double nearest, double farthest)
    {
        (Yaw, Target, Nearest, Farthest) = (yaw, default, nearest, farthest);
        Pitch = Math.Clamp(pitch, -SteepestPitch, SteepestPitch);
        Distance = Math.Clamp(distance, nearest, farthest);
    }

    public void Turn(double yaw, double pitch)
    {
        Yaw = (Yaw + yaw) % 360;
        Pitch = Math.Clamp(Pitch + pitch, -SteepestPitch, SteepestPitch);
    }

    /// <summary>Tourne pour amener cette direction face à l'œil.</summary>
    public void Face(MapPoint at)
    {
        Yaw = Math.Atan2(at.Y, at.X) * 180 / Math.PI;
        Pitch = Math.Clamp(
            Math.Atan2(at.Z, Math.Sqrt((at.X * at.X) + (at.Y * at.Y))) * 180 / Math.PI,
            -SteepestPitch,
            SteepestPitch);
    }

    public void Zoom(double factor) => Distance = Math.Clamp(Distance * factor, Nearest, Farthest);

    /// <summary>Glisse la vue, en fractions de la largeur de l'écran, sans sortir de la scène.</summary>
    public void Slide(double right, double up)
    {
        double span = 2 * HalfWidth * Distance;
        MapPoint moved = Target + (Right * (right * span)) + (Up * (up * span));
        double limit = Farthest / 2;

        Target = moved.Length > limit ? moved * (limit / moved.Length) : moved;
    }

    /// <summary>
    /// Où tombe ce point, le centre de l'écran étant (0, 0) et sa demi-largeur 1 ; et combien y
    /// mesure une longueur de 1. <c>null</c> s'il est derrière l'œil.
    /// </summary>
    public (double X, double Y, double Scale)? Project(MapPoint at)
    {
        MapPoint to = at - Eye;
        double depth = Dot(to, Look);

        if (depth < 0.01)
        {
            return null;
        }

        double scale = 1 / (depth * HalfWidth);
        return (Dot(to, Right) * scale, Dot(to, Up) * scale, scale);
    }

    /// <summary>Une sphère cache-t-elle ce point ?</summary>
    public bool Hides(MapPoint center, double radius, MapPoint at)
    {
        MapPoint ray = at - Eye;
        double length = ray.Length;
        MapPoint way = ray * (1 / length);
        MapPoint to = center - Eye;
        double along = Dot(to, way);
        double off = (to.Length * to.Length) - (along * along);

        // Un cheveu de tolérance : un lieu posé sur le sol n'est pas caché par ce sol.
        return along > 0 && off < radius * radius
               && along - Math.Sqrt((radius * radius) - off) < length - (radius * 0.02);
    }

    private static double Dot(MapPoint a, MapPoint b) => (a.X * b.X) + (a.Y * b.Y) + (a.Z * b.Z);
}
