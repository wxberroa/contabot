using Contabot.Application.Abstractions;
using Contabot.Domain.Security;
using Contabot.Domain.SharedKernel;

namespace Contabot.Application.Security;

/// <summary>
/// Un token es de quien lo crea: el propietario sale de la sesión, nunca de un parámetro. Y solo puede llevar permisos
/// que el rol de esa persona ya tiene (<see cref="ApiScopePolicy"/>).
/// </summary>
[RequiresRole(AppRole.Viewer)]
public sealed record IssueApiTokenCommand(
    string Name,
    IReadOnlyCollection<string> Scopes,
    int? LifetimeDays = 90);

/// <summary><see cref="PlainText"/> solo se devuelve aquí: no se puede recuperar después.</summary>
public sealed record IssuedApiTokenResult(ApiTokenId Id, string PlainText, DateTimeOffset? ExpiresAt);

/// <summary>Qué permisos de API puede llevar un token según el rol de su dueño.</summary>
public static class ApiScopePolicy
{
    private static readonly ApiScope[] ReadOnly = [ApiScope.AccountsRead, ApiScope.CategoriesRead, ApiScope.TransactionsRead, ApiScope.StatsRead, ApiScope.SummaryRead, ApiScope.AiChat];

    public static IReadOnlyList<ApiScope> AllowedFor(AppRole role) =>
        role >= AppRole.Member ? Enum.GetValues<ApiScope>() : ReadOnly;
}

internal sealed class IssueApiTokenHandler(IApiTokenRepository tokens, ISecurityUnitOfWork uow, TimeProvider clock, ICurrentActor actors)
    : ICommandHandler<IssueApiTokenCommand, IssuedApiTokenResult>
{
    /// <summary>Tope de tokens vigentes por usuario: acota el daño si una cuenta se ve comprometida.</summary>
    public const int MaxActiveTokens = 25;

    public Task<Result<IssuedApiTokenResult>> HandleAsync(IssueApiTokenCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<IssuedApiTokenResult>(async () =>
        {
            var actor = await actors.GetAsync(ct);
            if (actor is not { UserId: { } ownerId, Role: { } role }) return Error.Unauthorized();

            var requested = ApiScopes.Parse(c.Scopes);
            var allowed = ApiScopePolicy.AllowedFor(role);
            var denied = requested.Values.Where(s => !allowed.Contains(s)).ToList();
            if (denied.Count > 0)
                return Error.Forbidden("Tu rol ({0}) no permite el permiso «{1}».", AppRoles.Label(role).ToLowerInvariant(), ApiScopeNames.Of(denied[0]));

            var now = clock.GetUtcNow();
            if (await tokens.CountActiveAsync(ownerId, now, ct) >= MaxActiveTokens)
                return Error.Conflict("Has alcanzado el máximo de {0} tokens activos. Revoca alguno.", MaxActiveTokens);

            var issued = ApiToken.Issue(ownerId, c.Name, requested,
                c.LifetimeDays is { } days ? TimeSpan.FromDays(days) : null, now);

            tokens.Add(issued.Token);
            await uow.SaveChangesAsync(ct);
            return new IssuedApiTokenResult(issued.Token.Id, issued.PlainText, issued.Token.ExpiresAt);
        });
}

[RequiresRole(AppRole.Viewer)]
public sealed record RevokeApiTokenCommand(ApiTokenId TokenId);

internal sealed class RevokeApiTokenHandler(IApiTokenRepository tokens, ISecurityUnitOfWork uow, TimeProvider clock, ICurrentActor actors)
    : ICommandHandler<RevokeApiTokenCommand, ApiTokenId>
{
    public async Task<Result<ApiTokenId>> HandleAsync(RevokeApiTokenCommand c, CancellationToken ct = default)
    {
        if ((await actors.GetAsync(ct)).UserId is not { } me) return Error.Unauthorized();

        var token = await tokens.GetAsync(c.TokenId, ct);
        // Un token ajeno se trata como inexistente: no se revela qué ids existen (ni siquiera un administrador revoca los de otros).
        if (token is null || token.OwnerId != me) return Error.NotFound("El token no existe.");

        token.Revoke(clock.GetUtcNow());
        await uow.SaveChangesAsync(ct);
        return c.TokenId;
    }
}

/// <summary>Credencial presentada por una integración (la parte tras "Bearer ").</summary>
[AllowAnonymousCommand]
public sealed record AuthenticateApiTokenCommand(string? PresentedToken, string? RemoteIp);

public sealed record AuthenticatedToken(string OwnerId, ApiTokenId TokenId, string Name, ApiScopes Scopes);

internal sealed class AuthenticateApiTokenHandler(
    IApiTokenRepository tokens, ISecurityUnitOfWork uow, TimeProvider clock, Contabot.Application.Users.IUserDirectory users)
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

        // El token nunca puede más que su dueño HOY: si la persona se eliminó o bajó de rol, el token lo refleja al instante.
        if (await users.FindAsync(token.OwnerId, ct) is not { } owner) return Error.Unauthorized();
        var allowed = ApiScopePolicy.AllowedFor(owner.Role);
        var effective = token.Scopes.Values.Where(allowed.Contains).ToList();
        if (effective.Count == 0) return Error.Unauthorized();

        if (token.RecordUse(now, c.RemoteIp))
            await uow.SaveChangesAsync(ct);

        return new AuthenticatedToken(token.OwnerId, token.Id, token.Name, ApiScopes.Of(effective));
    }
}
