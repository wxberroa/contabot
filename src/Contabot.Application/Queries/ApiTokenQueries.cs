using Contabot.Domain.Security;

namespace Contabot.Application.Queries;

public enum ApiTokenStatus { Active, Expired, Revoked }

public sealed record ApiTokenDto(
    ApiTokenId Id,
    string Name,
    string PublicId,
    IReadOnlyList<ApiScope> Scopes,
    DateTimeOffset CreatedAt,
    DateTimeOffset? ExpiresAt,
    DateTimeOffset? LastUsedAt,
    string? LastUsedIp,
    ApiTokenStatus Status);

public interface IApiTokenQueries
{
    /// <summary>Los tokens de quien tiene la sesión abierta. No existe forma de pedir los de otra persona.</summary>
    Task<IReadOnlyList<ApiTokenDto>> ListMineAsync(CancellationToken ct = default);
}
