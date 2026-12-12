using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Design;

namespace Contabot.Infrastructure.Persistence;

/// <summary>Solo para `dotnet ef`: no se usa en ejecución. La cadena real viene de la configuración.</summary>
internal sealed class DesignTimeFactory : IDesignTimeDbContextFactory<ContabotDbContext>
{
    public ContabotDbContext CreateDbContext(string[] args)
    {
        var options = new DbContextOptionsBuilder<ContabotDbContext>()
            .UseNpgsql("Host=localhost;Database=contabot_design")
            .Options;
        return new ContabotDbContext(options);
    }
}
