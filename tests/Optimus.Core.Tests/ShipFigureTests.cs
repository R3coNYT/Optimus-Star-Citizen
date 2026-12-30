using Optimus.Core.Game;

namespace Optimus.Core.Tests;

/// <summary>La silhouette : le bon dessin, les bonnes faces, et rien d'inventé.</summary>
public sealed class ShipFigureTests
{
    private static readonly ShipSnapshot Flying = new(InGame: true, InVehicle: true);

    [Theory]
    [InlineData("AEGS_Avenger_Titan", ShipShape.Multirole)]
    [InlineData("AEGS_Gladius", ShipShape.Fighter)]
    [InlineData("ANVL_Hornet_F7C_Mk2", ShipShape.Fighter)]
    [InlineData("CRUS_Starfighter_Ion", ShipShape.Fighter)]
    [InlineData("MISC_Freelancer_MAX", ShipShape.Hauler)]
    [InlineData("CRUS_Starlifter_C2", ShipShape.Large)]
    [InlineData("DRAK_Dragonfly_Black", ShipShape.Bike)]

    // « constellation » contient « ion » : seul le mot entier compte.
    [InlineData("RSI_Constellation_Andromeda", ShipShape.Large)]
    [InlineData("XXXX_Vaisseau_De_Demain", ShipShape.Multirole)]
    [InlineData("", ShipShape.Multirole)]
    [InlineData(null, ShipShape.Multirole)]
    public void Chaque_vaisseau_a_sa_silhouette(string? className, ShipShape expected) =>
        Assert.Equal(expected, ShipDrawing.Recognize(className));

    /// <summary>Un contour qui ne part pas de l'axe laisserait un trou une fois reflété.</summary>
    [Fact]
    public void Chaque_dessin_est_ferme_et_tient_dans_son_cadre()
    {
        foreach (ShipShape shape in Enum.GetValues<ShipShape>())
        {
            ShipDrawing drawing = ShipDrawing.Of(shape);

            foreach (IReadOnlyList<ShapePoint> line in (IReadOnlyList<ShapePoint>[])[drawing.Outline, drawing.Canopy])
            {
                Assert.Equal((0, 0), (line[0].X, line[^1].X));
                Assert.True(line[0].Y < line[^1].Y);
            }

            Assert.All(
                [.. drawing.Outline, .. drawing.Canopy, .. drawing.Engines, .. drawing.Guns, .. drawing.Gear],
                p =>
                {
                    Assert.InRange(p.X, 0, 1);
                    Assert.InRange(p.Y, -1, 1);
                });
        }
    }

    [Fact]
    public void Les_faces_gardent_l_ordre_du_jeu()
    {
        Assert.Equal(new ShieldFaces(4, 0.1f, 0.2f, 0.3f, 0.4f), ShieldFaces.From([0.1f, 0.2f, 0.3f, 0.4f]));
        Assert.Equal((2, 0.1f, 0.2f), ShieldFaces.From([0.1f, 0.2f]) is { } two ? (two.Count, two.Front, two.Back) : default);
        Assert.Equal((1, 0.7f), ShieldFaces.From([0.7f]) is { } one ? (one.Count, one.Front) : default);
    }

    [Fact]
    public void Un_nombre_de_faces_inconnu_ne_se_dessine_pas()
    {
        Assert.Null(ShieldFaces.From([]));
        Assert.Null(ShieldFaces.From([1f, 1f, 1f]));
    }

    [Fact]
    public void Une_alerte_passe_devant_tout_le_reste()
    {
        IReadOnlyList<ShipReadout> readouts = ShipReadout.From(Flying with
        {
            Health = 1f,
            Alerts = new ShipAlerts(Missile: ShipAlert.Major, Radar: ShipAlert.Minor),
        });

        Assert.Equal(
            [("Ship.Missile", "Ship.Incoming", ReadoutTone.Critical), ("Ship.Radar", "Ship.AlertMinor", ReadoutTone.Attention)],
            readouts.Take(2).Select(r => (r.LabelKey, r.ValueKey, r.Tone)));
        Assert.Equal("Ship.Health", readouts[2].LabelKey);
    }
}
