using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;

namespace BambuMonitor.Services;

/// <summary>Atualizador do EXPOMIX BAMBU via GitHub Releases com distribuição em EXE único versionado.</summary>
public sealed class UpdateService
{
    private const string ProductFolder = "BambuMonitor";
    private const string ConfigResource = "BambuMonitor.Update.UpdateConfig.json";
    private const string InstallerResource = "BambuMonitor.Update.apply-update.ps1";
    private static readonly HttpClient Http = CreateHttpClient();
    private readonly LoggingService _logger;
    private readonly string _appDirectory = AppContext.BaseDirectory.TrimEnd(Path.DirectorySeparatorChar);
    private readonly string _dataDirectory = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), ProductFolder);

    public UpdateService(LoggingService logger) => _logger = logger;

    public async Task<bool> TryInstallUpdateAsync(
        bool printingInProgress,
        IProgress<string>? progress = null,
        CancellationToken cancellationToken = default)
    {
        string? downloadedFile = null;
        try
        {
            progress?.Report("Verificando atualizações no GitHub...");
            using var configStream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ConfigResource)
                ?? throw new FileNotFoundException("Configuração interna do atualizador não foi incorporada ao EXE.");
            using var configDoc = await JsonDocument.ParseAsync(configStream, cancellationToken: cancellationToken);
            var config = configDoc.RootElement;
            string owner = GetString(config, "GitHubOwner");
            string repository = GetString(config, "GitHubRepository");
            string assetPrefix = GetString(config, "ReleaseAssetPrefix");
            bool checkOnStartup = !config.TryGetProperty("CheckOnStartup", out var check) || check.GetBoolean();
            if (!checkOnStartup) return false;
            if (string.IsNullOrWhiteSpace(owner) || string.IsNullOrWhiteSpace(repository) ||
                string.IsNullOrWhiteSpace(assetPrefix))
            {
                _logger.Warn("Updater", "UpdateConfig.json está incompleto. Verifique GitHubOwner, GitHubRepository e ReleaseAssetPrefix.");
                return false;
            }

            bool deferWhilePrinting = !config.TryGetProperty("DeferWhilePrinting", out var defer) || defer.GetBoolean();
            if (deferWhilePrinting && printingInProgress)
            {
                _logger.Info("Updater", "Atualização adiada porque há uma impressão em andamento.");
                progress?.Report("Impressão em andamento. A atualização será verificada novamente na próxima abertura.");
                return false;
            }

            var apiUrl = $"https://api.github.com/repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repository)}/releases/latest";
            using var apiTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            apiTimeout.CancelAfter(TimeSpan.FromSeconds(15));
            using var response = await Http.GetAsync(apiUrl, HttpCompletionOption.ResponseHeadersRead, apiTimeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                _logger.Warn("Updater", $"GitHub Releases respondeu HTTP {(int)response.StatusCode}.");
                progress?.Report("Não foi possível consultar atualizações. Iniciando a versão instalada...");
                return false;
            }

            using var release = JsonDocument.Parse(await response.Content.ReadAsStreamAsync(apiTimeout.Token));
            var root = release.RootElement;
            string tag = GetString(root, "tag_name").TrimStart('v', 'V');
            if (!Version.TryParse(tag, out var latestVersion))
            {
                _logger.Warn("Updater", $"Tag de versão inválida no GitHub: {tag}");
                return false;
            }

            var assemblyVersion = Assembly.GetEntryAssembly()?.GetName().Version ?? new Version(0, 0, 0);
            var currentVersion = new Version(
                Math.Max(0, assemblyVersion.Major),
                Math.Max(0, assemblyVersion.Minor),
                Math.Max(0, assemblyVersion.Build));

            if (latestVersion <= currentVersion)
            {
                _logger.Info("Updater", $"Aplicativo atualizado (instalado {currentVersion}, publicado {latestVersion}).");
                progress?.Report($"EXPOMIX BAMBU v{currentVersion} — atualizado.");
                return false;
            }

            string assetName = $"{assetPrefix}{latestVersion}.exe";
            if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("A release não contém arquivos para download.");

            JsonElement asset = default;
            foreach (var candidate in assets.EnumerateArray())
            {
                if (string.Equals(GetString(candidate, "name"), assetName, StringComparison.OrdinalIgnoreCase))
                {
                    asset = candidate;
                    break;
                }
            }
            if (asset.ValueKind == JsonValueKind.Undefined)
                throw new FileNotFoundException($"Executável '{assetName}' não encontrado na release {tag}.");

            string downloadUrl = GetString(asset, "browser_download_url");
            string digest = GetString(asset, "digest");
            if (!Uri.TryCreate(downloadUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
                throw new InvalidDataException("URL de download inválida; somente HTTPS é permitido.");
            if (!digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("A release não publicou o digest SHA-256 do EXE. Atualização recusada por segurança.");

            string expectedHash = digest[7..].Trim().ToLowerInvariant();
            if (expectedHash.Length != 64 || expectedHash.Any(c => !Uri.IsHexDigit(c)))
                throw new InvalidDataException("Digest SHA-256 inválido na release.");

            string? currentExePath = Environment.ProcessPath;
            if (string.IsNullOrWhiteSpace(currentExePath) || !File.Exists(currentExePath))
                throw new FileNotFoundException("Não foi possível identificar o executável atualmente em execução.");

            string updateRoot = Path.Combine(Path.GetTempPath(), "EXPOMIX-BAMBU-updates");
            Directory.CreateDirectory(updateRoot);
            foreach (var stale in Directory.EnumerateDirectories(updateRoot, "staging-*"))
            {
                var directory = new DirectoryInfo(stale);
                if ((directory.Attributes & FileAttributes.ReparsePoint) != 0 ||
                    directory.LastWriteTimeUtc > DateTime.UtcNow.AddDays(-2)) continue;
                foreach (var file in directory.EnumerateFiles())
                {
                    if ((file.Attributes & FileAttributes.ReparsePoint) == 0 &&
                        System.Text.RegularExpressions.Regex.IsMatch(file.Name,
                            @"^(EXPOMIX_BAMBUv\d+\.\d+\.\d+\.exe|apply-update\.ps1|ready\.txt)$"))
                        file.Delete();
                }
                if (!directory.EnumerateFileSystemInfos().Any()) directory.Delete();
            }
            string stagePath = Path.Combine(updateRoot, $"staging-{Guid.NewGuid():N}");
            string scriptPath = Path.Combine(stagePath, "apply-update.ps1");
            downloadedFile = Path.Combine(stagePath, assetName);

            progress?.Report($"Nova versão v{latestVersion} encontrada. Baixando atualização...");
            _logger.Info("Updater", $"Baixando {assetName}...");
            using (var downloadTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                downloadTimeout.CancelAfter(TimeSpan.FromMinutes(8));
                using var download = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, downloadTimeout.Token);
                download.EnsureSuccessStatusCode();
                long? totalBytes = download.Content.Headers.ContentLength;
                await using var input = await download.Content.ReadAsStreamAsync(downloadTimeout.Token);
                await using var output = new FileStream(downloadedFile, FileMode.CreateNew, FileAccess.Write, FileShare.None, 128 * 1024, true);
                byte[] buffer = new byte[128 * 1024];
                long received = 0;
                int read;
                int lastPercent = -1;
                while ((read = await input.ReadAsync(buffer, downloadTimeout.Token)) > 0)
                {
                    await output.WriteAsync(buffer.AsMemory(0, read), downloadTimeout.Token);
                    received += read;
                    if (totalBytes is > 0)
                    {
                        int percent = (int)Math.Min(100, received * 100 / totalBytes.Value);
                        if (percent != lastPercent)
                        {
                            lastPercent = percent;
                            progress?.Report($"Baixando atualização: {percent}%");
                        }
                    }
                    else if (received > 0 && received % (5 * 1024 * 1024) < buffer.Length)
                    {
                        progress?.Report($"Baixando atualização: {received / (1024 * 1024)} MB recebidos...");
                    }
                }
                await output.FlushAsync(downloadTimeout.Token);
            }

            progress?.Report("Verificando integridade do executável...");
            string actualHash;
            await using (var executable = File.OpenRead(downloadedFile))
                actualHash = Convert.ToHexString(await SHA256.HashDataAsync(executable, cancellationToken)).ToLowerInvariant();
            if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(expectedHash), Convert.FromHexString(actualHash)))
                throw new CryptographicException("O SHA-256 do executável não confere com o digest publicado pelo GitHub. O arquivo foi descartado.");

            await using (var executable = File.OpenRead(downloadedFile))
            {
                byte[] signature = new byte[2];
                if (await executable.ReadAsync(signature, cancellationToken) != 2 || signature[0] != (byte)'M' || signature[1] != (byte)'Z')
                    throw new InvalidDataException("O asset baixado não é um executável Windows válido.");
            }

            progress?.Report("Preparando instalação e reinicialização...");

            using (var installer = Assembly.GetExecutingAssembly().GetManifestResourceStream(InstallerResource)
                ?? throw new FileNotFoundException("Instalador interno não foi incorporado ao EXE."))
            using (var output = new FileStream(scriptPath, FileMode.Create, FileAccess.Write, FileShare.None))
                await installer.CopyToAsync(output, cancellationToken);

            string backupRoot = Path.Combine(_dataDirectory, "update-backups");
            Directory.CreateDirectory(backupRoot);

            var startInfo = new ProcessStartInfo("powershell.exe")
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                WorkingDirectory = _appDirectory
            };
            foreach (string argument in new[]
            {
                "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", scriptPath,
                "-WaitPid", Environment.ProcessId.ToString(),
                "-AppDir", _appDirectory,
                "-CurrentExePath", currentExePath,
                "-StageDir", stagePath,
                "-BackupRoot", backupRoot,
                "-NewExeName", assetName,
                "-Version", latestVersion.ToString(), "-ExpectedHash", expectedHash
            })
                startInfo.ArgumentList.Add(argument);

            var updaterProcess = Process.Start(startInfo);
            if (updaterProcess is null)
                throw new InvalidOperationException("Não foi possível iniciar o instalador da atualização.");

            _logger.Info("Updater", $"Atualização {latestVersion} validada e preparada. Encerrando para instalação.");
            progress?.Report($"Instalando v{latestVersion}. O aplicativo será reaberto automaticamente...");
            _ = System.Windows.Application.Current.Dispatcher.BeginInvoke(
                new Action(() => System.Windows.Application.Current.Shutdown()));
            return true;
        }
        catch (OperationCanceledException)
        {
            progress?.Report("Verificação de atualização cancelada. Iniciando a versão atual...");
            return false;
        }
        catch (Exception ex)
        {
            if (downloadedFile is not null)
            {
                try { if (File.Exists(downloadedFile)) File.Delete(downloadedFile); } catch { }
            }
            _logger.Error("Updater", "Não foi possível aplicar a atualização automática; a versão atual será mantida.", ex);
            progress?.Report("Falha na atualização. Iniciando a versão instalada...");
            return false;
        }
    }

    private static string GetString(JsonElement element, string property) =>
        element.TryGetProperty(property, out var value) && value.ValueKind == JsonValueKind.String ? value.GetString() ?? "" : "";

    private static HttpClient CreateHttpClient()
    {
        var client = new HttpClient { Timeout = Timeout.InfiniteTimeSpan };
        client.DefaultRequestHeaders.UserAgent.Add(new ProductInfoHeaderValue("EXPOMIX-BAMBU", "2.6.1"));
        client.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue("application/vnd.github+json"));
        return client;
    }
}
