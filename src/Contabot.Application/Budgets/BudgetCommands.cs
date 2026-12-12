using Contabot.Application.Abstractions;
using Contabot.Domain;
using Contabot.Domain.Budgets;
using Contabot.Domain.Categories;
using Contabot.Domain.SharedKernel;

namespace Contabot.Application.Budgets;

/// <summary>Fija el límite mensual de una categoría en una moneda: lo crea o lo cambia si ya existía.</summary>
public sealed record SetBudgetCommand(CategoryId CategoryId, decimal Limit, string Currency);
public sealed record DeleteBudgetCommand(BudgetId Id);

internal sealed class SetBudgetHandler(IBudgetRepository budgets, ICategoryRepository categories, IUnitOfWork uow)
    : ICommandHandler<SetBudgetCommand, BudgetId>
{
    public Task<Result<BudgetId>> HandleAsync(SetBudgetCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<BudgetId>(async () =>
        {
            if (await categories.GetAsync(c.CategoryId, ct) is null)
                return Error.NotFound("La categoría no existe.");

            var currency = Currency.Of(c.Currency);
            var limit = Money.Of(c.Limit, currency);
            var existing = await budgets.FindAsync(c.CategoryId, currency, ct);
            if (existing is null)
            {
                existing = Budget.Create(c.CategoryId, limit);
                budgets.Add(existing);
            }
            else
            {
                existing.ChangeLimit(limit);
            }

            await uow.SaveChangesAsync(ct);
            return existing.Id;
        });
}

internal sealed class DeleteBudgetHandler(IBudgetRepository budgets, IUnitOfWork uow)
    : ICommandHandler<DeleteBudgetCommand, BudgetId>
{
    public async Task<Result<BudgetId>> HandleAsync(DeleteBudgetCommand c, CancellationToken ct = default)
    {
        if (await budgets.GetAsync(c.Id, ct) is not { } budget)
            return Error.NotFound("El presupuesto no existe.");
        budgets.Remove(budget);
        await uow.SaveChangesAsync(ct);
        return c.Id;
    }
}
