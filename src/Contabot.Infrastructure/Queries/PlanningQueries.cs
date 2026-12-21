using Contabot.Application.Queries;
using Contabot.Domain.Accounts;
using Contabot.Domain.SharedKernel;
using Contabot.Domain.Transactions;
using Contabot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Contabot.Infrastructure.Queries;

internal sealed class RecurringQueries(ContabotDbContext db) : IRecurringQueries
{
    public async Task<IReadOnlyList<RecurringDto>> ListAsync(CancellationToken ct = default) =>
        await (
            from r in db.RecurringTransactions.AsNoTracking()
            join s in db.Accounts on r.SourceAccountId equals s.Id
            join d in db.Accounts on r.DestinationAccountId equals d.Id
            join c in db.Categories on r.CategoryId equals c.Id into cats
            from c in cats.DefaultIfEmpty()
            orderby r.IsActive descending, r.NextDue, r.Description
            select new RecurringDto(r.Id, r.Description, r.Amount.Amount, r.Amount.Currency.Code, r.Type,
                r.SourceAccountId, s.Name, r.DestinationAccountId, d.Name,
                r.CategoryId, c != null ? c.Name : null,
                r.Frequency, r.NextDue, r.EndDate, r.IsActive, r.LastError, r.Anchor))
            .ToListAsync(ct);
}

internal sealed class BudgetQueries(ContabotDbContext db) : IBudgetQueries
{
    public async Task<BudgetOverview> GetAsync(DateOnly month, string currency, CancellationToken ct = default)
    {
        var cur = Currency.Of(currency);
        var from = new DateOnly(month.Year, month.Month, 1);
        var to = from.AddMonths(1).AddDays(-1);

        var categories = await db.Categories.AsNoTracking().OrderBy(c => c.Name).ToListAsync(ct);
        var limits = await db.Budgets.AsNoTracking().Where(b => b.Limit.Currency == cur).ToListAsync(ct);
        var spent = await db.Transactions.AsNoTracking()
            .Where(t => t.Type == TransactionType.Expense && t.Amount.Currency == cur
                        && t.CategoryId != null && t.Date >= from && t.Date <= to)
            .GroupBy(t => t.CategoryId!.Value)
            .Select(g => new { Id = g.Key, Total = g.Sum(t => t.Amount.Amount) })
            .ToDictionaryAsync(x => x.Id, x => x.Total, ct);

        var history = await SpentBeforeAsync(limits, cur, from, ct);

        var budgets = new List<BudgetLine>();
        var unbudgeted = new List<BudgetLine>();
        foreach (var c in categories)
        {
            var used = spent.GetValueOrDefault(c.Id);
            var budget = limits.FirstOrDefault(b => b.CategoryId == c.Id);
            if (budget is not null)
                budgets.Add(new BudgetLine(budget.Id, c.Id, c.Name, c.Color, budget.LimitFor(from), used,
                    CarryFor(budget, from, history), budget.Rollover, budget.HasMonthLimit(from)));
            else if (used > 0)
                unbudgeted.Add(new BudgetLine(null, c.Id, c.Name, c.Color, 0m, used));
        }

        return new BudgetOverview(cur.Code, from,
            budgets.OrderByDescending(b => b.Limit == 0 ? 0 : b.Spent / b.Limit).ToList(),
            unbudgeted.OrderByDescending(b => b.Spent).ToList());
    }

    /// <summary>Gasto mensual, desde que existen los presupuestos con arrastre hasta el mes anterior al pedido.</summary>
    private async Task<Dictionary<(Guid Category, DateOnly Month), decimal>> SpentBeforeAsync(
        IReadOnlyList<Contabot.Domain.Budgets.Budget> budgets, Currency cur, DateOnly month, CancellationToken ct)
    {
        var rolling = budgets.Where(b => b.Rollover && b.StartMonth < month).ToList();
        if (rolling.Count == 0) return [];

        var since = rolling.Min(b => b.StartMonth);
        var categoryIds = rolling.Select(b => b.CategoryId).ToList();
        var rows = await db.Transactions.AsNoTracking()
            .Where(t => t.Type == TransactionType.Expense && t.Amount.Currency == cur && t.CategoryId != null
                        && categoryIds.Contains(t.CategoryId.Value) && t.Date >= since && t.Date < month)
            .GroupBy(t => new { Category = t.CategoryId!.Value, t.Date.Year, t.Date.Month })
            .Select(g => new { g.Key.Category, g.Key.Year, g.Key.Month, Total = g.Sum(t => t.Amount.Amount) })
            .ToListAsync(ct);
        return rows.ToDictionary(r => (r.Category.Value, new DateOnly(r.Year, r.Month, 1)), r => r.Total);
    }

    /// <summary>Suma de (límite − gasto) de cada mes desde que empezó el presupuesto hasta el anterior al pedido.</summary>
    private static decimal CarryFor(Contabot.Domain.Budgets.Budget budget, DateOnly month,
        Dictionary<(Guid Category, DateOnly Month), decimal> history)
    {
        if (!budget.Rollover || budget.StartMonth >= month) return 0m;
        var carry = 0m;
        var cursor = budget.StartMonth;
        for (var i = 0; cursor < month && i < 600; i++, cursor = cursor.AddMonths(1))
            carry += budget.LimitFor(cursor) - history.GetValueOrDefault((budget.CategoryId.Value, cursor));
        return carry;
    }

    public async Task<IReadOnlyList<string>> CurrenciesAsync(CancellationToken ct = default) =>
        (await db.Accounts.AsNoTracking()
            .Where(a => a.Kind != AccountKind.Expense && a.Kind != AccountKind.Revenue && a.IsActive)
            .Select(a => a.Currency).Distinct().ToListAsync(ct))
        .Select(c => c.Code).Order().ToList();
}

internal sealed class CategoryQueries(ContabotDbContext db) : ICategoryQueries
{
    public async Task<IReadOnlyList<CategoryUsageDto>> ListWithUsageAsync(CancellationToken ct = default) =>
        await db.Categories.AsNoTracking().OrderBy(c => c.Name)
            .Select(c => new CategoryUsageDto(c.Id, c.Name, c.Color,
                db.Transactions.Count(t => t.CategoryId == c.Id),
                db.Budgets.Count(b => b.CategoryId == c.Id),
                db.CategoryRules.Count(r => r.CategoryId == c.Id)))
            .ToListAsync(ct);
}

internal sealed class CategoryRuleQueries(ContabotDbContext db) : ICategoryRuleQueries
{
    public async Task<IReadOnlyList<RuleDto>> ListAsync(CancellationToken ct = default) =>
        await (from r in db.CategoryRules.AsNoTracking()
               join c in db.Categories on r.CategoryId equals c.Id
               orderby c.Name, r.Pattern
               select new RuleDto(r.Id, r.Pattern, c.Id, c.Name)).ToListAsync(ct);
}

internal sealed class YearPlanQueries(ContabotDbContext db) : IYearPlanQueries
{
    public async Task<Contabot.Application.Planning.YearPlan> GetAsync(int year, string currency, CancellationToken ct = default)
    {
        var cur = Currency.Of(currency);
        var from = new DateOnly(year, 1, 1);
        var to = new DateOnly(year, 12, 31);

        var categories = (await db.Categories.AsNoTracking().ToListAsync(ct))
            .Select(c => new Contabot.Application.Planning.PlanCategory(c.Id, c.Name, c.Color)).ToList();
        var budgets = (await db.Budgets.AsNoTracking().Where(b => b.Limit.Currency == cur).ToListAsync(ct))
            .Select(b => new Contabot.Application.Planning.PlanBudget(b.CategoryId, b.LimitFor)).ToList();
        var recurring = (await db.RecurringTransactions.AsNoTracking()
                .Where(r => r.IsActive && r.Amount.Currency == cur && r.Type != TransactionType.Transfer).ToListAsync(ct))
            .Select(r => new Contabot.Application.Planning.PlanRecurring(r.Type, r.Amount.Amount, r.CategoryId, r.Frequency, r.Anchor, r.EndDate))
            .ToList();

        var income = await db.Transactions.AsNoTracking()
            .Where(t => t.Type == TransactionType.Income && t.Amount.Currency == cur && t.Date >= from && t.Date <= to)
            .GroupBy(t => t.Date.Month)
            .Select(g => new { Month = g.Key, Total = g.Sum(t => t.Amount.Amount) })
            .ToDictionaryAsync(x => x.Month, x => x.Total, ct);
        var expenses = await db.Transactions.AsNoTracking()
            .Where(t => t.Type == TransactionType.Expense && t.Amount.Currency == cur && t.Date >= from && t.Date <= to)
            .GroupBy(t => new { t.CategoryId, t.Date.Month })
            .Select(g => new { g.Key.CategoryId, g.Key.Month, Total = g.Sum(t => t.Amount.Amount) })
            .ToListAsync(ct);

        return Contabot.Application.Planning.YearPlanCalculator.Build(year, cur.Code, categories, budgets, recurring, income,
            expenses.ToDictionary(e => (e.CategoryId, e.Month), e => e.Total));
    }
}
