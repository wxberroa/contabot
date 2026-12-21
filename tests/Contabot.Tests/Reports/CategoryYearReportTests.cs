using Contabot.Application.Planning;
using Contabot.Application.Queries;
using Contabot.Domain.Accounts;
using Contabot.Domain.Categories;
using Contabot.Domain.Transactions;

namespace Contabot.Tests.Reports;

public sealed class CategoryYearReportTests
{
    private static readonly CategoryId Food = new(Guid.NewGuid());
    private static readonly CategoryId Fun = new(Guid.NewGuid());

    private static TransactionDto Tx(string date, decimal amount, TransactionType type, CategoryId? category, string? name, string currency = "DOP") =>
        new(new TransactionId(Guid.NewGuid()), DateOnly.Parse(date), "x", amount, currency, type,
            new AccountId(Guid.NewGuid()), "A", new AccountId(Guid.NewGuid()), "B", category, name, 0);

    private static readonly TransactionDto[] Sample =
    [
        Tx("2026-01-05", 100, TransactionType.Expense, Food, "Alimentación"),
        Tx("2026-01-20", 50, TransactionType.Expense, Food, "Alimentación"),
        Tx("2026-03-02", 80, TransactionType.Expense, Fun, "Ocio"),
        Tx("2026-03-03", 500, TransactionType.Expense, null, null),
        Tx("2026-02-01", 3000, TransactionType.Income, null, null),
        Tx("2026-02-02", 999, TransactionType.Transfer, null, null),
        Tx("2025-12-31", 70, TransactionType.Expense, Food, "Alimentación"),
        Tx("2026-04-01", 10, TransactionType.Expense, Food, "Alimentación", "USD"),
    ];

    [Fact]
    public void Suma_por_categoria_y_mes_sin_transferencias_ni_otros_años_ni_otras_monedas()
    {
        var report = CategoryYearReportBuilder.Build(2026, "dop", Sample);

        Assert.Equal(730, report.ExpenseTotal);
        Assert.Equal(3000, report.IncomeTotal);
        var food = report.Expenses.Single(r => r.Name == "Alimentación");
        Assert.Equal(150, food.Months[0]);
        Assert.Equal(150, food.Total);
        Assert.Equal(12, food.Months.Count);
        Assert.False(report.IsEmpty);
    }

    [Fact]
    public void Ordena_de_mayor_a_menor_y_deja_sin_categoria_al_final()
    {
        var names = CategoryYearReportBuilder.Build(2026, "DOP", Sample).Expenses.Select(r => r.Name).ToArray();
        Assert.Equal(["Alimentación", "Ocio", CategoryYearReportBuilder.NoCategory], names);
        Assert.True(CategoryYearReportBuilder.Build(2026, "DOP", Sample).Expenses[^1].Uncategorized);
    }

    [Fact]
    public void Un_ano_sin_movimientos_esta_vacio()
    {
        Assert.True(CategoryYearReportBuilder.Build(2030, "DOP", Sample).IsEmpty);
    }

    [Fact]
    public void El_csv_trae_encabezado_filas_y_protege_las_formulas()
    {
        var tricky = Tx("2026-05-01", 5, TransactionType.Expense, new CategoryId(Guid.NewGuid()), "=SUMA(1)\"x\"");
        var csv = CategoryYearReportBuilder.ToCsv(CategoryYearReportBuilder.Build(2026, "DOP", [.. Sample, tricky]));
        var lines = csv.Split("\r\n", StringSplitOptions.RemoveEmptyEntries);

        Assert.StartsWith("\ufefftype,category,2026-01,2026-02", lines[0]);
        Assert.EndsWith("2026-12,total,currency_code", lines[0]);
        Assert.Contains("income,\"Sin categoría\",0.00,3000.00,", csv);
        Assert.Contains("expense,\"Alimentación\",150.00,", csv);
        Assert.Contains("\"'=SUMA(1)\"\"x\"\"\"", csv);
        Assert.All(lines.Skip(1), l => Assert.EndsWith("\"DOP\"", l));
    }
}

public sealed class CategoryYearReportsQueryTests
{
    private sealed class PagedQueries(int count) : IFinanceQueries
    {
        public List<TransactionFilter> Filters { get; } = [];

        public Task<IReadOnlyList<TransactionDto>> GetTransactionsAsync(TransactionFilter filter, CancellationToken ct = default)
        {
            Filters.Add(filter);
            var rows = Enumerable.Range(filter.Skip, Math.Max(0, Math.Min(filter.Take, count - filter.Skip)))
                .Select(_ => new TransactionDto(new TransactionId(Guid.NewGuid()), new DateOnly(2026, 6, 1), "x", 1, "DOP", TransactionType.Expense,
                    new AccountId(Guid.NewGuid()), "A", new AccountId(Guid.NewGuid()), "B", null, null, 0)).ToList();
            return Task.FromResult<IReadOnlyList<TransactionDto>>(rows);
        }

        public Task<DashboardSummary> GetDashboardAsync(DateOnly month, string? currency = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<AccountDto>> GetOwnAccountsAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<CategoryDto>> GetCategoriesAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<CardStatementDto>> GetCardStatementsAsync(DateOnly today, CancellationToken ct = default) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Lee_todas_las_paginas_del_ano()
    {
        var queries = new PagedQueries(2500);
        var report = await new CategoryYearReports(queries).GetAsync(2026, "DOP");

        Assert.Equal(2500, report.ExpenseTotal);
        Assert.Equal(3, queries.Filters.Count);
        Assert.All(queries.Filters, f => { Assert.Equal(new DateOnly(2026, 1, 1), f.From); Assert.Equal(new DateOnly(2026, 12, 31), f.To); });
    }
}
