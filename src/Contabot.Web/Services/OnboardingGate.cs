using System.Security.Claims;
using Contabot.Application.Abstractions;

namespace Contabot.Web.Services;

/// <summary>
/// Recuerda en memoria que la configuración guiada ya terminó, para no consultar la base de datos en cada página.
/// Mientras no termine, el administrador es llevado a /bienvenida.
/// </summary>
public sealed class OnboardingGate
{
    private volatile bool _completed;

    public bool Completed => _completed;
    public void MarkCompleted() => _completed = true;

    public async Task<bool> IsPendingAsync(IOnboarding onboarding, CancellationToken ct)
    {
        if (_completed) return false;
        if (!await onboarding.IsCompletedAsync(ct)) return true;
        _completed = true;
        return false;
    }
}

/// <summary>
/// Tras crear la cuenta, el administrador pasa por la configuración guiada (moneda y primeras cuentas) antes de ver la aplicación.
/// Solo actúa sobre navegación normal (GET de una página HTML) de un administrador con sesión; nunca sobre la API ni los recursos.
/// </summary>
public sealed class OnboardingRedirectMiddleware(RequestDelegate next, OnboardingGate gate)
{
    public const string Path = "/bienvenida";

    public async Task InvokeAsync(HttpContext context)
    {
        if (!gate.Completed && IsPageNavigation(context) && IsAdmin(context.User))
        {
            var onboarding = context.RequestServices.GetRequiredService<IOnboarding>();
            if (await gate.IsPendingAsync(onboarding, context.RequestAborted))
            {
                context.Response.Redirect(Path);
                return;
            }
        }

        await next(context);
    }

    private static bool IsPageNavigation(HttpContext c)
    {
        var path = c.Request.Path;
        return HttpMethods.IsGet(c.Request.Method)
            && !path.StartsWithSegments(Path)
            && !path.StartsWithSegments("/api")
            && !path.StartsWithSegments("/_blazor") && !path.StartsWithSegments("/_framework") && !path.StartsWithSegments("/_content")
            && !path.StartsWithSegments("/login") && !path.StartsWithSegments("/configuracion-inicial")
            && !System.IO.Path.HasExtension(path.Value)
            && c.Request.Headers.Accept.ToString().Contains("text/html", StringComparison.OrdinalIgnoreCase);
    }

    private static bool IsAdmin(ClaimsPrincipal user) =>
        user.Identity?.IsAuthenticated == true && user.IsInRole(AppRoles.Name(AppRole.Admin));
}
