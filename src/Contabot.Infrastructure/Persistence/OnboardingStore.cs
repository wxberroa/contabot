using Contabot.Application.Abstractions;
using Contabot.Domain.Accounts;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Metadata.Builders;
using Microsoft.Extensions.DependencyInjection;

namespace Contabot.Infrastructure.Persistence;

/// <summary>Ajuste suelto del hogar (clave → valor). Solo infraestructura: no es parte del dominio financiero.</summary>
internal sealed class AppSetting
{
    public string Key { get; set; } = string.Empty;
    public string Value { get; set; } = string.Empty;
}

internal sealed class AppSettingConfiguration : IEntityTypeConfiguration<AppSetting>
{
    public void Configure(EntityTypeBuilder<AppSetting> b)
    {
        b.ToTable("settings");
        b.HasKey(x => x.Key);
        b.Property(x => x.Key).HasMaxLength(80);
        b.Property(x => x.Value).HasMaxLength(400).IsRequired();
    }
}

internal sealed class OnboardingService(ContabotDbContext db) : IOnboarding
{
    internal const string Key = "onboarding.completed";

    public Task<bool> IsCompletedAsync(CancellationToken ct = default) =>
        db.Settings.AsNoTracking().AnyAsync(s => s.Key == Key, ct);

    public async Task CompleteAsync(CancellationToken ct = default)
    {
        if (await db.Settings.AnyAsync(s => s.Key == Key, ct)) return;
        db.Settings.Add(new AppSetting { Key = Key, Value = DateTimeOffset.UtcNow.ToString("O") });
        await db.SaveChangesAsync(ct);
    }
}

public static class OnboardingSeeder
{
    /// <summary>
    /// Una instalación que ya tenía usuario y cuentas antes de existir la configuración guiada no la necesita:
    /// se da por completada para no estorbar a quien ya usa la aplicación.
    /// </summary>
    public static async Task SeedAsync(IServiceProvider services, bool usersExist)
    {
        var db = services.GetRequiredService<ContabotDbContext>();
        if (!usersExist || await db.Settings.AnyAsync(s => s.Key == OnboardingService.Key)) return;

        var hasAccounts = await db.Accounts.AnyAsync(a => a.Kind != AccountKind.Expense && a.Kind != AccountKind.Revenue);
        if (hasAccounts) await services.GetRequiredService<IOnboarding>().CompleteAsync();
    }
}
