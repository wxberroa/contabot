using Contabot.Domain.Notifications;

namespace Contabot.Web.Services;

public static class NotificationLabels
{
    public static string Kind(ChannelKind kind) => kind switch
    {
        ChannelKind.Smtp => "Correo (SMTP)",
        ChannelKind.SmtpRelay => "Correo (SMTP relay)",
        ChannelKind.Telegram => "Telegram",
        ChannelKind.Webhook => "Webhook",
        _ => kind.ToString(),
    };

    /// <summary>Resumen de a dónde envía, sin secretos.</summary>
    public static string Target(Application.Queries.NotificationChannelDto c) => c.Kind switch
    {
        ChannelKind.Smtp or ChannelKind.SmtpRelay =>
            $"{c.Settings.GetValueOrDefault(ChannelSettingKeys.Host)}:{c.Settings.GetValueOrDefault(ChannelSettingKeys.Port)} → {c.Settings.GetValueOrDefault(ChannelSettingKeys.To)}",
        ChannelKind.Telegram => $"Chat {c.Settings.GetValueOrDefault(ChannelSettingKeys.ChatId)}",
        ChannelKind.Webhook => Uri.TryCreate(c.Settings.GetValueOrDefault(ChannelSettingKeys.Url), UriKind.Absolute, out var u)
            ? $"{u.Scheme}://{u.Host}{(u.IsDefaultPort ? null : ":" + u.Port)}/…"
            : string.Empty,
        _ => string.Empty,
    };
}
