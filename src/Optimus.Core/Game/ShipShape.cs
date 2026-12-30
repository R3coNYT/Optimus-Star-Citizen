namespace Optimus.Core.Game;

/// <summary>À quoi le vaisseau ressemble vu de dessus. Une famille, pas un modèle.</summary>
public enum ShipShape
{
    /// <summary>Le cas général, et celui d'un vaisseau qu'on ne connaît pas encore.</summary>
    Multirole,

    Fighter,
    Hauler,
    Large,
    Ground,
    Bike,
}

/// <summary>Un point du dessin. X va de 0, l'axe, à 1 sur la droite ; Y de -1, le nez, à 1, la queue.</summary>
public readonly record struct ShapePoint(double X, double Y);

/// <summary>
/// Le dessin d'une famille de vaisseaux, vu de dessus.
///
/// <b>Dessiné pour Optimus, sans rien prendre au jeu</b> : ses modèles appartiennent à CIG. Seule la
/// moitié droite est écrite ; l'autre est son reflet, ce qui interdit un vaisseau de travers.
/// </summary>
/// <param name="Outline">Le contour, du nez à la queue.</param>
/// <param name="Canopy">La verrière, de l'avant à l'arrière.</param>
/// <param name="Engines">Les tuyères.</param>
/// <param name="Guns">Le bout des armes.</param>
/// <param name="Gear">Les patins de côté ; celui de l'avant est sur l'axe.</param>
public sealed record ShipDrawing(
    IReadOnlyList<ShapePoint> Outline,
    IReadOnlyList<ShapePoint> Canopy,
    IReadOnlyList<ShapePoint> Engines,
    IReadOnlyList<ShapePoint> Guns,
    IReadOnlyList<ShapePoint> Gear)
{
    private static readonly Dictionary<ShipShape, ShipDrawing> All = new()
    {
        [ShipShape.Multirole] = new(
            P(0, -1, .1, -.92, .16, -.6, .2, -.2, .34, -.05, .8, .25, .84, .5, .36, .42, .34, .8, .16, .88, 0, .84),
            P(0, -.8, .06, -.72, .08, -.45, 0, -.38), P(.25, .84), P(.62, .13), P(.24, .35)),
        [ShipShape.Fighter] = new(
            P(0, -1, .06, -.82, .12, -.35, .2, -.1, .86, .45, .9, .64, .3, .5, .26, .8, .1, .86, 0, .8),
            P(0, -.55, .06, -.45, .07, -.15, 0, -.05), P(.17, .82), P(.5, .15), P(.2, .4)),
        [ShipShape.Hauler] = new(
            P(0, -.95, .18, -.9, .24, -.62, .32, -.55, .34, .48, .54, .54, .56, .85, .32, .9, 0, .88),
            P(0, -.88, .12, -.84, .15, -.68, 0, -.66), P(.2, .89, .45, .87), P(.29, -.58), P(.26, .4)),
        [ShipShape.Large] = new(
            P(0, -1, .12, -.95, .2, -.6, .34, -.42, .36, 0, .6, .18, .62, .6, .42, .66, .4, .92, 0, .95),
            P(0, -.72, .08, -.68, .1, -.55, 0, -.52), P(.12, .94, .3, .93, .52, .63), P(.27, -.52, .48, .09), P(.3, .5)),
        [ShipShape.Ground] = new(
            P(0, -.8, .36, -.76, .44, -.5, .44, .66, .36, .8, 0, .8),
            P(0, -.6, .28, -.56, .3, -.3, 0, -.28), P(), P(.1, -.8), P()),
        [ShipShape.Bike] = new(
            P(0, -.95, .08, -.85, .1, -.3, .24, -.2, .26, .1, .12, .2, .14, .6, .1, .85, 0, .88),
            P(0, -.35, .05, -.3, .05, .1, 0, .15), P(.06, .87), P(.09, -.75), P()),
    };

    /// <summary>
    /// Des mots du nom interne du jeu (« AEGS_Avenger_Titan »). Absent d'ici, un vaisseau garde le
    /// dessin général : une liste incomplète donne un dessin moins juste, jamais un écran vide.
    /// </summary>
    private static readonly (string Word, ShipShape Shape)[] Known =
    [
        .. Family(ShipShape.Fighter,
            "arrow", "blade", "buccaneer", "defender", "eclipse", "f7", "f8", "gladiator", "gladius", "glaive",
            "guardian", "hawk", "hornet", "hurricane", "inferno", "ion", "khartu", "lightning", "m50", "mustang",
            "razor", "sabre", "scorpius", "scythe", "stinger", "talon", "vanguard", "wolf"),
        .. Family(ShipShape.Hauler,
            "c1", "caterpillar", "expanse", "freelancer", "hermes", "hull", "ironclad", "prospector", "raft",
            "railen", "shiv", "spirit", "vulture", "zeus"),
        .. Family(ShipShape.Large,
            "600i", "890jump", "a2", "c2", "carrack", "constellation", "galaxy", "hammerhead", "hercules", "idris",
            "javelin", "m2", "merchantman", "mole", "nautilus", "odyssey", "orion", "perseus", "polaris",
            "reclaimer", "redeemer", "retaliator", "starfarer", "starlifter", "valkyrie"),
        .. Family(ShipShape.Bike,
            "dragonfly", "hoverquad", "nox", "pulse", "ranger", "x1"),
    ];

    public static ShipDrawing Of(ShipShape shape) => All[shape];

    /// <summary>La famille d'un vaisseau, d'après son nom interne.</summary>
    public static ShipShape Recognize(string? className)
    {
        string[] words = (className ?? string.Empty).ToLowerInvariant().Split('_', ' ', '-');

        // Par mot entier : « ion » ne doit pas se reconnaître dans « constellation ».
        return Known.FirstOrDefault(k => words.Contains(k.Word)).Shape;
    }

    private static IEnumerable<(string, ShipShape)> Family(ShipShape shape, params string[] words) =>
        words.Select(w => (w, shape));

    private static ShapePoint[] P(params double[] xy) =>
        Enumerable.Range(0, xy.Length / 2).Select(i => new ShapePoint(xy[2 * i], xy[(2 * i) + 1])).ToArray();
}
