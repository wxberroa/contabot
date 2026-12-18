using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using Contabot.Application.Notifications;
using Contabot.Domain.Notifications;
using Contabot.Infrastructure;
using Microsoft.Extensions.DependencyInjection;
using K = Contabot.Domain.Notifications.ChannelSettingKeys;

namespace Contabot.Tests.Senders;

/// <summary>Los emisores reales contra servidores locales de mentira: nada sale a internet.</summary>
public class NotificationSenderTests
{
    private static readonly NotificationMessage Message = new("Título", "Cuerpo del aviso");

    private static INotificationSender Sender() =>
        new ServiceCollection().AddInfrastructure("Host=unused").BuildServiceProvider().GetRequiredService<INotificationSender>();

    private sealed class FakePush : IAppPush
    {
        public NotificationMessage? Published;
        public Task<SendOutcome> PublishAsync(NotificationMessage message, CancellationToken ct = default)
        {
            Published = message;
            return Task.FromResult(SendOutcome.Ok);
        }
    }

    [Fact]
    public async Task El_canal_de_la_app_entrega_el_aviso_con_su_ruta_al_puente_en_tiempo_real()
    {
        var push = new FakePush();
        var services = new ServiceCollection().AddInfrastructure("Host=unused").AddSingleton<IAppPush>(push).BuildServiceProvider();

        var outcome = await services.GetRequiredService<INotificationSender>()
            .SendAsync(ChannelKind.App, new Dictionary<string, string>(), new NotificationMessage("T", "B", "budgets"));

        Assert.True(outcome.Succeeded);
        Assert.Equal("budgets", push.Published?.Route);
    }

    [Fact]
    public async Task Sin_puente_en_tiempo_real_el_canal_de_la_app_falla_con_un_motivo()
    {
        var outcome = await Sender().SendAsync(ChannelKind.App, new Dictionary<string, string>(), Message);
        Assert.False(outcome.Succeeded);
    }

    private static int FreePort()
    {
        using var probe = new TcpListener(IPAddress.Loopback, 0);
        probe.Start();
        return ((IPEndPoint)probe.LocalEndpoint).Port;
    }

    [Fact]
    public async Task El_webhook_envia_json_firmado_con_HMAC()
    {
        var port = FreePort();
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/hook/");
        listener.Start();
        var served = Task.Run(async () =>
        {
            var ctx = await listener.GetContextAsync();
            using var body = new MemoryStream();
            await ctx.Request.InputStream.CopyToAsync(body);
            ctx.Response.StatusCode = 200;
            ctx.Response.Close();
            return (Body: body.ToArray(), Signature: ctx.Request.Headers["X-Contabot-Signature"]);
        });

        var outcome = await Sender().SendAsync(ChannelKind.Webhook,
            new Dictionary<string, string> { [K.Url] = $"http://127.0.0.1:{port}/hook/", [K.Secret] = "firma" }, Message);

        Assert.True(outcome.Succeeded, outcome.Error);
        var (bytes, signature) = await served;
        Assert.Equal("sha256=" + Convert.ToHexStringLower(HMACSHA256.HashData("firma"u8.ToArray(), bytes)), signature);
        Assert.Contains("\"title\":\"T\\u00EDtulo\"", Encoding.UTF8.GetString(bytes));
    }

    [Fact]
    public async Task El_webhook_sin_secreto_no_firma_y_un_error_http_se_explica()
    {
        var port = FreePort();
        using var listener = new HttpListener();
        listener.Prefixes.Add($"http://127.0.0.1:{port}/");
        listener.Start();
        var served = Task.Run(async () =>
        {
            var ctx = await listener.GetContextAsync();
            var signed = ctx.Request.Headers["X-Contabot-Signature"] is not null;
            ctx.Response.StatusCode = 500;
            ctx.Response.Close();
            return signed;
        });

        var outcome = await Sender().SendAsync(ChannelKind.Webhook, new Dictionary<string, string> { [K.Url] = $"http://127.0.0.1:{port}/" }, Message);

        Assert.False(outcome.Succeeded);
        Assert.Contains("500", outcome.Error);
        Assert.False(await served);
    }

    [Fact]
    public async Task Un_servidor_inalcanzable_devuelve_un_motivo_y_no_lanza()
    {
        var closed = new Dictionary<string, string> { [K.Url] = $"http://127.0.0.1:{FreePort()}/" };
        var webhook = await Sender().SendAsync(ChannelKind.Webhook, closed, Message);
        Assert.False(webhook.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(webhook.Error));

        var mail = await Sender().SendAsync(ChannelKind.SmtpRelay, new Dictionary<string, string>
        {
            [K.Host] = "127.0.0.1", [K.Port] = FreePort().ToString(), [K.Security] = "none",
            [K.From] = "a@example.com", [K.To] = "b@example.com",
        }, Message);
        Assert.False(mail.Succeeded);
        Assert.False(string.IsNullOrWhiteSpace(mail.Error));
    }

    [Fact]
    public async Task El_relay_entrega_el_correo_a_todos_los_destinatarios_sin_autenticarse()
    {
        using var smtp = new FakeSmtp();
        var outcome = await Sender().SendAsync(ChannelKind.SmtpRelay, new Dictionary<string, string>
        {
            [K.Host] = "127.0.0.1", [K.Port] = smtp.Port.ToString(), [K.Security] = "none",
            [K.From] = "contabot@example.com", [K.FromName] = "Contabot", [K.To] = "ana@example.com, luis@example.com",
            [K.Username] = "ignorado", [K.Password] = "ignorada", // un relay no se autentica aunque lleguen
        }, Message);

        Assert.True(outcome.Succeeded, outcome.Error);
        var session = await smtp.Session;
        Assert.Contains("MAIL FROM:<contabot@example.com>", session);
        Assert.Contains("RCPT TO:<ana@example.com>", session);
        Assert.Contains("RCPT TO:<luis@example.com>", session);
        Assert.Contains("Subject: ", session);
        Assert.DoesNotContain("AUTH", session);
    }

    /// <summary>SMTP mínimo en una sola conexión: acepta todo y devuelve lo que recibió.</summary>
    private sealed class FakeSmtp : IDisposable
    {
        private readonly TcpListener _listener = new(IPAddress.Loopback, 0);
        public int Port => ((IPEndPoint)_listener.LocalEndpoint).Port;
        public Task<string> Session { get; }

        public FakeSmtp()
        {
            _listener.Start();
            Session = Task.Run(Serve);
        }

        private async Task<string> Serve()
        {
            using var client = await _listener.AcceptTcpClientAsync();
            using var stream = client.GetStream();
            using var reader = new StreamReader(stream, Encoding.ASCII);
            await using var writer = new StreamWriter(stream, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };
            var log = new StringBuilder();
            await writer.WriteLineAsync("220 fake");
            var inData = false;
            while (await reader.ReadLineAsync() is { } line)
            {
                log.AppendLine(line);
                if (inData) { if (line == ".") { inData = false; await writer.WriteLineAsync("250 ok"); } continue; }
                var verb = line.ToUpperInvariant();
                if (verb == "DATA") { inData = true; await writer.WriteLineAsync("354 go"); }
                else if (verb == "QUIT") { await writer.WriteLineAsync("221 bye"); break; }
                else if (verb.StartsWith("EHLO") || verb.StartsWith("HELO")) await writer.WriteLineAsync("250 fake");
                else await writer.WriteLineAsync("250 ok");
            }
            return log.ToString();
        }

        public void Dispose() => _listener.Stop();
    }
}
