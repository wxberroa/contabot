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
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;

namespace Contabot.Infrastructure.Persistence.Configurations;

internal static class MoneyMapping
{
    /// <summary>Money se persiste como complex type: dos columnas con nombre explícito, sin tabla aparte.</summary>
    public static void MapMoney<T>(this EntityTypeBuilder<T> builder,
        System.Linq.Expressions.Expression<Func<T, Money?>> property, string amountColumn, string currencyColumn)
        where T : class =>
        builder.ComplexProperty(property, m =>
        {
            m.Property(p => p.Amount).HasColumnName(amountColumn).HasPrecision(18, 2);
            m.Property(p => p.Currency).HasColumnName(currencyColumn).HasMaxLength(3);
        });
}

internal sealed class AccountConfiguration : IEntityTypeConfiguration<Account>
{
    public void Configure(EntityTypeBuilder<Account> b)
    {
        b.ToTable("accounts");
        b.HasKey(x => x.Id);
        b.Property(x => x.Name).HasMaxLength(Account.MaxNameLength).IsRequired();
        b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.Currency).HasMaxLength(3);
        b.MapMoney(x => x.OpeningBalance, "opening_balance", "opening_balance_currency");
        b.Property(x => x.OpeningDate).HasColumnName("opening_date");
        b.Property(x => x.HolderId).HasColumnName("holder_id").HasMaxLength(Account.MaxHolderIdLength);
        b.Property(x => x.AccountNumber).HasColumnName("account_number").HasMaxLength(Account.MaxAccountNumberLength);
        b.Ignore(x => x.Group);
        b.Ignore(x => x.DomainEvents);
        b.HasIndex(x => new { x.Name, x.Kind }).IsUnique();
        // La entidad se referencia por Id; no se puede borrar una entidad con cuentas.
        b.HasOne<FinancialInstitution>().WithMany().HasForeignKey(x => x.InstitutionId).OnDelete(DeleteBehavior.Restrict);

        // Condiciones opcionales como complex types (EF Core 10): sin tabla aparte, columnas nulas si no aplican.
        b.ComplexProperty(x => x.CreditCardTerms, t =>
        {
            t.Property(p => p.StatementDay).HasColumnName("card_statement_day");
            t.Property(p => p.GraceDays).HasColumnName("card_grace_days");
            t.Property(p => p.AnnualRate).HasColumnName("card_annual_rate").HasPrecision(7, 4);
            t.ComplexProperty(p => p.CreditLimit, m =>
            {
                m.Property(p => p.Amount).HasColumnName("card_credit_limit").HasPrecision(18, 2);
                m.Property(p => p.Currency).HasColumnName("card_credit_limit_currency").HasMaxLength(3);
            });
        });

        b.ComplexProperty(x => x.LoanTerms, t =>
        {
            t.Property(p => p.TermMonths).HasColumnName("loan_term_months");
            t.Property(p => p.AnnualRate).HasColumnName("loan_annual_rate").HasPrecision(7, 4);
            t.Property(p => p.OriginalPrincipal).HasColumnName("loan_original_principal").HasPrecision(18, 2);
            t.Property(p => p.StartDate).HasColumnName("loan_start_date");
            t.Property(p => p.PaymentDay).HasColumnName("loan_payment_day");
            t.ComplexProperty(p => p.MonthlyPayment, m =>
            {
                m.Property(p => p.Amount).HasColumnName("loan_monthly_payment").HasPrecision(18, 2);
                m.Property(p => p.Currency).HasColumnName("loan_monthly_payment_currency").HasMaxLength(3);
            });
        });
    }
}

internal sealed class CategoryConfiguration : IEntityTypeConfiguration<Category>
{
    public void Configure(EntityTypeBuilder<Category> b)
    {
        b.ToTable("categories");
        b.HasKey(x => x.Id);
        b.Property(x => x.Name).HasMaxLength(80).IsRequired();
        b.Property(x => x.Color).HasMaxLength(9);
        b.Ignore(x => x.DomainEvents);
        b.HasIndex(x => x.Name).IsUnique();
    }
}

internal sealed class TransactionConfiguration : IEntityTypeConfiguration<Transaction>
{
    public void Configure(EntityTypeBuilder<Transaction> b)
    {
        b.ToTable("transactions");
        b.HasKey(x => x.Id);
        b.Property(x => x.Description).HasMaxLength(Transaction.MaxDescriptionLength);
        b.Property(x => x.Type).HasConversion<string>().HasMaxLength(10);
        b.MapMoney(x => x.Amount, "amount", "currency");
        b.Property(x => x.DestinationAmount).HasColumnName("destination_amount").HasPrecision(18, 2);
        b.Property(x => x.RecurringId).HasColumnName("recurring_id");
        b.Property(x => x.DeletedAt).HasColumnName("deleted_at");
        b.Ignore(x => x.DomainEvents);
        b.Ignore(x => x.IsTrashed);
        b.HasQueryFilter(x => x.DeletedAt == null); // la papelera queda fuera de cualquier consulta salvo la de su propia lista

        // Los agregados se referencian solo por Id: sin propiedades de navegación.
        b.HasOne<Account>().WithMany().HasForeignKey(x => x.SourceAccountId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Account>().WithMany().HasForeignKey(x => x.DestinationAccountId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Category>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.SetNull);

        b.HasIndex(x => x.Date);
        b.HasIndex(x => x.SourceAccountId);
        b.HasIndex(x => x.DestinationAccountId);
        b.HasIndex(x => x.GroupId);
        b.HasIndex(x => x.RecurringId);
        b.HasIndex(x => x.DeletedAt);
    }
}

internal sealed class CurrencyDefinitionConfiguration : IEntityTypeConfiguration<CurrencyDefinition>
{
    public void Configure(EntityTypeBuilder<CurrencyDefinition> b)
    {
        b.ToTable("currencies");
        b.HasKey(x => x.Id);
        b.Property(x => x.Id).HasColumnName("code").HasMaxLength(3).ValueGeneratedNever();
        b.Property(x => x.Name).HasMaxLength(80).IsRequired();
        b.Property(x => x.Symbol).HasMaxLength(10).IsRequired();
        b.Property(x => x.Country).HasMaxLength(80).IsRequired();
        b.Ignore(x => x.DomainEvents);
        b.HasIndex(x => x.IsEnabled);
        // A lo sumo una moneda predeterminada (índice único parcial).
        b.HasIndex(x => x.IsDefault).IsUnique().HasFilter("\"IsDefault\" = TRUE");
    }
}

internal sealed class ReceiptConfiguration : IEntityTypeConfiguration<Receipt>
{
    public void Configure(EntityTypeBuilder<Receipt> b)
    {
        b.ToTable("receipts");
        b.HasKey(x => x.Id);
        b.Property(x => x.FileName).HasMaxLength(120).IsRequired();
        b.Property(x => x.ContentType).HasMaxLength(40).IsRequired();
        b.Property(x => x.Content).HasColumnType("bytea").IsRequired();
        b.Ignore(x => x.DomainEvents);

        // Sin el movimiento no tiene sentido: al borrarlo se borran sus comprobantes (cascada en la base de datos).
        b.HasOne<Transaction>().WithMany().HasForeignKey(x => x.TransactionId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => x.TransactionId);
    }
}

internal sealed class FinancialInstitutionConfiguration : IEntityTypeConfiguration<FinancialInstitution>
{
    public void Configure(EntityTypeBuilder<FinancialInstitution> b)
    {
        b.ToTable("institutions");
        b.HasKey(x => x.Id);
        b.Property(x => x.Name).HasMaxLength(FinancialInstitution.MaxNameLength).IsRequired();
        b.Ignore(x => x.DomainEvents);
        b.HasIndex(x => x.Name).IsUnique();
    }
}

internal sealed class RecurringTransactionConfiguration : IEntityTypeConfiguration<RecurringTransaction>
{
    public void Configure(EntityTypeBuilder<RecurringTransaction> b)
    {
        b.ToTable("recurring_transactions");
        b.HasKey(x => x.Id);
        b.Property(x => x.Description).HasMaxLength(RecurringTransaction.MaxDescriptionLength).IsRequired();
        b.Property(x => x.Frequency).HasConversion<string>().HasMaxLength(10);
        b.Property(x => x.Type).HasConversion<string>().HasMaxLength(10);
        b.Property(x => x.LastError).HasMaxLength(400);
        b.MapMoney(x => x.Amount, "amount", "currency");
        b.Ignore(x => x.DomainEvents);

        b.HasOne<Account>().WithMany().HasForeignKey(x => x.SourceAccountId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Account>().WithMany().HasForeignKey(x => x.DestinationAccountId).OnDelete(DeleteBehavior.Restrict);
        b.HasOne<Category>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.SetNull);
        b.HasIndex(x => new { x.IsActive, x.NextDue });
    }
}

internal sealed class BudgetConfiguration : IEntityTypeConfiguration<Budget>
{
    public void Configure(EntityTypeBuilder<Budget> b)
    {
        b.ToTable("budgets");
        b.HasKey(x => x.Id);
        b.MapMoney(x => x.Limit, "limit_amount", "limit_currency");
        b.Property(x => x.Rollover).HasColumnName("rollover").HasDefaultValue(false);
        b.Property(x => x.StartMonth).HasColumnName("start_month");
        b.Ignore(x => x.DomainEvents);

        // Límites propios de ciertos meses: viven y mueren con el presupuesto.
        b.OwnsMany(x => x.MonthLimits, m =>
        {
            m.ToTable("budget_month_limits");
            m.WithOwner().HasForeignKey("BudgetId");
            m.Property<BudgetId>("BudgetId").HasColumnName("budget_id");
            m.HasKey("BudgetId", nameof(BudgetMonthLimit.Month));
            m.Property(x => x.Month).HasColumnName("month");
            m.Property(x => x.Amount).HasColumnName("amount").HasPrecision(18, 2);
        });
        b.Navigation(x => x.MonthLimits).HasField("_monthLimits").UsePropertyAccessMode(PropertyAccessMode.Field);

        // Un presupuesto no puede sobrevivir a su categoría.
        b.HasOne<Category>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => x.CategoryId);
    }
}

internal sealed class GoalConfiguration : IEntityTypeConfiguration<Goal>
{
    public void Configure(EntityTypeBuilder<Goal> b)
    {
        b.ToTable("goals");
        b.HasKey(x => x.Id);
        b.Property(x => x.Name).HasMaxLength(Goal.MaxNameLength).IsRequired();
        b.Property(x => x.TargetDate).HasColumnName("target_date");
        b.MapMoney(x => x.Target, "target_amount", "target_currency");
        b.MapMoney(x => x.Saved, "saved_amount", "saved_currency");
        b.Ignore(x => x.DomainEvents);

        // La cuenta asociada no se puede borrar si una meta la usa (las cuentas solo se cierran).
        b.HasOne<Account>().WithMany().HasForeignKey(x => x.AccountId).OnDelete(DeleteBehavior.Restrict);
        b.HasIndex(x => x.Name).IsUnique();
    }
}

internal sealed class CategoryRuleConfiguration : IEntityTypeConfiguration<CategoryRule>
{
    public void Configure(EntityTypeBuilder<CategoryRule> b)
    {
        b.ToTable("category_rules");
        b.HasKey(x => x.Id);
        b.Property(x => x.Pattern).HasMaxLength(CategoryRule.MaxPatternLength).IsRequired();
        b.Ignore(x => x.DomainEvents);

        // Una regla no sobrevive a su categoría, y no hay dos con el mismo texto.
        b.HasOne<Category>().WithMany().HasForeignKey(x => x.CategoryId).OnDelete(DeleteBehavior.Cascade);
        b.HasIndex(x => x.Pattern).IsUnique();
    }
}
