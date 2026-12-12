namespace Contabot.Domain;

/// <summary>Confirma de forma atómica los cambios de los agregados modificados.</summary>
public interface IUnitOfWork
{
    Task<int> SaveChangesAsync(CancellationToken ct = default);
}
