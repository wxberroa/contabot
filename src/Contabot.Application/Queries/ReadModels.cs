using Contabot.Domain.Accounts;
using Contabot.Domain.Categories;
using Contabot.Domain.Institutions;
using Contabot.Domain.Transactions;

namespace Contabot.Application.Queries;

// Lado de lectura (CQRS ligero): modelos planos pensados para la pantalla, sin pasar por los agregados.

public sealed record AccountDto(
    AccountId Id,
    string Name,
    AccountKind Kind,
    AccountGroup Group,
    string Currency,
    decimal SignedBalance,
    bool IsActive,
    decimal? CreditLimit,
    decimal? AvailableCredit,
    int? StatementDay,
    int? GraceDays,
    decimal? MonthlyPayment,
    int? TermMonths,
    decimal? AnnualRate,
    FinancialInstitutionId? InstitutionId = null,
    string? InstitutionName = null,
    DateOnly? OpeningDate = null,
    decimal OpeningBalance = 0m,
    string? AccountNumber = null,
    decimal? LoanOriginalPrincipal = null,
    DateOnly? LoanStartDate = null,
    int? LoanPaymentDay = null,
    string? HolderId = null,
    string? HolderName = null);

public sealed record CategoryDto(CategoryId Id, string Name, string? Color);

public sealed record TransactionDto(
    TransactionId Id,
    DateOnly Date,
    string Description,
    decimal Amount,
    string Currency,
    TransactionType Type,
    AccountId SourceAccountId,
    string SourceName,
    AccountId DestinationAccountId,
    string DestinationName,
    CategoryId? CategoryId,
    string? CategoryName,
    int ReceiptCount,
    decimal? DestinationAmount = null,
    string? DestinationCurrency = null,
    DateTimeOffset? DeletedAt = null);

public sealed record TransactionFilter(
    DateOnly? From = null,
    DateOnly? To = null,
    AccountId? AccountId = null,
    CategoryId? CategoryId = null,
    string? Search = null,
    int Take = 200,
    string? Currency = null,
    TransactionId? Id = null,
    int Skip = 0,
    bool Trashed = false);

/// <summary>
/// Estado del último corte de una tarjeta con día de corte y días para pagar configurados.
/// <see cref="ToPay"/> es lo que falta por pagar del corte (no incluye lo gastado después); <see cref="IsOverdue"/> si ya pasó la fecha límite.
/// </summary>
public sealed record CardStatementDto(
    AccountId AccountId,
    string Name,
    string Currency,
    DateOnly StatementDate,
    DateOnly DueDate,
    decimal StatementBalance,
    decimal PaidSince,
    decimal ToPay,
    bool IsOverdue);

public sealed record CategorySpending(string Category, string? Color, decimal Amount);

public sealed record DashboardSummary(
    string Currency,
    decimal Assets,
    decimal Debts,
    decimal NetWorth,
    decimal MonthIncome,
    decimal MonthExpenses,
    IReadOnlyList<CategorySpending> SpendingByCategory,
    IReadOnlyList<AccountDto> Liabilities,
    IReadOnlyList<string> CurrenciesInUse);

public interface IFinanceQueries
{
    /// <summary>Cuentas propias (activos y deudas) con su saldo calculado.</summary>
    Task<IReadOnlyList<AccountDto>> GetOwnAccountsAsync(CancellationToken ct = default);
    Task<IReadOnlyList<CategoryDto>> GetCategoriesAsync(CancellationToken ct = default);
    /// <summary>Último corte de cada tarjeta activa con día de corte y días para pagar, con lo que queda por pagar de él.</summary>
    Task<IReadOnlyList<CardStatementDto>> GetCardStatementsAsync(DateOnly today, CancellationToken ct = default);
    Task<IReadOnlyList<TransactionDto>> GetTransactionsAsync(TransactionFilter filter, CancellationToken ct = default);
    /// <summary>
    /// Resumen en UNA moneda (sin tipos de cambio no se pueden sumar divisas). Sin <paramref name="currency"/>,
    /// elige la predeterminada si tiene cuentas activas; si no, la más usada.
    /// </summary>
    Task<DashboardSummary> GetDashboardAsync(DateOnly month, string? currency = null, CancellationToken ct = default);
}
