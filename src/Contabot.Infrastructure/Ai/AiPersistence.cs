using Contabot.Application.Ai;
using Contabot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Contabot.Infrastructure.Ai;

/// <summary>Ajustes de IA sobre la tabla de ajustes sueltos. La clave se guarda ya cifrada (la cifra quien llama).</summary>
internal sealed class AiSettingsStore(ContabotDbContext db) : IAiSettingsStore, IAiQueries
{
    private const string Prefix = "ai.";
    private const string EnabledKey = Prefix + "enabled", ProviderKey = Prefix + "provider", ModelKey = Prefix + "model",
        BaseUrlKey = Prefix + "baseurl", ApiKeyKey = Prefix + "key", ChatKey = Prefix + "chat";

    public async Task<AiStored> LoadAsync(CancellationToken ct = default)
    {
        var rows = await db.Settings.AsNoTracking().Where(s => s.Key.StartsWith(Prefix)).ToDictionaryAsync(s => s.Key, s => s.Value, ct);
        var provider = rows.TryGetValue(ProviderKey, out var p) && Enum.TryParse<AiProvider>(p, out var parsed) && Enum.IsDefined(parsed)
            ? parsed : AiConfig.Off.Provider;
        var model = rows.GetValueOrDefault(ModelKey) is { Length: > 0 } m ? m : AiProviders.DefaultModel(provider);
        var key = rows.GetValueOrDefault(ApiKeyKey) is { Length: > 0 } k ? k : null;
        var config = new AiConfig(rows.GetValueOrDefault(EnabledKey) == "1", provider, model, rows.GetValueOrDefault(BaseUrlKey) is { Length: > 0 } u ? u : null, key is not null,
            rows.GetValueOrDefault(ChatKey) == "1");
        return new AiStored(config, key);
    }

    async Task<AiConfig> IAiQueries.GetAsync(CancellationToken ct) => (await LoadAsync(ct)).Config;

    public async Task SaveAsync(AiStored value, CancellationToken ct = default)
    {
        var rows = await db.Settings.Where(s => s.Key.StartsWith(Prefix)).ToDictionaryAsync(s => s.Key, ct);
        Set(rows, EnabledKey, value.Config.Enabled ? "1" : "0");
        Set(rows, ProviderKey, value.Config.Provider.ToString());
        Set(rows, ModelKey, value.Config.Model);
        Set(rows, BaseUrlKey, value.Config.BaseUrl);
        Set(rows, ApiKeyKey, value.ProtectedKey);
        Set(rows, ChatKey, value.Config.ChatEnabled ? "1" : null);
        await db.SaveChangesAsync(ct);
    }

    /// <summary>Un valor vacío borra la fila: no se guardan ajustes en blanco.</summary>
    private void Set(Dictionary<string, AppSetting> rows, string key, string? value)
    {
        rows.TryGetValue(key, out var row);
        if (string.IsNullOrEmpty(value)) { if (row is not null) db.Settings.Remove(row); return; }
        if (row is null) db.Settings.Add(new AppSetting { Key = key, Value = value });
        else row.Value = value;
    }
}
