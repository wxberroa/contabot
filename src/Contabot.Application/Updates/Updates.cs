namespace Contabot.Application.Updates;

/// <summary>
/// Lo que se sabe de las versiones publicadas. <see cref="LatestServer"/> es la última versión de Contabot;
/// <see cref="LatestApp"/> la última que trae APK de Android (pueden diferir si una release no cambia la app).
/// </summary>
public sealed record UpdateInfo(
    string Current,
    string? LatestServer,
    string? LatestApp,
    string? ReleaseUrl,
    string? ApkUrl,
    DateTimeOffset? CheckedAt)
{
    public bool ServerUpdateAvailable => ReleaseVersion.IsNewer(LatestServer, Current);

    public static UpdateInfo Unknown(string current) => new(current, null, null, null, null, null);
}

/// <summary>Versión instalada y última publicada. Solo avisa: nunca actualiza nada por sí mismo.</summary>
public interface IUpdateChecker
{
    /// <summary>Lo último que se averiguó (sin esperar a la red). Con la comprobación desactivada, nunca hay versión nueva.</summary>
    UpdateInfo Current { get; }
}

/// <summary>Comparación de versiones «1.2.3» (con o sin «v» y sufijo «-pre»). Una versión de desarrollo («0.0.0-dev») no se compara.</summary>
public static class ReleaseVersion
{
    public static bool TryParse(string? text, out Version version, out bool prerelease)
    {
        version = new Version(0, 0, 0);
        prerelease = false;
        if (string.IsNullOrWhiteSpace(text)) return false;

        var core = text.Trim().TrimStart('v', 'V');
        var plus = core.IndexOf('+');
        if (plus >= 0) core = core[..plus];
        var dash = core.IndexOf('-');
        if (dash >= 0) { prerelease = true; core = core[..dash]; }
        if (!Version.TryParse(core, out var parsed) || parsed.Major < 0) return false;
        version = new Version(parsed.Major, Math.Max(parsed.Minor, 0), Math.Max(parsed.Build, 0));
        return true;
    }

    /// <summary>True si <paramref name="latest"/> es posterior a <paramref name="current"/>. Sin datos o con versión de desarrollo: false.</summary>
    public static bool IsNewer(string? latest, string? current)
    {
        if (!TryParse(latest, out var l, out var lPre) || lPre) return false;
        if (!TryParse(current, out var c, out _) || c == new Version(0, 0, 0)) return false;
        return l > c;
    }
}
