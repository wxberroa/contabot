namespace Contabot.Application.Abstractions;

/// <summary>Defensa contra "open redirect": tras iniciar sesión solo se admite volver a rutas de esta misma aplicación.</summary>
public static class LocalRedirect
{
    public static string OrHome(string? returnUrl)
    {
        if (string.IsNullOrEmpty(returnUrl)) return "/";
        if (returnUrl.Any(char.IsControl)) return "/";            // saltos de línea, tabuladores…
        if (returnUrl[0] != '/') return "/";                      // "https://…", "evil.com", "javascript:…"
        if (returnUrl.Length > 1 && (returnUrl[1] == '/' || returnUrl[1] == '\\')) return "/"; // "//evil.com", "/\evil.com"
        return returnUrl;
    }
}
