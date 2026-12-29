namespace Optimus.Core.StarMap;

/// <summary>Un point posé dans la scène, à l'échelle du dessin.</summary>
/// <param name="At">Où le dessiner.</param>
/// <param name="Size">Rayon de la sphère, ou zéro pour une simple marque.</param>
public sealed record MapMark(MapSpot Spot, MapPoint At, double Size);

/// <summary>
/// Ce qu'on regarde : un système entier, ou un astre de près.
///
/// <b>Les tailles mentent, les directions non.</b> À l'échelle réelle Hurston ferait un
/// treize-millième de sa distance au soleil : un écran vide. Les astres sont donc grossis et les
/// lunes rapprochées, mais chacun reste dans sa vraie direction, et les distances affichées en
/// chiffres sont les vraies.
/// </summary>
public sealed record MapScene(MapSpot Center, IReadOnlyList<MapMark> Marks, MapPoint? Sun)
{
    /// <summary>Rayon du dessin d'un système : l'astre le plus lointain tombe à cette distance.</summary>
    private const double SystemSize = 10;

    public bool IsSystem => Center.Kind == MapKind.Star;

    public MapMark? Find(MapSpot? spot) => Marks.FirstOrDefault(m => m.Spot == spot);

    /// <summary>
    /// La marque qui représente ce point ici : lui-même, ou l'astre qui le porte. Lorville, vue du
    /// système, c'est Hurston.
    /// </summary>
    public MapMark? Nearest(MapSpot? spot)
    {
        for (MapSpot? s = spot; s is not null; s = s.Parent)
        {
            // Tout descend de l'étoile : s'arrêter dessus dirait « au soleil » d'un lieu absent.
            if (s.Kind == MapKind.Star && s != spot)
            {
                return null;
            }

            if (Find(s) is MapMark mark)
            {
                return mark;
            }
        }

        return null;
    }

    /// <summary>La scène où ce point se voit le mieux : l'astre qui le porte, ou le système.</summary>
    public static MapSpot CenterFor(MapSpot spot, MapSystem system) => spot switch
    {
        { IsBody: false, Parent: { IsGlobe: true } globe } => globe,
        { Kind: MapKind.Moon, Parent: MapSpot planet } => planet,
        { Kind: MapKind.Planet, Parent: { IsGlobe: true } planet } => planet,
        _ => system.Star,
    };

    public static MapScene For(MapSystem system, MapSpot center, DateTimeOffset when) =>
        center.IsGlobe ? OfGlobe(system, center, when) : OfSystem(system);

    private static MapScene OfSystem(MapSystem system)
    {
        MapSpot star = system.Star;

        // Un point de Lagrange qui abrite une station s'efface derrière elle : deux noms au même
        // endroit n'en feraient lire aucun.
        MapSpot[] spots = system.Spots
            .Where(s => s != star)
            .Where(s => s.Kind is MapKind.Lagrange or MapKind.Jump
                ? !system.ChildrenOf(s).Any()
                : s.Parent == star || s.Parent?.IsGlobe == false)
            .ToArray();

        double farthest = spots.Length == 0
            ? 1
            : spots.Max(s => (s.InSystem - star.InSystem).Length);

        List<MapMark> marks = [new(star, default, 0.5)];
        marks.AddRange(spots.Select(s => new MapMark(
            s,
            (s.InSystem - star.InSystem) * (SystemSize / farthest),
            s.IsGlobe ? Math.Clamp(0.08 * Math.Log10(s.Radius), 0.16, 0.36) : 0)));

        return new MapScene(star, marks, null);
    }

    private static MapScene OfGlobe(MapSystem system, MapSpot globe, DateTimeOffset when)
    {
        List<MapMark> marks = [new(globe, default, 1)];

        foreach (MapSpot place in system.ChildrenOf(globe).Where(s => !s.IsBody))
        {
            MapPoint at = place.At * (1 / globe.Radius);

            // Un bunker est sous la surface : il doit rester visible dessus.
            marks.Add(new MapMark(place, at.Length < 1 ? at * (1 / at.Length) : at, 0));
        }

        MapSpot[] moons = system.ChildrenOf(globe)
            .Where(s => s.IsGlobe)
            .OrderBy(s => (s.At - globe.At).Length)
            .ToArray();

        for (int i = 0; i < moons.Length; i++)
        {
            MapPoint to = moons[i].At - globe.At;

            // Le sol est fixe à l'écran : c'est donc le ciel, lunes comprises, qui tourne.
            MapPoint direction = Sunlight.Above(globe, moons[i], when) is (double lon, double lat)
                ? MapPoint.Toward(lon, lat)
                : to * (1 / to.Length);

            marks.Add(new MapMark(
                moons[i],
                direction * (2.9 + (0.55 * i)),
                Math.Clamp(moons[i].Radius / globe.Radius, 0.08, 0.3)));
        }

        return new MapScene(
            globe,
            marks,
            Sunlight.Sun(globe, when) is (double sunLon, double sunLat) ? MapPoint.Toward(sunLon, sunLat) : null);
    }
}
