using System.Collections.Concurrent;
using Contabot.Application.Abstractions;
using Contabot.Domain.SharedKernel;
using Microsoft.Extensions.DependencyInjection;

namespace Contabot.Infrastructure.Events;

/// <summary>Publicación en proceso: resuelve los <see cref="IDomainEventHandler{TEvent}"/> registrados para cada evento.</summary>
internal sealed class DomainEventDispatcher(IServiceProvider services) : IDomainEventDispatcher
{
    private static readonly ConcurrentDictionary<Type, (Type HandlerType, System.Reflection.MethodInfo Method)> Cache = new();

    public async Task DispatchAsync(IEnumerable<IDomainEvent> events, CancellationToken ct = default)
    {
        foreach (var domainEvent in events)
        {
            var (handlerType, method) = Cache.GetOrAdd(domainEvent.GetType(), type =>
            {
                var handler = typeof(IDomainEventHandler<>).MakeGenericType(type);
                return (handler, handler.GetMethod(nameof(IDomainEventHandler<IDomainEvent>.HandleAsync))!);
            });

            foreach (var handler in services.GetServices(handlerType))
                await (Task)method.Invoke(handler, [domainEvent, ct])!;
        }
    }
}
