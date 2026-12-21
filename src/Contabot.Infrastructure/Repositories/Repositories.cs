using Contabot.Domain.Accounts;
using Contabot.Domain.Budgets;
using Contabot.Domain.Goals;
using Contabot.Domain.Categories;
using Contabot.Domain.Currencies;
using Contabot.Domain.Institutions;
using Contabot.Domain.Receipts;
using Contabot.Domain.Recurring;
using Contabot.Domain.SharedKernel;
using Contabot.Domain.Transactions;
using Contabot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Contabot.Infrastructure.Repositories;

internal sealed class AccountRepository(ContabotDbContext db) : IAccountRepository
{
    public Task<Account?> GetAsync(AccountId id, CancellationToken ct = default) =>
        db.Accounts.FirstOrDefaultAsync(a => a.Id == id, ct);

    public async Task<Account?> FindAsync(string name, AccountKind kind, CancellationToken ct = default) =>
        // Primero lo ya rastreado: permite reutilizar un comercio creado en esta misma operación.
        db.Accounts.Local.FirstOrDefault(a => a.Kind == kind && a.Name == name)
        ?? await db.Accounts.FirstOrDefaultAsync(a => a.Kind == kind && a.Name == name, ct);

    public async Task<Account?> FindOwnByNameAsync(string name, CancellationToken ct = default)
    {
        var clean = (name ?? string.Empty).Trim();
        var lower = clean.ToLower();
        bool IsOwn(Account a) => a.Kind != AccountKind.Expense && a.Kind != AccountKind.Revenue;
        return db.Accounts.Local.FirstOrDefault(a => IsOwn(a) && string.Equals(a.Name, clean, StringComparison.OrdinalIgnoreCase))
            ?? await db.Accounts.FirstOrDefaultAsync(
                a => a.Kind != AccountKind.Expense && a.Kind != AccountKind.Revenue && a.Name.ToLower() == lower, ct);
    }

    public async Task<IReadOnlyList<Account>> FindOwnByLastDigitsAsync(string digits, CancellationToken ct = default)
    {
        // Pocas cuentas propias con número: se compara en memoria para ignorar espacios y guiones («ES12 3456 …»).
        var own = await db.Accounts
            .Where(a => a.IsActive && a.Kind != AccountKind.Expense && a.Kind != AccountKind.Revenue && a.AccountNumber != null)
            .ToListAsync(ct);
        return own.Where(a => new string(a.AccountNumber!.Where(char.IsAsciiLetterOrDigit).ToArray())
            .EndsWith(digits, StringComparison.OrdinalIgnoreCase)).ToList();
    }

    public void Add(Account account) => db.Accounts.Add(account);
}

internal sealed class CategoryRepository(ContabotDbContext db) : ICategoryRepository
{
    public Task<Category?> GetAsync(CategoryId id, CancellationToken ct = default) =>
        db.Categories.FirstOrDefaultAsync(c => c.Id == id, ct);

    public Task<bool> ExistsAsync(string name, CancellationToken ct = default) =>
        db.Categories.AnyAsync(c => c.Name == name, ct);

    public async Task<Category?> FindByNameAsync(string name, CancellationToken ct = default)
    {
        var clean = (name ?? string.Empty).Trim();
        var lower = clean.ToLower();
        return db.Categories.Local.FirstOrDefault(c => string.Equals(c.Name, clean, StringComparison.OrdinalIgnoreCase))
            ?? await db.Categories.FirstOrDefaultAsync(c => c.Name.ToLower() == lower, ct);
    }

    public Task<bool> AnyAsync(CancellationToken ct = default) => db.Categories.AnyAsync(ct);

    public void Add(Category category) => db.Categories.Add(category);

    public void Remove(Category category) => db.Categories.Remove(category);
}

internal sealed class TransactionRepository(ContabotDbContext db) : ITransactionRepository
{
    public Task<Transaction?> GetAsync(TransactionId id, CancellationToken ct = default) =>
        db.Transactions.FirstOrDefaultAsync(t => t.Id == id, ct);

    public async Task<IReadOnlyList<Transaction>> ListTrashedAsync(IReadOnlyCollection<TransactionId>? ids = null, CancellationToken ct = default)
    {
        var q = db.Transactions.IgnoreQueryFilters().Where(t => t.DeletedAt != null);
        if (ids is not null) q = q.Where(t => ids.Contains(t.Id));
        return await q.ToListAsync(ct);
    }

    public async Task<IReadOnlyList<Transaction>> ListTrashedBeforeAsync(DateTimeOffset cutoff, CancellationToken ct = default) =>
        await db.Transactions.IgnoreQueryFilters().Where(t => t.DeletedAt != null && t.DeletedAt < cutoff).ToListAsync(ct);

    public async Task<IReadOnlyList<Transaction>> ListAsync(IReadOnlyCollection<TransactionId> ids, CancellationToken ct = default) =>
        ids.Count == 0 ? [] : await db.Transactions.Where(t => ids.Contains(t.Id)).ToListAsync(ct);

    public async Task<IReadOnlyList<Transaction>> ListByRecurringAsync(Guid recurringId, CancellationToken ct = default) =>
        await db.Transactions.Where(t => t.RecurringId == recurringId).OrderBy(t => t.Date).ToListAsync(ct);

    public async Task<IReadOnlyList<TransactionKey>> ListKeysAsync(DateOnly from, DateOnly to, CancellationToken ct = default) =>
        await db.Transactions.AsNoTracking().Where(t => t.Date >= from && t.Date <= to)
            .Select(t => new TransactionKey(t.Date, t.Amount.Amount, t.SourceAccountId, t.DestinationAccountId, t.Description))
            .ToListAsync(ct);

    public async Task<CategoryId?> MostUsedCategoryAsync(string description, CancellationToken ct = default)
    {
        var lower = (description ?? string.Empty).Trim().ToLower();
        if (lower.Length == 0) return null;
        var top = await db.Transactions.AsNoTracking()
            .Where(t => t.CategoryId != null && t.Type != TransactionType.Transfer && t.Description.ToLower() == lower)
            .GroupBy(t => t.CategoryId!.Value)
            .Select(g => new { Id = g.Key, Count = g.Count() })
            .OrderByDescending(x => x.Count).Take(2).ToListAsync(ct);
        if (top.Count == 0 || top[0].Count < 2) return null;
        return top.Count == 1 || top[0].Count >= top[1].Count * 2 ? top[0].Id : null;
    }

    public async Task<IReadOnlyList<Transaction>> ListUncategorizedAsync(int take, CancellationToken ct = default) =>
        await db.Transactions.Where(t => t.CategoryId == null && t.Type != TransactionType.Transfer)
            .OrderByDescending(t => t.Date).ThenByDescending(t => t.Id).Take(take).ToListAsync(ct);

    public void Add(Transaction transaction) => db.Transactions.Add(transaction);
    public void Remove(Transaction transaction) => db.Transactions.Remove(transaction);

    public async Task<DateOnly?> EarliestDateAsync(AccountId accountId, CancellationToken ct = default)
    {
        var dates = db.Transactions.AsNoTracking().Where(t => t.SourceAccountId == accountId || t.DestinationAccountId == accountId);
        return await dates.AnyAsync(ct) ? await dates.MinAsync(t => t.Date, ct) : null;
    }
}

internal sealed class CurrencyRepository(ContabotDbContext db) : ICurrencyRepository
{
    public Task<CurrencyDefinition?> GetAsync(Currency code, CancellationToken ct = default) =>
        db.Currencies.FirstOrDefaultAsync(c => c.Id == code, ct);

    public Task<CurrencyDefinition?> GetDefaultAsync(CancellationToken ct = default) =>
        db.Currencies.FirstOrDefaultAsync(c => c.IsDefault, ct);

    public Task<bool> IsInUseAsync(Currency code, CancellationToken ct = default) =>
        db.Accounts.AnyAsync(a => a.Currency == code, ct);

    public void Add(CurrencyDefinition currency) => db.Currencies.Add(currency);
}

internal sealed class ReceiptRepository(ContabotDbContext db) : IReceiptRepository
{
    public Task<Receipt?> GetAsync(ReceiptId id, CancellationToken ct = default) =>
        db.Receipts.FirstOrDefaultAsync(r => r.Id == id, ct);

    public Task<int> CountForAsync(TransactionId transactionId, CancellationToken ct = default) =>
        db.Receipts.CountAsync(r => r.TransactionId == transactionId, ct);

    public void Add(Receipt receipt) => db.Receipts.Add(receipt);
    public void Remove(Receipt receipt) => db.Receipts.Remove(receipt);
}

internal sealed class FinancialInstitutionRepository(ContabotDbContext db) : IFinancialInstitutionRepository
{
    public Task<FinancialInstitution?> GetAsync(FinancialInstitutionId id, CancellationToken ct = default) =>
        db.Institutions.FirstOrDefaultAsync(i => i.Id == id, ct);

    public async Task<FinancialInstitution?> FindByNameAsync(string name, CancellationToken ct = default)
    {
        var clean = (name ?? string.Empty).Trim();
        var lower = clean.ToLower();
        // Primero lo ya rastreado: una entidad creada en esta misma operación también cuenta.
        return db.Institutions.Local.FirstOrDefault(i => string.Equals(i.Name, clean, StringComparison.OrdinalIgnoreCase))
            ?? await db.Institutions.FirstOrDefaultAsync(i => i.Name.ToLower() == lower, ct);
    }

    public Task<bool> IsInUseAsync(FinancialInstitutionId id, CancellationToken ct = default) =>
        db.Accounts.AnyAsync(a => a.InstitutionId == id, ct);

    public void Add(FinancialInstitution institution) => db.Institutions.Add(institution);
    public void Remove(FinancialInstitution institution) => db.Institutions.Remove(institution);
}

internal sealed class RecurringTransactionRepository(ContabotDbContext db) : IRecurringTransactionRepository
{
    public Task<RecurringTransaction?> GetAsync(RecurringTransactionId id, CancellationToken ct = default) =>
        db.RecurringTransactions.FirstOrDefaultAsync(r => r.Id == id, ct);

    public async Task<IReadOnlyList<RecurringTransaction>> ListDueAsync(DateOnly today, CancellationToken ct = default) =>
        await db.RecurringTransactions.Where(r => r.IsActive && r.NextDue <= today).OrderBy(r => r.NextDue).ToListAsync(ct);

    public void Add(RecurringTransaction item) => db.RecurringTransactions.Add(item);
    public void Remove(RecurringTransaction item) => db.RecurringTransactions.Remove(item);
}

internal sealed class GoalRepository(ContabotDbContext db) : IGoalRepository
{
    public Task<Goal?> GetAsync(GoalId id, CancellationToken ct = default) => db.Goals.FirstOrDefaultAsync(g => g.Id == id, ct);

    public Task<Goal?> FindByNameAsync(string name, CancellationToken ct = default)
    {
        var key = name.Trim().ToLower();
        return db.Goals.FirstOrDefaultAsync(g => g.Name.ToLower() == key, ct);
    }

    public void Add(Goal goal) => db.Goals.Add(goal);
    public void Remove(Goal goal) => db.Goals.Remove(goal);
}

internal sealed class BudgetRepository(ContabotDbContext db) : IBudgetRepository
{
    public Task<Budget?> GetAsync(BudgetId id, CancellationToken ct = default) =>
        db.Budgets.FirstOrDefaultAsync(b => b.Id == id, ct);

    public Task<Budget?> FindAsync(CategoryId categoryId, Currency currency, CancellationToken ct = default) =>
        db.Budgets.FirstOrDefaultAsync(b => b.CategoryId == categoryId && b.Limit.Currency == currency, ct);

    public async Task<IReadOnlyList<Budget>> ListAsync(Currency currency, CancellationToken ct = default) =>
        await db.Budgets.Where(b => b.Limit.Currency == currency).ToListAsync(ct);

    public void Add(Budget budget) => db.Budgets.Add(budget);
    public void Remove(Budget budget) => db.Budgets.Remove(budget);
}

internal sealed class CategoryRuleRepository(ContabotDbContext db) : ICategoryRuleRepository
{
    public Task<CategoryRule?> GetAsync(CategoryRuleId id, CancellationToken ct = default) =>
        db.CategoryRules.FirstOrDefaultAsync(r => r.Id == id, ct);

    public Task<CategoryRule?> FindByPatternAsync(string normalizedPattern, CancellationToken ct = default) =>
        db.CategoryRules.FirstOrDefaultAsync(r => r.Pattern == normalizedPattern, ct);

    public async Task<IReadOnlyList<CategoryRule>> ListAsync(CancellationToken ct = default) =>
        await db.CategoryRules.AsNoTracking().OrderBy(r => r.Pattern).ToListAsync(ct);

    public void Add(CategoryRule rule) => db.CategoryRules.Add(rule);
    public void Remove(CategoryRule rule) => db.CategoryRules.Remove(rule);
}
