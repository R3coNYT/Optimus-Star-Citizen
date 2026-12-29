using Optimus.Core.StarMap;

namespace Optimus.Core.Tests;

/// <summary>La caméra de la carte : si elle se trompe, les noms ne tombent plus sur les planètes.</summary>
public sealed class OrbitTests
{
    private readonly Orbit _orbit = new();

    public OrbitTests() => _orbit.Frame(0, 0, 10, 2, 40);

    [Fact]
    public void L_oeil_regarde_le_centre_depuis_sa_distance()
    {
        Assert.Equal(new MapPoint(10, 0, 0), _orbit.Eye);
        Assert.Equal(0, _orbit.Project(default)!.Value.X, 6);
        Assert.Equal(0, _orbit.Project(default)!.Value.Y, 6);
    }

    /// <summary>Vu depuis +X, l'axe Y part à droite et le nord monte.</summary>
    [Fact]
    public void La_droite_est_a_droite_et_le_nord_en_haut()
    {
        (double x, double y, _) = _orbit.Project(new MapPoint(0, 1, 2))!.Value;

        Assert.True(x > 0);
        Assert.Equal(2 * x, y, 6);
    }

    /// <summary>À dix de distance, un champ de 45° montre dix fois la tangente de 22,5° de chaque côté.</summary>
    [Fact]
    public void Le_bord_du_champ_tombe_au_bord_de_l_ecran() =>
        Assert.Equal(1, _orbit.Project(new MapPoint(0, 10 * Math.Tan(Math.PI / 8), 0))!.Value.X, 6);

    [Fact]
    public void Ce_qui_est_derriere_l_oeil_ne_se_dessine_pas() =>
        Assert.Null(_orbit.Project(new MapPoint(11, 0, 0)));

    [Theory]
    [InlineData(1, 0, 0, false)]
    [InlineData(-1, 0, 0, true)]
    [InlineData(0, 3, 0, false)]
    [InlineData(-3, 0.2, 0, true)]
    public void Une_planete_cache_son_autre_face(double x, double y, double z, bool hidden) =>
        Assert.Equal(hidden, _orbit.Hides(default, 1, new MapPoint(x, y, z)));

    [Fact]
    public void Un_astre_dans_notre_dos_ne_cache_rien() =>
        Assert.False(_orbit.Hides(new MapPoint(20, 0, 0), 1, default));

    [Fact]
    public void On_amene_un_lieu_cache_au_centre()
    {
        MapPoint place = MapPoint.Toward(200, -30);
        Assert.True(_orbit.Hides(default, 1, place));

        _orbit.Face(place);

        Assert.False(_orbit.Hides(default, 1, place));
        Assert.Equal(0, _orbit.Project(place)!.Value.X, 6);
        Assert.Equal(0, _orbit.Project(place)!.Value.Y, 6);
    }

    [Fact]
    public void Le_zoom_et_la_bascule_ont_des_butees()
    {
        _orbit.Zoom(1000);
        Assert.Equal(40, _orbit.Distance);
        _orbit.Zoom(0.0001);
        Assert.Equal(2, _orbit.Distance);
        _orbit.Turn(0, 500);
        Assert.Equal(85, _orbit.Pitch);
    }

    [Fact]
    public void On_ne_peut_pas_glisser_hors_de_la_carte()
    {
        for (int i = 0; i < 200; i++)
        {
            _orbit.Slide(1, 1);
        }

        Assert.Equal(20, _orbit.Target.Length, 6);
    }
}
