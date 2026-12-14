using System.Text.Json;
using BambuMonitor.Services;

namespace BambuMonitor.Data.Repositories;

/// <summary>
/// Armazenamento genérico chave→JSON no mesmo banco SQLite (tabela AppSettings, prefixo "store:").
/// Usado por módulos novos (projetos, saúde de componentes, estatísticas de energia) sem exigir
/// alteração de esquema; entra automaticamente em backups e restaurações do banco.
/// </summary>
public sealed class JsonStoreRepository
{
    private readonly AppDbContext _db;
    private readonly LoggingService _logger;
    private static readonly JsonSerializerOptions Opts = new() { WriteIndented = false };

    public JsonStoreRepository(AppDbContext db, LoggingService logger)
    {
        _db = db;
        _logger = logger;
    }

    public T Load<T>(string key, Func<T> factory, bool strict = false)
    {
        try
        {
            using var conn = _db.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT JsonValue FROM AppSettings WHERE Key = $k;";
            cmd.Parameters.AddWithValue("$k", "store:" + key);
            var raw = cmd.ExecuteScalar() as string;
            if (!string.IsNullOrWhiteSpace(raw))
            {
                var value = JsonSerializer.Deserialize<T>(raw, Opts);
                if (value != null) return value;
            }
        }
        catch (Exception ex) when (!strict)
        {
            _logger.Error("JsonStore", $"Falha ao carregar '{key}'", ex);
        }
        return factory();
    }

    public void Save<T>(string key, T value, bool strict = false)
    {
        try
        {
            using var conn = _db.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO AppSettings (Key, JsonValue, UpdatedAt)
                VALUES ($k, $json, $dt)
                ON CONFLICT(Key) DO UPDATE SET JsonValue = excluded.JsonValue, UpdatedAt = excluded.UpdatedAt;
                """;
            cmd.Parameters.AddWithValue("$k", "store:" + key);
            cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(value, Opts));
            cmd.Parameters.AddWithValue("$dt", DateTime.UtcNow.ToString("O"));
            cmd.ExecuteNonQuery();
        }
        catch (Exception ex) when (!strict)
        {
            _logger.Error("JsonStore", $"Falha ao salvar '{key}'", ex);
        }
    }
}
