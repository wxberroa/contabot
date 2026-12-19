using Contabot.Domain.SharedKernel;

namespace Contabot.Domain.Institutions;

public readonly record struct FinancialInstitutionId(Guid Value)
{
    public static FinancialInstitutionId New() => new(Guid.CreateVersion7());
    public override string ToString() => Value.ToString();
}

/// <summary>
/// Entidad financiera (banco, emisor de tarjetas, financiera…). Las cuentas, tarjetas y préstamos la referencian
/// por Id, de modo que renombrarla se refleja en todas a la vez.
/// </summary>
public sealed class FinancialInstitution : AggregateRoot<FinancialInstitutionId>
{
    public const int MaxNameLength = 80;

    public string Name { get; private set; } = string.Empty;

    private FinancialInstitution() { }

    public static FinancialInstitution Create(string name)
    {
        var institution = new FinancialInstitution { Id = FinancialInstitutionId.New() };
        institution.Rename(name);
        return institution;
    }

    public void Rename(string name)
    {
        var clean = (name ?? string.Empty).Trim();
        if (clean.Length == 0) throw new DomainException("La entidad necesita un nombre.");
        if (clean.Length > MaxNameLength) throw new DomainException("El nombre admite como máximo {0} caracteres.", MaxNameLength);
        Name = clean;
    }
}

public interface IFinancialInstitutionRepository
{
    Task<FinancialInstitution?> GetAsync(FinancialInstitutionId id, CancellationToken ct = default);
    /// <summary>Busca por nombre sin distinguir mayúsculas («BHD» = «bhd»).</summary>
    Task<FinancialInstitution?> FindByNameAsync(string name, CancellationToken ct = default);
    Task<bool> IsInUseAsync(FinancialInstitutionId id, CancellationToken ct = default);
    void Add(FinancialInstitution institution);
    void Remove(FinancialInstitution institution);
}
