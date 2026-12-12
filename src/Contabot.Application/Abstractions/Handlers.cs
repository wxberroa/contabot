using Contabot.Domain;
using Contabot.Domain.SharedKernel;

namespace Contabot.Application.Abstractions;

/// <summary>Caso de uso que modifica el estado del sistema.</summary>
public interface ICommandHandler<in TCommand, TResponse>
{
    Task<Result<TResponse>> HandleAsync(TCommand command, CancellationToken ct = default);
}

/// <summary>Reacción a un evento de dominio, ejecutada tras confirmar la transacción.</summary>
public interface IDomainEventHandler<in TEvent>
    where TEvent : IDomainEvent
{
    Task HandleAsync(TEvent domainEvent, CancellationToken ct = default);
}

public interface IDomainEventDispatcher
{
    Task DispatchAsync(IEnumerable<IDomainEvent> events, CancellationToken ct = default);
}

internal static class DomainGuard
{
    /// <summary>Traduce las infracciones del dominio a un <see cref="Result{T}"/> fallido.</summary>
    public static async Task<Result<T>> RunAsync<T>(Func<Task<Result<T>>> action)
    {
        try
        {
            return await action();
        }
        catch (DomainException ex)
        {
            return Error.Validation(ex.Message);
        }
    }
}
