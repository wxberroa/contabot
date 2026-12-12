using Contabot.Domain.Transactions;

namespace Contabot.Application.Abstractions;

/// <summary>Clave enviada por la integración (cabecera Idempotency-Key), acotada al token que la usa.</summary>
public sealed record IdempotencyKey(string Scope, string Value);

public sealed record IdempotencyEntry(TransactionId TransactionId, string Fingerprint);

/// <summary>
/// Evita duplicados cuando una integración reintenta una petición (cortes de red, reenvíos de n8n…).
/// <see cref="Remember"/> solo registra en la unidad de trabajo: se confirma en el MISMO SaveChanges que el movimiento.
/// </summary>
public interface IIdempotencyStore
{
    /// <summary>Exclusión mutua por clave dentro del proceso (la aplicación corre como una sola instancia).</summary>
    Task<IAsyncDisposable> LockAsync(IdempotencyKey key, CancellationToken ct = default);
    Task<IdempotencyEntry?> FindAsync(IdempotencyKey key, CancellationToken ct = default);
    void Remember(IdempotencyKey key, string fingerprint, TransactionId transactionId);
}
