using Contabot.Domain.Security;
using Contabot.Domain.SharedKernel;

namespace Contabot.Tests.Domain;

public class ApiTokenTests
{
    private static readonly DateTimeOffset Now = new(2026, 12, 11, 10, 0, 0, TimeSpan.Zero);
    private static readonly ApiScopes Read = ApiScopes.Of([ApiScope.AccountsRead, ApiScope.TransactionsRead]);

    private static IssuedApiToken Issue(TimeSpan? lifetime = null, string name = "Home Assistant") =>
        ApiToken.Issue("user-1", name, Read, lifetime ?? TimeSpan.FromDays(90), Now);

    [Fact]
    public void El_token_en_claro_tiene_el_formato_esperado_y_se_puede_separar()
    {
        var issued = Issue();

        Assert.StartsWith("ctb_", issued.PlainText);
        Assert.True(ApiToken.TryParse(issued.PlainText, out var publicId, out var secret));
        Assert.Equal(issued.Token.PublicId, publicId);
        Assert.True(issued.Token.Matches(secret));
    }

    [Fact]
    public void Nunca_se_guarda_el_secreto_solo_su_hash()
    {
        var issued = Issue();
        Assert.True(ApiToken.TryParse(issued.PlainText, out _, out var secret));

        Assert.Equal(32, issued.Token.SecretHash.Length); // SHA-256
        Assert.DoesNotContain(secret, Convert.ToBase64String(issued.Token.SecretHash));
        Assert.DoesNotContain(secret, issued.Token.PublicId);
    }

    [Fact]
    public void Un_secreto_incorrecto_no_autentica()
    {
        var issued = Issue();
        Assert.False(issued.Token.Matches("secreto-inventado"));
    }

    [Fact]
    public void Dos_tokens_nunca_coinciden()
    {
        var a = Issue();
        var b = Issue();
        Assert.NotEqual(a.PlainText, b.PlainText);
        Assert.NotEqual(a.Token.PublicId, b.Token.PublicId);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("ctb_abc")]
    [InlineData("xyz_0123456789abcdef_secreto")]
    [InlineData("ctb_0123_secreto")]
    [InlineData("ctb_0123456789abcdef_")]
    [InlineData("Bearer ctb_0123456789abcdef_secreto")]
    public void Los_formatos_invalidos_se_rechazan(string? presented)
    {
        Assert.False(ApiToken.TryParse(presented, out _, out _));
    }

    [Fact]
    public void Un_secreto_con_guion_bajo_no_rompe_el_formato()
    {
        Assert.True(ApiToken.TryParse("ctb_0123456789abcdef_ab_cd-ef", out var id, out var secret));
        Assert.Equal("0123456789abcdef", id);
        Assert.Equal("ab_cd-ef", secret);
    }

    [Fact]
    public void Caduca_a_la_fecha_indicada()
    {
        var token = Issue(TimeSpan.FromDays(30)).Token;

        Assert.True(token.IsUsable(Now.AddDays(29)));
        Assert.False(token.IsUsable(Now.AddDays(30)));
        Assert.True(token.IsExpired(Now.AddDays(31)));
    }

    [Fact]
    public void Sin_caducidad_es_una_decision_explicita()
    {
        var token = ApiToken.Issue("user-1", "Script", Read, lifetime: null, Now).Token;

        Assert.Null(token.ExpiresAt);
        Assert.True(token.IsUsable(Now.AddYears(10)));
    }

    [Theory]
    [InlineData(0)]
    [InlineData(-1)]
    [InlineData(366)]
    public void La_vigencia_fuera_de_rango_se_rechaza(int days)
    {
        Assert.Throws<DomainException>(() => ApiToken.Issue("user-1", "x", Read, TimeSpan.FromDays(days), Now));
    }

    [Fact]
    public void Revocar_lo_deja_inservible_y_emite_un_evento_una_sola_vez()
    {
        var token = Issue().Token;
        token.ClearDomainEvents();

        token.Revoke(Now.AddDays(1));
        token.Revoke(Now.AddDays(2)); // idempotente

        Assert.False(token.IsUsable(Now.AddDays(1)));
        Assert.Equal(Now.AddDays(1), token.RevokedAt);
        Assert.IsType<ApiTokenRevoked>(Assert.Single(token.DomainEvents));
    }

    [Fact]
    public void Emitir_un_token_lanza_el_evento_de_auditoria()
    {
        var evt = Assert.IsType<ApiTokenIssued>(Assert.Single(Issue().Token.DomainEvents));
        Assert.Equal("user-1", evt.OwnerId);
    }

    [Fact]
    public void El_ultimo_uso_no_se_reescribe_en_cada_peticion()
    {
        var token = Issue().Token;

        Assert.True(token.RecordUse(Now, "10.0.0.1"));            // primera vez
        Assert.False(token.RecordUse(Now.AddSeconds(30), "10.0.0.1")); // misma IP, reciente: sin escritura
        Assert.True(token.RecordUse(Now.AddSeconds(40), "10.0.0.2"));  // IP nueva: se anota
        Assert.True(token.RecordUse(Now.AddMinutes(10), "10.0.0.2"));  // pasado el margen
    }

    [Theory]
    [InlineData("")]
    [InlineData("   ")]
    public void El_nombre_es_obligatorio(string name)
    {
        Assert.Throws<DomainException>(() => Issue(name: name));
    }

    [Fact]
    public void Sin_permisos_no_se_puede_crear_un_conjunto()
    {
        Assert.Throws<DomainException>(() => ApiScopes.Of([]));
        Assert.Throws<DomainException>(() => ApiScopes.Parse(["accounts:read", "admin:all"]));
    }

    [Fact]
    public void Los_permisos_ni_se_duplican_ni_se_implican()
    {
        var scopes = ApiScopes.Of([ApiScope.TransactionsWrite, ApiScope.TransactionsWrite]);

        Assert.Single(scopes.Values);
        Assert.True(scopes.Has(ApiScope.TransactionsWrite));
        Assert.False(scopes.Has(ApiScope.TransactionsRead)); // escribir NO implica leer
    }

    [Fact]
    public void Los_permisos_sobreviven_al_almacenamiento()
    {
        var round = ApiScopes.FromStorage(Read.ToStorage());
        Assert.Equal(Read, round);
        Assert.Equal("accounts:read,transactions:read", Read.ToStorage());
    }

    [Fact]
    public void Cada_permiso_tiene_un_nombre_unico_que_se_puede_leer_de_vuelta()
    {
        var names = Enum.GetValues<ApiScope>().Select(ApiScopeNames.Of).ToList();

        Assert.Equal(names.Count, names.Distinct().Count());
        foreach (var scope in Enum.GetValues<ApiScope>())
        {
            Assert.Equal(scope, ApiScopeNames.Parse(ApiScopeNames.Of(scope)));
            Assert.False(string.IsNullOrWhiteSpace(ApiScopeNames.Describe(scope)));
        }
        Assert.Contains("accounts:write", names);
        Assert.Contains("categories:write", names);
        Assert.Contains("transactions:update", names);
        Assert.Contains("transactions:delete", names);
        Assert.Contains("stats:read", names);
        Assert.Contains("summary:read", names);
        Assert.Contains("ai:chat", names);
    }

    [Fact]
    public void Editar_y_eliminar_movimientos_son_permisos_aparte_de_crear()
    {
        var scopes = ApiScopes.Of([ApiScope.TransactionsRead, ApiScope.TransactionsWrite]);

        Assert.False(scopes.Has(ApiScope.TransactionsUpdate));
        Assert.False(scopes.Has(ApiScope.TransactionsDelete));
        Assert.False(scopes.Has(ApiScope.AccountsWrite));
    }
}

public sealed class ApiScopePolicyTests
{
    [Fact]
    public void Solo_lectura_puede_leer_cuentas_estadisticas_y_resumen_pero_nada_que_modifique()
    {
        var allowed = Contabot.Application.Security.ApiScopePolicy.AllowedFor(Contabot.Application.Abstractions.AppRole.Viewer);

        Assert.Contains(ApiScope.StatsRead, allowed);
        Assert.Contains(ApiScope.SummaryRead, allowed);
        Assert.DoesNotContain(ApiScope.AccountsWrite, allowed);
        Assert.DoesNotContain(ApiScope.CategoriesWrite, allowed);
        Assert.DoesNotContain(ApiScope.TransactionsWrite, allowed);
        Assert.DoesNotContain(ApiScope.TransactionsUpdate, allowed);
        Assert.DoesNotContain(ApiScope.TransactionsDelete, allowed);
    }

    [Fact]
    public void Un_miembro_puede_llevar_todos_los_permisos()
    {
        var allowed = Contabot.Application.Security.ApiScopePolicy.AllowedFor(Contabot.Application.Abstractions.AppRole.Member);

        Assert.Equal(Enum.GetValues<ApiScope>().Length, allowed.Count);
    }
}
