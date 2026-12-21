using Contabot.Application.Planning;

namespace Contabot.Tests.Calendar;

public sealed class HomeLayoutTests
{
    [Fact]
    public void Sin_texto_se_usa_el_orden_por_defecto()
    {
        Assert.Equal(HomeLayout.AllBlocks, HomeLayout.Parse(null).Order);
        Assert.Equal(HomeLayout.AllBlocks, HomeLayout.Parse("  ").Order);
        Assert.False(HomeLayout.Default.IsHidden(HomeLayout.Cards));
    }

    [Fact]
    public void Guardar_y_leer_conserva_el_orden_y_lo_oculto()
    {
        var layout = HomeLayout.Default.MoveTo(HomeLayout.Recent, 0).Toggle(HomeLayout.Upcoming);
        var back = HomeLayout.Parse(layout.Serialize());

        Assert.Equal(layout.Order, back.Order);
        Assert.Equal(HomeLayout.Recent, back.Order[0]);
        Assert.True(back.IsHidden(HomeLayout.Upcoming));
        Assert.False(back.IsHidden(HomeLayout.Recent));
    }

    [Fact]
    public void Los_ids_desconocidos_o_repetidos_se_ignoran_y_los_que_faltan_se_añaden_al_final()
    {
        var layout = HomeLayout.Parse("recent,raro,-recent,cards");

        Assert.Equal([HomeLayout.Recent, HomeLayout.Cards, HomeLayout.Accounts, HomeLayout.Upcoming, HomeLayout.Forecast], layout.Order);
        Assert.False(layout.IsHidden(HomeLayout.Recent));
    }

    [Fact]
    public void Mover_sube_y_baja_sin_salirse_de_los_extremos()
    {
        var layout = HomeLayout.Default;
        Assert.Equal(layout.Order, layout.Move(HomeLayout.Cards, -1).Order);
        Assert.Equal(layout.Order, layout.Move(HomeLayout.Recent, 1).Order);
        Assert.Equal(HomeLayout.Accounts, layout.Move(HomeLayout.Cards, 1).Order[0]);
        Assert.Equal(HomeLayout.Recent, layout.MoveTo(HomeLayout.Recent, -5).Order[0]);
        Assert.Equal(layout.Order, layout.Move("no-existe", 1).Order);
    }

    [Fact]
    public void Ocultar_y_mostrar_alternan_y_un_id_ajeno_no_hace_nada()
    {
        var hidden = HomeLayout.Default.Toggle(HomeLayout.Forecast);
        Assert.True(hidden.IsHidden(HomeLayout.Forecast));
        Assert.False(hidden.Toggle(HomeLayout.Forecast).IsHidden(HomeLayout.Forecast));
        Assert.Same(HomeLayout.Default, HomeLayout.Default.Toggle("raro"));
    }

    [Fact]
    public void Cada_bloque_tiene_su_titulo()
    {
        Assert.All(HomeLayout.AllBlocks, id => Assert.NotEqual(id, HomeLayout.LabelOf(id)));
        Assert.Equal("raro", HomeLayout.LabelOf("raro"));
    }
}
