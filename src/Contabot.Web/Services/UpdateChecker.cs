using System.Reflection;
using System.Text.Json;
using Contabot.Application.Updates;

namespace Contabot.Web.Services;

/// <summary>
/// Pregunta a GitHub cada 12 horas si hay una versión nueva y guarda la respuesta. Solo avisa. Contacta únicamente con
/// api.github.com (repositorio público), sin enviar nada de la instalación: ni usuarios, ni datos, ni dirección.
/// Se desactiva con <c>Updates:Check=false</c>.
/// </summary>
internal sealed class UpdateChecker(IConfiguration config, IHttpClientFactory http, TimeProvider clock, ILogger<UpdateChecker> logger)
    : BackgroundService, IUpdateChecker
{
    public const string ClientName = "updates";
    private static readonly TimeSpan Every = TimeSpan.FromHours(12), RetryAfterFailure = TimeSpan.FromHours(1);

    private readonly string _current = ReadCurrent();
    private volatile UpdateInfo _info = UpdateInfo.Unknown(ReadCurrent());

    public UpdateInfo Current => _info;

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!config.GetValue("Updates:Check", true) || !ReleaseVersion.TryParse(_current, out _, out _)) return;
        var repository = config["Updates:Repository"] is { Length: > 0 } r ? r : "wxberroa/contabot";

        await Task.Delay(TimeSpan.FromSeconds(30), stoppingToken); // sin frenar el arranque
        while (!stoppingToken.IsCancellationRequested)
        {
            var ok = await CheckAsync(repository, stoppingToken);
            await Task.Delay(ok ? Every : RetryAfterFailure, stoppingToken);
        }
    }

    private async Task<bool> CheckAsync(string repository, CancellationToken ct)
    {
        try
        {
            using var client = http.CreateClient(ClientName);
            using var response = await client.GetAsync($"https://api.github.com/repos/{repository}/releases?per_page=15", ct);
            response.EnsureSuccessStatusCode();
            using var doc = await JsonDocument.ParseAsync(await response.Content.ReadAsStreamAsync(ct), cancellationToken: ct);

            string? server = null, app = null, url = null, apk = null;
            foreach (var release in doc.RootElement.EnumerateArray())
            {
                if (release.GetProperty("draft").GetBoolean() || release.GetProperty("prerelease").GetBoolean()) continue;
                var tag = release.GetProperty("tag_name").GetString();
                if (!ReleaseVersion.TryParse(tag, out _, out var pre) || pre) continue;
                var version = tag!.TrimStart('v', 'V');

                if (server is null) { server = version; url = release.GetProperty("html_url").GetString(); }
                if (app is null && release.GetProperty("assets").EnumerateArray()
                        .FirstOrDefault(a => a.GetProperty("name").GetString()?.EndsWith(".apk", StringComparison.OrdinalIgnoreCase) == true)
                    is { ValueKind: JsonValueKind.Object } asset)
                {
                    app = version;
                    apk = asset.GetProperty("browser_download_url").GetString();
                }
                if (server is not null && app is not null) break;
            }
            _info = new UpdateInfo(_current, server, app, url, apk, clock.GetUtcNow());
            return true;
        }
        catch (Exception e) when (e is HttpRequestException or JsonException or KeyNotFoundException or InvalidOperationException or TaskCanceledException)
        {
            logger.LogInformation("No se pudo comprobar si hay una versión nueva: {Message}", e.Message);
            return false;
        }
    }

    private static string ReadCurrent() =>
        Assembly.GetEntryAssembly()?.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion?.Split('+')[0] ?? "0.0.0-dev";
}
