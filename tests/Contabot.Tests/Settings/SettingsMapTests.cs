using Contabot.Web.Services;

namespace Contabot.Tests.Settings;

public sealed class SettingsMapTests
{
    private static IEnumerable<SettingsEntry> AllEntries => SettingsMap.Groups.SelectMany(g => g.Entries);

    [Fact]
    public void Cada_pantalla_aparece_una_sola_vez_y_con_texto()
    {
        var hrefs = AllEntries.Select(e => e.Href).ToList();
        Assert.Equal(hrefs.Count, hrefs.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(AllEntries, e =>
        {
            Assert.False(string.IsNullOrWhiteSpace(e.Title));
            Assert.False(string.IsNullOrWhiteSpace(e.Description));
            Assert.False(string.IsNullOrWhiteSpace(e.Icon));
        });
    }

    [Fact]
    public void Los_textos_estan_traducidos_al_ingles()
    {
        var table = Loc.TableOf("en");
        var texts = SettingsMap.Groups.SelectMany(g => new[] { g.Title, g.Blurb })
            .Concat(AllEntries.SelectMany(e => new[] { e.Title, e.Description }))
            .Where(t => !table.ContainsKey(t)).Distinct().Order().ToList();
        Assert.True(texts.Count == 0, "Faltan en Localization/en.json:\n" + string.Join("\n", texts));
    }

    [Fact]
    public void Los_iconos_existen_en_el_catalogo()
    {
        var ico = File.ReadAllText(Path.Combine(SourceRoot(), "Contabot.Web", "Components", "Shared", "Ico.razor"));
        Assert.All(AllEntries.Select(e => e.Icon).Distinct(), name => Assert.Contains($"\"{name}\" =>", ico));
    }

    [Fact]
    public void Quien_no_es_administrador_no_ve_las_pantallas_de_administracion()
    {
        var member = SettingsMap.For(admin: false);
        Assert.DoesNotContain(member.SelectMany(g => g.Entries), e => e.AdminOnly);
        Assert.DoesNotContain(member, g => g.Title == "Administración");     // un grupo sin pantallas visibles desaparece

        var admin = SettingsMap.For(admin: true);
        Assert.Contains(admin, g => g.Title == "Administración" && g.Entries.Count == 3);
        Assert.Equal(AllEntries.Count(), admin.Sum(g => g.Entries.Count));
    }

    [Theory]
    [InlineData("/ajustes", true)]
    [InlineData("perfil", true)]
    [InlineData("/seguridad", true)]
    [InlineData("/categorias", true)]
    [InlineData("/monedas/", true)]
    [InlineData("/importar", true)]
    [InlineData("/movimientos", false)]
    [InlineData("/presupuestos", false)]
    [InlineData("", false)]
    public void El_engranaje_se_activa_solo_en_ajustes(string path, bool expected) =>
        Assert.Equal(expected, SettingsMap.Owns(path));

    [Theory]
    [InlineData("/categorias", "Finanzas")]
    [InlineData("/reglas", "Finanzas")]
    [InlineData("/usuarios", "Administración")]
    [InlineData("/perfil", "Mi cuenta")]
    [InlineData("/seguridad", "Mi cuenta")]
    [InlineData("/importar", "Datos")]
    [InlineData("/perfil?tab=tokens", "Mi cuenta")]
    public void Cada_ruta_pertenece_a_su_grupo(string path, string group) =>
        Assert.Equal(group, SettingsMap.GroupOf(path)?.Title);

    [Fact]
    public void Una_ruta_ajena_o_la_principal_no_tiene_grupo()
    {
        Assert.Null(SettingsMap.GroupOf("/movimientos"));
        Assert.Null(SettingsMap.GroupOf("/ajustes"));
    }

    [Fact]
    public void Las_hermanas_solo_salen_si_hay_paginas_distintas()
    {
        Assert.Equal(["categorias", "reglas", "monedas", "entidades"], SettingsMap.Siblings("/monedas", admin: false).Select(e => e.Path));
        Assert.Equal(3, SettingsMap.Siblings("/usuarios", admin: true).Count);
        Assert.Empty(SettingsMap.Siblings("/usuarios", admin: false));       // no ve ninguna pantalla de ese grupo
        Assert.Empty(SettingsMap.Siblings("/perfil", admin: true));          // las tres entradas son la misma página (pestañas)
        Assert.Empty(SettingsMap.Siblings("/importar", admin: true));        // un grupo de una sola pantalla
        Assert.Empty(SettingsMap.Siblings("/movimientos", admin: true));
    }

    [Fact]
    public void Las_entradas_con_pestana_comparten_ruta()
    {
        var tokens = AllEntries.Single(e => e.Href == "perfil?tab=tokens");
        Assert.Equal("perfil", tokens.Path);
        Assert.Equal("perfil", AllEntries.Single(e => e.Href == "perfil").Path);
    }

    private static string SourceRoot()
    {
        var dir = new DirectoryInfo(AppContext.BaseDirectory);
        while (dir is not null && !Directory.Exists(Path.Combine(dir.FullName, "src", "Contabot.Web"))) dir = dir.Parent;
        return Path.Combine(dir!.FullName, "src");
    }
}
