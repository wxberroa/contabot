using System.Net.Mail;
using Contabot.Domain.SharedKernel;

namespace Contabot.Domain.Notifications;

public readonly record struct NotificationChannelId(Guid Value)
{
    public static NotificationChannelId New() => new(Guid.CreateVersion7());
    public override string ToString() => Value.ToString();
}

/// <summary>Medio por el que se envía un aviso.</summary>
public enum ChannelKind
{
    /// <summary>Servidor SMTP con usuario y contraseña (Gmail, Outlook, tu proveedor…).</summary>
    Smtp = 0,
    /// <summary>Relay SMTP de confianza (Postfix, Exchange, Google Workspace relay…): sin credenciales, autoriza la IP.</summary>
    SmtpRelay = 1,
    Telegram = 2,
    /// <summary>POST con un JSON a la URL que indiques (n8n, Home Assistant, ntfy, Discord…).</summary>
    Webhook = 3,
    /// <summary>La app de Android, por una conexión en tiempo real (SignalR) con este servidor. Sin ajustes.</summary>
    App = 4,
}

/// <summary>Un campo de configuración de un canal. Los secretos nunca se devuelven a la pantalla.</summary>
public sealed record ChannelField(string Key, bool Secret = false, bool Required = true);

public static class ChannelSettingKeys
{
    public const string Host = "host";
    public const string Port = "port";
    /// <summary>«none», «starttls» o «ssl».</summary>
    public const string Security = "security";
    public const string Username = "username";
    public const string Password = "password";
    public const string From = "from";
    public const string FromName = "fromName";
    /// <summary>Destinatarios separados por coma o punto y coma.</summary>
    public const string To = "to";
    /// <summary>«true» exige un certificado válido (por defecto). «false» lo acepta aunque sea autofirmado.</summary>
    public const string ValidateCertificate = "validateCertificate";
    public const string BotToken = "botToken";
    public const string ChatId = "chatId";
    public const string Url = "url";
    /// <summary>Si se indica, cada envío lleva la cabecera <c>X-Contabot-Signature</c> (HMAC-SHA256 del cuerpo).</summary>
    public const string Secret = "secret";
}

/// <summary>
/// Canal de notificación configurado (SMTP, relay, Telegram o webhook). Guarda sus ajustes como pares clave/valor;
/// los campos secretos llegan ya protegidos desde la capa de aplicación y aquí se tratan como opacos.
/// </summary>
public sealed class NotificationChannel : AggregateRoot<NotificationChannelId>
{
    public const int MaxNameLength = 60;
    public static readonly string[] SecurityModes = ["none", "starttls", "ssl"];

    public string Name { get; private set; } = string.Empty;
    public ChannelKind Kind { get; private set; }
    public bool IsEnabled { get; private set; } = true;
    public IReadOnlyDictionary<string, string> Settings { get; private set; } = new Dictionary<string, string>();

    public DateTimeOffset? LastTestedAt { get; private set; }
    public bool? LastTestSucceeded { get; private set; }
    public string? LastTestError { get; private set; }

    private NotificationChannel() { }

    public static NotificationChannel Create(ChannelKind kind, string name, IReadOnlyDictionary<string, string> settings)
    {
        if (!Enum.IsDefined(kind)) throw new DomainException("Tipo de canal no válido.");
        var channel = new NotificationChannel { Id = NotificationChannelId.New(), Kind = kind };
        channel.Update(name, settings);
        return channel;
    }

    /// <summary>Campos de cada tipo de canal: lo que se guarda, qué es secreto y qué es obligatorio.</summary>
    public static IReadOnlyList<ChannelField> Fields(ChannelKind kind) => kind switch
    {
        ChannelKind.Smtp =>
        [
            new(ChannelSettingKeys.Host), new(ChannelSettingKeys.Port), new(ChannelSettingKeys.Security),
            new(ChannelSettingKeys.Username, Required: false), new(ChannelSettingKeys.Password, Secret: true, Required: false),
            new(ChannelSettingKeys.From), new(ChannelSettingKeys.FromName, Required: false), new(ChannelSettingKeys.To),
            new(ChannelSettingKeys.ValidateCertificate, Required: false),
        ],
        ChannelKind.SmtpRelay =>
        [
            new(ChannelSettingKeys.Host), new(ChannelSettingKeys.Port), new(ChannelSettingKeys.Security),
            new(ChannelSettingKeys.From), new(ChannelSettingKeys.FromName, Required: false), new(ChannelSettingKeys.To),
            new(ChannelSettingKeys.ValidateCertificate, Required: false),
        ],
        ChannelKind.Telegram =>
        [
            new(ChannelSettingKeys.BotToken, Secret: true), new(ChannelSettingKeys.ChatId),
        ],
        ChannelKind.Webhook =>
        [
            new(ChannelSettingKeys.Url), new(ChannelSettingKeys.Secret, Secret: true, Required: false),
        ],
        _ => [],
    };

    /// <summary>Renombra y cambia los ajustes. Solo se aceptan los campos del tipo del canal; el resto se descarta.</summary>
    public void Update(string name, IReadOnlyDictionary<string, string> settings)
    {
        var clean = (name ?? string.Empty).Trim();
        if (clean.Length == 0) throw new DomainException("El canal necesita un nombre.");
        if (clean.Length > MaxNameLength) throw new DomainException("El nombre admite como máximo {0} caracteres.", MaxNameLength);

        var accepted = new Dictionary<string, string>();
        foreach (var field in Fields(Kind))
        {
            var value = settings.TryGetValue(field.Key, out var v) ? (v ?? string.Empty).Trim() : string.Empty;
            if (value.Length == 0)
            {
                if (field.Required) throw new DomainException("Falta el campo «{0}».", Label(field.Key));
                continue;
            }
            accepted[field.Key] = value;
        }

        Validate(accepted);
        Name = clean;
        Settings = accepted;
    }

    public void SetEnabled(bool enabled) => IsEnabled = enabled;

    public void RecordTest(DateTimeOffset at, bool succeeded, string? error)
    {
        LastTestedAt = at;
        LastTestSucceeded = succeeded;
        LastTestError = succeeded ? null : Truncate(error, 300);
    }

    private void Validate(Dictionary<string, string> s)
    {
        switch (Kind)
        {
            case ChannelKind.Smtp or ChannelKind.SmtpRelay: ValidateMail(s); break;
            case ChannelKind.Telegram: ValidateTelegram(s); break;
            case ChannelKind.Webhook: ValidateWebhook(s); break;
        }
    }

    private void ValidateMail(Dictionary<string, string> s)
    {
        if (!int.TryParse(s[ChannelSettingKeys.Port], out var port) || port is < 1 or > 65535)
            throw new DomainException("El puerto debe estar entre 1 y 65535.");
        if (!SecurityModes.Contains(s[ChannelSettingKeys.Security]))
            throw new DomainException("La seguridad debe ser ninguna, STARTTLS o SSL.");
        if (!IsEmail(s[ChannelSettingKeys.From]))
            throw new DomainException("El remitente no es un correo válido.");
        if (Recipients(s[ChannelSettingKeys.To]).Any(r => !IsEmail(r)))
            throw new DomainException("Algún destinatario no es un correo válido.");
        if (s.TryGetValue(ChannelSettingKeys.ValidateCertificate, out var v) && v is not ("true" or "false"))
            throw new DomainException("«Validar certificado» debe ser sí o no.");
        if (Kind == ChannelKind.Smtp && s.ContainsKey(ChannelSettingKeys.Password) != s.ContainsKey(ChannelSettingKeys.Username))
            throw new DomainException("Indica usuario y contraseña, o ninguno de los dos.");
    }

    private static void ValidateTelegram(Dictionary<string, string> s)
    {
        var chat = s[ChannelSettingKeys.ChatId];
        if (!long.TryParse(chat, out _) && !chat.StartsWith('@'))
            throw new DomainException("El chat es un número (o @canal).");
    }

    private static void ValidateWebhook(Dictionary<string, string> s)
    {
        if (!Uri.TryCreate(s[ChannelSettingKeys.Url], UriKind.Absolute, out var url) || url.Scheme is not ("http" or "https"))
            throw new DomainException("La URL debe empezar por http:// o https://.");
    }

    /// <summary>Destinatarios de un valor separado por comas o punto y coma.</summary>
    public static IReadOnlyList<string> Recipients(string value) =>
        value.Split([',', ';'], StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries);

    private static bool IsEmail(string value) =>
        MailAddress.TryCreate(value, out var address) && address.Address == value && value.Contains('@');

    private static string? Truncate(string? text, int max)
    {
        if (text is null || text.Length <= max) return text;
        return text[..max];
    }

    private static string Label(string key) => key switch
    {
        ChannelSettingKeys.Host => "Servidor",
        ChannelSettingKeys.Port => "Puerto",
        ChannelSettingKeys.Security => "Seguridad",
        ChannelSettingKeys.From => "Remitente",
        ChannelSettingKeys.To => "Destinatarios",
        ChannelSettingKeys.BotToken => "Token del bot",
        ChannelSettingKeys.ChatId => "Chat",
        ChannelSettingKeys.Url => "URL",
        _ => key,
    };
}

public interface INotificationChannelRepository
{
    Task<NotificationChannel?> GetAsync(NotificationChannelId id, CancellationToken ct = default);
    Task<IReadOnlyList<NotificationChannel>> ListEnabledAsync(CancellationToken ct = default);
    void Add(NotificationChannel channel);
    void Remove(NotificationChannel channel);
}
