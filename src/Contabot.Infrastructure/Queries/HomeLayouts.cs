using Contabot.Application.Planning;
using Contabot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Contabot.Infrastructure.Queries;

/// <summary>El orden del Resumen de cada persona, en la tabla de ajustes sueltos (una fila por usuario).</summary>
internal sealed class HomeLayouts(ContabotDbContext db) : IHomeLayouts
{
    private static string KeyOf(string userId) => "home." + userId;

    public async Task<HomeLayout> GetAsync(string userId, CancellationToken ct = default) =>
        HomeLayout.Parse(await db.Settings.AsNoTracking().Where(s => s.Key == KeyOf(userId)).Select(s => s.Value).FirstOrDefaultAsync(ct));

    public async Task SaveAsync(string userId, HomeLayout layout, CancellationToken ct = default)
    {
        var row = await db.Settings.FirstOrDefaultAsync(s => s.Key == KeyOf(userId), ct);
        // El orden por defecto no se guarda: así un bloque nuevo de una versión futura aparece donde toca.
        if (layout.Serialize() == HomeLayout.Default.Serialize())
        {
            if (row is not null) db.Settings.Remove(row);
        }
        else if (row is null) db.Settings.Add(new AppSetting { Key = KeyOf(userId), Value = layout.Serialize() });
        else row.Value = layout.Serialize();
        await db.SaveChangesAsync(ct);
    }
}
