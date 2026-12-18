using System.Net.Http.Json;
using System.Security.Cryptography;
using System.Text;
using Contabot.Application.Notifications;
using Contabot.Domain.Notifications;
using MailKit;
using MailKit.Net.Smtp;
using MailKit.Security;
using MimeKit;
using Keys = Contabot.Domain.Notifications.ChannelSettingKeys;

namespace Contabot.Infrastructure.Notifications;

/// <summary>
/// Envía por el canal que corresponda. Nunca lanza: cualquier fallo vuelve como <see cref="SendOutcome"/> con un motivo
/// legible. Los mensajes de error no incluyen URLs ni secretos (la URL de Telegram contiene el token del bot).
/// </summary>
internal sealed class NotificationSender(IAppPush? appPush = null) : INotificationSender
{
    private static readonly TimeSpan Timeout = TimeSpan.FromSeconds(20);

    // Sin IHttpClientFactory a propósito: su registro de peticiones escribiría en el log la URL con el token del bot.
    private static readonly HttpClient Http = new(new SocketsHttpHandler { PooledConnectionLifetime = TimeSpan.FromMinutes(5) })
    {
        Timeout = Timeout,
    };

    public async Task<SendOutcome> SendAsync(
        ChannelKind kind, IReadOnlyDictionary<string, string> settings, NotificationMessage message, CancellationToken ct = default)
    {
        try
        {
            return kind switch
            {
                ChannelKind.Smtp or ChannelKind.SmtpRelay => await SendMailAsync(kind, settings, message, ct),
                ChannelKind.Telegram => await SendTelegramAsync(settings, message, ct),
                ChannelKind.Webhook => await SendWebhookAsync(settings, message, ct),
                ChannelKind.App => appPush is null ? SendOutcome.Fail("La conexión con la app no está disponible.") : await appPush.PublishAsync(message, ct),
                _ => SendOutcome.Fail("Tipo de canal no soportado."),
            };
        }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (OperationCanceledException) { return SendOutcome.Fail("Se agotó el tiempo de espera."); }
        catch (AuthenticationException) { return SendOutcome.Fail("El servidor rechazó el usuario o la contraseña."); }
        catch (SslHandshakeException) { return SendOutcome.Fail("No se pudo validar el certificado del servidor (o la seguridad elegida no coincide con el puerto)."); }
        catch (SmtpCommandException ex) { return SendOutcome.Fail($"El servidor de correo respondió: {ex.Message}"); }
        catch (HttpRequestException ex) { return SendOutcome.Fail($"No se pudo conectar: {ex.HttpRequestError}."); }
        catch (Exception ex) when (ex is IOException or System.Net.Sockets.SocketException or ProtocolException)
        {
            return SendOutcome.Fail($"No se pudo conectar con el servidor: {ex.Message}");
        }
    }

    private static async Task<SendOutcome> SendMailAsync(
        ChannelKind kind, IReadOnlyDictionary<string, string> s, NotificationMessage message, CancellationToken ct)
    {
        var mime = new MimeMessage();
        mime.From.Add(new MailboxAddress(s.GetValueOrDefault(Keys.FromName) ?? "Contabot", s[Keys.From]));
        foreach (var to in NotificationChannel.Recipients(s[Keys.To])) mime.To.Add(MailboxAddress.Parse(to));
        mime.Subject = message.Title;
        mime.Body = new TextPart("plain") { Text = message.Body };

        var options = s[Keys.Security] switch
        {
            "ssl" => SecureSocketOptions.SslOnConnect,
            "starttls" => SecureSocketOptions.StartTls,
            _ => SecureSocketOptions.None,
        };

        using var client = new SmtpClient { Timeout = (int)Timeout.TotalMilliseconds };
        // El usuario eligió expresamente no validar el certificado (servidor interno autofirmado): es opt-in y se avisa en la pantalla.
        if (s.GetValueOrDefault(Keys.ValidateCertificate) == "false")
            client.ServerCertificateValidationCallback = (_, _, _, _) => true; // NOSONAR

        await client.ConnectAsync(s[Keys.Host], int.Parse(s[Keys.Port]), options, ct);
        // El relay no se autentica: confía en la IP de origen. El SMTP normal usa usuario y contraseña si los hay.
        if (kind == ChannelKind.Smtp && s.TryGetValue(Keys.Username, out var user) && s.TryGetValue(Keys.Password, out var pass))
            await client.AuthenticateAsync(user, pass, ct);

        await client.SendAsync(mime, ct);
        await client.DisconnectAsync(true, ct);
        return SendOutcome.Ok;
    }

    private static async Task<SendOutcome> SendTelegramAsync(
        IReadOnlyDictionary<string, string> s, NotificationMessage message, CancellationToken ct)
    {
        var url = $"https://api.telegram.org/bot{s[Keys.BotToken]}/sendMessage";
        var text = $"{message.Title}\n\n{message.Body}";
        using var response = await Http.PostAsJsonAsync(url, new { chat_id = s[Keys.ChatId], text }, ct);
        if (response.IsSuccessStatusCode) return SendOutcome.Ok;

        var detail = await response.Content.ReadAsStringAsync(ct);
        return SendOutcome.Fail($"Telegram respondió {(int)response.StatusCode}: {TelegramDescription(detail) ?? response.ReasonPhrase}");
    }

    private static string? TelegramDescription(string json)
    {
        try
        {
            using var doc = System.Text.Json.JsonDocument.Parse(json);
            return doc.RootElement.TryGetProperty("description", out var d) ? d.GetString() : null;
        }
        catch (System.Text.Json.JsonException)
        {
            return null;
        }
    }

    private static async Task<SendOutcome> SendWebhookAsync(
        IReadOnlyDictionary<string, string> s, NotificationMessage message, CancellationToken ct)
    {
        var body = System.Text.Json.JsonSerializer.SerializeToUtf8Bytes(new
        {
            app = "contabot", title = message.Title, message = message.Body, text = $"{message.Title}\n{message.Body}",
            sentAt = DateTimeOffset.UtcNow,
        });

        using var request = new HttpRequestMessage(HttpMethod.Post, s[Keys.Url]) { Content = new ByteArrayContent(body) };
        request.Content.Headers.ContentType = new("application/json") { CharSet = "utf-8" };
        if (s.TryGetValue(Keys.Secret, out var secret))
        {
            var signature = Convert.ToHexStringLower(HMACSHA256.HashData(Encoding.UTF8.GetBytes(secret), body));
            request.Headers.Add("X-Contabot-Signature", $"sha256={signature}");
        }

        using var response = await Http.SendAsync(request, ct);
        return response.IsSuccessStatusCode
            ? SendOutcome.Ok
            : SendOutcome.Fail($"El webhook respondió {(int)response.StatusCode} {response.ReasonPhrase}.");
    }
}
