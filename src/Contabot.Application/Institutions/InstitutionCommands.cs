using Contabot.Application.Abstractions;
using Contabot.Domain;
using Contabot.Domain.Accounts;
using Contabot.Domain.Institutions;

namespace Contabot.Application.Institutions;

public sealed record CreateInstitutionCommand(string Name);
public sealed record RenameInstitutionCommand(FinancialInstitutionId Id, string Name);
public sealed record DeleteInstitutionCommand(FinancialInstitutionId Id);

/// <summary>
/// Asigna (o quita, con ambos campos vacíos) la entidad de una cuenta. Con <paramref name="NewInstitutionName"/>
/// se reutiliza la entidad de ese nombre o se crea en el momento.
/// </summary>
public sealed record AssignInstitutionCommand(
    AccountId AccountId, FinancialInstitutionId? InstitutionId = null, string? NewInstitutionName = null);

internal sealed class CreateInstitutionHandler(IFinancialInstitutionRepository institutions, IUnitOfWork uow)
    : ICommandHandler<CreateInstitutionCommand, FinancialInstitutionId>
{
    public Task<Result<FinancialInstitutionId>> HandleAsync(CreateInstitutionCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<FinancialInstitutionId>(async () =>
        {
            if (await institutions.FindByNameAsync(c.Name, ct) is not null)
                return Error.Conflict("Ya existe la entidad «{0}».", c.Name.Trim());

            var institution = FinancialInstitution.Create(c.Name);
            institutions.Add(institution);
            await uow.SaveChangesAsync(ct);
            return institution.Id;
        });
}

internal sealed class RenameInstitutionHandler(IFinancialInstitutionRepository institutions, IUnitOfWork uow)
    : ICommandHandler<RenameInstitutionCommand, FinancialInstitutionId>
{
    public Task<Result<FinancialInstitutionId>> HandleAsync(RenameInstitutionCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<FinancialInstitutionId>(async () =>
        {
            if (await institutions.GetAsync(c.Id, ct) is not { } institution)
                return Error.NotFound("La entidad no existe.");
            if (await institutions.FindByNameAsync(c.Name, ct) is { } other && other.Id != c.Id)
                return Error.Conflict("Ya existe la entidad «{0}».", c.Name.Trim());

            institution.Rename(c.Name);
            await uow.SaveChangesAsync(ct);
            return c.Id;
        });
}

internal sealed class DeleteInstitutionHandler(IFinancialInstitutionRepository institutions, IUnitOfWork uow)
    : ICommandHandler<DeleteInstitutionCommand, FinancialInstitutionId>
{
    public async Task<Result<FinancialInstitutionId>> HandleAsync(DeleteInstitutionCommand c, CancellationToken ct = default)
    {
        if (await institutions.GetAsync(c.Id, ct) is not { } institution)
            return Error.NotFound("La entidad no existe.");
        if (await institutions.IsInUseAsync(c.Id, ct))
            return Error.Conflict("Hay cuentas de esta entidad: cámbialas o quítales la entidad antes de borrarla.");

        institutions.Remove(institution);
        await uow.SaveChangesAsync(ct);
        return c.Id;
    }
}

internal sealed class AssignInstitutionHandler(
    IAccountRepository accounts, IFinancialInstitutionRepository institutions, IUnitOfWork uow)
    : ICommandHandler<AssignInstitutionCommand, AccountId>
{
    public Task<Result<AccountId>> HandleAsync(AssignInstitutionCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<AccountId>(async () =>
        {
            if (await accounts.GetAsync(c.AccountId, ct) is not { } account)
                return Error.NotFound("La cuenta no existe.");

            var resolved = await InstitutionResolver.ResolveAsync(institutions, c.InstitutionId, c.NewInstitutionName, ct);
            if (resolved.IsFailure) return resolved.Error!;

            account.AssignInstitution(resolved.Value);
            await uow.SaveChangesAsync(ct);
            return account.Id;
        });
}

/// <summary>Convierte «una existente» o «una nueva por nombre» en un Id (o ninguno).</summary>
internal static class InstitutionResolver
{
    public static async Task<Result<FinancialInstitutionId?>> ResolveAsync(
        IFinancialInstitutionRepository institutions, FinancialInstitutionId? id, string? newName, CancellationToken ct)
    {
        if (id is { } existing)
            return await institutions.GetAsync(existing, ct) is null
                ? Error.NotFound("La entidad seleccionada no existe.")
                : existing;

        if (string.IsNullOrWhiteSpace(newName)) return (FinancialInstitutionId?)null;

        var found = await institutions.FindByNameAsync(newName, ct);
        if (found is not null) return found.Id;

        var created = FinancialInstitution.Create(newName);
        institutions.Add(created); // se confirma junto con el resto de cambios de quien llama
        return created.Id;
    }
}
