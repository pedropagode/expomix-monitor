using System.Text.Json;
using System.IO;
using BambuMonitor.Data;
using Microsoft.Data.Sqlite;

namespace BambuMonitor.Services;

public sealed record RecordedChange(string Id, DateTime At, string Actor, string Action, bool Reversed,
    string? ReversedBy=null, string? ReversedAt=null);

public sealed class ChangeJournal(AppDbContext db)
{
    private sealed record Operation(string Id, string Actor, string Label);
    private sealed record Entry(string Table, string Key, string? Before, string? After);
    private static readonly AsyncLocal<Operation?> Current = new();
    private static readonly Dictionary<string, string> Tables = new()
    {
        ["Printers"] = "Id", ["Filaments"] = "Id", ["PrintJobs"] = "Id", ["MaintenanceTasks"] = "Id", ["Alerts"] = "Id",
        ["AppSettings"] = "Key"
    };

    internal static bool IsRecording => Current.Value != null;

    public static IDisposable Begin(string label)
    {
        var previous = Current.Value;
        if (previous == null && App.Accounts?.Current is { } account)
            Current.Value = new(Guid.NewGuid().ToString("N"), account.Username, label);
        return new ResetScope(previous);
    }

    private sealed class ResetScope(Operation? previous) : IDisposable
    {
        public void Dispose() => Current.Value = previous;
    }

    internal static void Initialize(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS UserChanges (
                Sequence INTEGER PRIMARY KEY AUTOINCREMENT,
                OperationId TEXT NOT NULL,
                At TEXT NOT NULL,
                Actor TEXT NOT NULL,
                Action TEXT NOT NULL,
                Target TEXT NOT NULL,
                RowKey TEXT NOT NULL,
                BeforeJson TEXT,
                AfterJson TEXT,
                Reversed INTEGER NOT NULL DEFAULT 0
            );
            CREATE INDEX IF NOT EXISTS IX_UserChanges_Operation ON UserChanges(OperationId);
            CREATE TABLE IF NOT EXISTS UndoAudit(OperationId TEXT PRIMARY KEY, Username TEXT NOT NULL, AtUtc TEXT NOT NULL);
            """;
        cmd.ExecuteNonQuery();
    }

    internal static void Attach(SqliteConnection conn)
    {
        if (Current.Value is not { } action) return;
        conn.CreateFunction("audit_id", () => action.Id);
        conn.CreateFunction("audit_actor", () => action.Actor);
        conn.CreateFunction("audit_action", () => action.Label);
        using var trigger = conn.CreateCommand();
        // TEMP triggers belong to this connection and never affect maintenance tools opening the database.
        trigger.CommandText = "PRAGMA recursive_triggers=ON;";
        trigger.ExecuteNonQuery();
        foreach (var (table, key) in Tables)
        {
            var columns = Columns(conn, table);
            if (columns.Count == 0) continue;
            string Row(string alias) => $"json_object({string.Join(",", columns.Select(c => $"'{c}',{alias}.\"{c}\""))})";
            foreach (var kind in new[] { "INSERT", "UPDATE", "DELETE" })
            {
                var alias = kind == "DELETE" ? "OLD" : "NEW";
                var before = kind == "INSERT" ? "NULL" : Row("OLD");
                var after = kind == "DELETE" ? "NULL" : Row("NEW");
                var filter = table == "AppSettings"
                    ? $" AND {alias}.\"{key}\" IN ('main','store:projects','store:component-health','store:local-accounts-v1','store:printer-filaments-v1')"
                    : "";
                var changed = table == "AppSettings" && kind == "UPDATE"
                    ? "OLD.JsonValue IS NOT NEW.JsonValue"
                    : $"{before} IS NOT {after}";
                trigger.CommandText = $"""
                    CREATE TEMP TRIGGER IF NOT EXISTS audit_{table}_{kind} AFTER {kind} ON main."{table}"
                    WHEN ({changed}){filter}
                    BEGIN
                        INSERT INTO UserChanges(OperationId,At,Actor,Action,Target,RowKey,BeforeJson,AfterJson)
                        VALUES(audit_id(),strftime('%Y-%m-%dT%H:%M:%fZ','now'),audit_actor(),audit_action(),'{table}',
                            {alias}."{key}",{before},{after});
                    END;
                    """;
                trigger.ExecuteNonQuery();
            }
        }
    }

    private static List<string> Columns(SqliteConnection conn, string table, SqliteTransaction? tx = null)
    {
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = $"PRAGMA table_info(\"{table}\");";
        using var reader = cmd.ExecuteReader();
        var columns = new List<string>();
        while (reader.Read()) columns.Add(reader.GetString(1));
        return columns;
    }

    public List<RecordedChange> Recent()
    {
        using var conn = db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            SELECT u.OperationId,u.At,u.Actor,u.Action,u.Reversed,a.Username,a.AtUtc FROM UserChanges u
            LEFT JOIN UndoAudit a ON a.OperationId=u.OperationId
            GROUP BY u.OperationId ORDER BY MAX(Sequence) DESC LIMIT 1500;
            """;
        using var r = cmd.ExecuteReader();
        var results = new List<RecordedChange>();
        while (r.Read())
            results.Add(new(r.GetString(0), DateTime.Parse(r.GetString(1)).ToLocalTime(), r.GetString(2),
                r.GetString(3), r.GetInt32(4) != 0,r.IsDBNull(5)?null:r.GetString(5),r.IsDBNull(6)?null:r.GetString(6)));
        return results;
    }

    public IReadOnlyCollection<string> Undo(string id,bool remote=false)
    {
        if (App.Accounts?.IsAdmin != true) throw new InvalidOperationException("Apenas Admin pode desfazer alterações.");
        using var conn = db.CreateConnection();
        using var tx = conn.BeginTransaction();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            SELECT Target,RowKey,BeforeJson,AfterJson FROM UserChanges
            WHERE OperationId=$id AND Reversed=0 ORDER BY Sequence DESC;
            """;
        cmd.Parameters.AddWithValue("$id", id);
        var entries = new List<Entry>();
        using (var reader = cmd.ExecuteReader())
        {
            while (reader.Read())
                entries.Add(new(reader.GetString(0), reader.GetString(1),
                    reader.IsDBNull(2) ? null : reader.GetString(2),
                    reader.IsDBNull(3) ? null : reader.GetString(3)));
        }
        if (entries.Count == 0) throw new InvalidOperationException("Esta ação já foi desfeita ou não está disponível.");
        if(remote && entries.Any(e=>e.Table is not ("Filaments" or "MaintenanceTasks" or "PrintJobs" or "Alerts")
            && !(e.Table=="AppSettings" && e.Key=="store:projects")))
            throw new InvalidOperationException("Desfaça esta alteração diretamente na central.");
        foreach (var entry in entries) Restore(conn, tx, entry);
        cmd.CommandText = "UPDATE UserChanges SET Reversed=1 WHERE OperationId=$id;";
        cmd.ExecuteNonQuery();
        cmd.CommandText="INSERT INTO UndoAudit VALUES($id,$actor,$time)";
        cmd.Parameters.AddWithValue("$actor",App.Accounts.Current!.Username);
        cmd.Parameters.AddWithValue("$time",DateTime.UtcNow.ToString("O"));
        cmd.ExecuteNonQuery();
        tx.Commit();
        App.Accounts.Audit($"Desfez a operação {id}.");
        return entries.Select(e => e.Table switch
        {
            "AppSettings" => e.Key,
            "Printers" => $"Printers:{e.Key}",
            _ => e.Table
        }).Distinct().ToList();
    }

    private static void Restore(SqliteConnection conn, SqliteTransaction tx, Entry entry)
    {
        if (!Tables.TryGetValue(entry.Table, out var key)) throw new InvalidDataException("Tipo de alteração inválido.");
        var table = entry.Table;
        var columns = Columns(conn, table, tx);
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.Parameters.AddWithValue("$key", entry.Key);
        var json = $"json_object({string.Join(",", columns.Select(c => $"'{c}',\"{c}\""))})";
        cmd.CommandText = $"SELECT {json} FROM \"{table}\" WHERE \"{key}\"=$key;";
        var current = cmd.ExecuteScalar() as string;
        static string? SettingsValue(string? row)
        {
            if (row == null) return null;
            using var doc = JsonDocument.Parse(row);
            return doc.RootElement.GetProperty("JsonValue").GetString();
        }
        var matches = table == "AppSettings" ? SettingsValue(current) == SettingsValue(entry.After) : current == entry.After;
        if (!matches)
            throw new InvalidOperationException("Este registro mudou depois da ação. Desfaça as alterações mais recentes primeiro.");
        if (table == "AppSettings" && entry.Key == "store:local-accounts-v1")
        {
            using var accountRow = JsonDocument.Parse(entry.Before ?? throw new InvalidOperationException("A base de contas deve ser mantida."));
            var users = JsonSerializer.Deserialize<List<LocalAccount>>(accountRow.RootElement.GetProperty("JsonValue").GetString()!);
            if (users?.Any(a => a.IsAdmin && a.Username == App.Accounts?.Current?.Username) != true)
                throw new InvalidOperationException("Entre com outra conta Admin para desfazer esta alteração.");
        }
        if (entry.Before == null)
        {
            cmd.CommandText = $"DELETE FROM \"{table}\" WHERE \"{key}\"=$key;";
            cmd.ExecuteNonQuery();
            return;
        }
        using var previous = JsonDocument.Parse(entry.Before);
        var parameters = columns.Select((_, i) => $"$v{i}").ToArray();
        for (int i = 0; i < columns.Count; i++)
        {
            var value = previous.RootElement.GetProperty(columns[i]);
            object data = value.ValueKind switch
            {
                JsonValueKind.Null => DBNull.Value,
                JsonValueKind.Number => value.TryGetInt64(out var number) ? (object)number : value.GetDouble(),
                JsonValueKind.String => value.GetString()!,
                _ => throw new InvalidDataException("Coluna inválida no registro de alterações.")
            };
            cmd.Parameters.AddWithValue(parameters[i], data);
        }
        cmd.CommandText = $"INSERT OR REPLACE INTO \"{table}\" ({string.Join(",", columns.Select(c => $"\"{c}\""))}) VALUES ({string.Join(",", parameters)});";
        cmd.ExecuteNonQuery();
    }
}
