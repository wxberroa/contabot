using Contabot.Application.Updates;

namespace Contabot.Tests.Updates;

public sealed class ReleaseVersionTests
{
    [Theory]
    [InlineData("v0.0.6", "0.0.5", true)]
    [InlineData("0.1.0", "0.0.9", true)]
    [InlineData("v1.0.0", "0.9.9+abc123", true)]
    [InlineData("0.0.5", "0.0.5", false)]
    [InlineData("0.0.4", "0.0.5", false)]
    [InlineData("0.0.6-rc1", "0.0.5", false)]   // una prerelease no se anuncia
    [InlineData("0.0.6", "0.0.0-dev", false)]   // una compilación de desarrollo no se compara
    [InlineData(null, "0.0.5", false)]
    [InlineData("basura", "0.0.5", false)]
    public void Compara_versiones(string? latest, string? current, bool expected) =>
        Assert.Equal(expected, ReleaseVersion.IsNewer(latest, current));

    [Fact]
    public void Sin_datos_no_hay_actualizacion() =>
        Assert.False(UpdateInfo.Unknown("0.0.5").ServerUpdateAvailable);
}
