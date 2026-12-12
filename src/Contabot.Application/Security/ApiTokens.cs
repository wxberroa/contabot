using Contabot.Application.Abstractions;
using Contabot.Domain.Security;
using Contabot.Domain.SharedKernel;

namespace Contabot.Application.Security;

public sealed record IssueApiTokenCommand(
    string OwnerId,
    string Name,
    IReadOnlyCollection<string> Scopes,
    int? LifetimeDays = 90);

/// <summary><see cref="PlainText"/> solo se devuelve aquí: no se puede recuperar después.</summary>
public sealed record IssuedApiTokenResult(ApiTokenId Id, string PlainText, DateTimeOffset? ExpiresAt);

internal sealed class IssueApiTokenHandler(IApiTokenRepository tokens, ISecurityUnitOfWork uow, TimeProvider clock)
    : ICommandHandler<IssueApiTokenCommand, IssuedApiTokenResult>
{
    /// <summary>Tope de tokens vigentes por usuario: acota el daño si una cuenta se ve comprometida.</summary>
    public const int MaxActiveTokens = 25;

    public Task<Result<IssuedApiTokenResult>> HandleAsync(IssueApiTokenCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<IssuedApiTokenResult>(async () =>
        {
            var now = clock.GetUtcNow();
            if (await tokens.CountActiveAsync(c.OwnerId, now, ct) >= MaxActiveTokens)
                return Error.Conflict($"Has alcanzado el máximo de {MaxActiveTokens} tokens activos. Revoca alguno.");

            var issued = ApiToken.Issue(c.OwnerId, c.Name, ApiScopes.Parse(c.Scopes),
                c.LifetimeDays is { } days ? TimeSpan.FromDays(days) : null, now);

            tokens.Add(issued.Token);
            await uow.SaveChangesAsync(ct);
            return new IssuedApiTokenResult(issued.Token.Id, issued.PlainText, issued.Token.ExpiresAt);
        });
}

public sealed record RevokeApiTokenCommand(string OwnerId, ApiTokenId TokenId);

internal sealed class RevokeApiTokenHandler(IApiTokenRepository tokens, ISecurityUnitOfWork uow, TimeProvider clock)
    : ICommandHandler<RevokeApiTokenCommand, ApiTokenId>
{
    public async Task<Result<ApiTokenId>> HandleAsync(RevokeApiTokenCommand c, CancellationToken ct = default)
    {
        var token = await tokens.GetAsync(c.TokenId, ct);
        // Un token ajeno se trata como inexistente: no se revela qué ids existen.
        if (token is null || token.OwnerId != c.OwnerId) return Error.NotFound("El token no existe.");

        token.Revoke(clock.GetUtcNow());
        await uow.SaveChangesAsync(ct);
        return c.TokenId;
    }
}

/// <summary>Credencial presentada por una integración (la parte tras "Bearer ").</summary>
public sealed record AuthenticateApiTokenCommand(string? PresentedToken, string? RemoteIp);

public sealed record AuthenticatedToken(string OwnerId, ApiTokenId TokenId, string Name, ApiScopes Scopes);

internal sealed class AuthenticateApiTokenHandler(IApiTokenRepository tokens, ISecurityUnitOfWork uow, TimeProvider clock)
    : ICommandHandler<AuthenticateApiTokenCommand, AuthenticatedToken>
{
    public async Task<Result<AuthenticatedToken>> HandleAsync(AuthenticateApiTokenCommand c, CancellationToken ct = default)
    {
        if (!ApiToken.TryParse(c.PresentedToken, out var publicId, out var secret))
            return Error.Unauthorized();

        var token = await tokens.FindByPublicIdAsync(publicId, ct);
        var now = clock.GetUtcNow();

        // Una sola respuesta para "no existe", "secreto erróneo", "caducado" y "revocado": no ayuda a quien adivina.
        if (token is null || !token.Matches(secret) || !token.IsUsable(now))
            return Error.Unauthorized();

        if (token.RecordUse(now, c.RemoteIp))
            await uow.SaveChangesAsync(ct);

        return new AuthenticatedToken(token.OwnerId, token.Id, token.Name, token.Scopes);
    }
}
