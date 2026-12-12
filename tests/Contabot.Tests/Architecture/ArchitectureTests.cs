using Contabot.Application;
using Contabot.Domain.SharedKernel;
using Contabot.Infrastructure;
using NetArchTest.Rules;

namespace Contabot.Tests.Architecture;

/// <summary>Hacen cumplir la regla de dependencias: Domain ← Application ← Infrastructure/Web.</summary>
public class ArchitectureTests
{
    private static readonly System.Reflection.Assembly Domain = typeof(Money).Assembly;
    private static readonly System.Reflection.Assembly Application = typeof(Application.DependencyInjection).Assembly;
    private static readonly System.Reflection.Assembly Infrastructure = typeof(Infrastructure.DependencyInjection).Assembly;

    [Fact]
    public void Domain_no_depende_de_ninguna_otra_capa_ni_de_EF()
    {
        var result = Types.InAssembly(Domain).ShouldNot().HaveDependencyOnAny(
            "Contabot.Application", "Contabot.Infrastructure", "Contabot.Web",
            "Microsoft.EntityFrameworkCore", "Npgsql", "Microsoft.AspNetCore", "MudBlazor").GetResult();
        Assert.True(result.IsSuccessful, Offenders(result));
    }

    [Fact]
    public void Application_solo_depende_del_dominio()
    {
        var result = Types.InAssembly(Application).ShouldNot().HaveDependencyOnAny(
            "Contabot.Infrastructure", "Contabot.Web",
            "Microsoft.EntityFrameworkCore", "Npgsql", "Microsoft.AspNetCore", "MudBlazor").GetResult();
        Assert.True(result.IsSuccessful, Offenders(result));
    }

    [Fact]
    public void Infrastructure_no_depende_de_la_interfaz()
    {
        var result = Types.InAssembly(Infrastructure).ShouldNot().HaveDependencyOnAny("Contabot.Web", "MudBlazor").GetResult();
        Assert.True(result.IsSuccessful, Offenders(result));
    }

    [Fact]
    public void Los_agregados_tienen_constructor_no_publico()
    {
        // Los agregados nacen solo por sus fábricas (Open, Record, Create): así se aplican las invariantes.
        var aggregates = Types.InAssembly(Domain).That().Inherit(typeof(AggregateRoot<>)).GetTypes();
        Assert.NotEmpty(aggregates);
        Assert.All(aggregates, t => Assert.Empty(t.GetConstructors()));
    }

    [Fact]
    public void Los_manejadores_de_aplicacion_no_son_publicos()
    {
        var result = Types.InAssembly(Application).That().ImplementInterface(typeof(Application.Abstractions.ICommandHandler<,>))
            .Should().NotBePublic().GetResult();
        Assert.True(result.IsSuccessful, Offenders(result));
    }

    private static string Offenders(TestResult result) =>
        result.FailingTypeNames is null ? string.Empty : "Infractores: " + string.Join(", ", result.FailingTypeNames);
}
