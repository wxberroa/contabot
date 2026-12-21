using System.Security.Claims;
using Contabot.Application.Abstractions;
using Contabot.Web.Services;
using Microsoft.AspNetCore.Components.Authorization;

namespace Contabot.Tests.Sessions;

public class UserSessionTests
{
    private sealed class FakeAuth : AuthenticationStateProvider
    {
        private ClaimsPrincipal _user = new(new ClaimsIdentity());

        public override Task<AuthenticationState> GetAuthenticationStateAsync() => Task.FromResult(new AuthenticationState(_user));

        public void SignIn(string email, string given, params string[] roles)
        {
            var claims = new List<Claim>
            {
                new(ClaimTypes.NameIdentifier, "u-1"),
                new(ClaimTypes.Email, email),
                new(ClaimTypes.GivenName, given),
            };
            claims.AddRange(roles.Select(r => new Claim(ClaimTypes.Role, r)));
            _user = new ClaimsPrincipal(new ClaimsIdentity(claims, "test"));
            NotifyAuthenticationStateChanged(Task.FromResult(new AuthenticationState(_user)));
        }
    }

    [Fact]
    public async Task Sin_sesion_es_solo_lectura()
    {
        var session = new UserSession(new FakeAuth());
        await session.LoadAsync();

        Assert.Equal(AppRole.Viewer, session.Role);
        Assert.False(session.CanWrite);
        Assert.False(session.IsAdmin);
        Assert.Equal("?", session.Initial);
    }

    [Fact]
    public async Task Lee_el_usuario_y_el_rol_mas_alto()
    {
        var auth = new FakeAuth();
        auth.SignIn("ana@casa.test", "Ana", "Member", "Admin");
        var session = new UserSession(auth);
        await session.LoadAsync();

        Assert.Equal("u-1", session.UserId);
        Assert.Equal("ana@casa.test", session.Email);
        Assert.Equal("Ana", session.DisplayName);
        Assert.Equal("A", session.Initial);
        Assert.Equal(AppRole.Admin, session.Role);
        Assert.True(session.CanWrite);
        Assert.True(session.IsAdmin);
    }

    [Fact]
    public async Task Se_actualiza_cuando_cambia_la_sesion()
    {
        var auth = new FakeAuth();
        var session = new UserSession(auth);
        await session.LoadAsync();
        Assert.False(session.CanWrite);

        auth.SignIn("luis@casa.test", "Luis", "Member");
        await Task.Yield();

        Assert.Equal(AppRole.Member, session.Role);
        Assert.Equal("Luis", session.DisplayName);
    }

    [Fact]
    public async Task Al_liberarse_deja_de_escuchar_los_cambios()
    {
        var auth = new FakeAuth();
        var session = new UserSession(auth);
        await session.LoadAsync();
        session.Dispose();

        auth.SignIn("luis@casa.test", "Luis", "Admin");
        await Task.Yield();

        Assert.Equal(AppRole.Viewer, session.Role);
    }
}
