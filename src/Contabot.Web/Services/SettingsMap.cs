namespace Contabot.Web.Services;

/// <summary>Una pantalla de Ajustes: adónde lleva, cómo se llama y qué se hace en ella.</summary>
public sealed record SettingsEntry(string Href, string Title, string Description, string Icon, bool AdminOnly = false)
{
    /// <summary>La ruta sin la parte «?tab=…»: varias entradas pueden compartir página y distinguirse por la pestaña.</summary>
    public string Path => Href.Split('?', 2)[0];
}

/// <summary>Un grupo de pantallas afines, con su título y una línea que dice para qué sirve.</summary>
public sealed record SettingsGroup(string Title, string Blurb, IReadOnlyList<SettingsEntry> Entries)
{
    public IReadOnlyList<SettingsEntry> VisibleTo(bool admin) => [.. Entries.Where(e => admin || !e.AdminOnly)];
}

/// <summary>
/// El mapa de Ajustes: una sola fuente para la pantalla principal (<c>/ajustes</c>), el rastro de migas de cada subpantalla
/// y el resaltado del engranaje de la barra lateral. Añadir una pantalla de ajustes es añadir una entrada aquí.
/// </summary>
public static class SettingsMap
{
    public const string Home = "ajustes";

    public static IReadOnlyList<SettingsGroup> Groups { get; } =
    [
        new("Mi cuenta", "Tu acceso, tu idioma y lo que conecta tus dispositivos",
        [
            new("perfil", "Perfil y contraseña", "Tu rol, el idioma y el cambio de contraseña", "user"),
            new("perfil?tab=movil", "App móvil", "Vincula el teléfono con un código QR", "phone"),
            new("perfil?tab=tokens", "Tokens de API", "Acceso para scripts, n8n y asistentes de IA (MCP)", "key"),
        ]),
        new("Finanzas", "Cómo se ordenan y se leen tus movimientos",
        [
            new("categorias", "Categorías", "Crea, renombra y colorea las categorías", "tag"),
            new("reglas", "Reglas de categoría", "Asigna categoría según la descripción", "filter"),
            new("monedas", "Monedas", "Qué monedas usas y cuál es la predeterminada", "coins"),
            new("entidades", "Entidades", "Bancos, emisores de tarjetas y prestamistas", "bank"),
        ]),
        new("Administración", "Quién entra y cómo te avisa Contabot",
        [
            new("usuarios", "Usuarios", "Personas del hogar y qué puede hacer cada una", "users", AdminOnly: true),
            new("notificaciones", "Notificaciones", "Correo, Telegram, webhooks y avisos al móvil", "bell", AdminOnly: true),
            new("ia", "Inteligencia artificial", "Proveedor, clave y qué funciones usan IA", "spark", AdminOnly: true),
        ]),
        new("Datos", "Tu información, dentro y fuera de Contabot",
        [
            new("importar", "Importar y exportar", "CSV y OFX, descargas y respaldo cifrado", "db"),
        ]),
    ];

    /// <summary>Los grupos que ve esa persona: sin las pantallas de administración si no lo es, y sin grupos vacíos.</summary>
    public static IReadOnlyList<SettingsGroup> For(bool admin) =>
        [.. Groups.Select(g => g with { Entries = g.VisibleTo(admin) }).Where(g => g.Entries.Count > 0)];

    private static string Normalize(string path) => path.Split('?', 2)[0].Trim('/');

    /// <summary>La ruta pertenece a Ajustes (incluida la propia pantalla principal). <c>/seguridad</c> es el enlace de antes a los tokens.</summary>
    public static bool Owns(string path)
    {
        var p = Normalize(path);
        return p.Equals(Home, StringComparison.OrdinalIgnoreCase) || p.Equals("seguridad", StringComparison.OrdinalIgnoreCase)
            || Groups.SelectMany(g => g.Entries).Any(e => e.Path.Equals(p, StringComparison.OrdinalIgnoreCase));
    }

    /// <summary>El grupo al que pertenece la ruta (el primero, si la comparten varias entradas), o nada si no es de Ajustes.</summary>
    public static SettingsGroup? GroupOf(string path)
    {
        var p = Normalize(path);
        if (p.Equals("seguridad", StringComparison.OrdinalIgnoreCase)) p = "perfil";
        return Groups.FirstOrDefault(g => g.Entries.Any(e => e.Path.Equals(p, StringComparison.OrdinalIgnoreCase)));
    }

    /// <summary>Las otras pantallas del mismo grupo, para saltar entre ellas sin volver al inicio. Vacío si el grupo no tiene páginas distintas.</summary>
    public static IReadOnlyList<SettingsEntry> Siblings(string path, bool admin)
    {
        var entries = GroupOf(path)?.VisibleTo(admin) ?? [];
        return entries.Select(e => e.Path).Distinct(StringComparer.OrdinalIgnoreCase).Count() > 1 ? entries : [];
    }
}
