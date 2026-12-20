using Contabot.Domain.SharedKernel;

namespace Contabot.Domain.Security;

/// <summary>Permiso concreto que un token de API puede tener. Principio de mínimo privilegio: nada se hereda ni se implica.</summary>
public enum ApiScope
{
    AccountsRead,
    CategoriesRead,
    TransactionsRead,
    TransactionsWrite,
    AccountsWrite,
    TransactionsUpdate,
    TransactionsDelete,
    StatsRead,
    SummaryRead,
    AiChat,
    CategoriesWrite,
}

public static class ApiScopeNames
{
    public static string Of(ApiScope scope) => scope switch
    {
        ApiScope.AccountsRead => "accounts:read",
        ApiScope.CategoriesRead => "categories:read",
        ApiScope.TransactionsRead => "transactions:read",
        ApiScope.TransactionsWrite => "transactions:write",
        ApiScope.AccountsWrite => "accounts:write",
        ApiScope.TransactionsUpdate => "transactions:update",
        ApiScope.TransactionsDelete => "transactions:delete",
        ApiScope.StatsRead => "stats:read",
        ApiScope.SummaryRead => "summary:read",
        ApiScope.AiChat => "ai:chat",
        ApiScope.CategoriesWrite => "categories:write",
        _ => throw new DomainException("Permiso no válido."),
    };

    public static ApiScope Parse(string name) =>
        Enum.GetValues<ApiScope>().Cast<ApiScope?>().FirstOrDefault(s => Of(s!.Value) == name.Trim())
        ?? throw new DomainException("Permiso desconocido: «{0}».", name);

    public static string Describe(ApiScope scope) => scope switch
    {
        ApiScope.AccountsRead => "Leer cuentas y saldos",
        ApiScope.CategoriesRead => "Leer categorías",
        ApiScope.TransactionsRead => "Leer movimientos",
        ApiScope.TransactionsWrite => "Crear movimientos",
        ApiScope.AccountsWrite => "Crear y editar cuentas, abrirlas y cerrarlas",
        ApiScope.TransactionsUpdate => "Editar movimientos existentes",
        ApiScope.TransactionsDelete => "Eliminar movimientos",
        ApiScope.StatsRead => "Leer estadísticas",
        ApiScope.SummaryRead => "Leer el resumen (patrimonio, mes y gastos por categoría)",
        ApiScope.AiChat => "Preguntar a la IA sobre tus datos (envía un resumen al proveedor de IA)",
        ApiScope.CategoriesWrite => "Crear, editar y eliminar categorías",
        _ => scope.ToString(),
    };
}

/// <summary>Conjunto inmutable y no vacío de permisos. Objeto de valor.</summary>
public sealed record ApiScopes
{
    private readonly ApiScope[] _values;

    public IReadOnlyList<ApiScope> Values => _values;

    private ApiScopes(ApiScope[] values) => _values = values;

    public static ApiScopes Of(IEnumerable<ApiScope> scopes)
    {
        var distinct = scopes.Distinct().OrderBy(s => s).ToArray();
        if (distinct.Length == 0) throw new DomainException("El token necesita al menos un permiso.");
        return new ApiScopes(distinct);
    }

    public static ApiScopes Parse(IEnumerable<string> names) => Of(names.Select(ApiScopeNames.Parse));

    /// <summary>Formato de almacenamiento: nombres separados por coma.</summary>
    public static ApiScopes FromStorage(string stored) => Parse(stored.Split(',', StringSplitOptions.RemoveEmptyEntries));

    public string ToStorage() => string.Join(',', _values.Select(ApiScopeNames.Of));

    public bool Has(ApiScope scope) => _values.Contains(scope);

    public bool Equals(ApiScopes? other) => other is not null && _values.SequenceEqual(other._values);
    public override int GetHashCode() => _values.Aggregate(0, (h, s) => HashCode.Combine(h, s));
}
