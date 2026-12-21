using System.Security.Claims;
using Contabot.Application.Abstractions;
using Contabot.Infrastructure.Identity;
using Microsoft.AspNetCore.Components.Authorization;
using Microsoft.AspNetCore.Identity;

namespace Contabot.Web.Services;

/// <summary>Marca un ámbito (scope) como proceso interno: lo usa el generador de recurrentes, que no es una persona.</summary>
public sealed class SystemActorFlag
{
    public bool IsSystem { get; private set; }
    public void Enable() => IsSystem = true;
}

/// <summary>
/// Quién ejecuta el comando. La sesión dice QUIÉN es; el ROL se lee de la base de datos, no de la cookie:
/// así un cambio de rol (o borrar un usuario) surte efecto al instante aunque tenga la pantalla abierta.
/// </summary>
internal sealed class CurrentActor(
    IServiceProvider services, IHttpContextAccessor http, UserManager<ApplicationUser> users, SystemActorFlag flag)
    : ICurrentActor
{
    private static readonly long CacheTicks = 5_000; // ms: evita repetir la consulta en ráfagas de comandos
    private Actor? _cached;
    private long _cachedAt;

    public async Task<Actor> GetAsync(CancellationToken ct = default)
    {
        if (flag.IsSystem) return Actor.System;
        if (_cached is not null && Environment.TickCount64 - _cachedAt < CacheTicks) return _cached;

        var id = (await PrincipalAsync())?.FindFirstValue(ClaimTypes.NameIdentifier);
        var actor = Actor.Anonymous;
        if (id is not null && await users.FindByIdAsync(id) is { } user)
        {
            var roles = await users.GetRolesAsync(user);
            var role = roles.Select(r => AppRoles.TryParse(r, out var parsed) ? parsed : AppRole.Viewer)
                .DefaultIfEmpty(AppRole.Viewer).Max();
            actor = Actor.User(user.Id, role);
        }

        _cached = actor;
        _cachedAt = Environment.TickCount64;
        return actor;
    }

    private async Task<ClaimsPrincipal?> PrincipalAsync()
    {
        // En una pantalla interactiva la sesión vive en el circuito; en la API, en la petición HTTP.
        if (services.GetService<AuthenticationStateProvider>() is { } provider)
        {
            try
            {
                var state = await provider.GetAuthenticationStateAsync();
                if (state.User.Identity?.IsAuthenticated == true) return state.User;
            }
            catch (InvalidOperationException) { /* fuera de un circuito: se usa la petición HTTP */ }
        }

        var principal = http.HttpContext?.User;
        return principal?.Identity?.IsAuthenticated == true ? principal : null;
    }
}

/// <summary>La sesión tal como la ve la interfaz (solo lee la cookie, sin base de datos): sirve para mostrar u ocultar acciones.</summary>
public sealed class UserSession : IDisposable
{
    private readonly AuthenticationStateProvider _auth;

    public UserSession(AuthenticationStateProvider auth)
    {
        _auth = auth;
        _auth.AuthenticationStateChanged += OnAuthenticationStateChanged; // si la sesión cambia, no se queda con datos viejos
    }

    public void Dispose() => _auth.AuthenticationStateChanged -= OnAuthenticationStateChanged;

    private void OnAuthenticationStateChanged(Task<AuthenticationState> state) => _ = ApplyAsync(state);

    private async Task ApplyAsync(Task<AuthenticationState> state) => Apply((await state).User);

    public AppRole Role { get; private set; } = AppRole.Viewer;
    public string DisplayName { get; private set; } = string.Empty;
    public string Email { get; private set; } = string.Empty;
    public string UserId { get; private set; } = string.Empty;
    public bool CanWrite => Role >= AppRole.Member;
    public bool IsAdmin => Role == AppRole.Admin;
    public string Initial => DisplayName.Length > 0 ? DisplayName[..1].ToUpperInvariant() : "?";

    public async Task LoadAsync() => Apply((await _auth.GetAuthenticationStateAsync()).User);

    private void Apply(ClaimsPrincipal user)
    {
        UserId = user.FindFirstValue(ClaimTypes.NameIdentifier) ?? string.Empty;
        Email = user.FindFirstValue(ClaimTypes.Email) ?? user.Identity?.Name ?? string.Empty;
        DisplayName = user.FindFirstValue(ClaimTypes.GivenName) ?? Email.Split('@')[0];
        Role = user.FindAll(ClaimTypes.Role).Select(c => AppRoles.TryParse(c.Value, out var r) ? r : AppRole.Viewer)
            .DefaultIfEmpty(AppRole.Viewer).Max();
    }
}
