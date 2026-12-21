using Contabot.Application.Abstractions;
using Microsoft.Extensions.DependencyInjection;

namespace Contabot.Application;

public static class DependencyInjection
{
    private static readonly Type[] OpenGenerics = [typeof(ICommandHandler<,>), typeof(IDomainEventHandler<>)];

    /// <summary>Registra por convención todos los manejadores de comandos y de eventos de dominio.</summary>
    public static IServiceCollection AddApplication(this IServiceCollection services)
    {
        var handlers = typeof(DependencyInjection).Assembly.GetTypes()
            .Where(t => t is { IsClass: true, IsAbstract: false })
            .SelectMany(t => t.GetInterfaces()
                .Where(i => i.IsGenericType && OpenGenerics.Contains(i.GetGenericTypeDefinition()))
                .Select(i => (Service: i, Implementation: t)));

        foreach (var (service, implementation) in handlers)
        {
            if (service.GetGenericTypeDefinition() == typeof(ICommandHandler<,>))
                services.AddCommandHandler(service, implementation);
            else
                services.AddScoped(service, implementation);
        }

        services.AddScoped<Notifications.INotifier, Notifications.Notifier>();
        services.AddScoped<Notifications.PaymentSchedule>();
        services.AddScoped<Queries.IUpcomingQueries, Planning.UpcomingQueries>();
        services.AddScoped<Queries.ICashFlowQueries, Planning.CashFlowQueries>();
        services.AddScoped<Queries.IRecurringSuggestions, Planning.RecurringSuggestions>();
        services.AddScoped<Categories.CategoryResolver>();
        services.AddScoped<Ai.IFinanceChat, Ai.FinanceChat>();
        services.AddScoped<Ai.ICategorySuggester, Ai.CategorySuggester>();
        services.AddScoped<Ai.IDebtAdvisor, Ai.DebtAdvisor>();
        services.AddScoped<Planning.IHealthQueries, Planning.HealthQueries>();
        services.AddScoped<Planning.ICategoryYearReports, Planning.CategoryYearReports>();
        services.AddScoped<Planning.ISpendingCalendars, Planning.SpendingCalendars>();
        services.AddScoped<Ai.IReceiptScanner, Ai.ReceiptScanner>();
        services.AddSingleton<Statements.IStatementStore, Statements.StatementStore>();
        return services;
    }

    /// <summary>
    /// Registra un manejador de comandos envuelto en la comprobación de rol (<see cref="AuthorizedCommandHandler{TCommand,TResponse}"/>).
    /// Requiere un <see cref="ICurrentActor"/> registrado por quien hospeda la aplicación.
    /// </summary>
    public static IServiceCollection AddCommandHandler(this IServiceCollection services, Type service, Type implementation)
    {
        services.AddScoped(implementation);
        var decorator = typeof(AuthorizedCommandHandler<,>).MakeGenericType(service.GetGenericArguments());
        services.AddScoped(service, sp => ActivatorUtilities.CreateInstance(sp, decorator, sp.GetRequiredService(implementation)));
        return services;
    }
}
