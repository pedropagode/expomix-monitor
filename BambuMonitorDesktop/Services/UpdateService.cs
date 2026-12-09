using System.Diagnostics;
using System.IO;
using System.Net.Http;
using System.Net.Http.Headers;
using System.Reflection;
using System.Security.Cryptography;
using System.Text.Json;
using System.Windows;

namespace BambuMonitor.Services;

/// <summary>Atualizador do EXPOMIX BAMBU via GitHub Releases com distribuição em EXE único.</summary>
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

    public async Task<bool> TryInstallUpdateAsync(bool printingInProgress, CancellationToken cancellationToken = default)
    {
        try
        {
            using var configStream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ConfigResource)
                ?? throw new FileNotFoundException("Configuração interna do atualizador não foi incorporada ao EXE.");
            using var configDoc = await JsonDocument.ParseAsync(configStream, cancellationToken: cancellationToken);
            var config = configDoc.RootElement;
            string owner = GetString(config, "GitHubOwner");
            string repository = GetString(config, "GitHubRepository");
            string assetName = GetString(config, "ReleaseAssetName");
            bool checkOnStartup = !config.TryGetProperty("CheckOnStartup", out var check) || check.GetBoolean();
            if (!checkOnStartup) return false;
            if (string.IsNullOrWhiteSpace(owner) || owner == "SEU_USUARIO_GITHUB" ||
                string.IsNullOrWhiteSpace(repository) || repository == "SEU_REPOSITORIO_GITHUB")
            {
                _logger.Warn("Updater", "Configure GitHubOwner e GitHubRepository no recurso interno UpdateConfig.json.");
                return false;
            }

            bool deferWhilePrinting = !config.TryGetProperty("DeferWhilePrinting", out var defer) || defer.GetBoolean();
            if (deferWhilePrinting && printingInProgress)
            {
                _logger.Info("Updater", "Atualização adiada porque há uma impressão em andamento.");
                return false;
            }

            var apiUrl = $"https://api.github.com/repos/{Uri.EscapeDataString(owner)}/{Uri.EscapeDataString(repository)}/releases/latest";
            using var apiTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken);
            apiTimeout.CancelAfter(TimeSpan.FromSeconds(12));
            using var response = await Http.GetAsync(apiUrl, HttpCompletionOption.ResponseHeadersRead, apiTimeout.Token);
            if (!response.IsSuccessStatusCode)
            {
                _logger.Warn("Updater", $"GitHub Releases respondeu HTTP {(int)response.StatusCode}.");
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
            var currentVersion = new Version(Math.Max(0, assemblyVersion.Major), Math.Max(0, assemblyVersion.Minor), Math.Max(0, assemblyVersion.Build));
            if (latestVersion <= currentVersion)
            {
                _logger.Info("Updater", $"Aplicativo atualizado (instalado {currentVersion}, publicado {latestVersion}).");
                return false;
            }

            if (!root.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array)
                throw new InvalidDataException("A release não contém assets.");
            JsonElement asset = default;
            foreach (var candidate in assets.EnumerateArray())
                if (string.Equals(GetString(candidate, "name"), assetName, StringComparison.OrdinalIgnoreCase)) { asset = candidate; break; }
            if (asset.ValueKind == JsonValueKind.Undefined)
                throw new FileNotFoundException($"Asset '{assetName}' não encontrado na release {tag}.");

            string downloadUrl = GetString(asset, "browser_download_url");
            string digest = GetString(asset, "digest");
            if (!Uri.TryCreate(downloadUrl, UriKind.Absolute, out var uri) || uri.Scheme != Uri.UriSchemeHttps)
                throw new InvalidDataException("URL de download inválida; somente HTTPS é permitido.");
            if (!digest.StartsWith("sha256:", StringComparison.OrdinalIgnoreCase))
                throw new InvalidDataException("A release não publicou o digest SHA-256 do EXE. Atualização recusada por segurança.");
            string expectedHash = digest[7..].Trim().ToLowerInvariant();
            if (expectedHash.Length != 64 || expectedHash.Any(c => !Uri.IsHexDigit(c)))
                throw new InvalidDataException("Digest SHA-256 inválido na release.");

            string updateRoot = Path.Combine(_dataDirectory, "updates");
            string executablePath = Path.Combine(updateRoot, $"BambuMonitor-{latestVersion}.exe");
            string stagePath = Path.Combine(updateRoot, $"staging-{latestVersion}");
            string scriptPath = Path.Combine(updateRoot, "apply-update.ps1");
            Directory.CreateDirectory(updateRoot);
            if (Directory.Exists(stagePath)) Directory.Delete(stagePath, true);
            if (File.Exists(executablePath)) File.Delete(executablePath);

            _logger.Info("Updater", $"Baixando executável único da versão {latestVersion}...");
            using (var downloadTimeout = CancellationTokenSource.CreateLinkedTokenSource(cancellationToken))
            {
                downloadTimeout.CancelAfter(TimeSpan.FromMinutes(5));
                using var download = await Http.GetAsync(uri, HttpCompletionOption.ResponseHeadersRead, downloadTimeout.Token);
                download.EnsureSuccessStatusCode();
                await using var input = await download.Content.ReadAsStreamAsync(downloadTimeout.Token);
                await using var output = new FileStream(executablePath, FileMode.CreateNew, FileAccess.Write, FileShare.None, 81920, true);
                await input.CopyToAsync(output, downloadTimeout.Token);
            }

            string actualHash;
            await using (var executable = File.OpenRead(executablePath))
                actualHash = Convert.ToHexString(await SHA256.HashDataAsync(executable, cancellationToken)).ToLowerInvariant();
            if (!CryptographicOperations.FixedTimeEquals(Convert.FromHexString(expectedHash), Convert.FromHexString(actualHash)))
                throw new CryptographicException("O SHA-256 do executável não confere com o digest publicado pelo GitHub. O arquivo foi descartado.");

            // Confere assinatura estrutural PE (MZ) antes de entregar o arquivo ao instalador.
            await using (var executable = File.OpenRead(executablePath))
            {
                byte[] signature = new byte[2];
                if (await executable.ReadAsync(signature, cancellationToken) != 2 || signature[0] != (byte)'M' || signature[1] != (byte)'Z')
                    throw new InvalidDataException("O asset baixado não é um executável Windows válido.");
            }

            Directory.CreateDirectory(stagePath);
            File.Copy(executablePath, Path.Combine(stagePath, "BambuMonitor.exe"), true);
            using (var installer = Assembly.GetExecutingAssembly().GetManifestResourceStream(InstallerResource)
                ?? throw new FileNotFoundException("Instalador interno não foi incorporado ao EXE."))
            using (var output = new FileStream(scriptPath, FileMode.Create, FileAccess.Write, FileShare.None))
                await installer.CopyToAsync(output, cancellationToken);

            string backupRoot = Path.Combine(_dataDirectory, "update-backups");
            Directory.CreateDirectory(backupRoot);
            var args = $"-NoProfile -ExecutionPolicy Bypass -File \"{scriptPath}\" -WaitPid {Environment.ProcessId} -AppDir \"{_appDirectory}\" -StageDir \"{stagePath}\" -BackupRoot \"{backupRoot}\" -Version \"{latestVersion}\"";
            Process.Start(new ProcessStartInfo("powershell.exe", args) { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = _appDirectory });
            _logger.Info("Updater", $"Atualização {latestVersion} preparada a partir de um único EXE. Encerrando para instalação.");
            System.Windows.Application.Current.Dispatcher.BeginInvoke(new Action(() => System.Windows.Application.Current.Shutdown()));
            return true;
        }
        catch (OperationCanceledException) { return false; }
        catch (Exception ex)
        {
            _logger.Error("Updater", "Não foi possível aplicar a atualização automática; a versão atual será mantida.", ex);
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
