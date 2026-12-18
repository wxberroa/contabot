using Contabot.Application.Abstractions;
using Contabot.Domain.Security;
using Contabot.Domain.SharedKernel;
using Microsoft.AspNetCore.Identity.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore;

namespace Contabot.Infrastructure.Identity;

/// <summary>
/// Almacén de seguridad: usuarios (Identity) y tokens de API, en el esquema "identity" y con su propio
/// historial de migraciones. Es también la unidad de trabajo de seguridad y publica sus eventos de dominio.
/// </summary>
public sealed class AppIdentityDbContext(
    DbContextOptions<AppIdentityDbContext> options,
    IDomainEventDispatcher? dispatcher = null)
    : IdentityDbContext<ApplicationUser>(options), ISecurityUnitOfWork
{
    public const string Schema = "identity";

    public DbSet<ApiToken> ApiTokens => Set<ApiToken>();

    protected override void OnModelCreating(ModelBuilder builder)
    {
        base.OnModelCreating(builder);
        builder.HasDefaultSchema(Schema);
        builder.Entity<ApplicationUser>().Property(u => u.DisplayName).HasMaxLength(ApplicationUser.MaxDisplayNameLength).IsRequired();
        builder.Entity<ApplicationUser>().Property(u => u.Language).HasMaxLength(ApplicationUser.MaxLanguageLength);

        builder.Entity<ApiToken>(e =>
        {
            e.ToTable("api_tokens");
            e.HasKey(x => x.Id);
            e.Property(x => x.Id).HasConversion(id => id.Value, v => new ApiTokenId(v));
            e.Property(x => x.OwnerId).HasMaxLength(450).IsRequired();
            e.Property(x => x.Name).HasMaxLength(ApiToken.MaxNameLength).IsRequired();
            e.Property(x => x.PublicId).HasMaxLength(16).IsRequired();
            e.Property(x => x.SecretHash).HasMaxLength(32).IsRequired();
            e.Property(x => x.Scopes).HasConversion(s => s.ToStorage(), v => ApiScopes.FromStorage(v)).HasMaxLength(200).IsRequired();
            e.Property(x => x.LastUsedIp).HasMaxLength(45);
            e.Ignore(x => x.DomainEvents);
            e.Ignore(x => x.IsRevoked);
            e.HasIndex(x => x.PublicId).IsUnique();
            e.HasIndex(x => x.OwnerId);
            // Al borrar un usuario se borran sus tokens.
            e.HasOne<ApplicationUser>().WithMany().HasForeignKey(x => x.OwnerId).OnDelete(DeleteBehavior.Cascade);
        });
    }

    public override async Task<int> SaveChangesAsync(CancellationToken ct = default)
    {
        var roots = ChangeTracker.Entries<IHasDomainEvents>().Select(e => e.Entity).Where(e => e.DomainEvents.Count > 0).ToList();
        var events = roots.SelectMany(r => r.DomainEvents).ToList();
        foreach (var root in roots) root.ClearDomainEvents();

        var written = await base.SaveChangesAsync(ct);

        if (dispatcher is not null && events.Count > 0)
            await dispatcher.DispatchAsync(events, ct);
        return written;
    }
}
