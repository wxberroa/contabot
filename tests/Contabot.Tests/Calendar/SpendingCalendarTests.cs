using Contabot.Application.Planning;
using Contabot.Application.Queries;
using Contabot.Domain.Accounts;
using Contabot.Domain.Transactions;

namespace Contabot.Tests.Calendar;

public sealed class SpendingCalendarTests
{
    private static TransactionDto Tx(string date, decimal amount, TransactionType type = TransactionType.Expense, string currency = "DOP") =>
        new(new TransactionId(Guid.NewGuid()), DateOnly.Parse(date), "x", amount, currency, type,
            new AccountId(Guid.NewGuid()), "A", new AccountId(Guid.NewGuid()), "B", null, null, 0);

    private static readonly TransactionDto[] Sample =
    [
        Tx("2026-03-02", 100), Tx("2026-03-02", 50), Tx("2026-03-10", 600), Tx("2026-03-15", 60),
        Tx("2026-03-20", 999, TransactionType.Income), Tx("2026-03-21", 999, TransactionType.Transfer),
        Tx("2026-03-22", 70, currency: "USD"), Tx("2026-04-01", 70), Tx("2026-02-28", 70),
    ];

    [Fact]
    public void Suma_por_dia_solo_gastos_del_mes_y_la_moneda()
    {
        var month = SpendingCalendarBuilder.Build(2026, 3, "dop", Sample);

        Assert.Equal(31, month.Days.Count);
        Assert.Equal(810, month.Total);
        Assert.Equal(150, month.Days[1].Spent);
        Assert.Equal(2, month.Days[1].Count);
        Assert.Equal(3, month.ActiveDays);
        Assert.Equal(810m / 31, month.DailyAverage);
        Assert.Equal(new DateOnly(2026, 3, 10), month.Peak!.Date);
    }

    [Fact]
    public void Cada_dia_trae_sus_gastos_del_mayor_al_menor()
    {
        var month = SpendingCalendarBuilder.Build(2026, 3, "DOP", Sample);

        var day = month.Days[1];
        Assert.Equal(day.Count, day.Items.Count);
        Assert.Equal(day.Items.OrderByDescending(t => t.Amount).Select(t => t.Id), day.Items.Select(t => t.Id));
        Assert.Equal(day.Spent, day.Items.Sum(t => t.Amount));
        Assert.Empty(month.Days[0].Items);
        Assert.Empty(new CalendarDay(new DateOnly(2026, 3, 1), 0, 0, 0).Items);
    }

    [Fact]
    public void La_intensidad_es_proporcional_al_dia_mas_fuerte_y_cualquier_gasto_se_ve()
    {
        var month = SpendingCalendarBuilder.Build(2026, 3, "DOP", Sample);
        Assert.Equal(4, month.Days[9].Level);    // 600 = el pico
        Assert.Equal(1, month.Days[1].Level);    // 150 de 600 = 25 % -> nivel 1
        Assert.Equal(1, month.Days[14].Level);   // 60: pequeño pero visible
        Assert.Equal(0, month.Days[0].Level);

        Assert.Equal(0, SpendingCalendarBuilder.LevelOf(0, 100));
        Assert.Equal(0, SpendingCalendarBuilder.LevelOf(5, 0));
        Assert.Equal(2, SpendingCalendarBuilder.LevelOf(50, 100));
        Assert.Equal(4, SpendingCalendarBuilder.LevelOf(100, 100));
    }

    [Fact]
    public void Un_mes_sin_gastos_esta_en_cero_y_sin_pico()
    {
        var month = SpendingCalendarBuilder.Build(2026, 7, "DOP", Sample);
        Assert.Equal(0, month.Total);
        Assert.Null(month.Peak);
        Assert.All(month.Days, d => Assert.Equal(0, d.Level));
        Assert.Equal(0, SpendingCalendarBuilder.Build(2026, 7, "DOP", []).DailyAverage * 0);
    }

    [Fact]
    public void El_bisiesto_tiene_29_dias()
    {
        Assert.Equal(29, SpendingCalendarBuilder.Build(2028, 2, "DOP", []).Days.Count);
    }

    private sealed class Paged(int count) : IFinanceQueries
    {
        public List<TransactionFilter> Filters { get; } = [];

        public Task<IReadOnlyList<TransactionDto>> GetTransactionsAsync(TransactionFilter filter, CancellationToken ct = default)
        {
            Filters.Add(filter);
            var rows = Enumerable.Range(0, Math.Max(0, Math.Min(filter.Take, count - filter.Skip))).Select(_ => Tx("2026-03-05", 1)).ToList();
            return Task.FromResult<IReadOnlyList<TransactionDto>>(rows);
        }

        public Task<DashboardSummary> GetDashboardAsync(DateOnly month, string? currency = null, CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<AccountDto>> GetOwnAccountsAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<CategoryDto>> GetCategoriesAsync(CancellationToken ct = default) => throw new NotSupportedException();
        public Task<IReadOnlyList<CardStatementDto>> GetCardStatementsAsync(DateOnly today, CancellationToken ct = default) => throw new NotSupportedException();
    }

    [Fact]
    public async Task El_servicio_lee_todas_las_paginas_del_mes_en_su_moneda()
    {
        var queries = new Paged(2200);
        var month = await new SpendingCalendars(queries).GetAsync(2026, 3, "DOP");

        Assert.Equal(2200, month.Total);
        Assert.Equal(3, queries.Filters.Count);
        Assert.All(queries.Filters, f =>
        {
            Assert.Equal(new DateOnly(2026, 3, 1), f.From);
            Assert.Equal(new DateOnly(2026, 3, 31), f.To);
            Assert.Equal("DOP", f.Currency);
        });
    }
}
