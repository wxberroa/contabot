using System.Globalization;
using Contabot.Application.Abstractions;
using Contabot.Application.Notifications;
using Contabot.Domain.Accounts;
using Contabot.Domain.Notifications;
using Contabot.Domain.Recurring;
using Contabot.Domain.Transactions;
using Contabot.Web.Services;

namespace Contabot.Tests.Localization;

/// <summary>Las etiquetas del código (tipos, frecuencias, avisos) se ven en cada idioma y nunca salen vacías.</summary>
public sealed class LabelTests
{
    private static T InCulture<T>(string culture, Func<T> action)
    {
        var (c, u) = (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture);
        try
        {
            CultureInfo.CurrentCulture = CultureInfo.CurrentUICulture = CultureInfo.GetCultureInfo(culture);
            return action();
        }
        finally { (CultureInfo.CurrentCulture, CultureInfo.CurrentUICulture) = (c, u); }
    }

    [Theory]
    [InlineData("es-ES")]
    [InlineData("en-US")]
    public void Every_label_has_text(string culture) => InCulture(culture, () =>
    {
        foreach (var k in Enum.GetValues<AccountKind>()) Assert.False(string.IsNullOrWhiteSpace(Fmt.Kind(k)));
        foreach (var t in Enum.GetValues<TransactionType>()) Assert.False(string.IsNullOrWhiteSpace(Fmt.Type(t)));
        foreach (var f in Enum.GetValues<Frequency>()) Assert.False(string.IsNullOrWhiteSpace(Fmt.FrequencyLabel(f)));
        foreach (var k in Enum.GetValues<AccountKind>()) _ = Fmt.NumberLabel(k);
        foreach (var k in Enum.GetValues<ChannelKind>()) Assert.False(string.IsNullOrWhiteSpace(NotificationLabels.Kind(k)));
        foreach (var n in Enum.GetValues<NotificationType>())
        {
            Assert.False(string.IsNullOrWhiteSpace(NotificationLabels.Name(n)));
            Assert.False(string.IsNullOrWhiteSpace(NotificationLabels.Description(n)));
        }
        return true;
    });

    [Fact]
    public void English_labels_differ_from_spanish()
    {
        var es = InCulture("es-ES", () => Fmt.Kind(AccountKind.Checking));
        var en = InCulture("en-US", () => Fmt.Kind(AccountKind.Checking));
        Assert.NotEqual(es, en);
        Assert.Equal("dd/MM", InCulture("es-ES", () => Fmt.DayMonth));
        Assert.Equal("MM/dd", InCulture("en-US", () => Fmt.DayMonth));
    }

    [Fact]
    public void Sizes_are_readable()
    {
        Assert.Equal("512 B", Fmt.Size(512));
        Assert.Equal("2 KB", Fmt.Size(2048));
        Assert.Equal("2,4 MB", Fmt.Size((long)(2.4 * 1024 * 1024)));
    }

    [Fact]
    public void Loc_translates_with_arguments_and_errors()
    {
        Assert.Equal("Save", Loc.Translate("Guardar", "en"));
        Assert.Equal("Guardar", Loc.Translate("Guardar", "es"));
        Assert.Equal("Texto sin traducción", Loc.Translate("Texto sin traducción", "en"));

        InCulture("en-US", () =>
        {
            Assert.Equal("Save", Loc.Of("Guardar"));
            var error = Error.NotFound("Ya existe la entidad «{0}».", "X");
            Assert.Contains("X", Loc.OfError(error));
            Assert.DoesNotContain("Ya existe", Loc.OfError(error));
            Assert.Equal(Loc.OfError(error), new Loc().Err(error));
            Assert.Equal("en", new Loc().Code);
            Assert.Equal("Save", new Loc()["Guardar"]);
            Assert.Contains("3", new Loc().F("Faltan {0} días", 3));
            Assert.Contains("<b>&lt;x&gt;</b>", new Loc().Html("<b>{0}</b>", "<x>").Value);
            return true;
        });
        InCulture("fr-FR", () => { Assert.Equal("es", new Loc().Code); return true; });
        Assert.True(Languages.IsSupported("en"));
        Assert.Equal("es", Languages.Of("zz").Code);
    }
}
