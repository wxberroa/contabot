using System.Text.Json.Serialization;
using Contabot.Application.Queries;
using Contabot.Domain.Accounts;
using Contabot.Domain.Transactions;

namespace Contabot.Web.Api;

// Contrato público de la API v1. Es independiente del modelo interno: los ids son GUID planos
// y los nombres no cambian aunque el dominio se refactorice.

public sealed record ApiAccount(
    Guid Id, string Name, string Kind, string Group, string Currency,
    decimal Balance, bool IsActive, decimal? CreditLimit, decimal? AvailableCredit, string? Institution = null,
    int? StatementDay = null, int? GraceDays = null, decimal? MonthlyPayment = null, int? TermMonths = null,
    decimal? AnnualRate = null, Guid? InstitutionId = null, DateOnly? OpeningDate = null, decimal OpeningBalance = 0m,
    string? AccountNumber = null, ApiCardStatement? Statement = null,
    decimal? OriginalPrincipal = null, DateOnly? LoanStartDate = null, int? PaymentDay = null,
    string? HolderId = null, string? Holder = null)
{
    public static ApiAccount From(AccountDto a, CardStatementDto? statement = null) =>
        new(a.Id.Value, a.Name, a.Kind.ToString(), a.Group.ToString(), a.Currency, a.SignedBalance, a.IsActive, a.CreditLimit, a.AvailableCredit, a.InstitutionName,
            a.StatementDay, a.GraceDays, a.MonthlyPayment, a.TermMonths, a.AnnualRate, a.InstitutionId?.Value, a.OpeningDate, Math.Abs(a.OpeningBalance), a.AccountNumber,
            statement is null ? null : ApiCardStatement.From(statement),
            a.LoanOriginalPrincipal, a.LoanStartDate, a.LoanPaymentDay, a.HolderId, a.HolderName);
}

/// <summary>
/// Último corte de una tarjeta con día de corte y días para pagar. <c>toPay</c> es lo que falta por pagar de ese corte
/// (no incluye lo gastado después); <c>overdue</c>, si ya pasó la fecha límite con saldo pendiente.
/// </summary>
public sealed record ApiCardStatement(
    DateOnly StatementDate, DateOnly DueDate, decimal StatementBalance, decimal PaidSince, decimal ToPay, bool Overdue)
{
    public static ApiCardStatement From(CardStatementDto s) =>
        new(s.StatementDate, s.DueDate, s.StatementBalance, s.PaidSince, s.ToPay, s.IsOverdue);
}

public sealed record ApiCategory(Guid Id, string Name, string? Color)
{
    public static ApiCategory From(CategoryDto c) => new(c.Id.Value, c.Name, c.Color);
}

public sealed record ApiTransaction(
    Guid Id, DateOnly Date, string Description, decimal Amount, string Currency, TransactionType Type,
    Guid SourceAccountId, string SourceName, Guid DestinationAccountId, string DestinationName,
    Guid? CategoryId, string? CategoryName,
    decimal? DestinationAmount = null, string? DestinationCurrency = null)
{
    /// <remarks>
    /// En una transferencia entre monedas distintas, <c>amount</c>/<c>currency</c> es lo que sale del origen y
    /// <c>destinationAmount</c>/<c>destinationCurrency</c> lo que recibe el destino (la tasa es uno entre el otro).
    /// </remarks>
    public static ApiTransaction From(TransactionDto t) =>
        new(t.Id.Value, t.Date, t.Description, t.Amount, t.Currency, t.Type,
            t.SourceAccountId.Value, t.SourceName, t.DestinationAccountId.Value, t.DestinationName, t.CategoryId?.Value, t.CategoryName,
            t.DestinationAmount, t.DestinationCurrency);
}

/// <param name="Type">expense | income | transfer</param>
/// <param name="AccountId">Tu cuenta: origen del gasto o de la transferencia, destino del ingreso.</param>
/// <param name="Payee">Comercio (gasto) o fuente (ingreso). Se crea la primera vez que se usa.</param>
/// <param name="TargetAccountId">Solo transferencias. Pagar una tarjeta o préstamo = transferencia hacia esa cuenta.</param>
/// <param name="DestinationAmount">Solo transferencias entre cuentas de monedas distintas: lo que recibe el destino, en su moneda (<c>amount</c> es lo que sale del origen).</param>
public sealed record CreateTransactionRequest(
    TransactionType Type, DateOnly Date, decimal Amount, Guid AccountId,
    string? Description = null, string? Payee = null, Guid? TargetAccountId = null, Guid? CategoryId = null,
    decimal? DestinationAmount = null);

public sealed record CreatedTransaction(Guid Id, [property: JsonPropertyName("replayed")] bool Replayed);

/// <summary>
/// Un pago detectado en el móvil. <c>amount</c> siempre en positivo. La cuenta se indica con <c>accountId</c> o, si solo
/// se conoce la tarjeta, con <c>cardLast4</c> (el servidor busca entre tus cuentas activas).
/// </summary>
/// <param name="Merchant">Comercio tal como llega en la notificación.</param>
/// <param name="OccurredAt">Cuándo ocurrió, con la zona horaria del dispositivo; sin valor, hoy.</param>
/// <param name="Currency">Opcional: si se indica, debe coincidir con la divisa de la cuenta.</param>
/// <param name="Direction">expense (por defecto) o income (devoluciones, cobros).</param>
/// <param name="AllowDuplicate">Si ya hay un movimiento parecido (mismo importe, cuenta y comercio, ±1 día) se responde 409 con code «duplicate»; con true se registra igualmente.</param>
public sealed record IngestPaymentRequest(
    decimal Amount, string Merchant, string? CardLast4 = null, Guid? AccountId = null,
    DateTimeOffset? OccurredAt = null, string? Currency = null, string? Direction = null, bool AllowDuplicate = false);

/// <summary>
/// Cuenta nueva. <c>kind</c>: checking, savings, cash, investment, creditCard, loan o mortgage. En una deuda
/// (tarjeta, préstamo) <c>openingBalance</c> es lo que debes hoy, en positivo.
/// </summary>
public sealed record CreateAccountRequest(
    string Name, AccountKind Kind, string Currency, decimal OpeningBalance = 0m,
    decimal? CreditLimit = null, int? StatementDay = null, int? GraceDays = null,
    decimal? MonthlyPayment = null, int? TermMonths = null, decimal? AnnualRate = null,
    Guid? InstitutionId = null, string? InstitutionName = null, DateOnly? OpeningDate = null, string? AccountNumber = null,
    decimal? OriginalPrincipal = null, DateOnly? LoanStartDate = null, int? PaymentDay = null);

/// <summary>Corrección parcial: lo que no se envía conserva su valor actual. El tipo y la moneda no cambian.</summary>
public sealed record UpdateAccountRequest(
    string? Name = null, decimal? OpeningBalance = null, DateOnly? OpeningDate = null, string? AccountNumber = null,
    decimal? CreditLimit = null, int? StatementDay = null, int? GraceDays = null,
    decimal? MonthlyPayment = null, int? TermMonths = null, decimal? AnnualRate = null,
    Guid? InstitutionId = null, string? InstitutionName = null,
    decimal? OriginalPrincipal = null, DateOnly? LoanStartDate = null, int? PaymentDay = null);

public sealed record SetActiveRequest(bool Active);

/// <summary>Corrección parcial: lo que no se envía conserva su valor actual. El tipo y la moneda no cambian.</summary>
public sealed record UpdateTransactionRequest(
    DateOnly? Date = null, decimal? Amount = null, Guid? AccountId = null,
    string? Description = null, string? Payee = null, Guid? TargetAccountId = null, Guid? CategoryId = null,
    decimal? DestinationAmount = null);

public sealed record CreatedAccount(Guid Id);

/// <summary>Alta de categoría: <c>color</c> opcional (<c>#RRGGBB</c>).</summary>
public sealed record CreateCategoryRequest(string? Name, string? Color);

/// <summary>Edición de categoría: lo que se omite se conserva.</summary>
public sealed record UpdateCategoryRequest(string? Name, string? Color);

/// <summary>Resumen de un mes en una sola divisa (sin tipos de cambio no se pueden sumar monedas).</summary>
public sealed record ApiSummary(
    string Month, string Currency, decimal Assets, decimal Debts, decimal NetWorth,
    decimal MonthIncome, decimal MonthExpenses, decimal MonthNet,
    IReadOnlyList<CategorySpending> SpendingByCategory, IReadOnlyList<ApiAccount> Liabilities,
    IReadOnlyList<string> CurrenciesInUse)
{
    public static ApiSummary From(DashboardSummary d, DateOnly month) =>
        new($"{month.Year:0000}-{month.Month:00}", d.Currency, d.Assets, d.Debts, d.NetWorth,
            d.MonthIncome, d.MonthExpenses, d.MonthIncome - d.MonthExpenses,
            d.SpendingByCategory, d.Liabilities.Select(a => ApiAccount.From(a)).ToList(), d.CurrenciesInUse);
}

/// <summary>Moneda activa con su símbolo y decimales, para que un cliente formatee igual que la web.</summary>
public sealed record ApiCurrency(string Code, string Name, string Symbol, int Decimals, bool IsEnabled)
{
    public static ApiCurrency From(CurrencyDto c) => new(c.Code, c.Name, c.Symbol, c.DecimalPlaces, c.IsEnabled);
}

/// <summary>Qué token está usando el cliente: su nombre y los permisos que tiene HOY (ya recortados al rol de su dueño).</summary>
/// <param name="Language">Idioma elegido por su dueño en el perfil (<c>es</c>, <c>en</c>…), o <c>null</c> si no eligió ninguno: el cliente usa entonces el del dispositivo.</param>
public sealed record ApiTokenInfo(string Name, IReadOnlyList<string> Scopes, string? Language = null);

/// <param name="Limit">Límite que vale ese mes (puede ser propio del mes).</param>
/// <param name="Carry">Lo que se arrastra de meses anteriores si el presupuesto tiene arrastre (negativo si se pasó).</param>
/// <param name="Remaining">Lo que queda: límite + arrastre − gastado.</param>
/// <param name="Percent">Porcentaje de lo disponible (límite + arrastre) ya gastado (puede pasar de 100).</param>
public sealed record ApiBudgetLine(Guid CategoryId, string Category, decimal Limit, decimal Spent, decimal Remaining, decimal Percent,
    decimal Carry = 0m, bool Rollover = false)
{
    public static ApiBudgetLine From(BudgetLine b) =>
        new(b.CategoryId.Value, b.Category, b.Limit, b.Spent, b.Remaining, b.Available > 0 ? Math.Round(b.Spent * 100 / b.Available, 1) : 0m,
            b.Carry, b.Rollover);
}

public sealed record ApiUnbudgeted(Guid CategoryId, string Category, decimal Spent);

/// <summary>Presupuestos de un mes en una divisa, con lo gastado de cada categoría, y el gasto de las categorías sin presupuesto.</summary>
public sealed record ApiBudgets(string Month, string Currency, IReadOnlyList<ApiBudgetLine> Budgets, IReadOnlyList<ApiUnbudgeted> Unbudgeted)
{
    public static ApiBudgets From(BudgetOverview o) =>
        new($"{o.Month.Year:0000}-{o.Month.Month:00}", o.Currency, o.Budgets.Select(ApiBudgetLine.From).ToList(),
            o.Unbudgeted.Select(u => new ApiUnbudgeted(u.CategoryId.Value, u.Category, u.Spent)).ToList());
}

/// <param name="Kind">recurring (un recurrente que toca) o card (fecha límite de una tarjeta, con lo que queda por pagar de su corte).</param>
/// <param name="Overdue">Solo tarjetas: la fecha límite ya pasó y sigue habiendo saldo del corte sin pagar.</param>
public sealed record ApiUpcomingPayment(DateOnly Date, string Name, decimal Amount, string Currency, string Kind, string? Account, bool Overdue)
{
    public static ApiUpcomingPayment From(UpcomingPayment p) =>
        new(p.Date, p.Name, p.Amount, p.Currency, p.Kind == UpcomingKind.Card ? "card" : "recurring", p.Account, p.IsOverdue);
}

public sealed record ApiFixedLeft(string Currency, decimal Amount, int Count);

/// <summary>Pagos de hoy a los próximos días y lo que falta por salir este mes por recurrentes (por divisa).</summary>
public sealed record ApiUpcoming(DateOnly Start, DateOnly End, IReadOnlyList<ApiUpcomingPayment> Payments, IReadOnlyList<ApiFixedLeft> FixedLeftThisMonth)
{
    public static ApiUpcoming From(UpcomingOverview o) =>
        new(o.From, o.To, o.Payments.Select(ApiUpcomingPayment.From).ToList(),
            o.FixedLeftThisMonth.Select(f => new ApiFixedLeft(f.Currency, f.Amount, f.Count)).ToList());
}

/// <summary>Versiones conocidas: la del servidor y las últimas publicadas. Los campos «latest» son null si no se sabe.</summary>
public sealed record ApiUpdates(string Current, string? LatestServer, string? LatestApp, string? ReleaseUrl, string? ApkUrl);
