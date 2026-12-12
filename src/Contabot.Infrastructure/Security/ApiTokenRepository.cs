using Contabot.Application.Abstractions;
using Contabot.Application.Queries;
using Contabot.Domain.Security;
using Contabot.Infrastructure.Identity;
using Microsoft.EntityFrameworkCore;

namespace Contabot.Infrastructure.Security;

internal sealed class ApiTokenRepository(AppIdentityDbContext db) : IApiTokenRepository
{
    public Task<ApiToken?> GetAsync(ApiTokenId id, CancellationToken ct = default) =>
        db.ApiTokens.FirstOrDefaultAsync(t => t.Id == id, ct);

    public Task<ApiToken?> FindByPublicIdAsync(string publicId, CancellationToken ct = default) =>
        db.ApiTokens.FirstOrDefaultAsync(t => t.PublicId == publicId, ct);

    public Task<int> CountActiveAsync(string ownerId, DateTimeOffset now, CancellationToken ct = default) =>
        db.ApiTokens.CountAsync(t => t.OwnerId == ownerId && t.RevokedAt == null && (t.ExpiresAt == null || t.ExpiresAt > now), ct);

    public void Add(ApiToken token) => db.ApiTokens.Add(token);
}

internal sealed class ApiTokenQueries(AppIdentityDbContext db, TimeProvider clock, ICurrentActor actors) : IApiTokenQueries
{
    public async Task<IReadOnlyList<ApiTokenDto>> ListMineAsync(CancellationToken ct = default)
    {
        if ((await actors.GetAsync(ct)).UserId is not { } ownerId) return [];

        var now = clock.GetUtcNow();
        var tokens = await db.ApiTokens.AsNoTracking().Where(t => t.OwnerId == ownerId).ToListAsync(ct);

        return tokens
            .OrderByDescending(t => t.CreatedAt)
            .Select(t => new ApiTokenDto(t.Id, t.Name, t.PublicId, t.Scopes.Values, t.CreatedAt, t.ExpiresAt, t.LastUsedAt, t.LastUsedIp,
                t.IsRevoked ? ApiTokenStatus.Revoked : t.IsExpired(now) ? ApiTokenStatus.Expired : ApiTokenStatus.Active))
            .ToList();
    }
}
