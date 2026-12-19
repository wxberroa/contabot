using Contabot.Application.Abstractions;
using Contabot.Domain;
using Contabot.Domain.Notifications;
using Microsoft.Extensions.Logging;

namespace Contabot.Application.Notifications;

/// <summary>Un aviso para las personas del hogar. El texto es plano; cada canal lo adapta a su formato.</summary>
/// <param name="Route">Dónde lleva el aviso dentro de la app («budgets», «upcoming», «account/{id}»…). Los demás canales lo ignoran.</param>
public sealed record NotificationMessage(string Title, string Body, string? Route = null);

/// <summary>Entrega en tiempo real a las apps móviles conectadas (lo implementa quien hospeda la conexión).</summary>
public interface IAppPush
{
    /// <summary>Envía el aviso a los móviles conectados y lo guarda un tiempo para quien se conecte después.</summary>
    Task<SendOutcome> PublishAsync(NotificationMessage message, CancellationToken ct = default);
}

public sealed record SendOutcome(bool Succeeded, string? Error = null)
{
    public static SendOutcome Ok { get; } = new(true);
    public static SendOutcome Fail(string error) => new(false, error);
}

/// <summary>Cifra los secretos (contraseñas, tokens) antes de guardarlos. Lo implementa quien hospeda la aplicación.</summary>
public interface ISecretProtector
{
    string Protect(string plainText);
    /// <summary>Devuelve <c>null</c> si no se puede descifrar (p. ej. se perdieron las claves de protección de datos).</summary>
    string? Unprotect(string protectedText);
}

/// <summary>Envío real por un canal concreto (SMTP, Telegram, webhook). Recibe los ajustes ya descifrados.</summary>
public interface INotificationSender
{
    Task<SendOutcome> SendAsync(
        ChannelKind kind, IReadOnlyDictionary<string, string> settings, NotificationMessage message, CancellationToken ct = default);
}

/// <summary>Punto de entrada para avisar desde cualquier parte: lo envía por todos los canales activos.</summary>
public interface INotifier
{
    /// <summary>Número de canales por los que se envió correctamente. Nunca lanza: un canal caído no debe romper el proceso que avisa.</summary>
    Task<int> NotifyAsync(NotificationMessage message, CancellationToken ct = default);
}

[RequiresRole(AppRole.Admin)]
public sealed record CreateChannelCommand(ChannelKind Kind, string Name, IReadOnlyDictionary<string, string> Settings);

/// <summary>En los campos secretos, un valor vacío conserva el que ya estaba guardado.</summary>
[RequiresRole(AppRole.Admin)]
public sealed record UpdateChannelCommand(
    NotificationChannelId Id, string Name, IReadOnlyDictionary<string, string> Settings, bool Enabled);

[RequiresRole(AppRole.Admin)]
public sealed record DeleteChannelCommand(NotificationChannelId Id);
[RequiresRole(AppRole.Admin)]
public sealed record SetChannelEnabledCommand(NotificationChannelId Id, bool Enabled);
[RequiresRole(AppRole.Admin)]
public sealed record SendTestNotificationCommand(NotificationChannelId Id);

internal static class ChannelSecrets
{
    /// <summary>Cifra los secretos nuevos y conserva los ya guardados cuando llegan vacíos.</summary>
    public static Dictionary<string, string> Prepare(
        ChannelKind kind, IReadOnlyDictionary<string, string> incoming,
        IReadOnlyDictionary<string, string>? existing, ISecretProtector protector)
    {
        var result = new Dictionary<string, string>(incoming);
        foreach (var key in NotificationChannel.Fields(kind).Where(f => f.Secret).Select(f => f.Key))
        {
            var typed = incoming.TryGetValue(key, out var v) ? v?.Trim() : null;
            if (!string.IsNullOrEmpty(typed)) result[key] = protector.Protect(typed);
            else if (existing is not null && existing.TryGetValue(key, out var kept)) result[key] = kept;
            else result.Remove(key);
        }
        return result;
    }

    /// <summary>Ajustes en claro, o <c>null</c> si algún secreto no se puede descifrar.</summary>
    public static Dictionary<string, string>? Reveal(NotificationChannel channel, ISecretProtector protector)
    {
        var secrets = NotificationChannel.Fields(channel.Kind).Where(f => f.Secret).Select(f => f.Key).ToHashSet();
        var plain = new Dictionary<string, string>();
        foreach (var (key, value) in channel.Settings)
        {
            if (!secrets.Contains(key)) { plain[key] = value; continue; }
            if (protector.Unprotect(value) is not { } revealed) return null;
            plain[key] = revealed;
        }
        return plain;
    }
}

internal sealed class CreateChannelHandler(INotificationChannelRepository channels, ISecretProtector protector, IUnitOfWork uow)
    : ICommandHandler<CreateChannelCommand, NotificationChannelId>
{
    public Task<Result<NotificationChannelId>> HandleAsync(CreateChannelCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<NotificationChannelId>(async () =>
        {
            // Se valida con los valores en claro; después se guardan cifrados los secretos.
            _ = NotificationChannel.Create(c.Kind, c.Name, c.Settings);
            var channel = NotificationChannel.Create(c.Kind, c.Name, ChannelSecrets.Prepare(c.Kind, c.Settings, null, protector));
            channels.Add(channel);
            await uow.SaveChangesAsync(ct);
            return channel.Id;
        });
}

internal sealed class UpdateChannelHandler(INotificationChannelRepository channels, ISecretProtector protector, IUnitOfWork uow)
    : ICommandHandler<UpdateChannelCommand, NotificationChannelId>
{
    public Task<Result<NotificationChannelId>> HandleAsync(UpdateChannelCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<NotificationChannelId>(async () =>
        {
            if (await channels.GetAsync(c.Id, ct) is not { } channel) return Error.NotFound("El canal no existe.");

            var merged = ChannelSecrets.Prepare(channel.Kind, c.Settings, channel.Settings, protector);
            channel.Update(c.Name, merged);
            channel.SetEnabled(c.Enabled);
            await uow.SaveChangesAsync(ct);
            return channel.Id;
        });
}

internal sealed class DeleteChannelHandler(INotificationChannelRepository channels, IUnitOfWork uow)
    : ICommandHandler<DeleteChannelCommand, NotificationChannelId>
{
    public async Task<Result<NotificationChannelId>> HandleAsync(DeleteChannelCommand c, CancellationToken ct = default)
    {
        if (await channels.GetAsync(c.Id, ct) is not { } channel) return Error.NotFound("El canal no existe.");
        channels.Remove(channel);
        await uow.SaveChangesAsync(ct);
        return c.Id;
    }
}

internal sealed class SetChannelEnabledHandler(INotificationChannelRepository channels, IUnitOfWork uow)
    : ICommandHandler<SetChannelEnabledCommand, NotificationChannelId>
{
    public async Task<Result<NotificationChannelId>> HandleAsync(SetChannelEnabledCommand c, CancellationToken ct = default)
    {
        if (await channels.GetAsync(c.Id, ct) is not { } channel) return Error.NotFound("El canal no existe.");
        channel.SetEnabled(c.Enabled);
        await uow.SaveChangesAsync(ct);
        return c.Id;
    }
}

/// <summary>Envía un aviso de prueba y guarda el resultado en el canal. Un fallo del envío se devuelve como error con su motivo.</summary>
internal sealed class SendTestNotificationHandler(
    INotificationChannelRepository channels, ISecretProtector protector, INotificationSender sender,
    IUnitOfWork uow, TimeProvider clock)
    : ICommandHandler<SendTestNotificationCommand, NotificationChannelId>
{
    public async Task<Result<NotificationChannelId>> HandleAsync(SendTestNotificationCommand c, CancellationToken ct = default)
    {
        if (await channels.GetAsync(c.Id, ct) is not { } channel) return Error.NotFound("El canal no existe.");

        var outcome = ChannelSecrets.Reveal(channel, protector) is { } settings
            ? await sender.SendAsync(channel.Kind, settings,
                new NotificationMessage(Tr.T("Contabot: prueba"), Tr.T("Si lees esto, el canal está bien configurado.")), ct)
            : SendOutcome.Fail("No se pueden leer los datos guardados (cambiaron las claves del servidor). Vuelve a escribir los secretos.");

        channel.RecordTest(clock.GetUtcNow(), outcome.Succeeded, outcome.Error);
        await uow.SaveChangesAsync(ct);

        return outcome.Succeeded ? channel.Id : Error.Validation(outcome.Error ?? "No se pudo enviar.");
    }
}

internal sealed class Notifier(
    INotificationChannelRepository channels, ISecretProtector protector, INotificationSender sender, ILogger<Notifier> logger)
    : INotifier
{
    public async Task<int> NotifyAsync(NotificationMessage message, CancellationToken ct = default)
    {
        var sent = 0;
        foreach (var channel in await channels.ListEnabledAsync(ct))
        {
            try
            {
                if (ChannelSecrets.Reveal(channel, protector) is not { } settings)
                {
                    logger.LogWarning("Canal «{Channel}»: no se pueden descifrar sus secretos.", channel.Name);
                    continue;
                }
                var outcome = await sender.SendAsync(channel.Kind, settings, message, ct);
                if (outcome.Succeeded) sent++;
                else logger.LogWarning("Canal «{Channel}»: {Error}", channel.Name, outcome.Error);
            }
            catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
            catch (Exception ex)
            {
                logger.LogWarning(ex, "Canal «{Channel}»: falló el envío.", channel.Name);
            }
        }
        return sent;
    }
}
