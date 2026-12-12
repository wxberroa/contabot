using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Contabot.Infrastructure.Identity;

/// <summary>Solo para `dotnet ef`. En ejecución la cadena viene de la configuración.</summary>
internal sealed class IdentityDesignTimeFactory : IDesignTimeDbContextFactory<AppIdentityDbContext>
{
    public AppIdentityDbContext CreateDbContext(string[] args) =>
        new(new DbContextOptionsBuilder<AppIdentityDbContext>()
            .UseNpgsql("Host=localhost;Database=contabot_design", o => o.MigrationsHistoryTable("__ef_migrations", AppIdentityDbContext.Schema))
            .Options);
}
