using System.Text.Json;
using Contabot.Application.Abstractions;
using Contabot.Application.Queries;
using Contabot.Domain.Notifications;
using Contabot.Infrastructure.Persistence;
using Microsoft.EntityFrameworkCore;

namespace Contabot.Infrastructure.Notifications;

internal sealed class NotificationChannelRepository(ContabotDbContext db) : INotificationChannelRepository
{
    public Task<NotificationChannel?> GetAsync(NotificationChannelId id, CancellationToken ct = default) =>
        db.NotificationChannels.FirstOrDefaultAsync(c => c.Id == id, ct);

    public async Task<IReadOnlyList<NotificationChannel>> ListEnabledAsync(CancellationToken ct = default) =>
        await db.NotificationChannels.Where(c => c.IsEnabled).OrderBy(c => c.Name).ToListAsync(ct);

    public void Add(NotificationChannel channel) => db.NotificationChannels.Add(channel);
    public void Remove(NotificationChannel channel) => db.NotificationChannels.Remove(channel);
}

/// <summary>Solo un administrador (o un proceso interno) ve los canales: aunque la pantalla falle, el servidor no los entrega.</summary>
internal sealed class NotificationQueries(ContabotDbContext db, ICurrentActor actors) : INotificationQueries
{
    public async Task<IReadOnlyList<NotificationChannelDto>> ListAsync(CancellationToken ct = default)
    {
        var actor = await actors.GetAsync(ct);
        if (!actor.IsSystem && actor.Role != AppRole.Admin) return [];

        var channels = await db.NotificationChannels.AsNoTracking().OrderBy(c => c.Name).ToListAsync(ct);
        return channels.Select(c =>
        {
            var secretKeys = NotificationChannel.Fields(c.Kind).Where(f => f.Secret).Select(f => f.Key).ToHashSet();
            return new NotificationChannelDto(
                c.Id, c.Kind, c.Name, c.IsEnabled,
                c.Settings.Where(p => !secretKeys.Contains(p.Key)).ToDictionary(p => p.Key, p => p.Value),
                c.Settings.Keys.Where(secretKeys.Contains).ToHashSet(),
                c.LastTestedAt, c.LastTestSucceeded, c.LastTestError);
        }).ToList();
    }
}

internal sealed class NotificationChannelIdConverter()
    : Microsoft.EntityFrameworkCore.Storage.ValueConversion.ValueConverter<NotificationChannelId, Guid>(
        id => id.Value, v => new NotificationChannelId(v));

internal sealed class NotificationChannelConfiguration
    : Microsoft.EntityFrameworkCore.IEntityTypeConfiguration<NotificationChannel>
{
    public void Configure(Microsoft.EntityFrameworkCore.Metadata.Builders.EntityTypeBuilder<NotificationChannel> b)
    {
        b.ToTable("notification_channels");
        b.HasKey(x => x.Id);
        b.Property(x => x.Name).HasMaxLength(NotificationChannel.MaxNameLength).IsRequired();
        b.Property(x => x.Kind).HasConversion<string>().HasMaxLength(20);
        b.Property(x => x.LastTestError).HasMaxLength(300);

        var comparer = new Microsoft.EntityFrameworkCore.ChangeTracking.ValueComparer<IReadOnlyDictionary<string, string>>(
            (a, c) => a != null && c != null && a.Count == c.Count && !a.Except(c).Any(),
            d => d.Aggregate(0, (h, p) => HashCode.Combine(h, p.Key, p.Value)),
            d => d.ToDictionary(p => p.Key, p => p.Value));
        b.Property(x => x.Settings)
            .HasConversion(
                d => JsonSerializer.Serialize(d, (JsonSerializerOptions?)null),
                s => (IReadOnlyDictionary<string, string>)(JsonSerializer.Deserialize<Dictionary<string, string>>(s, (JsonSerializerOptions?)null)
                     ?? new Dictionary<string, string>()),
                comparer)
            .HasColumnType("text").IsRequired();
        b.Ignore(x => x.DomainEvents);
    }
}

/// <summary>Preferencias y registro de recordatorios sobre la tabla de ajustes sueltos.</summary>
internal sealed class NotificationPreferences(ContabotDbContext db) : Application.Notifications.INotificationPreferences
{
    private const string Key = "notify.paymentReminders";

    public async Task<bool> PaymentRemindersEnabledAsync(CancellationToken ct = default) =>
        await db.Settings.AsNoTracking().Where(s => s.Key == Key).Select(s => s.Value).FirstOrDefaultAsync(ct) != "0";

    public async Task SetPaymentRemindersEnabledAsync(bool enabled, CancellationToken ct = default)
    {
        var setting = await db.Settings.FirstOrDefaultAsync(s => s.Key == Key, ct);
        if (setting is null) db.Settings.Add(new AppSetting { Key = Key, Value = enabled ? "1" : "0" });
        else setting.Value = enabled ? "1" : "0";
        await db.SaveChangesAsync(ct);
    }
}

internal sealed class ReminderLog(ContabotDbContext db) : Application.Notifications.IReminderLog
{
    private const string Prefix = "reminder:";

    public async Task<IReadOnlySet<string>> SentAsync(IReadOnlyCollection<string> keys, CancellationToken ct = default) =>
        (await db.Settings.AsNoTracking().Where(s => keys.Contains(s.Key)).Select(s => s.Key).ToListAsync(ct)).ToHashSet();

    public async Task MarkSentAsync(IReadOnlyCollection<string> keys, DateOnly today, CancellationToken ct = default)
    {
        foreach (var key in keys) db.Settings.Add(new AppSetting { Key = key, Value = today.ToString("yyyy-MM-dd") });

        // Los avisos de hace más de una semana ya no sirven para evitar repeticiones.
        var oldest = today.AddDays(-7).ToString("yyyy-MM-dd");
        var stale = await db.Settings.Where(s => s.Key.StartsWith(Prefix) && string.Compare(s.Value, oldest) < 0).ToListAsync(ct);
        db.Settings.RemoveRange(stale);
        await db.SaveChangesAsync(ct);
    }
}
