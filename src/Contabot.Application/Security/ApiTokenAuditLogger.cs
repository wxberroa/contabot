using Contabot.Application.Abstractions;
using Contabot.Domain.Security;
using Microsoft.Extensions.Logging;

namespace Contabot.Application.Security;

/// <summary>Rastro de auditoría de la vida de un token. Nunca registra el secreto.</summary>
internal sealed partial class ApiTokenAuditLogger(ILogger<ApiTokenAuditLogger> logger)
    : IDomainEventHandler<ApiTokenIssued>, IDomainEventHandler<ApiTokenRevoked>
{
    public Task HandleAsync(ApiTokenIssued e, CancellationToken ct = default)
    {
        LogIssued(e.TokenId.Value, e.OwnerId, e.Name, e.Scopes.ToStorage(), e.ExpiresAt);
        return Task.CompletedTask;
    }

    public Task HandleAsync(ApiTokenRevoked e, CancellationToken ct = default)
    {
        LogRevoked(e.TokenId.Value, e.OwnerId, e.Name);
        return Task.CompletedTask;
    }

    [LoggerMessage(Level = LogLevel.Warning, Message = "AUDITORÍA token emitido {TokenId} «{Name}» usuario {OwnerId} permisos [{Scopes}] caduca {ExpiresAt}")]
    private partial void LogIssued(Guid tokenId, string ownerId, string name, string scopes, DateTimeOffset? expiresAt);

    [LoggerMessage(Level = LogLevel.Warning, Message = "AUDITORÍA token revocado {TokenId} «{Name}» usuario {OwnerId}")]
    private partial void LogRevoked(Guid tokenId, string ownerId, string name);
}
