using Contabot.Web.Services;

namespace Contabot.Tests.Localization;

public class ChatMarkupTests
{
    [Fact]
    public void Nunca_deja_pasar_html_del_modelo_ni_de_los_datos()
    {
        var html = ChatMarkup.ToHtml("<script>alert(1)</script> y <img src=x onerror=alert(2)> **negrita**");

        Assert.DoesNotContain("<script", html);
        Assert.DoesNotContain("<img", html);
        Assert.Contains("&lt;script&gt;", html);
        Assert.Contains("<strong>negrita</strong>", html);
    }

    [Fact]
    public void Las_cifras_se_resaltan_pero_no_las_fechas_ni_las_entidades()
    {
        var html = ChatMarkup.ToHtml("El 2026-12-18 gastaste 1,250.50 DOP (15%) en «Café» y 3 veces \"más\" it's");

        Assert.Contains("<span class=\"num\">1,250.50 DOP</span>", html);
        Assert.Contains("<span class=\"num\">15%</span>", html);
        Assert.DoesNotContain("<span class=\"num\">2026", html);
        Assert.DoesNotContain("&#<span", html); // la comilla escapada (&#39;) no se parte
        Assert.Contains("<span class=\"num\">3</span>", html);
    }

    [Fact]
    public void Reconoce_listas_titulos_y_parrafos()
    {
        var html = ChatMarkup.ToHtml("## Resumen\nPrimera línea\nSegunda\n\n- uno\n- dos\n\n1. a\n2. b");

        Assert.Contains("<h4>Resumen</h4>", html);
        Assert.Contains("<p>Primera línea<br>Segunda</p>", html);
        Assert.Contains("<ul><li>uno</li><li>dos</li></ul>", html);
        Assert.Contains("<ol><li>a</li><li>b</li></ol>", html);
    }

    [Fact]
    public void Un_punto_final_no_entra_en_la_cifra()
    {
        Assert.Contains("<span class=\"num\">500</span>.", ChatMarkup.ToHtml("Gastaste 500."));
        Assert.Equal(string.Empty, ChatMarkup.ToHtml(null));
    }
}
