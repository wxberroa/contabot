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
            services.AddScoped(service, implementation);

        return services;
    }
}
