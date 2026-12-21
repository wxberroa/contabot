using Contabot.Application.Queries;
using Contabot.Domain.Accounts;
using Contabot.Domain.SharedKernel;
using Contabot.Domain.Transactions;
using Contabot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Contabot.Infrastructure.Queries;

/// <summary>
/// Lado de lectura: proyecciones directas a DTO, sin pasar por los agregados.
/// El saldo reutiliza <see cref="BalanceCalculator"/> para que la regla viva solo en el dominio.
/// </summary>
internal sealed class FinanceQueries(ContabotDbContext db, Contabot.Application.Users.IUserDirectory? users = null) : IFinanceQueries
{
    public async Task<IReadOnlyList<AccountDto>> GetOwnAccountsAsync(CancellationToken ct = default)
    {
        var accounts = await db.Accounts.AsNoTracking()
            .Where(a => a.Kind != AccountKind.Expense && a.Kind != AccountKind.Revenue)
            .OrderBy(a => a.Kind).ThenBy(a => a.Name)
            .ToListAsync(ct);

        var inflows = await db.Transactions.AsNoTracking()
            .GroupBy(t => t.DestinationAccountId)
            .Select(g => new { Id = g.Key, Total = g.Sum(t => t.DestinationAmount ?? t.Amount.Amount) }) // entra lo que recibe el destino
            .ToDictionaryAsync(x => x.Id, x => x.Total, ct);
        var outflows = await db.Transactions.AsNoTracking()
            .GroupBy(t => t.SourceAccountId)
            .Select(g => new { Id = g.Key, Total = g.Sum(t => t.Amount.Amount) })
            .ToDictionaryAsync(x => x.Id, x => x.Total, ct);

        var names = await db.Institutions.AsNoTracking().ToDictionaryAsync(i => i.Id, i => i.Name, ct);
        // Sin directorio de usuarios (contextos sin Identity) no se resuelven nombres.
        var holders = users is not null && accounts.Any(a => a.HolderId is not null)
            ? (await users.ListAsync(ct)).ToDictionary(u => u.Id, u => u.DisplayName)
            : [];

        return accounts.Select(a =>
        {
            var inflow = Money.Of(inflows.GetValueOrDefault(a.Id), a.Currency);
            var outflow = Money.Of(outflows.GetValueOrDefault(a.Id), a.Currency);
            var balance = BalanceCalculator.SignedBalance(a, inflow, outflow);
            var available = a.Kind == AccountKind.CreditCard ? BalanceCalculator.AvailableCredit(a, inflow, outflow) : null;

            return new AccountDto(a.Id, a.Name, a.Kind, a.Group, a.Currency.Code, balance.Amount, a.IsActive,
                a.CreditCardTerms?.CreditLimit.Amount, available?.Amount,
                a.CreditCardTerms?.StatementDay, a.CreditCardTerms?.GraceDays,
                a.LoanTerms?.MonthlyPayment.Amount, a.LoanTerms?.TermMonths,
                a.CreditCardTerms?.AnnualRate ?? a.LoanTerms?.AnnualRate,
                a.InstitutionId, a.InstitutionId is { } inst ? names.GetValueOrDefault(inst) : null,
                a.OpeningDate, a.Group == AccountGroup.Liability ? -a.OpeningBalance.Amount : a.OpeningBalance.Amount,
                a.AccountNumber, a.LoanTerms?.OriginalPrincipal, a.LoanTerms?.StartDate, a.LoanTerms?.PaymentDay,
                a.HolderId, a.HolderId is { } h ? holders.GetValueOrDefault(h) : null);
        }).ToList();
    }

    public async Task<IReadOnlyList<CategoryDto>> GetCategoriesAsync(CancellationToken ct = default) =>
        await db.Categories.AsNoTracking().OrderBy(c => c.Name)
            .Select(c => new CategoryDto(c.Id, c.Name, c.Color)).ToListAsync(ct);

    public async Task<IReadOnlyList<CardStatementDto>> GetCardStatementsAsync(DateOnly today, CancellationToken ct = default)
    {
        var cards = await db.Accounts.AsNoTracking()
            .Where(a => a.Kind == AccountKind.CreditCard && a.IsActive && a.CreditCardTerms != null)
            .OrderBy(a => a.Name).ToListAsync(ct);

        var result = new List<CardStatementDto>();
        foreach (var card in cards)
        {
            var terms = card.CreditCardTerms!;
            var statement = CardCycle.LastStatement(terms.StatementDay, today);
            var due = CardStatement.DueDate(statement, terms.GraceDays);

            // Deuda al cierre del corte: saldo inicial (negativo en una deuda) + entradas - salidas hasta ese día.
            var inflow = await SumAsync(t => t.DestinationAccountId == card.Id && t.Date <= statement, t => t.DestinationAmount ?? t.Amount.Amount, ct);
            var outflow = await SumAsync(t => t.SourceAccountId == card.Id && t.Date <= statement, t => t.Amount.Amount, ct);
            var debt = -BalanceCalculator.SignedBalance(card, Money.Of(inflow, card.Currency), Money.Of(outflow, card.Currency)).Amount;

            var paid = await SumAsync(t => t.DestinationAccountId == card.Id && t.Date > statement && t.Date <= today, t => t.DestinationAmount ?? t.Amount.Amount, ct);
            var toPay = CardStatement.ToPay(debt, paid);
            result.Add(new CardStatementDto(card.Id, card.Name, card.Currency.Code, statement, due,
                Math.Max(0m, debt), paid, toPay, CardStatement.IsOverdue(toPay, due, today)));
        }
        return result;
    }

    private async Task<decimal> SumAsync(System.Linq.Expressions.Expression<Func<Transaction, bool>> where,
        System.Linq.Expressions.Expression<Func<Transaction, decimal>> amount, CancellationToken ct) =>
        (await db.Transactions.AsNoTracking().Where(where).Select(amount).ToListAsync(ct)).Sum();

    public async Task<IReadOnlyList<TransactionDto>> GetTransactionsAsync(TransactionFilter f, CancellationToken ct = default)
    {
        var q = f.Trashed
            ? db.Transactions.IgnoreQueryFilters().AsNoTracking().Where(t => t.DeletedAt != null)
            : db.Transactions.AsNoTracking();
        if (f.Id is { } id) q = q.Where(t => t.Id == id);
        if (f.From is { } from) q = q.Where(t => t.Date >= from);
        if (f.To is { } to) q = q.Where(t => t.Date <= to);
        if (f.AccountId is { } acc) q = q.Where(t => t.SourceAccountId == acc || t.DestinationAccountId == acc);
        if (f.CategoryId is { } cat) q = q.Where(t => t.CategoryId == cat);
        if (!string.IsNullOrWhiteSpace(f.Currency))
        {
            var currency = Currency.Of(f.Currency);
            q = q.Where(t => t.Amount.Currency == currency);
        }
        if (!string.IsNullOrWhiteSpace(f.Search))
        {
            var term = f.Search.Trim().ToLower();
            q = q.Where(t => t.Description.ToLower().Contains(term));
        }

        return await (
                from t in q
                join s in db.Accounts on t.SourceAccountId equals s.Id
                join d in db.Accounts on t.DestinationAccountId equals d.Id
                join c in db.Categories on t.CategoryId equals c.Id into cats
                from c in cats.DefaultIfEmpty()
                orderby t.Date descending, t.Id descending
                select new TransactionDto(t.Id, t.Date, t.Description, t.Amount.Amount, t.Amount.Currency.Code,
                    t.Type, s.Id, s.Name, d.Id, d.Name, t.CategoryId, c != null ? c.Name : null,
                    db.Receipts.Count(r => r.TransactionId == t.Id),
                    t.DestinationAmount, t.DestinationAmount != null ? d.Currency.Code : null, t.DeletedAt))
            .Skip(Math.Max(f.Skip, 0))
            .Take(Math.Clamp(f.Take, 1, 1000))
            .ToListAsync(ct);
    }

    public async Task<DashboardSummary> GetDashboardAsync(DateOnly month, string? currency = null, CancellationToken ct = default)
    {
        var first = new DateOnly(month.Year, month.Month, 1);
        var last = first.AddMonths(1).AddDays(-1);

        var own = await GetOwnAccountsAsync(ct);
        var active = own.Where(a => a.IsActive).ToList();

        // Sin tipos de cambio no se pueden sumar divisas: el resumen se calcula en una sola moneda.
        var defaultCode = (await db.Currencies.AsNoTracking().Where(c => c.IsDefault).Select(c => c.Id).ToListAsync(ct))
            .Select(c => c.Code).FirstOrDefault() ?? Currency.Eur.Code;
        // La más usada primero; a igualdad de cuentas, la predeterminada.
        var inUse = active.GroupBy(a => a.Currency)
            .OrderByDescending(g => g.Count()).ThenBy(g => g.Key != defaultCode).ThenBy(g => g.Key)
            .Select(g => g.Key).ToList();
        var primary = currency?.Trim().ToUpperInvariant() ?? inUse.FirstOrDefault() ?? defaultCode;
        var main = active.Where(a => a.Currency == primary).ToList();
        var assets = main.Where(a => a.Group == AccountGroup.Asset).Sum(a => a.SignedBalance);
        var liabilities = main.Where(a => a.Group == AccountGroup.Liability).ToList();
        var debts = liabilities.Sum(a => a.SignedBalance); // negativo
        var primaryCurrency = Currency.Of(primary);

        var rows = await db.Transactions.AsNoTracking()
            .Where(t => t.Date >= first && t.Date <= last && t.Type != TransactionType.Transfer
                && t.Amount.Currency == primaryCurrency)
            .GroupBy(t => new { t.Type, t.CategoryId })
            .Select(g => new { g.Key.Type, g.Key.CategoryId, Total = g.Sum(t => t.Amount.Amount) })
            .ToListAsync(ct);

        var income = rows.Where(r => r.Type == TransactionType.Income).Sum(r => r.Total);
        var expenses = rows.Where(r => r.Type == TransactionType.Expense).Sum(r => r.Total);

        var categories = await db.Categories.AsNoTracking().ToDictionaryAsync(c => c.Id, ct);
        var byCategory = rows.Where(r => r.Type == TransactionType.Expense)
            .Select(r =>
            {
                var cat = r.CategoryId is { } id && categories.TryGetValue(id, out var c) ? c : null;
                return new CategorySpending(cat?.Name ?? Contabot.Application.Abstractions.Tr.T("Sin categoría"), cat?.Color, r.Total);
            })
            .GroupBy(x => x.Category)
            .Select(g => new CategorySpending(g.Key, g.First().Color, g.Sum(x => x.Amount)))
            .OrderByDescending(x => x.Amount)
            .ToList();

        return new DashboardSummary(primary, assets, debts, assets + debts, income, expenses, byCategory, liabilities, inUse.Order().ToList());
    }
}
