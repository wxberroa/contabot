using System.Collections.Frozen;
using System.Globalization;
using System.Reflection;
using System.Text.Json;

namespace Contabot.Web.Services;

/// <summary>Idiomas de la interfaz. El español es el idioma base: sus textos viven en el código.</summary>
public static class Languages
{
    public const string Base = "es";

    public sealed record Language(string Code, string Culture, string Name);

    /// <summary>Para añadir un idioma: una entrada aquí y su archivo Localization/«código».json.</summary>
    public static readonly IReadOnlyList<Language> All =
    [
        new("es", "es-ES", "Español"),
        new("en", "en-US", "English"),
    ];

    public static bool IsSupported(string? code) => All.Any(l => l.Code == code);

    public static Language Of(string? code) => All.FirstOrDefault(l => l.Code == code) ?? All[0];
}

/// <summary>
/// Traduce los textos de la interfaz. La clave es el propio texto en español: si falta la traducción se ve el español
/// en lugar de un error, y el código sigue leyéndose igual. El idioma sale de la cultura de la petición/circuito.
/// </summary>
public sealed class Loc
{
    private static readonly IReadOnlyDictionary<string, FrozenDictionary<string, string>> Tables = Load();

    /// <summary>Código de idioma de la cultura actual («es», «en»).</summary>
    public string Code => Languages.IsSupported(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName)
        ? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName
        : Languages.Base;

    public string this[string text] => Translate(text, Code);

    /// <summary>Texto con huecos: <c>T.F(«Hola, {0}», nombre)</c>.</summary>
    public string F(string text, params object?[] args) => string.Format(CultureInfo.CurrentCulture, Translate(text, Code), args);

    /// <summary>
    /// Párrafo con etiquetas en el propio texto (<c>T.Html(«Pulsa &lt;b&gt;{0}&lt;/b&gt;», nombre)</c>): se traduce entero, sin
    /// partirlo, y los valores que se insertan se codifican, así que no abren la puerta a HTML ajeno.
    /// </summary>
    public Microsoft.AspNetCore.Components.MarkupString Html(string text, params object?[] args) =>
        new(string.Format(CultureInfo.CurrentCulture, Translate(text, Code),
            args.Select(a => System.Net.WebUtility.HtmlEncode(Convert.ToString(a, CultureInfo.CurrentCulture))).ToArray<object?>()));

    /// <summary>Lo mismo para código sin inyección (etiquetas estáticas): usa el idioma de la cultura del hilo actual.</summary>
    /// <summary>Mensaje de un <see cref="Contabot.Application.Abstractions.Error"/> en el idioma actual (plantilla traducida + sus valores).</summary>
    public string Err(Contabot.Application.Abstractions.Error e) => OfError(e);

    public static string OfError(Contabot.Application.Abstractions.Error e) =>
        e.Args is { Length: > 0 } ? string.Format(CultureInfo.CurrentCulture, Of(e.Template ?? e.Message), e.Args) : Of(e.Template ?? e.Message);

    public static string Of(string text) => Translate(text, CurrentCode);

    public static string OfF(string text, params object?[] args) => string.Format(CultureInfo.CurrentCulture, Of(text), args);

    private static string CurrentCode => Languages.IsSupported(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName)
        ? CultureInfo.CurrentUICulture.TwoLetterISOLanguageName
        : Languages.Base;

    public static string Translate(string text, string code) =>
        code != Languages.Base && Tables.TryGetValue(code, out var table) && table.TryGetValue(text, out var found) && found.Length > 0
            ? found
            : text;

    /// <summary>Todas las traducciones de un idioma (para las pruebas que vigilan que no falte ni sobre ninguna).</summary>
    public static IReadOnlyDictionary<string, string> TableOf(string code) =>
        Tables.TryGetValue(code, out var table) ? table : FrozenDictionary<string, string>.Empty;

    private static Dictionary<string, FrozenDictionary<string, string>> Load()
    {
        var assembly = typeof(Loc).Assembly;
        var result = new Dictionary<string, FrozenDictionary<string, string>>();
        foreach (var language in Languages.All.Where(l => l.Code != Languages.Base))
        {
            using var stream = assembly.GetManifestResourceStream($"Contabot.Web.Localization.{language.Code}.json");
            if (stream is null) continue;
            var map = JsonSerializer.Deserialize<Dictionary<string, string>>(stream) ?? [];
            result[language.Code] = map.ToFrozenDictionary();
        }
        return result;
    }
}

/// <summary>Cookie con el idioma elegido; la lee el middleware de localización en cada petición.</summary>
public static class LanguageCookie
{
    public static void Set(HttpContext http, string code)
    {
        var options = new CookieOptions { Expires = DateTimeOffset.UtcNow.AddYears(1), IsEssential = true, SameSite = SameSiteMode.Lax, HttpOnly = true }; // NOSONAR S2092: Secure solo por https (ver la línea siguiente)
        if (http.Request.IsHttps) options.Secure = true; // por http (red de casa) un navegador descartaría la cookie
        http.Response.Cookies.Append(Microsoft.AspNetCore.Localization.CookieRequestCultureProvider.DefaultCookieName,
            Microsoft.AspNetCore.Localization.CookieRequestCultureProvider.MakeCookieValue(
                new Microsoft.AspNetCore.Localization.RequestCulture(Languages.Of(code).Culture)), options);
    }
}

/// <summary>
/// Los avisos programados no tienen petición ni sesión: salen en el idioma del primer administrador (quien configuró los
/// canales), o en español si no ha elegido ninguno.
/// </summary>
public static class NotificationCulture
{
    public static async Task ApplyAsync(IServiceProvider services)
    {
        var users = services.GetRequiredService<Microsoft.AspNetCore.Identity.UserManager<Contabot.Infrastructure.Identity.ApplicationUser>>();
        var admins = await users.GetUsersInRoleAsync("Admin");
        var code = admins.Select(a => a.Language).FirstOrDefault(l => Languages.IsSupported(l)) ?? Languages.Base;
        var culture = CultureInfo.GetCultureInfo(Languages.Of(code).Culture);
        CultureInfo.CurrentCulture = culture;
        CultureInfo.CurrentUICulture = culture;
    }
}
