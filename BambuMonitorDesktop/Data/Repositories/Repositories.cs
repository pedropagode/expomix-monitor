using System.IO;
using System.Text.Json;
using BambuMonitor.Models;
using BambuMonitor.Services;
using Microsoft.Data.Sqlite;

namespace BambuMonitor.Data.Repositories;

public sealed class SettingsRepository
{
    private readonly AppDbContext _db;
    private readonly LoggingService _logger;
    private static readonly JsonSerializerOptions JsonOpts = new() { WriteIndented = false };

    public SettingsRepository(AppDbContext db, LoggingService logger)
    {
        _db = db;
        _logger = logger;
    }

    public AppSettings Load()
    {
        try
        {
            using var conn = _db.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = "SELECT JsonValue FROM AppSettings WHERE Key = 'main';";
            var raw = cmd.ExecuteScalar() as string;
            if (!string.IsNullOrWhiteSpace(raw))
            {
                var loaded = JsonSerializer.Deserialize<AppSettings>(raw, JsonOpts);
                if (loaded != null) return EnsureDefaults(loaded);
            }
        }
        catch (Exception ex)
        {
            _logger.Error("SettingsRepo", "Falha ao carregar configurações do SQLite", ex);
        }

        return EnsureDefaults(new AppSettings());
    }

    public void Save(AppSettings settings)
    {
        try
        {
            using var conn = _db.CreateConnection();
            using var cmd = conn.CreateCommand();
            cmd.CommandText = """
                INSERT INTO AppSettings (Key, JsonValue, UpdatedAt)
                VALUES ('main', $json, $dt)
                ON CONFLICT(Key) DO UPDATE SET JsonValue = excluded.JsonValue, UpdatedAt = excluded.UpdatedAt;
                """;
            cmd.Parameters.AddWithValue("$json", JsonSerializer.Serialize(settings, JsonOpts));
            cmd.Parameters.AddWithValue("$dt", DateTime.UtcNow.ToString("O"));
            cmd.ExecuteNonQuery();
        }
        catch (Exception ex)
        {
            _logger.Error("SettingsRepo", "Falha ao salvar configurações no SQLite", ex);
        }
    }

    private static AppSettings EnsureDefaults(AppSettings s)
    {
        s.Layout ??= new DashboardLayoutConfig();
        if (s.Layout.Cards.Count == 0)
            s.Layout.Cards = new DashboardLayoutConfig().Cards;
        s.Costs ??= new CostSettings();
        s.Notifications ??= new NotificationPreferences();
        s.Windows ??= new WindowsPreferences();
        s.Palette ??= new ThemePalette();
        s.RefreshIntervalSeconds = Math.Clamp(s.RefreshIntervalSeconds, 1, 60);
        return s;
    }
}

public sealed class PrinterRepository
{
    private readonly AppDbContext _db;

    public PrinterRepository(AppDbContext db) => _db = db;

    public List<PrinterModel> GetAll()
    {
        var list = new List<PrinterModel>();
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM Printers ORDER BY IsDemo ASC, Name ASC;";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            var isDemo = r.GetInt32(r.GetOrdinal("IsDemo")) == 1;
            list.Add(new PrinterModel
            {
                Id = r.GetString(r.GetOrdinal("Id")),
                Name = r.GetString(r.GetOrdinal("Name")),
                TagCode = r.GetString(r.GetOrdinal("TagCode")),
                Model = r.GetString(r.GetOrdinal("Model")),
                IpAddress = r.GetString(r.GetOrdinal("IpAddress")),
                SerialNumber = r.GetString(r.GetOrdinal("SerialNumber")),
                EncryptedAccessCode = r.GetString(r.GetOrdinal("EncryptedAccessCode")),
                ConnectionType = r.GetString(r.GetOrdinal("ConnectionType")),
                AccentColorHex = r.GetString(r.GetOrdinal("AccentColorHex")),
                IsDemo = isDemo,
                IsMonitoringEnabled = r.GetInt32(r.GetOrdinal("IsMonitoringEnabled")) == 1,
                NotificationsEnabled = r.GetInt32(r.GetOrdinal("NotificationsEnabled")) == 1,
                DefaultFilamentCostPerKg = r.GetDouble(r.GetOrdinal("DefaultFilamentCostPerKg")),
                DefaultMaterial = r.GetString(r.GetOrdinal("DefaultMaterial")),
                PowerWatts = r.GetDouble(r.GetOrdinal("PowerWatts")),
                DisconnectAlertSeconds = r.GetInt32(r.GetOrdinal("DisconnectAlertSeconds")),
                PauseAlertMinutes = r.GetInt32(r.GetOrdinal("PauseAlertMinutes")),
                MaxNozzleTempAlert = r.GetDouble(r.GetOrdinal("MaxNozzleTempAlert")),
                MaxBedTempAlert = r.GetDouble(r.GetOrdinal("MaxBedTempAlert")),
                DefaultMaintenanceIntervalDays = r.GetInt32(r.GetOrdinal("DefaultMaintenanceIntervalDays")),
                DefaultMaintenanceIntervalHours = r.GetInt32(r.GetOrdinal("DefaultMaintenanceIntervalHours")),
                TotalPrintHours = r.GetDouble(r.GetOrdinal("TotalPrintHours")),
                TotalCompletedJobs = r.GetInt32(r.GetOrdinal("TotalCompletedJobs")),
                TotalFailedJobs = r.GetInt32(r.GetOrdinal("TotalFailedJobs")),
                Status = isDemo ? PrinterStatus.Idle : PrinterStatus.Disconnected,
                StatusLabel = isDemo ? "Ociosa" : "Aguardando conexão",
                LanState = LanConnectionState.Disconnected,
                LanStateLabel = isDemo ? "Simulação DEMO" : "Desconectado"
            });
        }
        return list;
    }

    public void Upsert(PrinterModel p)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Printers (
                Id, Name, TagCode, Model, IpAddress, SerialNumber, EncryptedAccessCode,
                ConnectionType, AccentColorHex, IsDemo, IsMonitoringEnabled, NotificationsEnabled,
                DefaultFilamentCostPerKg, DefaultMaterial, PowerWatts, DisconnectAlertSeconds,
                PauseAlertMinutes, MaxNozzleTempAlert, MaxBedTempAlert, DefaultMaintenanceIntervalDays,
                DefaultMaintenanceIntervalHours, TotalPrintHours, TotalCompletedJobs, TotalFailedJobs, CreatedAt
            ) VALUES (
                $id, $name, $tag, $model, $ip, $serial, $code,
                $conn, $color, $demo, $mon, $notif,
                $cost, $mat, $watts, $discSec,
                $pauseMin, $maxNoz, $maxBed, $mDays,
                $mHours, $totHrs, $totComp, $totFail, $created
            )
            ON CONFLICT(Id) DO UPDATE SET
                Name=excluded.Name, TagCode=excluded.TagCode, Model=excluded.Model,
                IpAddress=excluded.IpAddress, SerialNumber=excluded.SerialNumber,
                EncryptedAccessCode=excluded.EncryptedAccessCode, ConnectionType=excluded.ConnectionType,
                AccentColorHex=excluded.AccentColorHex, IsDemo=excluded.IsDemo,
                IsMonitoringEnabled=excluded.IsMonitoringEnabled, NotificationsEnabled=excluded.NotificationsEnabled,
                DefaultFilamentCostPerKg=excluded.DefaultFilamentCostPerKg, DefaultMaterial=excluded.DefaultMaterial,
                PowerWatts=excluded.PowerWatts, DisconnectAlertSeconds=excluded.DisconnectAlertSeconds,
                PauseAlertMinutes=excluded.PauseAlertMinutes, MaxNozzleTempAlert=excluded.MaxNozzleTempAlert,
                MaxBedTempAlert=excluded.MaxBedTempAlert, DefaultMaintenanceIntervalDays=excluded.DefaultMaintenanceIntervalDays,
                DefaultMaintenanceIntervalHours=excluded.DefaultMaintenanceIntervalHours,
                TotalPrintHours=excluded.TotalPrintHours, TotalCompletedJobs=excluded.TotalCompletedJobs,
                TotalFailedJobs=excluded.TotalFailedJobs;
            """;
        cmd.Parameters.AddWithValue("$id", p.Id);
        cmd.Parameters.AddWithValue("$name", p.Name);
        cmd.Parameters.AddWithValue("$tag", p.TagCode ?? string.Empty);
        cmd.Parameters.AddWithValue("$model", p.Model ?? "Bambu Lab A1");
        cmd.Parameters.AddWithValue("$ip", p.IpAddress ?? string.Empty);
        cmd.Parameters.AddWithValue("$serial", p.SerialNumber ?? string.Empty);
        cmd.Parameters.AddWithValue("$code", p.EncryptedAccessCode ?? string.Empty);
        cmd.Parameters.AddWithValue("$conn", p.ConnectionType ?? "LAN (MQTT/TLS)");
        cmd.Parameters.AddWithValue("$color", p.AccentColorHex ?? "#3B82F6");
        cmd.Parameters.AddWithValue("$demo", p.IsDemo ? 1 : 0);
        cmd.Parameters.AddWithValue("$mon", p.IsMonitoringEnabled ? 1 : 0);
        cmd.Parameters.AddWithValue("$notif", p.NotificationsEnabled ? 1 : 0);
        cmd.Parameters.AddWithValue("$cost", p.DefaultFilamentCostPerKg);
        cmd.Parameters.AddWithValue("$mat", p.DefaultMaterial ?? "PLA");
        cmd.Parameters.AddWithValue("$watts", p.PowerWatts);
        cmd.Parameters.AddWithValue("$discSec", p.DisconnectAlertSeconds);
        cmd.Parameters.AddWithValue("$pauseMin", p.PauseAlertMinutes);
        cmd.Parameters.AddWithValue("$maxNoz", p.MaxNozzleTempAlert);
        cmd.Parameters.AddWithValue("$maxBed", p.MaxBedTempAlert);
        cmd.Parameters.AddWithValue("$mDays", p.DefaultMaintenanceIntervalDays);
        cmd.Parameters.AddWithValue("$mHours", p.DefaultMaintenanceIntervalHours);
        cmd.Parameters.AddWithValue("$totHrs", p.TotalPrintHours);
        cmd.Parameters.AddWithValue("$totComp", p.TotalCompletedJobs);
        cmd.Parameters.AddWithValue("$totFail", p.TotalFailedJobs);
        cmd.Parameters.AddWithValue("$created", DateTime.UtcNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    public void Delete(string printerId)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM Printers WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", printerId);
        cmd.ExecuteNonQuery();
    }

    public void DeleteAllDemo()
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM Printers WHERE IsDemo = 1;";
        cmd.ExecuteNonQuery();
    }
}

public sealed class FilamentRepository
{
    private readonly AppDbContext _db;

    public FilamentRepository(AppDbContext db) => _db = db;

    public List<FilamentRollModel> GetAll()
    {
        var list = new List<FilamentRollModel>();
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM Filaments ORDER BY Material ASC, ColorName ASC;";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new FilamentRollModel
            {
                Id = r.GetString(r.GetOrdinal("Id")),
                Material = r.GetString(r.GetOrdinal("Material")),
                ColorName = r.GetString(r.GetOrdinal("ColorName")),
                ColorHex = r.GetString(r.GetOrdinal("ColorHex")),
                Brand = r.GetString(r.GetOrdinal("Brand")),
                InitialGramsPerRoll = r.GetDouble(r.GetOrdinal("InitialGramsPerRoll")),
                RemainingGrams = r.GetDouble(r.GetOrdinal("RemainingGrams")),
                RollsCount = r.GetInt32(r.GetOrdinal("RollsCount")),
                PricePerKg = r.GetDouble(r.GetOrdinal("PricePerKg")),
                DiameterMm = r.GetDouble(r.GetOrdinal("DiameterMm")),
                AcquiredDate = DateTime.TryParse(r.GetString(r.GetOrdinal("AcquiredDate")), out var dt) ? dt : DateTime.Today,
                Notes = r.GetString(r.GetOrdinal("Notes")),
                CatalogSku = r.GetString(r.GetOrdinal("CatalogSku")),
                CatalogLine = r.GetString(r.GetOrdinal("CatalogLine")),
                LowStockThresholdGrams = r.GetDouble(r.GetOrdinal("LowStockThresholdGrams")),
                IsDemo = r.GetInt32(r.GetOrdinal("IsDemo")) == 1
            });
        }
        return list;
    }

    public void Upsert(FilamentRollModel f)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO Filaments (
                Id, Material, ColorName, ColorHex, Brand, InitialGramsPerRoll,
                RemainingGrams, RollsCount, PricePerKg, DiameterMm, AcquiredDate,
                Notes, LowStockThresholdGrams, IsDemo, CatalogSku, CatalogLine
            ) VALUES (
                $id, $mat, $color, $hex, $brand, $initG,
                $remG, $rolls, $price, $diam, $acq,
                $notes, $thresh, $demo, $sku, $line
            )
            ON CONFLICT(Id) DO UPDATE SET
                Material=excluded.Material, ColorName=excluded.ColorName, ColorHex=excluded.ColorHex,
                Brand=excluded.Brand, InitialGramsPerRoll=excluded.InitialGramsPerRoll,
                RemainingGrams=excluded.RemainingGrams, RollsCount=excluded.RollsCount,
                PricePerKg=excluded.PricePerKg, DiameterMm=excluded.DiameterMm,
                AcquiredDate=excluded.AcquiredDate, Notes=excluded.Notes,
                LowStockThresholdGrams=excluded.LowStockThresholdGrams, IsDemo=excluded.IsDemo, CatalogSku=excluded.CatalogSku, CatalogLine=excluded.CatalogLine;
            """;
        cmd.Parameters.AddWithValue("$id", f.Id);
        cmd.Parameters.AddWithValue("$mat", f.Material);
        cmd.Parameters.AddWithValue("$color", f.ColorName);
        cmd.Parameters.AddWithValue("$hex", f.ColorHex);
        cmd.Parameters.AddWithValue("$brand", f.Brand ?? string.Empty);
        cmd.Parameters.AddWithValue("$initG", f.InitialGramsPerRoll);
        cmd.Parameters.AddWithValue("$remG", f.RemainingGrams);
        cmd.Parameters.AddWithValue("$rolls", f.RollsCount);
        cmd.Parameters.AddWithValue("$price", f.PricePerKg);
        cmd.Parameters.AddWithValue("$diam", f.DiameterMm);
        cmd.Parameters.AddWithValue("$acq", f.AcquiredDate.ToString("yyyy-MM-dd"));
        cmd.Parameters.AddWithValue("$notes", f.Notes ?? string.Empty);
        cmd.Parameters.AddWithValue("$thresh", f.LowStockThresholdGrams);
        cmd.Parameters.AddWithValue("$sku", f.CatalogSku);
        cmd.Parameters.AddWithValue("$line", f.CatalogLine);
        cmd.Parameters.AddWithValue("$demo", f.IsDemo ? 1 : 0);
        cmd.ExecuteNonQuery();
    }

    public void Delete(string id)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM Filaments WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public void DeleteAllDemo()
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM Filaments WHERE IsDemo = 1;";
        cmd.ExecuteNonQuery();
    }
}

public sealed class JobHistoryRepository
{
    private readonly AppDbContext _db;

    public JobHistoryRepository(AppDbContext db) => _db = db;

    // Histórico completo: a manutenção por percurso precisa considerar todas as impressões,
    // não apenas as 500 mais recentes. Passe limit > 0 somente quando uma tela pedir paginação.
    public List<PrintJobRecord> GetAll(int limit = 0)
    {
        var list = new List<PrintJobRecord>();
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = limit > 0
            ? "SELECT * FROM PrintJobs ORDER BY StartedAt DESC LIMIT $lim;"
            : "SELECT * FROM PrintJobs ORDER BY StartedAt DESC;";
        if (limit > 0) cmd.Parameters.AddWithValue("$lim", limit);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new PrintJobRecord
            {
                Id = r.GetString(r.GetOrdinal("Id")),
                PrinterId = r.GetString(r.GetOrdinal("PrinterId")),
                PrinterName = r.GetString(r.GetOrdinal("PrinterName")),
                JobName = r.GetString(r.GetOrdinal("JobName")),
                Material = r.GetString(r.GetOrdinal("Material")),
                ColorHex = r.GetString(r.GetOrdinal("ColorHex")),
                StartedAt = DateTime.Parse(r.GetString(r.GetOrdinal("StartedAt"))),
                EndedAt = r.IsDBNull(r.GetOrdinal("EndedAt")) ? null : DateTime.Parse(r.GetString(r.GetOrdinal("EndedAt"))),
                DurationMinutes = r.GetInt32(r.GetOrdinal("DurationMinutes")),
                FilamentGrams = r.GetDouble(r.GetOrdinal("FilamentGrams")),
                FilamentSource = r.GetString(r.GetOrdinal("FilamentSource")),
                FilamentSlotSnapshotJson = r["FilamentSlotSnapshotJson"] as string,
                FilamentBreakdownJson = r["FilamentBreakdownJson"] as string,
                AxisXMillimeters = r["AxisXMillimeters"] as double?,
                AxisYMillimeters = r["AxisYMillimeters"] as double?,
                AxisZMillimeters = r["AxisZMillimeters"] as double?,
                IsConsumptionEstimated = r.GetInt32(r.GetOrdinal("IsConsumptionEstimated")) == 1,
                FilamentCostBrl = r.GetDouble(r.GetOrdinal("FilamentCostBrl")),
                EnergyCostBrl = r.GetDouble(r.GetOrdinal("EnergyCostBrl")),
                OperationalCostBrl = r.GetDouble(r.GetOrdinal("OperationalCostBrl")),
                Outcome = (JobOutcome)r.GetInt32(r.GetOrdinal("Outcome")),
                Notes = r.GetString(r.GetOrdinal("Notes")),
                IsDemo = r.GetInt32(r.GetOrdinal("IsDemo")) == 1
            });
        }
        return list;
    }

    public void Insert(PrintJobRecord j)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT OR REPLACE INTO PrintJobs (
                Id, PrinterId, PrinterName, JobName, Material, ColorHex,
                StartedAt, EndedAt, DurationMinutes, FilamentGrams, IsConsumptionEstimated,
                FilamentCostBrl, EnergyCostBrl, OperationalCostBrl, Outcome, Notes, IsDemo, FilamentSource, AxisXMillimeters, AxisYMillimeters, AxisZMillimeters, FilamentSlotSnapshotJson, FilamentBreakdownJson
            ) VALUES (
                $id, $pid, $pname, $jname, $mat, $hex,
                $start, $end, $dur, $grams, $est,
                $fcost, $ecost, $ocost, $out, $notes, $demo, $source, $axisX, $axisY, $axisZ, $snapshot, $breakdown
            );
            """;
        cmd.Parameters.AddWithValue("$id", j.Id);
        cmd.Parameters.AddWithValue("$pid", j.PrinterId);
        cmd.Parameters.AddWithValue("$pname", j.PrinterName);
        cmd.Parameters.AddWithValue("$jname", j.JobName);
        cmd.Parameters.AddWithValue("$mat", j.Material);
        cmd.Parameters.AddWithValue("$hex", j.ColorHex);
        cmd.Parameters.AddWithValue("$start", j.StartedAt.ToString("O"));
        cmd.Parameters.AddWithValue("$end", (object?)j.EndedAt?.ToString("O") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$dur", j.DurationMinutes);
        cmd.Parameters.AddWithValue("$grams", j.FilamentGrams);
        cmd.Parameters.AddWithValue("$source", j.FilamentSource);
        cmd.Parameters.AddWithValue("$snapshot", (object?)j.FilamentSlotSnapshotJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$breakdown", (object?)j.FilamentBreakdownJson ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$axisX", (object?)j.AxisXMillimeters ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$axisY", (object?)j.AxisYMillimeters ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$axisZ", (object?)j.AxisZMillimeters ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$est", j.IsConsumptionEstimated ? 1 : 0);
        cmd.Parameters.AddWithValue("$fcost", j.FilamentCostBrl);
        cmd.Parameters.AddWithValue("$ecost", j.EnergyCostBrl);
        cmd.Parameters.AddWithValue("$ocost", j.OperationalCostBrl);
        cmd.Parameters.AddWithValue("$out", (int)j.Outcome);
        cmd.Parameters.AddWithValue("$notes", j.Notes ?? string.Empty);
        cmd.Parameters.AddWithValue("$demo", j.IsDemo ? 1 : 0);
        cmd.ExecuteNonQuery();
    }

    public void Delete(string id)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM PrintJobs WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public void AddEvent(PrinterEventRecord ev)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO PrinterEvents (PrinterId, PrinterName, Timestamp, EventType, Description, IsDemo)
            VALUES ($pid, $pname, $ts, $type, $desc, $demo);
            """;
        cmd.Parameters.AddWithValue("$pid", ev.PrinterId);
        cmd.Parameters.AddWithValue("$pname", ev.PrinterName);
        cmd.Parameters.AddWithValue("$ts", ev.Timestamp.ToString("O"));
        cmd.Parameters.AddWithValue("$type", ev.EventType);
        cmd.Parameters.AddWithValue("$desc", ev.Description);
        cmd.Parameters.AddWithValue("$demo", ev.IsDemo ? 1 : 0);
        cmd.ExecuteNonQuery();
    }

    public List<PrinterEventRecord> GetEvents(string? printerId = null, int limit = 200)
    {
        var list = new List<PrinterEventRecord>();
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = string.IsNullOrWhiteSpace(printerId)
            ? "SELECT * FROM PrinterEvents ORDER BY Timestamp DESC LIMIT $lim;"
            : "SELECT * FROM PrinterEvents WHERE PrinterId = $pid ORDER BY Timestamp DESC LIMIT $lim;";
        if (!string.IsNullOrWhiteSpace(printerId))
            cmd.Parameters.AddWithValue("$pid", printerId);
        cmd.Parameters.AddWithValue("$lim", limit);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new PrinterEventRecord
            {
                Id = r.GetInt64(r.GetOrdinal("Id")),
                PrinterId = r.GetString(r.GetOrdinal("PrinterId")),
                PrinterName = r.GetString(r.GetOrdinal("PrinterName")),
                Timestamp = DateTime.Parse(r.GetString(r.GetOrdinal("Timestamp"))),
                EventType = r.GetString(r.GetOrdinal("EventType")),
                Description = r.GetString(r.GetOrdinal("Description")),
                IsDemo = r.GetInt32(r.GetOrdinal("IsDemo")) == 1
            });
        }
        return list;
    }

    public void DeleteAllDemo()
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM PrintJobs WHERE IsDemo = 1; DELETE FROM PrinterEvents WHERE IsDemo = 1;";
        cmd.ExecuteNonQuery();
    }
}

public sealed class AlertRepository
{
    private readonly AppDbContext _db;

    public AlertRepository(AppDbContext db) => _db = db;

    public List<AlertItem> GetAll(int limit = 250)
    {
        var list = new List<AlertItem>();
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM Alerts ORDER BY Timestamp DESC LIMIT $lim;";
        cmd.Parameters.AddWithValue("$lim", limit);
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new AlertItem
            {
                Id = r.GetString(r.GetOrdinal("Id")),
                Timestamp = DateTime.Parse(r.GetString(r.GetOrdinal("Timestamp"))),
                PrinterId = r.GetString(r.GetOrdinal("PrinterId")),
                PrinterName = r.GetString(r.GetOrdinal("PrinterName")),
                Category = (AlertCategory)r.GetInt32(r.GetOrdinal("Category")),
                Severity = (AlertSeverity)r.GetInt32(r.GetOrdinal("Severity")),
                Description = r.GetString(r.GetOrdinal("Description")),
                DedupeKey = r.GetString(r.GetOrdinal("DedupeKey")),
                IsAcknowledged = r.GetInt32(r.GetOrdinal("IsAcknowledged")) == 1,
                IsDemo = r.GetInt32(r.GetOrdinal("IsDemo")) == 1
            });
        }
        return list;
    }

    public bool ExistsByDedupeKey(string dedupeKey)
    {
        if (string.IsNullOrWhiteSpace(dedupeKey)) return false;
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM Alerts WHERE DedupeKey = $key LIMIT 1;";
        cmd.Parameters.AddWithValue("$key", dedupeKey);
        return cmd.ExecuteScalar() is not null;
    }

    public bool ExistsUnacknowledgedByDedupeKey(string dedupeKey)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT 1 FROM Alerts WHERE DedupeKey = $key AND IsAcknowledged = 0 LIMIT 1;";
        cmd.Parameters.AddWithValue("$key", dedupeKey);
        return cmd.ExecuteScalar() is not null;
    }

    public void Insert(AlertItem a)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT OR REPLACE INTO Alerts (Id, Timestamp, PrinterId, PrinterName, Category, Severity, Description, DedupeKey, IsAcknowledged, IsDemo)
            VALUES ($id, $ts, $pid, $pname, $cat, $sev, $desc, $key, $ack, $demo);
            """;
        cmd.Parameters.AddWithValue("$id", a.Id);
        cmd.Parameters.AddWithValue("$ts", a.Timestamp.ToString("O"));
        cmd.Parameters.AddWithValue("$pid", a.PrinterId);
        cmd.Parameters.AddWithValue("$pname", a.PrinterName);
        cmd.Parameters.AddWithValue("$cat", (int)a.Category);
        cmd.Parameters.AddWithValue("$sev", (int)a.Severity);
        cmd.Parameters.AddWithValue("$desc", a.Description);
        cmd.Parameters.AddWithValue("$key", a.DedupeKey);
        cmd.Parameters.AddWithValue("$ack", a.IsAcknowledged ? 1 : 0);
        cmd.Parameters.AddWithValue("$demo", a.IsDemo ? 1 : 0);
        cmd.ExecuteNonQuery();
    }

    public void SetAcknowledged(string id, bool ack)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE Alerts SET IsAcknowledged = $ack WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$ack", ack ? 1 : 0);
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public int DeleteAcknowledged()
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM Alerts WHERE IsAcknowledged = 1;";
        return cmd.ExecuteNonQuery();
    }

    public void AcknowledgeAll()
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "UPDATE Alerts SET IsAcknowledged = 1;";
        cmd.ExecuteNonQuery();
    }

    public void DeleteAllDemo()
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM Alerts WHERE IsDemo = 1;";
        cmd.ExecuteNonQuery();
    }
}

public sealed class MaintenanceRepository
{
    private readonly AppDbContext _db;

    public MaintenanceRepository(AppDbContext db) => _db = db;

    public List<MaintenanceTask> GetAll()
    {
        var list = new List<MaintenanceTask>();
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT * FROM MaintenanceTasks ORDER BY Title ASC;";
        using var r = cmd.ExecuteReader();
        while (r.Read())
        {
            list.Add(new MaintenanceTask
            {
                Id = r.GetString(r.GetOrdinal("Id")),
                PrinterId = r.GetString(r.GetOrdinal("PrinterId")),
                PrinterName = r.GetString(r.GetOrdinal("PrinterName")),
                Title = r.GetString(r.GetOrdinal("Title")),
                Category = r.GetString(r.GetOrdinal("Category")),
                IntervalDays = r.GetInt32(r.GetOrdinal("IntervalDays")),
                IntervalPrintHours = r.GetInt32(r.GetOrdinal("IntervalPrintHours")),
                LastExecutedAt = r.IsDBNull(r.GetOrdinal("LastExecutedAt")) ? null : DateTime.Parse(r.GetString(r.GetOrdinal("LastExecutedAt"))),
                LastExecutedPrintHours = r.GetDouble(r.GetOrdinal("LastExecutedPrintHours")),
                Notes = r.GetString(r.GetOrdinal("Notes")),
                IsDemo = r.GetInt32(r.GetOrdinal("IsDemo")) == 1
            });
        }
        return list;
    }

    public void Upsert(MaintenanceTask t)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            INSERT INTO MaintenanceTasks (Id, PrinterId, PrinterName, Title, Category, IntervalDays, IntervalPrintHours, LastExecutedAt, LastExecutedPrintHours, Notes, IsDemo)
            VALUES ($id, $pid, $pname, $title, $cat, $days, $hrs, $lastAt, $lastHrs, $notes, $demo)
            ON CONFLICT(Id) DO UPDATE SET
                PrinterId=excluded.PrinterId, PrinterName=excluded.PrinterName, Title=excluded.Title,
                Category=excluded.Category, IntervalDays=excluded.IntervalDays,
                IntervalPrintHours=excluded.IntervalPrintHours, LastExecutedAt=excluded.LastExecutedAt,
                LastExecutedPrintHours=excluded.LastExecutedPrintHours, Notes=excluded.Notes, IsDemo=excluded.IsDemo;
            """;
        cmd.Parameters.AddWithValue("$id", t.Id);
        cmd.Parameters.AddWithValue("$pid", t.PrinterId ?? string.Empty);
        cmd.Parameters.AddWithValue("$pname", t.PrinterName ?? "Todas / Geral");
        cmd.Parameters.AddWithValue("$title", t.Title);
        cmd.Parameters.AddWithValue("$cat", t.Category);
        cmd.Parameters.AddWithValue("$days", t.IntervalDays);
        cmd.Parameters.AddWithValue("$hrs", t.IntervalPrintHours);
        cmd.Parameters.AddWithValue("$lastAt", (object?)t.LastExecutedAt?.ToString("O") ?? DBNull.Value);
        cmd.Parameters.AddWithValue("$lastHrs", t.LastExecutedPrintHours);
        cmd.Parameters.AddWithValue("$notes", t.Notes ?? string.Empty);
        cmd.Parameters.AddWithValue("$demo", t.IsDemo ? 1 : 0);
        cmd.ExecuteNonQuery();
    }

    public void Delete(string id)
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM MaintenanceTasks WHERE Id = $id;";
        cmd.Parameters.AddWithValue("$id", id);
        cmd.ExecuteNonQuery();
    }

    public void DeleteAllDemo()
    {
        using var conn = _db.CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "DELETE FROM MaintenanceTasks WHERE IsDemo = 1;";
        cmd.ExecuteNonQuery();
    }
}
