using Contabot.Application.Abstractions;

namespace Contabot.Tests.Domain;

public class LocalRedirectTests
{
    [Theory]
    [InlineData("/cuentas", "/cuentas")]
    [InlineData("/movimientos?x=1", "/movimientos?x=1")]
    [InlineData("/", "/")]
    [InlineData(null, "/")]
    [InlineData("", "/")]
    [InlineData("https://evil.com", "/")]
    [InlineData("//evil.com", "/")]
    [InlineData("/\\evil.com", "/")]
    [InlineData("evil.com", "/")]
    [InlineData("javascript:alert(1)", "/")]
    [InlineData("/ok\r\nSet-Cookie: x=1", "/")]
    public void Solo_se_aceptan_rutas_locales(string? input, string expected)
    {
        Assert.Equal(expected, LocalRedirect.OrHome(input));
    }
}
