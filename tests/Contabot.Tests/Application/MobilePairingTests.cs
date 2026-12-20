using Contabot.Application.Abstractions;
using Contabot.Application.Mobile;

namespace Contabot.Tests.Mobile;

public class MobilePairingTests
{
    [Fact]
    public void Server_info_identifies_contabot_without_exposing_anything_else()
    {
        var info = ServerInfo.Current;

        Assert.Equal("contabot", info.App);
        Assert.Equal(1, info.ApiVersion);
        // Solo dos campos: añadir más a una respuesta pública debe ser una decisión consciente.
        Assert.Equal(2, typeof(ServerInfo).GetProperties(System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Public).Count(p => p.Name != "EqualityContract"));
    }

    [Theory]
    [InlineData(AppRole.Admin, 10)]
    [InlineData(AppRole.Member, 10)]
    [InlineData(AppRole.Viewer, 6)]
    public void Device_scopes_never_exceed_the_role(AppRole role, int expected)
    {
        var scopes = MobilePairing.ScopesFor(role);

        Assert.Equal(expected, scopes.Count);
        Assert.Equal(role >= AppRole.Member, scopes.Contains("transactions:write"));
    }

    [Fact]
    public void Link_encodes_server_and_token_and_normalizes_the_trailing_slash()
    {
        var link = MobilePairing.BuildLink("https://finanzas.example.com/", "ctb_abc_def");

        Assert.Equal("contabot://connect?server=https%3A%2F%2Ffinanzas.example.com&token=ctb_abc_def", link);
    }

    [Fact]
    public void Link_keeps_a_sub_path_and_a_port()
    {
        var link = MobilePairing.BuildLink("http://192.168.2.10:8080/contabot/", "t");

        Assert.Contains("server=http%3A%2F%2F192.168.2.10%3A8080%2Fcontabot&", link);
    }

    [Theory]
    [InlineData(null, "Móvil · Móvil · 2026-12-12")]
    [InlineData("  Pixel de Ana ", "Móvil · Pixel de Ana · 2026-12-12")]
    public void Token_name_has_a_sensible_default(string? device, string expected) =>
        Assert.Equal(expected, MobilePairing.TokenName(device, new DateOnly(2026, 12, 12)));

    [Fact]
    public void Token_name_respects_the_80_char_limit() =>
        Assert.True(MobilePairing.TokenName(new string('x', 200), new DateOnly(2026, 12, 12)).Length <= 80);
}
