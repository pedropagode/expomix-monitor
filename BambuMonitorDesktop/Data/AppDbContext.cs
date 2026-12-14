using System.IO;
using BambuMonitor.Services;
using Microsoft.Data.Sqlite;

namespace BambuMonitor.Data;

public sealed class AppDbContext
{
    private readonly LoggingService _logger;
    public string DataDirectory { get; }
    public string DatabasePath { get; }
    public string BackupDirectory { get; }

    public AppDbContext(LoggingService logger)
        : this(logger, Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BambuMonitor"))
    {
    }

    internal AppDbContext(LoggingService logger, string dataDirectory)
    {
        _logger = logger;
        DataDirectory = dataDirectory;
        DatabasePath = Path.Combine(DataDirectory, "bambumonitor.db");
        BackupDirectory = Path.Combine(DataDirectory, "backups");
        Directory.CreateDirectory(DataDirectory);
        Directory.CreateDirectory(BackupDirectory);
    }

    public SqliteConnection CreateConnection()
    {
        var conn = new SqliteConnection($"Data Source={DatabasePath};Mode=ReadWriteCreate;Cache=Shared;Pooling={!ChangeJournal.IsRecording}");
        conn.Open();
        using var pragma = conn.CreateCommand();
        pragma.CommandText = "PRAGMA journal_mode=WAL; PRAGMA foreign_keys=ON; PRAGMA busy_timeout=4000;";
        pragma.ExecuteNonQuery();
        ChangeJournal.Attach(conn);
        return conn;
    }

    public void InitializeAndMigrate()
    {
        using var conn = CreateConnection();
        using var cmd = conn.CreateCommand();
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS SchemaVersion (
                Version INTEGER PRIMARY KEY,
                AppliedAt TEXT NOT NULL
            );
            """;
        cmd.ExecuteNonQuery();

        var currentVersion = GetCurrentVersion(conn);
        if (currentVersion < 1)
        {
            ApplyMigrationV1(conn);
            SetVersion(conn, 1);
            _logger.Info("Database", "Migração v1 aplicada com sucesso.");
        }
        if (currentVersion < 2)
        {
            if (currentVersion > 0)
                CreateBackup(Path.Combine(BackupDirectory, $"pre-schema-v2-{Guid.NewGuid():N}.db"));

            using var transaction = conn.BeginTransaction();
            using var migration = conn.CreateCommand();
            migration.Transaction = transaction;
            migration.CommandText = """
                ALTER TABLE PrintJobs ADD COLUMN FilamentSource TEXT NOT NULL DEFAULT '';
                ALTER TABLE PrintJobs ADD COLUMN AxisXMillimeters REAL;
                ALTER TABLE PrintJobs ADD COLUMN AxisYMillimeters REAL;
                ALTER TABLE PrintJobs ADD COLUMN AxisZMillimeters REAL;
                INSERT INTO SchemaVersion (Version, AppliedAt) VALUES (2, CURRENT_TIMESTAMP);
                """;
            migration.ExecuteNonQuery();
            transaction.Commit();
            _logger.Info("Database", "Migração v2 aplicada.");
        }
        if (currentVersion < 3)
        {
            if (currentVersion == 2)
                CreateBackup(Path.Combine(BackupDirectory, $"pre-schema-v3-{Guid.NewGuid():N}.db"));
            using var transaction = conn.BeginTransaction();
            using var migration = conn.CreateCommand();
            migration.Transaction = transaction;
            migration.CommandText = """
                ALTER TABLE Filaments ADD COLUMN CatalogSku TEXT NOT NULL DEFAULT '';
                ALTER TABLE Filaments ADD COLUMN CatalogLine TEXT NOT NULL DEFAULT '';
                INSERT INTO SchemaVersion (Version, AppliedAt) VALUES (3, CURRENT_TIMESTAMP);
                """;
            migration.ExecuteNonQuery();
            transaction.Commit();
        }
        if (currentVersion < 4)
        {
            if (currentVersion == 3)
                CreateBackup(Path.Combine(BackupDirectory, $"pre-schema-v4-{Guid.NewGuid():N}.db"));
            using var transaction = conn.BeginTransaction();
            using var migration = conn.CreateCommand();
            migration.Transaction = transaction;
            migration.CommandText = """
                ALTER TABLE PrintJobs ADD COLUMN FilamentSlotSnapshotJson TEXT;
                ALTER TABLE PrintJobs ADD COLUMN FilamentBreakdownJson TEXT;
                INSERT INTO SchemaVersion (Version, AppliedAt) VALUES (4, CURRENT_TIMESTAMP);
                """;
            migration.ExecuteNonQuery();
            transaction.Commit();
        }
        ChangeJournal.Initialize(conn);
    }

    private static int GetCurrentVersion(SqliteConnection conn)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "SELECT COALESCE(MAX(Version), 0) FROM SchemaVersion;";
        var result = cmd.ExecuteScalar();
        return Convert.ToInt32(result);
    }

    private static void SetVersion(SqliteConnection conn, int version)
    {
        using var cmd = conn.CreateCommand();
        cmd.CommandText = "INSERT OR REPLACE INTO SchemaVersion (Version, AppliedAt) VALUES ($v, $dt);";
        cmd.Parameters.AddWithValue("$v", version);
        cmd.Parameters.AddWithValue("$dt", DateTime.UtcNow.ToString("O"));
        cmd.ExecuteNonQuery();
    }

    private static void ApplyMigrationV1(SqliteConnection conn)
    {
        using var tx = conn.BeginTransaction();
        using var cmd = conn.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = """
            CREATE TABLE IF NOT EXISTS AppSettings (
                Key TEXT PRIMARY KEY,
                JsonValue TEXT NOT NULL,
                UpdatedAt TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS Printers (
                Id TEXT PRIMARY KEY,
                Name TEXT NOT NULL,
                TagCode TEXT NOT NULL DEFAULT '',
                Model TEXT NOT NULL DEFAULT 'Bambu Lab A1',
                IpAddress TEXT NOT NULL DEFAULT '',
                SerialNumber TEXT NOT NULL DEFAULT '',
                EncryptedAccessCode TEXT NOT NULL DEFAULT '',
                ConnectionType TEXT NOT NULL DEFAULT 'LAN (MQTT/TLS)',
                AccentColorHex TEXT NOT NULL DEFAULT '#3B82F6',
                IsDemo INTEGER NOT NULL DEFAULT 0,
                IsMonitoringEnabled INTEGER NOT NULL DEFAULT 1,
                NotificationsEnabled INTEGER NOT NULL DEFAULT 1,
                DefaultFilamentCostPerKg REAL NOT NULL DEFAULT 110.0,
                DefaultMaterial TEXT NOT NULL DEFAULT 'PLA',
                PowerWatts REAL NOT NULL DEFAULT 120.0,
                DisconnectAlertSeconds INTEGER NOT NULL DEFAULT 60,
                PauseAlertMinutes INTEGER NOT NULL DEFAULT 20,
                MaxNozzleTempAlert REAL NOT NULL DEFAULT 305.0,
                MaxBedTempAlert REAL NOT NULL DEFAULT 105.0,
                DefaultMaintenanceIntervalDays INTEGER NOT NULL DEFAULT 15,
                DefaultMaintenanceIntervalHours INTEGER NOT NULL DEFAULT 50,
                TotalPrintHours REAL NOT NULL DEFAULT 0,
                TotalCompletedJobs INTEGER NOT NULL DEFAULT 0,
                TotalFailedJobs INTEGER NOT NULL DEFAULT 0,
                CreatedAt TEXT NOT NULL
            );

            CREATE TABLE IF NOT EXISTS Filaments (
                Id TEXT PRIMARY KEY,
                Material TEXT NOT NULL,
                ColorName TEXT NOT NULL,
                ColorHex TEXT NOT NULL,
                Brand TEXT NOT NULL DEFAULT '',
                InitialGramsPerRoll REAL NOT NULL DEFAULT 1000.0,
                RemainingGrams REAL NOT NULL DEFAULT 1000.0,
                RollsCount INTEGER NOT NULL DEFAULT 1,
                PricePerKg REAL NOT NULL DEFAULT 110.0,
                DiameterMm REAL NOT NULL DEFAULT 1.75,
                AcquiredDate TEXT NOT NULL,
                Notes TEXT NOT NULL DEFAULT '',
                LowStockThresholdGrams REAL NOT NULL DEFAULT 250.0,
                IsDemo INTEGER NOT NULL DEFAULT 0
            );

            CREATE TABLE IF NOT EXISTS PrintJobs (
                Id TEXT PRIMARY KEY,
                PrinterId TEXT NOT NULL,
                PrinterName TEXT NOT NULL,
                JobName TEXT NOT NULL,
                Material TEXT NOT NULL,
                ColorHex TEXT NOT NULL,
                StartedAt TEXT NOT NULL,
                EndedAt TEXT,
                DurationMinutes INTEGER NOT NULL DEFAULT 0,
                FilamentGrams REAL NOT NULL DEFAULT 0,
                IsConsumptionEstimated INTEGER NOT NULL DEFAULT 1,
                FilamentCostBrl REAL NOT NULL DEFAULT 0,
                EnergyCostBrl REAL NOT NULL DEFAULT 0,
                OperationalCostBrl REAL NOT NULL DEFAULT 0,
                Outcome INTEGER NOT NULL DEFAULT 1,
                Notes TEXT NOT NULL DEFAULT '',
                IsDemo INTEGER NOT NULL DEFAULT 0
            );

            CREATE TABLE IF NOT EXISTS PrinterEvents (
                Id INTEGER PRIMARY KEY AUTOINCREMENT,
                PrinterId TEXT NOT NULL,
                PrinterName TEXT NOT NULL,
                Timestamp TEXT NOT NULL,
                EventType TEXT NOT NULL,
                Description TEXT NOT NULL,
                IsDemo INTEGER NOT NULL DEFAULT 0
            );

            CREATE TABLE IF NOT EXISTS Alerts (
                Id TEXT PRIMARY KEY,
                Timestamp TEXT NOT NULL,
                PrinterId TEXT NOT NULL,
                PrinterName TEXT NOT NULL,
                Category INTEGER NOT NULL,
                Severity INTEGER NOT NULL,
                Description TEXT NOT NULL,
                DedupeKey TEXT NOT NULL,
                IsAcknowledged INTEGER NOT NULL DEFAULT 0,
                IsDemo INTEGER NOT NULL DEFAULT 0
            );

            CREATE TABLE IF NOT EXISTS MaintenanceTasks (
                Id TEXT PRIMARY KEY,
                PrinterId TEXT NOT NULL DEFAULT '',
                PrinterName TEXT NOT NULL DEFAULT 'Todas / Geral',
                Title TEXT NOT NULL,
                Category TEXT NOT NULL,
                IntervalDays INTEGER NOT NULL DEFAULT 14,
                IntervalPrintHours INTEGER NOT NULL DEFAULT 50,
                LastExecutedAt TEXT,
                LastExecutedPrintHours REAL NOT NULL DEFAULT 0,
                Notes TEXT NOT NULL DEFAULT '',
                IsDemo INTEGER NOT NULL DEFAULT 0
            );

            CREATE INDEX IF NOT EXISTS IX_PrintJobs_StartedAt ON PrintJobs(StartedAt DESC);
            CREATE INDEX IF NOT EXISTS IX_Alerts_Timestamp ON Alerts(Timestamp DESC);
            CREATE INDEX IF NOT EXISTS IX_PrinterEvents_Timestamp ON PrinterEvents(Timestamp DESC);
            """;
        cmd.ExecuteNonQuery();
        tx.Commit();
    }

    public string CreateBackup(string? destinationPath = null)
    {
        var fileName = $"bambumonitor-backup-{DateTime.Now:yyyyMMdd-HHmmss}.db";
        var target = string.IsNullOrWhiteSpace(destinationPath)
            ? Path.Combine(BackupDirectory, fileName)
            : destinationPath;

        Directory.CreateDirectory(Path.GetDirectoryName(target)!);

        using var source = CreateConnection();
        using var dest = new SqliteConnection($"Data Source={target}");
        dest.Open();
        source.BackupDatabase(dest);
        _logger.Info("Backup", $"Backup SQLite criado em {target}");
        return target;
    }

    public void RestoreBackup(string backupFilePath)
    {
        if (!File.Exists(backupFilePath))
            throw new FileNotFoundException("Arquivo de backup não encontrado.", backupFilePath);

        // Validate backup SQLite integrity and required tables before replacing live DB
        using (var testConn = new SqliteConnection($"Data Source={backupFilePath};Mode=ReadOnly"))
        {
            testConn.Open();
            using var check = testConn.CreateCommand();
            check.CommandText = "SELECT COUNT(*) FROM sqlite_master WHERE type='table' AND name IN ('Printers','Filaments','AppSettings');";
            var tableCount = Convert.ToInt32(check.ExecuteScalar());
            if (tableCount < 3)
                throw new InvalidDataException("O arquivo selecionado não é um banco válido do EXPOMIX BAMBU.");
        }

        // Safety snapshot before restore
        CreateBackup(Path.Combine(BackupDirectory, $"pre-restore-{DateTime.Now:yyyyMMdd-HHmmss}.db"));

        SqliteConnection.ClearAllPools();
        using var source = new SqliteConnection($"Data Source={backupFilePath};Mode=ReadOnly");
        using var dest = CreateConnection();
        source.Open();
        source.BackupDatabase(dest);
        _logger.Info("Backup", $"Banco restaurado a partir de {backupFilePath}");
    }
}
