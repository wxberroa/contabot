namespace Contabot.Tests.Integration;

/// <summary>
/// Pruebas contra PostgreSQL real. Se activan definiendo la variable de entorno
/// CONTABOT_TEST_SERVER (p. ej. "Host=localhost;Port=5432;Username=contabot;Password=...").
/// Sin ella se omiten, para no exigir infraestructura en cada máquina.
/// </summary>
public sealed class RequiresDatabaseFactAttribute : FactAttribute
{
    public const string Variable = "CONTABOT_TEST_SERVER";

    public RequiresDatabaseFactAttribute()
    {
        if (string.IsNullOrWhiteSpace(Environment.GetEnvironmentVariable(Variable)))
            Skip = $"Define {Variable} para ejecutar las pruebas de integración.";
    }
}
