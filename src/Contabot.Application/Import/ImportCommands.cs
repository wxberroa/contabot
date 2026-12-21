using Contabot.Application.Abstractions;
using Contabot.Application.Transactions;
using Contabot.Domain;
using Contabot.Domain.Accounts;
using Contabot.Domain.Categories;
using Contabot.Domain.Currencies;
using Contabot.Domain.SharedKernel;
using Contabot.Domain.Transactions;

namespace Contabot.Application.Import;

/// <summary>Lee el CSV y resume lo que contiene, sin tocar nada. <paramref name="AccountId"/> solo en formato genérico.</summary>
public sealed record PreviewImportCommand(
    string Csv, ImportFormat Format, AccountId? AccountId = null, ImportPreset Preset = ImportPreset.Auto, ImportMapping? Mapping = null);

public sealed record ImportPreview(
    int Rows, int Expenses, int Incomes, int Transfers, int Skipped,
    DateOnly? From, DateOnly? To,
    IReadOnlyList<string> NewAccounts, IReadOnlyList<string> ExistingAccounts,
    IReadOnlyList<ImportError> Errors);

/// <summary>
/// Importa los movimientos del CSV de una vez (todo o nada). Crea las cuentas tuyas que falten, los comercios y las
/// categorías; omite las filas ya existentes (misma fecha, importe, cuentas y descripción), de modo que repetir la
/// importación no duplica nada.
/// </summary>
public sealed record ImportTransactionsCommand(
    string Csv, ImportFormat Format, AccountId? AccountId = null, ImportPreset Preset = ImportPreset.Auto, ImportMapping? Mapping = null);

public sealed record ImportResult(
    int Imported, int Duplicates, int Skipped,
    IReadOnlyList<string> CreatedAccounts, int CreatedCategories, IReadOnlyList<ImportError> Errors);

internal sealed class PreviewImportHandler(IAccountRepository accounts)
    : ICommandHandler<PreviewImportCommand, ImportPreview>
{
    public async Task<Result<ImportPreview>> HandleAsync(PreviewImportCommand c, CancellationToken ct = default)
    {
        var name = await ImportSupport.GenericAccountNameAsync(accounts, c.Format, c.AccountId, ct);
        if (name.IsFailure) return name.Error!;

        var parsed = ImportParser.Parse(c.Csv, c.Format, name.Value, c.Preset, c.Mapping);
        var movements = parsed.Rows.Where(r => r.Kind != ImportKind.Opening).ToList();

        var names = parsed.Rows.SelectMany(r => new[] { r.Own }.Concat(r.Kind == ImportKind.Transfer ? [r.Other!] : []))
            .Distinct(StringComparer.OrdinalIgnoreCase).Order().ToList();
        var existing = new List<string>();
        var created = new List<string>();
        foreach (var n in names)
            (await accounts.FindOwnByNameAsync(n, ct) is null ? created : existing).Add(n);

        return new ImportPreview(
            movements.Count,
            movements.Count(r => r.Kind == ImportKind.Expense), movements.Count(r => r.Kind == ImportKind.Income),
            movements.Count(r => r.Kind == ImportKind.Transfer), parsed.Skipped,
            movements.Count == 0 ? null : movements.Min(r => r.Date), movements.Count == 0 ? null : movements.Max(r => r.Date),
            created, existing, parsed.Errors.Take(50).ToList());
    }
}

internal sealed class ImportTransactionsHandler(
    IAccountRepository accounts, ICategoryRepository categories, ITransactionRepository transactions,
    ICurrencyRepository currencies, Categories.CategoryResolver categoryResolver, IUnitOfWork uow)
    : ICommandHandler<ImportTransactionsCommand, ImportResult>
{
    public Task<Result<ImportResult>> HandleAsync(ImportTransactionsCommand c, CancellationToken ct = default) =>
        DomainGuard.RunAsync<ImportResult>(async () =>
        {
            var generic = await ImportSupport.GenericAccountNameAsync(accounts, c.Format, c.AccountId, ct);
            if (generic.IsFailure) return generic.Error!;

            var parsed = ImportParser.Parse(c.Csv, c.Format, generic.Value, c.Preset, c.Mapping);
            var movements = parsed.Rows.Where(r => r.Kind != ImportKind.Opening).ToList();
            if (movements.Count == 0)
                return Error.Validation(parsed.Errors.Count > 0
                    ? Tr.T("No hay movimientos que importar. {0}", parsed.Errors[0].Message)
                    : "No hay movimientos que importar.");

            var errors = parsed.Errors.ToList();
            var defaultCurrency = (await currencies.GetDefaultAsync(ct))?.Id ?? Currency.Eur;
            var openings = parsed.Rows.Where(r => r.Kind == ImportKind.Opening)
                .GroupBy(r => r.Own, StringComparer.OrdinalIgnoreCase).ToDictionary(g => g.Key, g => g.First(), StringComparer.OrdinalIgnoreCase);

            // Cuentas tuyas: las que existen se reutilizan; las que faltan se crean (corriente si no se sabe más).
            var createdAccounts = new List<string>();
            var own = new Dictionary<string, Account>(StringComparer.OrdinalIgnoreCase);
            async Task<Account> OwnAsync(string name, AccountKind? kind, string? currency)
            {
                if (own.TryGetValue(name, out var known)) return known;
                var account = await accounts.FindOwnByNameAsync(name, ct);
                if (account is null)
                {
                    var cur = currency is null ? defaultCurrency : Currency.Of(currency);
                    var opening = openings.TryGetValue(name, out var o) ? Money.Of(o.Amount, cur) : (Money?)null;
                    account = Account.Open(name, kind ?? AccountKind.Checking, cur, opening);
                    accounts.Add(account);
                    createdAccounts.Add(name.Trim());
                }
                return own[name] = account;
            }

            var keys = await ExistingKeysAsync(movements, ct);
            var matcher = await categoryResolver.LoadAsync(ct);
            var categoryIds = new Dictionary<string, CategoryId>(StringComparer.OrdinalIgnoreCase);
            var createdCategories = 0;
            var (imported, duplicates) = (0, 0);

            foreach (var row in movements)
            {
                try
                {
                    var mine = await OwnAsync(row.Own, row.OwnKind, row.Currency);
                    if (row.Currency is { } rc && Currency.Of(rc) != mine.Currency)
                    {
                        errors.Add(new(row.Line, Tr.T("«{0}» es una cuenta en {1} y el movimiento está en {2}.", mine.Name, mine.Currency, rc)));
                        continue;
                    }

                    Account source, destination;
                    switch (row.Kind)
                    {
                        case ImportKind.Expense:
                            source = mine;
                            destination = await ExternalAccounts.ResolveAsync(accounts, row.Other, AccountKind.Expense, mine.Currency, ct);
                            break;
                        case ImportKind.Income:
                            source = await ExternalAccounts.ResolveAsync(accounts, row.Other, AccountKind.Revenue, mine.Currency, ct);
                            destination = mine;
                            break;
                        default:
                            source = mine;
                            destination = await OwnAsync(row.Other!, row.OtherKind, row.ForeignCurrency ?? row.Currency);
                            break;
                    }

                    var description = string.IsNullOrWhiteSpace(row.Description) ? row.Other ?? string.Empty : row.Description;
                    var key = new TransactionKey(row.Date, row.Amount, source.Id, destination.Id, description.Trim());
                    if (keys.TryGetValue(key, out var left) && left > 0)
                    {
                        keys[key] = left - 1; // ya estaba: consume una de las copias existentes
                        duplicates++;
                        continue;
                    }

                    CategoryId? category = null;
                    if (row.Category is { } categoryName)
                    {
                        if (!categoryIds.TryGetValue(categoryName, out var id))
                        {
                            var found = await categories.FindByNameAsync(categoryName, ct);
                            if (found is null)
                            {
                                found = Category.Create(categoryName);
                                categories.Add(found);
                                createdCategories++;
                            }
                            categoryIds[categoryName] = id = found.Id;
                        }
                        category = id;
                    }

                    // Sin categoría en el archivo, se aplican tus reglas (el texto del comercio o de la descripción).
                    if (category is null && row.Kind != ImportKind.Transfer) category = matcher.Match(row.Other, description);

                    // Transferencia entre monedas: lo que recibe el destino viene en el archivo (foreign_amount).
                    var received = row.Kind == ImportKind.Transfer && destination.Currency != mine.Currency ? row.ForeignAmount : null;
                    transactions.Add(Transaction.Record(row.Date, description, Money.Of(row.Amount, mine.Currency), source, destination, category,
                        destinationAmount: received));
                    imported++;
                }
                catch (DomainException ex)
                {
                    errors.Add(new(row.Line, ex.Message));
                }
            }

            await uow.SaveChangesAsync(ct);
            return new ImportResult(imported, duplicates, parsed.Skipped, createdAccounts, createdCategories, errors.OrderBy(e => e.Line).Take(100).ToList());
        });

    /// <summary>Cuántas copias de cada movimiento hay ya guardadas en el rango del archivo.</summary>
    private async Task<Dictionary<TransactionKey, int>> ExistingKeysAsync(IReadOnlyList<ImportRow> rows, CancellationToken ct)
    {
        var existing = await transactions.ListKeysAsync(rows.Min(r => r.Date), rows.Max(r => r.Date), ct);
        var counts = new Dictionary<TransactionKey, int>();
        foreach (var k in existing) counts[k] = counts.GetValueOrDefault(k) + 1;
        return counts;
    }
}

internal static class ImportSupport
{
    /// <summary>En formato genérico u OFX, el nombre de la cuenta elegida; en Firefly no hace falta.</summary>
    public static async Task<Result<string?>> GenericAccountNameAsync(
        IAccountRepository accounts, ImportFormat format, AccountId? accountId, CancellationToken ct)
    {
        if (format == ImportFormat.Firefly) return (string?)null;
        if (accountId is not { } id) return Error.Validation("Elige la cuenta a la que pertenecen los movimientos.");
        var account = await accounts.GetAsync(id, ct);
        if (account is null || account.Group == AccountGroup.External) return Error.NotFound("La cuenta seleccionada no existe.");
        return account.Name;
    }
}
