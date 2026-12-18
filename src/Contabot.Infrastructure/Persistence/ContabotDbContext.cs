using Contabot.Application.Abstractions;
using Contabot.Domain;
using Contabot.Domain.Accounts;
using Contabot.Domain.Budgets;
using Contabot.Domain.Goals;
using Contabot.Domain.Categories;
using Contabot.Domain.Currencies;
using Contabot.Domain.Institutions;
using Contabot.Domain.Notifications;
using Contabot.Domain.Receipts;
using Contabot.Domain.Recurring;
using Contabot.Domain.SharedKernel;
using Contabot.Domain.Transactions;
using Microsoft.EntityFrameworkCore;

namespace Contabot.Infrastructure.Persistence;

/// <summary>
/// DbContext + Unit of Work. Los eventos de dominio se publican DESPUÉS de confirmar los cambios,
/// de modo que un manejador nunca ve estado no persistido.
/// </summary>
public sealed class ContabotDbContext(
    DbContextOptions<ContabotDbContext> options,
    IDomainEventDispatcher? dispatcher = null) : DbContext(options), IUnitOfWork
{
    public DbSet<Account> Accounts => Set<Account>();
    public DbSet<Category> Categories => Set<Category>();
    public DbSet<Transaction> Transactions => Set<Transaction>();
    public DbSet<CurrencyDefinition> Currencies => Set<CurrencyDefinition>();
    public DbSet<Receipt> Receipts => Set<Receipt>();
    public DbSet<FinancialInstitution> Institutions => Set<FinancialInstitution>();
    public DbSet<RecurringTransaction> RecurringTransactions => Set<RecurringTransaction>();
    public DbSet<Budget> Budgets => Set<Budget>();
    public DbSet<Goal> Goals => Set<Goal>();
    public DbSet<CategoryRule> CategoryRules => Set<CategoryRule>();
    public DbSet<NotificationChannel> NotificationChannels => Set<NotificationChannel>();
    internal DbSet<AppSetting> Settings => Set<AppSetting>();

    protected override void OnModelCreating(ModelBuilder modelBuilder) =>
        modelBuilder.ApplyConfigurationsFromAssembly(typeof(ContabotDbContext).Assembly);

    protected override void ConfigureConventions(ModelConfigurationBuilder builder)
    {
        builder.Properties<AccountId>().HaveConversion<AccountIdConverter>();
        builder.Properties<CategoryId>().HaveConversion<CategoryIdConverter>();
        builder.Properties<TransactionId>().HaveConversion<TransactionIdConverter>();
        builder.Properties<ReceiptId>().HaveConversion<ReceiptIdConverter>();
        builder.Properties<FinancialInstitutionId>().HaveConversion<FinancialInstitutionIdConverter>();
        builder.Properties<RecurringTransactionId>().HaveConversion<RecurringTransactionIdConverter>();
        builder.Properties<NotificationChannelId>().HaveConversion<Contabot.Infrastructure.Notifications.NotificationChannelIdConverter>();
        builder.Properties<BudgetId>().HaveConversion<BudgetIdConverter>();
        builder.Properties<GoalId>().HaveConversion<GoalIdConverter>();
        builder.Properties<CategoryRuleId>().HaveConversion<CategoryRuleIdConverter>();
        builder.Properties<Currency>().HaveConversion<CurrencyConverter>().HaveMaxLength(3);
    }

    public override async Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        var roots = ChangeTracker.Entries<IHasDomainEvents>()
            .Select(e => e.Entity)
            .Where(e => e.DomainEvents.Count > 0)
            .ToList();
        var events = roots.SelectMany(r => r.DomainEvents).ToList();
        foreach (var root in roots) root.ClearDomainEvents();

        var written = await base.SaveChangesAsync(ct);

        if (dispatcher is not null && events.Count > 0)
            await dispatcher.DispatchAsync(events, ct);
        return written;
    }
}
