using System.Data.Common;
using System.Text.Json;
using System.Text.Json.Nodes;
using Contabot.Application.Abstractions;
using Contabot.Application.Respaldo;
using Contabot.Application.Notifications;
using Microsoft.EntityFrameworkCore;
using Npgsql;

namespace Contabot.Infrastructure.Persistence;

/// <summary>
/// Copia y restauración de TODA la base (esquemas «public» e «identity»), tabla por tabla y sin conocer cada entidad:
/// una tabla nueva entra sola en el respaldo. Solo se trata aparte lo que depende del servidor: los secretos de los
/// canales de notificación, que se cifran con las claves de protección de datos de esta instalación.
/// </summary>
internal sealed class BackupStore(ContabotDbContext db, ISecretProtector protector) : IBackupStore
{
    private static readonly string[] Schemas = ["public", "identity"];
    private const string SecretMarker = "\u0001ctb-secret:";

    private readonly record struct Table(string Schema, string Name)
    {
        public string Key => $"{Schema}.{Name}";
        public string Sql => $"\"{Schema}\".\"{Name}\"";
    }

    public async Task<BackupSnapshot> ReadAsync(CancellationToken ct = default)
    {
        var conn = await OpenAsync(ct);
        var tables = await ListTablesAsync(conn, null, ct);
        var data = new Dictionary<string, string>();
        foreach (var t in tables)
        {
            var json = (string)(await Scalar(conn, null, $"SELECT coalesce(jsonb_agg(to_jsonb(t)), '[]'::jsonb)::text FROM {t.Sql} t", ct))!;
            data[t.Key] = t.Key == "public.notification_channels" ? ExposeSecrets(json) : json;
        }
        return new BackupSnapshot(BackupSnapshot.CurrentFormat, DateTimeOffset.UtcNow, await MigrationsAsync(conn, null, ct), data);
    }

    public async Task<Result<RestoreSummary>> ReplaceAllAsync(BackupSnapshot snapshot, CancellationToken ct = default)
    {
        if (snapshot.Format != BackupSnapshot.CurrentFormat)
            return Error.Validation("El respaldo es de un formato que esta versión no entiende.");

        var conn = await OpenAsync(ct);
        var tables = await ListTablesAsync(conn, null, ct);
        var current = await MigrationsAsync(conn, null, ct);
        // Un respaldo de una versión ANTERIOR se puede cargar (las columnas nuevas toman su valor por defecto);
        // uno de una versión posterior no: esta instalación no conoce lo que añadió.
        if (snapshot.Migrations.Except(current).Any())
            return Error.Validation("El respaldo es de una versión más nueva de Contabot que esta. Actualiza Contabot y vuelve a intentarlo.");

        await using var tx = await conn.BeginTransactionAsync(ct);
        var rows = 0;
        try
        {
            await Exec(conn, tx, $"TRUNCATE {string.Join(", ", tables.Select(t => t.Sql))} RESTART IDENTITY CASCADE", ct);
            foreach (var t in await InDependencyOrderAsync(conn, tx, tables, ct))
            {
                if (!snapshot.Tables.TryGetValue(t.Key, out var json)) continue; // tabla nueva en esta versión: queda vacía
                if (t.Key == "public.notification_channels") json = ProtectSecrets(json);
                using var doc = JsonDocument.Parse(json);
                var count = doc.RootElement.GetArrayLength();
                if (count == 0) continue;

                // Solo las columnas que existen en el respaldo Y en esta versión; las demás usan su valor por defecto.
                var inBackup = doc.RootElement[0].EnumerateObject().Select(p => p.Name).ToHashSet();
                var columns = (await ColumnsAsync(conn, tx, t, ct)).Where(inBackup.Contains).Select(c => $"\"{c}\"").ToList();
                var list = string.Join(", ", columns);

                await using var cmd = new NpgsqlCommand(
                    $"INSERT INTO {t.Sql} ({list}) OVERRIDING SYSTEM VALUE SELECT {list} FROM jsonb_populate_recordset(NULL::{t.Sql}, @j)", conn, tx);
                cmd.Parameters.Add(new NpgsqlParameter("j", NpgsqlTypes.NpgsqlDbType.Jsonb) { Value = json });
                await cmd.ExecuteNonQueryAsync(ct);
                rows += count;
            }
            await ResetSequencesAsync(conn, tx, tables, ct);
            await tx.CommitAsync(ct);
        }
        catch (PostgresException e)
        {
            await tx.RollbackAsync(ct);
            return Error.Validation("No se pudo restaurar (no se cambió nada): {0}", e.MessageText);
        }
        db.ChangeTracker.Clear();
        return new RestoreSummary(tables.Count, rows);
    }

    // ---- secretos de canales -----------------------------------------------------------------------------------------

    /// <summary>Los secretos salen en claro (el respaldo va cifrado con contraseña) para poder abrirlos en otro servidor.</summary>
    private string ExposeSecrets(string tableJson) => MapSettings(tableJson, value =>
    {
        try { return protector.Unprotect(value) is { } plain ? SecretMarker + plain : value; }
        catch (Exception) { return value; }
    });

    private string ProtectSecrets(string tableJson) => MapSettings(tableJson, value =>
        value.StartsWith(SecretMarker, StringComparison.Ordinal) ? protector.Protect(value[SecretMarker.Length..]) : value);

    private static string MapSettings(string tableJson, Func<string, string> map)
    {
        var rows = JsonNode.Parse(tableJson)!.AsArray();
        foreach (var row in rows.OfType<JsonObject>())
        {
            var key = row.Select(p => p.Key).FirstOrDefault(k => k.Equals("settings", StringComparison.OrdinalIgnoreCase));
            if (key is null || row[key]?.GetValue<string>() is not { } text) continue;
            var settings = JsonNode.Parse(text)?.AsObject();
            if (settings is null) continue;
            foreach (var p in settings.ToList())
                if (p.Value?.GetValue<string>() is { } v) settings[p.Key] = map(v);
            row[key] = settings.ToJsonString();
        }
        return rows.ToJsonString();
    }

    // ---- SQL auxiliar --------------------------------------------------------------------------------------------------

    private async Task<NpgsqlConnection> OpenAsync(CancellationToken ct)
    {
        var conn = (NpgsqlConnection)db.Database.GetDbConnection();
        if (conn.State != System.Data.ConnectionState.Open) await conn.OpenAsync(ct);
        return conn;
    }

    private static async Task<object?> Scalar(NpgsqlConnection conn, DbTransaction? tx, string sql, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, conn, (NpgsqlTransaction?)tx);
        return await cmd.ExecuteScalarAsync(ct);
    }

    private static async Task Exec(NpgsqlConnection conn, DbTransaction? tx, string sql, CancellationToken ct)
    {
        await using var cmd = new NpgsqlCommand(sql, conn, (NpgsqlTransaction?)tx);
        await cmd.ExecuteNonQueryAsync(ct);
    }

    private static async Task<List<Table>> ListTablesAsync(NpgsqlConnection conn, DbTransaction? tx, CancellationToken ct)
    {
        var list = new List<Table>();
        await using var cmd = new NpgsqlCommand(
            "SELECT table_schema, table_name FROM information_schema.tables WHERE table_type = 'BASE TABLE' " +
            "AND table_schema = ANY(@s) AND left(table_name, 2) <> '__' AND table_name <> 'idempotency_keys' ORDER BY 1, 2", conn, (NpgsqlTransaction?)tx);
        cmd.Parameters.AddWithValue("s", Schemas);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) list.Add(new Table(r.GetString(0), r.GetString(1)));
        return list;
    }

    private static async Task<List<string>> ColumnsAsync(NpgsqlConnection conn, DbTransaction tx, Table t, CancellationToken ct)
    {
        var cols = new List<string>();
        await using var cmd = new NpgsqlCommand(
            "SELECT column_name FROM information_schema.columns WHERE table_schema = @s AND table_name = @t AND is_generated = 'NEVER' ORDER BY ordinal_position",
            conn, (NpgsqlTransaction)tx);
        cmd.Parameters.AddWithValue("s", t.Schema);
        cmd.Parameters.AddWithValue("t", t.Name);
        await using var r = await cmd.ExecuteReaderAsync(ct);
        while (await r.ReadAsync(ct)) cols.Add(r.GetString(0));
        return cols;
    }

    private static async Task<List<string>> MigrationsAsync(NpgsqlConnection conn, DbTransaction? tx, CancellationToken ct)
    {
        var ids = new List<string>();
        foreach (var (schema, table) in new[] { ("public", "__EFMigrationsHistory"), ("identity", "__ef_migrations") })
        {
            await using var cmd = new NpgsqlCommand($"SELECT \"MigrationId\" FROM \"{schema}\".\"{table}\"", conn, (NpgsqlTransaction?)tx);
            await using var r = await cmd.ExecuteReaderAsync(ct);
            while (await r.ReadAsync(ct)) ids.Add($"{schema}:{r.GetString(0)}");
        }
        return ids;
    }

    /// <summary>Primero las tablas de las que otras dependen (claves foráneas). Las autorreferencias se resuelven dentro de una sola sentencia.</summary>
    private static async Task<List<Table>> InDependencyOrderAsync(NpgsqlConnection conn, DbTransaction tx, List<Table> tables, CancellationToken ct)
    {
        var deps = tables.ToDictionary(t => t.Key, _ => new HashSet<string>());
        await using (var cmd = new NpgsqlCommand(
            "SELECT n1.nspname, c1.relname, n2.nspname, c2.relname FROM pg_constraint k " +
            "JOIN pg_class c1 ON c1.oid = k.conrelid JOIN pg_namespace n1 ON n1.oid = c1.relnamespace " +
            "JOIN pg_class c2 ON c2.oid = k.confrelid JOIN pg_namespace n2 ON n2.oid = c2.relnamespace WHERE k.contype = 'f'", conn, (NpgsqlTransaction)tx))
        await using (var r = await cmd.ExecuteReaderAsync(ct))
            while (await r.ReadAsync(ct))
            {
                var (child, parent) = ($"{r.GetString(0)}.{r.GetString(1)}", $"{r.GetString(2)}.{r.GetString(3)}");
                if (child != parent && deps.ContainsKey(child) && deps.ContainsKey(parent)) deps[child].Add(parent);
            }

        var ordered = new List<Table>();
        var pending = tables.ToList();
        while (pending.Count > 0)
        {
            var ready = pending.Where(t => deps[t.Key].All(d => ordered.Any(o => o.Key == d))).ToList();
            if (ready.Count == 0) ready = [pending[0]]; // ciclo: se intenta igual
            ordered.AddRange(ready);
            pending.RemoveAll(ready.Contains);
        }
        return ordered;
    }

    private static async Task ResetSequencesAsync(NpgsqlConnection conn, DbTransaction tx, List<Table> tables, CancellationToken ct)
    {
        foreach (var t in tables)
        {
            var cols = new List<string>();
            await using (var cmd = new NpgsqlCommand(
                "SELECT a.attname FROM pg_attribute a WHERE a.attrelid = @t::regclass AND a.attnum > 0 AND NOT a.attisdropped " +
                "AND pg_get_serial_sequence(@t, a.attname) IS NOT NULL", conn, (NpgsqlTransaction)tx))
            {
                cmd.Parameters.AddWithValue("t", t.Sql);
                await using var r = await cmd.ExecuteReaderAsync(ct);
                while (await r.ReadAsync(ct)) cols.Add(r.GetString(0));
            }
            foreach (var col in cols)
                await Exec(conn, tx,
                    $"SELECT setval(pg_get_serial_sequence('{t.Sql.Replace("'", "''")}', '{col.Replace("'", "''")}'), " +
                    $"coalesce((SELECT max(\"{col}\") FROM {t.Sql}), 1), (SELECT max(\"{col}\") FROM {t.Sql}) IS NOT NULL)", ct);
        }
    }
}
