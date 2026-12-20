using Contabot.Application.Queries;
using Contabot.Domain.Accounts;
using Contabot.Domain.Categories;
using Contabot.Domain.Transactions;

namespace Contabot.Application.Statements;

public enum StatementLineKind { Charge, Payment, Credit, Interest, Fee }

/// <summary>Una línea del estado de cuenta ya leída: <see cref="Amount"/> siempre positivo; el sentido lo da <see cref="Kind"/>.</summary>
public sealed record StatementLine(DateOnly Date, string Description, decimal Amount, StatementLineKind Kind);

/// <param name="Matched">Línea del estado y el movimiento de Contabot que ya la recoge.</param>
/// <param name="Missing">Cargos y créditos del estado que no están en Contabot: son los que se proponen registrar.</param>
/// <param name="UnregisteredPayments">Pagos a la tarjeta que no están: no se pueden registrar solos porque no se sabe de qué cuenta salió el dinero.</param>
/// <param name="NotOnStatement">Movimientos de Contabot, dentro de las fechas del estado, que el estado no trae.</param>
public sealed record Reconciliation(
    IReadOnlyList<(StatementLine Line, TransactionDto Transaction)> Matched,
    IReadOnlyList<StatementLine> Missing,
    IReadOnlyList<StatementLine> UnregisteredPayments,
    IReadOnlyList<TransactionDto> NotOnStatement);

/// <summary>
/// Compara las líneas de un estado de cuenta de tarjeta con los movimientos que Contabot ya tiene en esa tarjeta. Es código
/// determinista, no el modelo: mismo importe (al centavo), fecha a menos de 4 días (la tarjeta tarda en asentar las compras) y
/// el mismo sentido (compra, crédito o pago). Cada movimiento de Contabot solo puede casar con una línea.
/// </summary>
public static class StatementReconciler
{
    public const int DateToleranceDays = 4;

    private enum Direction { Charge, Credit, Payment }

    public static Reconciliation Reconcile(IReadOnlyList<StatementLine> lines, IReadOnlyList<TransactionDto> existing, AccountId card)
    {
        var pool = existing.Select(t => (Tx: t, Dir: DirectionOf(t, card))).Where(x => x.Dir is not null).Select(x => (x.Tx, Dir: x.Dir!.Value)).ToList();
        var used = new HashSet<TransactionId>();
        var matched = new List<(StatementLine, TransactionDto)>();
        var missing = new List<StatementLine>();
        var payments = new List<StatementLine>();

        foreach (var line in lines.OrderBy(l => l.Date))
        {
            var dir = LineDirection(line.Kind);
            var best = pool
                .Where(p => p.Dir == dir && !used.Contains(p.Tx.Id) && Math.Abs(AmountOf(p.Tx, dir) - line.Amount) < 0.005m
                    && Math.Abs(p.Tx.Date.DayNumber - line.Date.DayNumber) <= DateToleranceDays)
                .OrderBy(p => Math.Abs(p.Tx.Date.DayNumber - line.Date.DayNumber))
                .ThenByDescending(p => Similarity(line.Description, p.Tx))
                .Select(p => ((TransactionDto Tx, Direction Dir)?)p).FirstOrDefault();

            if (best is { } hit) { used.Add(hit.Tx.Id); matched.Add((line, hit.Tx)); }
            else if (dir == Direction.Payment) payments.Add(line);
            else missing.Add(line);
        }

        var from = lines.Count == 0 ? DateOnly.MaxValue : lines.Min(l => l.Date);
        var to = lines.Count == 0 ? DateOnly.MinValue : lines.Max(l => l.Date);
        var extra = pool.Where(p => !used.Contains(p.Tx.Id) && p.Tx.Date >= from && p.Tx.Date <= to).Select(p => p.Tx).OrderBy(t => t.Date).ToList();
        return new(matched, missing, payments, extra);
    }

    private static Direction LineDirection(StatementLineKind kind) => kind switch
    {
        StatementLineKind.Payment => Direction.Payment,
        StatementLineKind.Credit => Direction.Credit,
        _ => Direction.Charge,
    };

    /// <summary>Qué hace el movimiento a la tarjeta: una compra la sube, un reembolso la baja y un pago de otra cuenta también.</summary>
    private static Direction? DirectionOf(TransactionDto t, AccountId card) => t.Type switch
    {
        TransactionType.Expense when t.SourceAccountId == card => Direction.Charge,
        TransactionType.Income when t.DestinationAccountId == card => Direction.Credit,
        TransactionType.Transfer when t.DestinationAccountId == card => Direction.Payment,
        _ => null,
    };

    /// <summary>En una transferencia entre monedas distintas lo que recibe la tarjeta es el importe de destino.</summary>
    private static decimal AmountOf(TransactionDto t, Direction dir) => dir == Direction.Payment ? t.DestinationAmount ?? t.Amount : t.Amount;

    /// <summary>Solo desempata entre candidatos del mismo importe y distancia: palabras en común entre el estado y el movimiento.</summary>
    private static double Similarity(string description, TransactionDto t)
    {
        var a = Words(description);
        var b = Words(t.Description + " " + t.DestinationName + " " + t.SourceName);
        return a.Count == 0 || b.Count == 0 ? 0 : (double)a.Intersect(b).Count() / a.Union(b).Count();
    }

    private static HashSet<string> Words(string text) =>
        CategoryRule.Normalize(text).Split([' ', '*', '-', '.', ','], StringSplitOptions.RemoveEmptyEntries).Where(w => w.Length > 2).ToHashSet();
}
