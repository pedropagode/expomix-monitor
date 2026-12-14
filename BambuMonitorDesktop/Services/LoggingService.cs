using System.IO;
using System.Diagnostics;
using System.Text.RegularExpressions;

namespace BambuMonitor.Services;

public sealed partial class LoggingService
{
    private readonly string _logDir;
    private readonly object _lock = new();
    private const long MaxFileBytes = 4 * 1024 * 1024;
    private const int MaxFiles = 10;

    public string LogDirectory => _logDir;

    public LoggingService()
        : this(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "BambuMonitor", "logs"))
    {
    }

    internal LoggingService(string logDirectory)
    {
        _logDir = logDirectory;
        Directory.CreateDirectory(_logDir);
    }

    public void Debug(string category, string message) => Write("DEBUG", category, message);
    public void Info(string category, string message) => Write("INFO", category, message);
    public void Audit(string category, string message) => Write("AUDIT", category, message);
    public void Warn(string category, string message) => Write("WARN", category, message);
    public void Error(string category, string message, Exception? ex = null)
    {
        var full = ex == null ? message :
            $"{message} | exception={ex.GetType().FullName} | HRESULT=0x{ex.HResult:X8} | message={ex.Message}{Environment.NewLine}{ex}";
        Write("ERROR", category, full);
    }

    private void Write(string level, string category, string message)
    {
        try
        {
            var sanitized = RedactSecrets(message);
            var now = DateTimeOffset.Now;
            var line = $"[{now:yyyy-MM-dd HH:mm:ss.fff zzz}] [{level}] [{category}] [PID:{Environment.ProcessId}] [TID:{Environment.CurrentManagedThreadId}] {sanitized}{Environment.NewLine}";
            lock (_lock)
            {
                var currentPath = Path.Combine(_logDir, "bambumonitor.log");
                RotateIfNeeded(currentPath);
                File.AppendAllText(currentPath, line);
            }
        }
        catch
        {
            // Logging must never crash the desktop app.
        }
    }

    private void RotateIfNeeded(string currentPath)
    {
        if (!File.Exists(currentPath)) return;
        var info = new FileInfo(currentPath);
        if (info.Length < MaxFileBytes) return;

        for (int i = MaxFiles - 1; i >= 1; i--)
        {
            var src = Path.Combine(_logDir, $"bambumonitor.{i}.log");
            var dst = Path.Combine(_logDir, $"bambumonitor.{i + 1}.log");
            if (File.Exists(dst)) File.Delete(dst);
            if (File.Exists(src)) File.Move(src, dst);
        }

        var firstArchive = Path.Combine(_logDir, "bambumonitor.1.log");
        if (File.Exists(firstArchive)) File.Delete(firstArchive);
        File.Move(currentPath, firstArchive);
    }

    public static string RedactSecrets(string input)
    {
        if (string.IsNullOrEmpty(input)) return input;
        var s = AccessCodeRegex().Replace(input, "$1***REDACTED***");
        s = PasswordRegex().Replace(s, "$1***REDACTED***");
        return s;
    }

    [GeneratedRegex(@"(access[_\s-]?code\s*[:=]\s*[""']?)[^""'\s,}]+", RegexOptions.IgnoreCase)]
    private static partial Regex AccessCodeRegex();

    [GeneratedRegex(@"(password|token|secret\s*[:=]\s*[""']?)[^""'\s,}]+", RegexOptions.IgnoreCase)]
    private static partial Regex PasswordRegex();
}
