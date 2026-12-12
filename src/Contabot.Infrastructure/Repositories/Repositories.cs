using Contabot.Domain.Accounts;
using Contabot.Domain.Categories;
using Contabot.Domain.Currencies;
using Contabot.Domain.Institutions;
using Contabot.Domain.Receipts;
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

    public void Add(Account account) => db.Accounts.Add(account);
}

internal sealed class CategoryRepository(ContabotDbContext db) : ICategoryRepository
{
    public Task<Category?> GetAsync(CategoryId id, CancellationToken ct = default) =>
        db.Categories.FirstOrDefaultAsync(c => c.Id == id, ct);

    public Task<bool> ExistsAsync(string name, CancellationToken ct = default) =>
        db.Categories.AnyAsync(c => c.Name == name, ct);

    public void Add(Category category) => db.Categories.Add(category);
}

internal sealed class TransactionRepository(ContabotDbContext db) : ITransactionRepository
{
    public Task<Transaction?> GetAsync(TransactionId id, CancellationToken ct = default) =>
        db.Transactions.FirstOrDefaultAsync(t => t.Id == id, ct);

    public void Add(Transaction transaction) => db.Transactions.Add(transaction);
    public void Remove(Transaction transaction) => db.Transactions.Remove(transaction);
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
