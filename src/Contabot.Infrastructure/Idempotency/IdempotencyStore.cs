using Contabot.Application.Abstractions;
using Contabot.Domain.Transactions;
using Contabot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Contabot.Infrastructure.Idempotency;

/// <summary>Fila de la tabla de claves de idempotencia. Detalle de infraestructura: no forma parte del dominio.</summary>
internal sealed class IdempotencyRecord
{
    public string Scope { get; set; } = string.Empty;
    public string Key { get; set; } = string.Empty;
    public string Fingerprint { get; set; } = string.Empty;
    public TransactionId TransactionId { get; set; }
    public DateTimeOffset CreatedAt { get; set; }
}

internal sealed class IdempotencyRecordConfiguration : IEntityTypeConfiguration<IdempotencyRecord>
{
    public void Configure(EntityTypeBuilder<IdempotencyRecord> b)
    {
        b.ToTable("idempotency_keys");
        b.HasKey(x => new { x.Scope, x.Key });
        b.Property(x => x.Scope).HasMaxLength(64);
        b.Property(x => x.Key).HasMaxLength(128);
        b.Property(x => x.Fingerprint).HasMaxLength(64).IsRequired();
        // Si se borra el movimiento, la clave deja de apuntar a algo que ya no existe.
        b.HasOne<Transaction>().WithMany().HasForeignKey(x => x.TransactionId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => x.CreatedAt);
    }
}

internal sealed class IdempotencyStore(ContabotDbContext db, TimeProvider clock) : IIdempotencyStore
{
    // Cerrojos "por franjas": sin diccionario que crezca; dos claves distintas solo se serializan si caen en la misma franja.
    private static readonly SemaphoreSlim[] Locks = Enumerable.Range(0, 64).Select(_ => new SemaphoreSlim(1, 1)).ToArray();

    public async Task<IAsyncDisposable> LockAsync(IdempotencyKey key, CancellationToken ct = default)
    {
        var gate = Locks[(uint)HashCode.Combine(key.Scope, key.Value) % (uint)Locks.Length];
        await gate.WaitAsync(ct);
        return new Releaser(gate);
    }

    public async Task<IdempotencyEntry?> FindAsync(IdempotencyKey key, CancellationToken ct = default)
    {
        var row = await db.Set<IdempotencyRecord>().AsNoTracking()
            .FirstOrDefaultAsync(r => r.Scope == key.Scope && r.Key == key.Value, ct);
        return row is null ? null : new IdempotencyEntry(row.TransactionId, row.Fingerprint);
    }

    public void Remember(IdempotencyKey key, string fingerprint, TransactionId transactionId) =>
        db.Set<IdempotencyRecord>().Add(new IdempotencyRecord
        {
            Scope = key.Scope,
            Key = key.Value,
            Fingerprint = fingerprint,
            TransactionId = transactionId,
            CreatedAt = clock.GetUtcNow(),
        });

    private sealed class Releaser(SemaphoreSlim gate) : IAsyncDisposable
    {
        public ValueTask DisposeAsync()
        {
            gate.Release();
            return ValueTask.CompletedTask;
        }
    }
}
