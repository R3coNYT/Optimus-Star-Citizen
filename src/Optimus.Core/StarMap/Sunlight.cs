namespace Optimus.Core.StarMap;

/// <summary>Le jour ou la nuit en un lieu.</summary>
/// <param name="IsDay">Le soleil est au-dessus de l'horizon.</param>
/// <param name="LocalTime">Heure locale : midi quand le soleil est au plus haut.</param>
/// <param name="NextChange">Temps réel avant le prochain lever ou coucher ; <c>null</c> si cela n'arrive jamais.</param>
public sealed record Daylight(bool IsDay, TimeSpan LocalTime, TimeSpan? NextChange);

/// <summary>
/// Où est le soleil au-dessus d'un astre, à une heure donnée.
///
/// Le jeu fait tourner ses planètes à vitesse constante depuis une date fixe, la même pour tous les
/// serveurs : l'heure réelle suffit donc, sans rien demander au jeu. La méthode et les décalages
/// viennent de VerseTime (dydrmr, GPL-3.0), qui les a relevés sur place.
/// </summary>
public static class Sunlight
{
    private static readonly DateTimeOffset Epoch = new(2020, 1, 1, 0, 0, 0, TimeSpan.Zero);

    /// <summary>
    /// Longitude et latitude de l'astre <paramref name="other"/> au zénith de <paramref name="body"/>,
    /// ou <c>null</c> si l'on ignore comment <paramref name="body"/> tourne.
    /// </summary>
    public static (double Longitude, double Latitude)? Above(MapSpot body, MapSpot other, DateTimeOffset when)
    {
        ArgumentNullException.ThrowIfNull(body);
        ArgumentNullException.ThrowIfNull(other);

        if (body.DayHours is not double hours || hours <= 0)
        {
            return null;
        }

        MapPoint to = other.InSystem - body.InSystem;
        double turns = (when - Epoch).TotalHours / hours;
        double spin = 360 - ((turns - Math.Floor(turns)) * 360) - body.DayOffset;
        double still = (Math.Atan2(to.Y, to.X) * 180 / Math.PI) - 90;

        return (
            Around(still + spin),
            Math.Atan2(to.Z, Math.Sqrt((to.X * to.X) + (to.Y * to.Y))) * 180 / Math.PI);
    }

    /// <summary>L'étoile au-dessus de l'astre, ou <c>null</c> si on ne sait pas la placer.</summary>
    public static (double Longitude, double Latitude)? Sun(MapSpot body, DateTimeOffset when)
    {
        MapSpot? star = body;

        while (star is not null && star.Kind != MapKind.Star)
        {
            star = star.Parent;
        }

        return star is null || star == body ? null : Above(body, star, when);
    }

    /// <summary>Le jour ou la nuit en ce lieu, ou <c>null</c> s'il n'est pas à la surface d'un astre connu.</summary>
    public static Daylight? At(MapSpot place, DateTimeOffset when)
    {
        ArgumentNullException.ThrowIfNull(place);

        if (place.IsBody || place.Parent is not { IsGlobe: true, DayHours: double hours } body
            || Sun(body, when) is not (double sunLongitude, double sunLatitude))
        {
            return null;
        }

        double longitude = Math.Atan2(place.At.Y, place.At.X) * 180 / Math.PI;
        double latitude = Math.Atan2(place.At.Z, Math.Sqrt((place.At.X * place.At.X) + (place.At.Y * place.At.Y)));

        // Négatif le matin, nul à midi, positif l'après-midi. Le soleil avance vers l'ouest.
        double angle = Around(longitude - sunLongitude);
        TimeSpan local = TimeSpan.FromDays((angle + 180) / 360 % 1);

        double horizon = -Math.Tan(latitude) * Math.Tan(sunLatitude * Math.PI / 180);

        // Près d'un pôle, le soleil peut ne jamais se lever, ou ne jamais se coucher.
        if (Math.Abs(horizon) >= 1)
        {
            return new Daylight(horizon < 0, local, null);
        }

        double half = Math.Acos(horizon) * 180 / Math.PI;
        bool isDay = Math.Abs(angle) < half;
        double left = isDay ? half - angle : (360 - half - angle) % 360;

        return new Daylight(isDay, local, TimeSpan.FromHours(left / 360 * hours));
    }

    /// <summary>Ramène un angle entre -180 et 180 degrés.</summary>
    private static double Around(double degrees)
    {
        double turn = ((degrees % 360) + 360) % 360;
        return turn > 180 ? turn - 360 : turn;
    }
}
