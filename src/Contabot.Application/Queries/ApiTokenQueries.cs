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
    Task<IReadOnlyList<ApiTokenDto>> ListAsync(string ownerId, CancellationToken ct = default);
}
