using Contabot.Domain;
using Contabot.Domain.Currencies;
using Contabot.Domain.SharedKernel;

namespace Contabot.Tests.Domain;

public sealed class CurrencyDefinitionTests
{
    private static CurrencyDefinition Eur() => CurrencyDefinition.Create(Currency.Eur, "Euro", "€", "Eurozona");

    [Fact]
    public void Una_moneda_nueva_esta_inactiva_y_no_es_predeterminada()
    {
        var c = Eur();
        Assert.False(c.IsEnabled);
        Assert.False(c.IsDefault);
    }

    [Fact]
    public void Hacerla_predeterminada_la_activa()
    {
        var c = Eur();
        c.MakeDefault();
        Assert.True(c.IsEnabled);
        Assert.True(c.IsDefault);
    }

    [Fact]
    public void La_predeterminada_no_se_puede_desactivar()
    {
        var c = Eur();
        c.MakeDefault();
        Assert.Throws<DomainException>(c.Disable);
        c.ClearDefault();
        c.Disable();
        Assert.False(c.IsEnabled);
    }

    [Theory]
    [InlineData("", "€", 2)]
    [InlineData("Euro", " ", 2)]
    [InlineData("Euro", "€", 3)]
    [InlineData("Euro", "€", -1)]
    public void Rechaza_datos_invalidos(string name, string symbol, int decimals) =>
        Assert.Throws<DomainException>(() => CurrencyDefinition.Create(Currency.Eur, name, symbol, "x", decimals));
}
