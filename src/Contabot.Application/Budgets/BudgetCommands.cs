using Contabot.Application.Abstractions;
using Contabot.Domain;
using Contabot.Domain.Budgets;
using Contabot.Domain.Categories;
using Contabot.Domain.SharedKernel;

namespace Contabot.Application.Budgets;

/// <summary>
/// Fija el límite mensual de una categoría en una moneda: lo crea o lo cambia si ya existía. Con <paramref name="OnlyMonth"/> el
/// límite vale solo para ese mes (si el presupuesto no existía, se crea con ese límite como habitual).
/// <paramref name="Rollover"/> null deja el arrastre como estaba (en uno nuevo, desactivado).
/// </summary>
public sealed record SetBudgetCommand(CategoryId CategoryId, decimal Limit, string Currency, bool? Rollover = null, DateOnly? OnlyMonth = null);
public sealed record DeleteBudgetCommand(BudgetId Id);
/// <summary>Quita el límite propio de un mes: vuelve a valer el habitual.</summary>
public sealed record ClearBudgetMonthCommand(BudgetId Id, DateOnly Month);
/// <summary>Deja los límites del mes de destino iguales a los del de origen (en esa moneda). Devuelve cuántos presupuestos cambió.</summary>
public sealed record CopyBudgetMonthCommand(string Currency, DateOnly From, DateOnly To);

internal sealed class SetBudgetHandler(IBudgetRepository budgets, ICategoryRepository categories, IUnitOfWork uow, TimeProvider clock)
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
                var today = clock.GetLocalNow();
                existing = Budget.Create(c.CategoryId, limit, new DateOnly(today.Year, today.Month, 1), c.Rollover ?? false);
                budgets.Add(existing);
            }
            else
            {
                if (c.OnlyMonth is { } month) existing.SetMonthLimit(month, c.Limit);
                else existing.ChangeLimit(limit);
                if (c.Rollover is { } rollover) existing.SetRollover(rollover);
            }

            await uow.SaveChangesAsync(ct);
            return existing.Id;
        });
}

internal sealed class ClearBudgetMonthHandler(IBudgetRepository budgets, IUnitOfWork uow)
    : ICommandHandler<ClearBudgetMonthCommand, BudgetId>
{
    public async Task<Result<BudgetId>> HandleAsync(ClearBudgetMonthCommand c, CancellationToken ct = default)
    {
        if (await budgets.GetAsync(c.Id, ct) is not { } budget)
            return Error.NotFound("El presupuesto no existe.");
        if (budget.ClearMonthLimit(c.Month)) await uow.SaveChangesAsync(ct);
        return c.Id;
    }
}

internal sealed class CopyBudgetMonthHandler(IBudgetRepository budgets, IUnitOfWork uow)
    : ICommandHandler<CopyBudgetMonthCommand, int>
{
    public Task<Result<int>> HandleAsync(CopyBudgetMonthCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<int>(async () =>
        {
            if (Budget.FirstOfMonth(c.From) == Budget.FirstOfMonth(c.To))
                return Error.Validation("Elige dos meses distintos.");

            var changed = 0;
            foreach (var budget in await budgets.ListAsync(Currency.Of(c.Currency), ct))
            {
                var wanted = budget.LimitFor(c.From);
                if (budget.LimitFor(c.To) == wanted) continue;
                if (wanted == budget.Limit.Amount) budget.ClearMonthLimit(c.To);
                else budget.SetMonthLimit(c.To, wanted);
                changed++;
            }

            if (changed > 0) await uow.SaveChangesAsync(ct);
            return changed;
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
