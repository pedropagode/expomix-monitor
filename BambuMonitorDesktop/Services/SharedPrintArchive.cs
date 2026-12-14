using System.IO;
using System.Security.Cryptography;

namespace BambuMonitor.Services;

/// <summary>Publishes complete print files without moving the local database.</summary>
internal static class SharedPrintArchive
{
    internal static string DefaultRoot => Environment.GetEnvironmentVariable("EXPOMIX_ARCHIVE_PATH")
        ?? throw new InvalidOperationException("Defina EXPOMIX_ARCHIVE_PATH com o caminho UNC do histórico 3MF.");

    internal static string Publish(string localPath, string printerId, LoggingService logger)
    {
        string? temporary = null;
        try
        {
            var root = Environment.GetEnvironmentVariable("EXPOMIX_ARCHIVE_PATH") ?? DefaultRoot;
            var printerFolder = Convert.ToHexString(SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(printerId)));
            var directory = Path.Combine(root, printerFolder);
            Directory.CreateDirectory(directory);
            using var source = File.OpenRead(localPath);
            var hash = Convert.ToHexString(SHA256.HashData(source));
            source.Position = 0;
            var destination = Path.Combine(directory, hash + ".3mf");
            if (File.Exists(destination))
            {
                using var existing = File.OpenRead(destination);
                if (Convert.ToHexString(SHA256.HashData(existing)) != hash)
                    throw new IOException("Arquivo compartilhado com conteúdo inválido: " + destination);
                return destination;
            }
            temporary = Path.Combine(directory, Guid.NewGuid().ToString("N") + ".partial");
            using (var output = new FileStream(temporary, FileMode.CreateNew, FileAccess.Write, FileShare.None))
            {
                source.CopyTo(output);
                output.Flush(true);
            }
            try { File.Move(temporary, destination); }
            catch (IOException) when (File.Exists(destination))
            {
                using var existing = File.OpenRead(destination);
                if (Convert.ToHexString(SHA256.HashData(existing)) != hash) throw;
            }
            logger.Info("Arquivo compartilhado", destination);
            return destination;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
            logger.Warn("Arquivo compartilhado", "Não foi possível publicar na rede. Cópia local preservada: " + ex.Message);
            return localPath;
        }
        finally
        {
            if (temporary != null)
                try { File.Delete(temporary); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        }
    }
}
