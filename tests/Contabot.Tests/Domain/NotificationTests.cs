using Contabot.Domain.Notifications;
using Contabot.Domain.Recurring;
using Contabot.Domain.SharedKernel;
using K = Contabot.Domain.Notifications.ChannelSettingKeys;

namespace Contabot.Tests.Domain;

public class NotificationChannelTests
{
    private static Dictionary<string, string> Smtp() => new()
    {
        [K.Host] = "smtp.example.com", [K.Port] = "587", [K.Security] = "starttls",
        [K.Username] = "ana", [K.Password] = "secreto", [K.From] = "contabot@example.com", [K.To] = "ana@example.com, luis@example.com",
    };

    [Fact]
    public void El_canal_de_la_app_no_lleva_ajustes_y_descarta_los_que_lleguen()
    {
        var channel = NotificationChannel.Create(ChannelKind.App, "Móvil", new Dictionary<string, string> { [K.Url] = "https://x.example" });
        Assert.Empty(channel.Settings);
    }

    [Fact]
    public void Un_smtp_valido_se_crea_y_separa_los_destinatarios()
    {
        var channel = NotificationChannel.Create(ChannelKind.Smtp, "  Correo  ", Smtp());
        Assert.Equal("Correo", channel.Name);
        Assert.Equal(["ana@example.com", "luis@example.com"], NotificationChannel.Recipients(channel.Settings[K.To]));
    }

    [Fact]
    public void El_relay_no_guarda_credenciales_aunque_lleguen()
    {
        var settings = Smtp();
        var relay = NotificationChannel.Create(ChannelKind.SmtpRelay, "Relay", settings);
        Assert.DoesNotContain(K.Username, relay.Settings.Keys);
        Assert.DoesNotContain(K.Password, relay.Settings.Keys);
    }

    [Theory]
    [InlineData(K.Port, "0")]
    [InlineData(K.Port, "70000")]
    [InlineData(K.Port, "abc")]
    [InlineData(K.Security, "tls13")]
    [InlineData(K.From, "no-es-correo")]
    [InlineData(K.To, "ana@example.com, roto")]
    [InlineData(K.Host, "")]
    public void Un_smtp_con_ajustes_invalidos_se_rechaza(string key, string value)
    {
        var settings = Smtp();
        settings[key] = value;
        Assert.Throws<DomainException>(() => NotificationChannel.Create(ChannelKind.Smtp, "Correo", settings));
    }

    [Fact]
    public void Usuario_y_contrasena_van_juntos()
    {
        var settings = Smtp();
        settings.Remove(K.Password);
        Assert.Throws<DomainException>(() => NotificationChannel.Create(ChannelKind.Smtp, "Correo", settings));
    }

    [Theory]
    [InlineData("12345", true)]
    [InlineData("-100123456", true)]
    [InlineData("@micanal", true)]
    [InlineData("hola", false)]
    public void El_chat_de_telegram_es_un_numero_o_un_canal(string chat, bool valid)
    {
        var settings = new Dictionary<string, string> { [K.BotToken] = "123:abc", [K.ChatId] = chat };
        if (valid) Assert.NotNull(NotificationChannel.Create(ChannelKind.Telegram, "TG", settings));
        else Assert.Throws<DomainException>(() => NotificationChannel.Create(ChannelKind.Telegram, "TG", settings));
    }

    [Theory]
    [InlineData("https://hooks.example.com/x", true)]
    [InlineData("http://192.168.1.10:8123/api/webhook/abc", true)]
    [InlineData("ftp://example.com", false)]
    [InlineData("example.com/hook", false)]
    public void El_webhook_exige_una_url_http_o_https(string url, bool valid)
    {
        var settings = new Dictionary<string, string> { [K.Url] = url };
        if (valid) Assert.NotNull(NotificationChannel.Create(ChannelKind.Webhook, "WH", settings));
        else Assert.Throws<DomainException>(() => NotificationChannel.Create(ChannelKind.Webhook, "WH", settings));
    }

    [Fact]
    public void El_resultado_de_la_prueba_se_recuerda_y_se_limpia_al_acertar()
    {
        var channel = NotificationChannel.Create(ChannelKind.Webhook, "WH", new Dictionary<string, string> { [K.Url] = "https://example.com" });
        var at = DateTimeOffset.UtcNow;
        channel.RecordTest(at, false, "boom");
        Assert.Equal((false, "boom"), (channel.LastTestSucceeded, channel.LastTestError));
        channel.RecordTest(at, true, null);
        Assert.Null(channel.LastTestError);
    }
}

public class OccurrencesTests
{
    [Fact]
    public void Una_repeticion_mensual_cae_en_su_dia_y_respeta_meses_cortos()
    {
        var anchor = new DateOnly(2026, 1, 31);
        var dates = Recurrence.Occurrences(Frequency.Monthly, anchor, new DateOnly(2026, 2, 1), new DateOnly(2026, 4, 1)).ToList();
        Assert.Equal([new DateOnly(2026, 2, 28), new DateOnly(2026, 3, 31)], dates);
    }

    [Fact]
    public void Una_semanal_incluye_los_dos_extremos()
    {
        var anchor = new DateOnly(2026, 12, 7);
        var dates = Recurrence.Occurrences(Frequency.Weekly, anchor, new DateOnly(2026, 12, 14), new DateOnly(2026, 12, 21)).ToList();
        Assert.Equal([new DateOnly(2026, 12, 14), new DateOnly(2026, 12, 21)], dates);
    }
}
