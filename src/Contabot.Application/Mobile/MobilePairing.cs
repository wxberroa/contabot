using Contabot.Application.Abstractions;
using Contabot.Application.Security;
using Contabot.Domain.Security;

namespace Contabot.Application.Mobile;

/// <summary>
/// Respuesta pública de <c>GET /api/v1/server-info</c>. Una app móvil que no sabe a qué servidor hablar la usa para
/// comprobar que la dirección escrita (o escaneada) es realmente un Contabot antes de enviarle ninguna credencial.
/// No expone nada sensible: ni versión de .NET, ni usuarios, ni datos.
/// </summary>
public sealed record ServerInfo(string App, int ApiVersion)
{
    public const string AppName = "contabot";
    public const int CurrentApiVersion = 1;

    public static ServerInfo Current { get; } = new(AppName, CurrentApiVersion);
}

/// <summary>Vinculación de un dispositivo móvil: qué permisos recibe y qué enlace se codifica en el QR.</summary>
public static class MobilePairing
{
    public const string Scheme = "contabot";
    public const int LifetimeDays = 365;

    /// <summary>
    /// Permisos que se proponen por defecto al vincular un dispositivo (<see cref="DeviceScopes"/>), nunca más de lo que su
    /// dueño puede tener (el rol ya lo limita: un lector solo lee). La persona puede cambiarlos al generar el código, con el
    /// mismo tope de <see cref="ApiScopePolicy"/> que rige para cualquier token.
    /// </summary>
    public static IReadOnlyCollection<string> ScopesFor(AppRole role) =>
        ApiScopePolicy.AllowedFor(role).Where(DeviceScopes.Contains).Select(ApiScopeNames.Of).ToList();

    /// <summary>
    /// Lo que usa la app nativa: leer todo (cuentas, movimientos, categorías, estadísticas, resumen), registrar, corregir y
    /// eliminar movimientos y gestionar categorías. Gestionar cuentas no se propone: eso se hace en la web, o marcándolo a mano al vincular.
    /// </summary>
    public static readonly IReadOnlyList<ApiScope> DeviceScopes =
    [
        ApiScope.AccountsRead, ApiScope.CategoriesRead, ApiScope.TransactionsRead, ApiScope.StatsRead, ApiScope.SummaryRead, ApiScope.AiChat,
        ApiScope.TransactionsWrite, ApiScope.TransactionsUpdate, ApiScope.TransactionsDelete, ApiScope.CategoriesWrite,
    ];

    public static string TokenName(string? deviceName, DateOnly today)
    {
        var device = string.IsNullOrWhiteSpace(deviceName) ? "Móvil" : deviceName.Trim();
        var name = $"Móvil · {device} · {today:yyyy-MM-dd}";
        return name.Length <= 80 ? name : name[..80];
    }

    /// <summary>
    /// <c>contabot://connect?server=https%3A%2F%2F…&amp;token=ctb_…</c>. La app lee el servidor y el token de aquí; el
    /// servidor se normaliza (sin barra final) para que la app no tenga que adivinar.
    /// </summary>
    public static string BuildLink(string serverUrl, string token) =>
        $"{Scheme}://connect?server={Uri.EscapeDataString(NormalizeServer(serverUrl))}&token={Uri.EscapeDataString(token)}";

    public static string NormalizeServer(string serverUrl) => serverUrl.Trim().TrimEnd('/');
}
