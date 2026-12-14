using Contabot.Domain.Notifications;

namespace Contabot.Application.Queries;

/// <summary>
/// Canal tal como lo ve la pantalla: sin secretos. <see cref="SecretsSet"/> indica cuáles están guardados
/// (para mostrar «••••» sin devolver nunca el valor).
/// </summary>
public sealed record NotificationChannelDto(
    NotificationChannelId Id, ChannelKind Kind, string Name, bool IsEnabled,
    IReadOnlyDictionary<string, string> Settings, IReadOnlySet<string> SecretsSet,
    DateTimeOffset? LastTestedAt, bool? LastTestSucceeded, string? LastTestError);

public interface INotificationQueries
{
    Task<IReadOnlyList<NotificationChannelDto>> ListAsync(CancellationToken ct = default);
}
