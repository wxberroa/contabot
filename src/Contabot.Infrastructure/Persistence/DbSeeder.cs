using Contabot.Domain.Categories;
using Contabot.Domain.Currencies;
using Contabot.Domain.SharedKernel;
using Microsoft.EntityFrameworkCore;

namespace Contabot.Infrastructure.Persistence;

public static class DbSeeder
{
    private static readonly (string Name, string Color)[] DefaultCategories =
    [
        ("Alimentación", "#43A047"), ("Vivienda", "#5E35B1"), ("Transporte", "#1E88E5"),
        ("Ocio", "#E53935"), ("Salud", "#00ACC1"), ("Suscripciones", "#FB8C00"),
        ("Ropa", "#D81B60"), ("Educación", "#6D4C41"), ("Intereses y comisiones", "#757575"),
        ("Otros", "#9E9E9E"),
    ];

    public static async Task SeedAsync(ContabotDbContext db, CancellationToken ct = default)
    {
        await SeedCategoriesAsync(db, ct);
        await SeedCurrenciesAsync(db, ct);
    }

    private static async Task SeedCategoriesAsync(ContabotDbContext db, CancellationToken ct)
    {
        if (await db.Categories.AnyAsync(ct)) return;
        db.Categories.AddRange(DefaultCategories.Select(c => Category.Create(c.Name, c.Color)));
        await db.SaveChangesAsync(ct);
    }

    /// <summary>
    /// Idempotente: añade las divisas que falten (también las que lleguen en futuras versiones) y nunca pisa lo
    /// que la persona haya cambiado (activas, predeterminada, símbolos propios).
    /// </summary>
    private static async Task SeedCurrenciesAsync(ContabotDbContext db, CancellationToken ct)
    {
        var existing = await db.Currencies.ToDictionaryAsync(c => c.Id.Code, ct);
        var firstRun = existing.Count == 0;

        foreach (var entry in CurrencyCatalogData.All.Where(e => !existing.ContainsKey(e.Code)))
        {
            var currency = CurrencyDefinition.Create(Currency.Of(entry.Code), entry.Name, entry.Symbol, entry.Country, entry.Decimals);
            // Solo la primera vez se activan las habituales: después, lo que se desactive se queda desactivado.
            if (firstRun && CurrencyCatalogData.EnabledByDefault.Contains(entry.Code)) currency.Enable();
            if (firstRun && entry.Code == CurrencyCatalogData.DefaultCode) currency.MakeDefault();
            db.Currencies.Add(currency);
            existing[entry.Code] = currency;
        }

        // Cuentas ya existentes en divisas que no estén (o estén inactivas): deben seguir funcionando.
        var used = await db.Accounts.Select(a => a.Currency).Distinct().ToListAsync(ct);
        foreach (var code in used.Select(c => c.Code))
        {
            if (!existing.TryGetValue(code, out var currency))
            {
                currency = CurrencyDefinition.Create(Currency.Of(code), code, code, string.Empty);
                db.Currencies.Add(currency);
                existing[code] = currency;
            }
            currency.Enable();
        }

        // Debe haber siempre una predeterminada.
        if (!existing.Values.Any(c => c.IsDefault) && existing.TryGetValue(CurrencyCatalogData.DefaultCode, out var fallback))
            fallback.MakeDefault();

        await db.SaveChangesAsync(ct);
    }
}
