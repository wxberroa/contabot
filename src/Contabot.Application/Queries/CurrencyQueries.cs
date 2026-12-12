namespace Contabot.Application.Queries;

public sealed record CurrencyDto(
    string Code,
    string Name,
    string Symbol,
    string Country,
    int DecimalPlaces,
    bool IsEnabled,
    bool IsDefault,
    int AccountCount);

public interface ICurrencyQueries
{
    /// <summary>Catálogo completo, activas primero.</summary>
    Task<IReadOnlyList<CurrencyDto>> ListAsync(CancellationToken ct = default);
}
