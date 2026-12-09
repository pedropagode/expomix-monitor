using System.Collections.ObjectModel;
using System.IO;
using System.IO.Compression;
using System.Net.Security;
using System.Net.Sockets;
using System.Security.Authentication;
using System.Text;
using System.Text.RegularExpressions;
using BambuMonitor.Data.Repositories;
using BambuMonitor.Models;

namespace BambuMonitor.Services;

/// <summary>
/// Lê o arquivo impresso (.gcode.3mf / .gcode) e conta as trocas de filamento (cada troca da AMS faz um corte).
/// O arquivo é obtido (1) da impressora por FTPS na rede local (tentativa best-effort) ou (2) importado manualmente.
/// O resultado fica em cache pelo nome do arquivo, então só precisa ser lido uma vez.
/// </summary>
public sealed class JobAnalysisService
{
    private const string StoreKey = "gcode-analysis";
    private static readonly Regex ChangeRx = new(@"^M620\s+S(\d+)A", RegexOptions.Compiled);
    private static readonly Regex UsedGRx = new("used_g=\"([0-9.]+)\"", RegexOptions.Compiled);
    private static readonly Regex FilamentTagRx = new("<filament\\s", RegexOptions.Compiled);
    private static readonly Regex AxisWordRx = new(@"([XYZ])\s*(-?\d+(?:\.\d+)?)", RegexOptions.Compiled | RegexOptions.IgnoreCase);

    private readonly JsonStoreRepository _json;
    private readonly SecretProtectionService _secrets;
    private readonly LoggingService _logger;
    private readonly Dictionary<string, DateTime> _lastAttempt = new();
    private readonly HashSet<string> _running = new();
    private bool _loaded;

    public ObservableCollection<GcodeAnalysis> Analyses { get; } = [];
    public event Action? Changed;

    public JobAnalysisService(JsonStoreRepository json, SecretProtectionService secrets, LoggingService logger)
    {
        _json = json;
        _secrets = secrets;
        _logger = logger;
    }

    public void Start()
    {
        if (_loaded) return;
        _loaded = true;
        foreach (var a in _json.Load<List<GcodeAnalysis>>(StoreKey, () => [])) Analyses.Add(a);
    }

    public static string Normalize(string? name)
    {
        var n = (name ?? string.Empty).Trim().ToLowerInvariant();
        foreach (var ext in new[] { ".gcode.3mf", ".3mf", ".gcode" })
            if (n.EndsWith(ext)) { n = n[..^ext.Length]; break; }
        return n.Replace('_', ' ').Trim();
    }

    public GcodeAnalysis? TryGet(string? jobName, string? printerId = null)
    {
        var key = Normalize(jobName);
        if (key.Length == 0 || key == "—") return null;
        bool Matches(GcodeAnalysis a) => a.Key == key || Normalize(a.AssociatedJobName) == key;
        if (!string.IsNullOrWhiteSpace(printerId))
        {
            var scoped = Analyses.FirstOrDefault(a => a.PrinterId == printerId && Matches(a));
            if (scoped != null) return scoped;
        }
        return Analyses.FirstOrDefault(a => string.IsNullOrWhiteSpace(a.PrinterId) && Matches(a));
    }

    private void Store(GcodeAnalysis a)
    {
        void Apply()
        {
            var old = Analyses.FirstOrDefault(x => x.Key == a.Key && x.PrinterId == a.PrinterId);
            if (old != null) Analyses.Remove(old);
            Analyses.Insert(0, a);
            _json.Save(StoreKey, Analyses.ToList());
            Changed?.Invoke();
        }
        var d = System.Windows.Application.Current?.Dispatcher;
        if (d == null || d.CheckAccess()) Apply(); else d.Invoke(Apply);
    }

    public void Remove(GcodeAnalysis a)
    {
        Analyses.Remove(a);
        _json.Save(StoreKey, Analyses.ToList());
        Changed?.Invoke();
    }

    // ------------------------------------------------------------------ Análise do arquivo

    public GcodeAnalysis AnalyzeFile(string path, string source, string? associatedJobName = null, string? printerId = null)
    {
        var a = new GcodeAnalysis
        {
            FileName = Path.GetFileName(path),
            Key = Normalize(Path.GetFileName(path)),
            Source = source,
            AssociatedJobName = associatedJobName ?? string.Empty,
            PrinterId = printerId ?? string.Empty
        };

        if (path.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase))
        {
            using var zip = ZipFile.OpenRead(path);
            var gcodeEntry = zip.Entries
                .Where(e => e.FullName.StartsWith("Metadata/", StringComparison.OrdinalIgnoreCase) &&
                            e.FullName.EndsWith(".gcode", StringComparison.OrdinalIgnoreCase))
                .OrderBy(e => e.FullName, StringComparer.OrdinalIgnoreCase).FirstOrDefault();
            if (gcodeEntry == null) throw new InvalidDataException("O arquivo .3mf não contém um G-code fatiado (Metadata/plate_N.gcode).");

            using (var s = gcodeEntry.Open()) ScanGcode(s, a);

            var info = zip.GetEntry("Metadata/slice_info.config");
            if (info != null)
            {
                using var r = new StreamReader(info.Open());
                var xml = r.ReadToEnd();
                var colors = FilamentTagRx.Matches(xml).Count;
                if (colors > 0) a.Colors = colors;
                a.TotalGrams = Math.Round(UsedGRx.Matches(xml).Sum(m => double.Parse(m.Groups[1].Value, System.Globalization.CultureInfo.InvariantCulture)), 1);
            }
        }
        else
        {
            using var fs = File.OpenRead(path);
            ScanGcode(fs, a);
        }

        if (a.Colors == 0) a.Colors = 1;
        Store(a);
        _logger.Info("Gcode", $"Arquivo analisado: {a.FileName} — {a.Summary}");
        return a;
    }

    private static void ScanGcode(Stream stream, GcodeAnalysis a)
    {
        int changes = 0, afterFirstLayer = 0, layers = 0;
        var tools = new HashSet<int>();
        // G-code Bambu: G90/G91 definem coordenadas absolutas/relativas; G20/G21 definem unidades.
        bool absolute = true;
        double unit = 1.0;
        double x = 0, y = 0, z = 0;
        double dxTotal = 0, dyTotal = 0, dzTotal = 0;
        using var reader = new StreamReader(stream, Encoding.UTF8, false, 1 << 16);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            if (line.StartsWith("; CHANGE_LAYER") || line.StartsWith(";LAYER_CHANGE") || line.StartsWith("; LAYER_CHANGE")) layers++;
            if (line.Length < 2) continue;
            var code = line.Split(';', 2)[0].Trim();
            if (code.Length == 0) continue;
            // Aceita linhas numeradas (N123 G1...) e ignora comandos que não movimentam os eixos.
            if (Regex.IsMatch(code, @"(?:^|\s)G90(?:\s|$)", RegexOptions.IgnoreCase)) { absolute = true; continue; }
            if (Regex.IsMatch(code, @"(?:^|\s)G91(?:\s|$)", RegexOptions.IgnoreCase)) { absolute = false; continue; }
            if (Regex.IsMatch(code, @"(?:^|\s)G20(?:\s|$)", RegexOptions.IgnoreCase)) { unit = 25.4; continue; }
            if (Regex.IsMatch(code, @"(?:^|\s)G21(?:\s|$)", RegexOptions.IgnoreCase)) { unit = 1.0; continue; }
            if (Regex.IsMatch(code, @"(?:^|\s)G92(?:\s|$)", RegexOptions.IgnoreCase))
            {
                foreach (Match w in AxisWordRx.Matches(code))
                {
                    var v = double.Parse(w.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) * unit;
                    switch (w.Groups[1].Value.ToUpperInvariant()) { case "X": x=v; break; case "Y": y=v; break; case "Z": z=v; break; }
                }
                continue;
            }
            if (Regex.IsMatch(code, @"(?:^|\s)G28(?:\s|$)", RegexOptions.IgnoreCase))
            {
                // Homing reposiciona a referência; não contabilizamos a distância desconhecida até os fins de curso.
                if (Regex.IsMatch(code, @"(?:^|\s)X(?:\s|$)", RegexOptions.IgnoreCase)) x=0;
                if (Regex.IsMatch(code, @"(?:^|\s)Y(?:\s|$)", RegexOptions.IgnoreCase)) y=0;
                if (Regex.IsMatch(code, @"(?:^|\s)Z(?:\s|$)", RegexOptions.IgnoreCase)) z=0;
                if (!Regex.IsMatch(code, @"(?:^|\s)[XYZ](?:\s|$)", RegexOptions.IgnoreCase)) x=y=z=0;
                continue;
            }

            var move = Regex.IsMatch(code, @"(?:^|\s)G0?\d+(?:\s|$)", RegexOptions.IgnoreCase) &&
                       Regex.IsMatch(code, @"(?:^|\s)G0?([01])(?:\s|$)", RegexOptions.IgnoreCase);
            if (move)
            {
                foreach (Match w in AxisWordRx.Matches(code))
                {
                    var axis = w.Groups[1].Value.ToUpperInvariant();
                    var value = double.Parse(w.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) * unit;
                    switch (axis)
                    {
                        case "X": { var next = absolute ? value : x + value; dxTotal += Math.Abs(next-x); x=next; break; }
                        case "Y": { var next = absolute ? value : y + value; dyTotal += Math.Abs(next-y); y=next; break; }
                        case "Z": { var next = absolute ? value : z + value; dzTotal += Math.Abs(next-z); z=next; break; }
                    }
                }
            }

            if (code.Length > 0 && char.ToUpperInvariant(code[0]) == 'M')
            {
                var m = ChangeRx.Match(code);
                if (m.Success && int.TryParse(m.Groups[1].Value, out var slot) && slot < 250)
                {
                    changes++; tools.Add(slot); if (layers > 0) afterFirstLayer++;
                }
            }
        }
        a.FilamentChanges = changes;
        a.Cuts = layers > 0 ? afterFirstLayer : Math.Max(0, changes - 1);
        a.Layers = layers;
        a.Colors = tools.Count;
        a.AxisXMillimeters = Math.Round(dxTotal, 2);
        a.AxisYMillimeters = Math.Round(dyTotal, 2);
        a.AxisZMillimeters = Math.Round(dzTotal, 2);
    }

    public Task<GcodeAnalysis> AnalyzeFileAsync(string path, string source) => Task.Run(() => AnalyzeFile(path, source));

    // ---------------------------------------------------------- Obtenção automática (FTPS)

    /// <summary>Tenta baixar o arquivo da impressora e analisá-lo. Em caso de falha só registra no log.</summary>
    public async Task TryAutoAnalyzeAsync(PrinterModel printer, string jobName)
    {
        var key = Normalize(jobName);
        if (key.Length == 0 || key == "—" || TryGet(jobName, printer.Id) != null || printer.IsDemo) return;
        if (string.IsNullOrWhiteSpace(printer.IpAddress) || string.IsNullOrWhiteSpace(printer.EncryptedAccessCode)) return;

        var attemptKey = printer.Id + "|" + key;
        lock (_running)
        {
            if (_running.Contains(attemptKey)) return;
            // Retentativas curtas no início do trabalho; não bloquear nova tentativa por 30 min.
            if (_lastAttempt.TryGetValue(attemptKey, out var last) && (DateTime.Now - last).TotalMinutes < 4) return;
            _running.Add(attemptKey);
            _lastAttempt[attemptKey] = DateTime.Now;
        }

        string? temp = null;
        try
        {
            var code = _secrets.Unprotect(printer.EncryptedAccessCode);
            var safeName = string.Concat(jobName.Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
            temp = Path.Combine(Path.GetTempPath(), $"{printer.Id}_{safeName}_{Guid.NewGuid():N}.gcode.3mf");
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(150));
            string? remote = null;
            for (int attempt = 1; attempt <= 5 && remote == null; attempt++)
            {
                remote = await FindRemoteFileAsync(printer.IpAddress, code, jobName, cts.Token);
                if (remote == null && attempt < 5) await Task.Delay(TimeSpan.FromSeconds(12), cts.Token);
            }
            if (remote == null)
            {
                _logger.Warn("Gcode", $"FTPS conectado, mas nenhum arquivo compatível foi encontrado para '{jobName}' em {printer.Name}. Consulte o teste FTPS no detalhe da impressora.");
                return;
            }

            using (var ftp = new ImplicitFtpsClient(printer.IpAddress))
            {
                await ftp.ConnectAsync("bblp", code, cts.Token);
                await ftp.DownloadAsync(remote, temp, cts.Token);
            }
            if (!File.Exists(temp) || new FileInfo(temp).Length < 1024)
                throw new InvalidDataException("O arquivo localizado está vazio ou incompleto.");

            // Confirma que o 3MF é válido, preserva uma cópia local e a associa ao histórico.
            using (ZipFile.OpenRead(temp)) { }
            var cacheDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EXPOMIX BAMBU", "Jobs", printer.Id);
            Directory.CreateDirectory(cacheDir);
            var cachedPath = Path.Combine(cacheDir, $"{DateTime.Now:yyyyMMdd_HHmmss}_{safeName}.gcode.3mf");
            File.Copy(temp, cachedPath, overwrite: true);
            var result = await Task.Run(() => AnalyzeFile(cachedPath, "Impressora (FTPS)", jobName, printer.Id));
            result.LocalFilePath = cachedPath;
            try
            {
                using var archive = ZipFile.OpenRead(cachedPath);
                var preview = archive.Entries.FirstOrDefault(e => e.FullName.StartsWith("Metadata/", StringComparison.OrdinalIgnoreCase) &&
                    (e.FullName.EndsWith(".png", StringComparison.OrdinalIgnoreCase) || e.FullName.EndsWith(".jpg", StringComparison.OrdinalIgnoreCase) || e.FullName.EndsWith(".jpeg", StringComparison.OrdinalIgnoreCase)));
                if (preview != null)
                {
                    var previewPath = Path.Combine(cacheDir, Path.GetFileNameWithoutExtension(cachedPath) + "_preview" + Path.GetExtension(preview.FullName));
                    using var input = preview.Open(); using var output = File.Create(previewPath); await input.CopyToAsync(output, cts.Token);
                    result.PreviewImagePath = previewPath;
                    var dispatcher = System.Windows.Application.Current?.Dispatcher;
                    void ApplyPreview()
                    {
                        if (printer.Status is PrinterStatus.Printing or PrinterStatus.Preparing or PrinterStatus.Paused)
                            printer.CurrentJobPreviewPath = previewPath;
                    }
                    if (dispatcher == null || dispatcher.CheckAccess()) ApplyPreview();
                    else dispatcher.BeginInvoke((Action)ApplyPreview);
                }
            }
            catch (Exception ex) { _logger.Warn("Gcode", $"Prévia do projeto indisponível: {ex.Message}"); }
            Store(result);
            _logger.Info("Gcode", $"Captura automática concluída: '{Path.GetFileName(remote)}' associado ao trabalho '{jobName}' ({printer.Name}). Cópia: {cachedPath}");
        }
        catch (Exception ex)
        {
            _logger.Warn("Gcode", $"Análise automática falhou para '{jobName}' em {printer.Name}: {ex.Message}");
        }
        finally
        {
            lock (_running) _running.Remove(attemptKey);
            try { if (temp != null && File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }

    /// <summary>Testa FTPS e retorna as pastas e arquivos .3mf visíveis para exibir no detalhe da impressora.</summary>
    public async Task<string> TestFtpsAsync(string host, string accessCode, CancellationToken ct = default)
    {
        if (string.IsNullOrWhiteSpace(host)) return "Informe o endereço IP da impressora.";
        if (string.IsNullOrWhiteSpace(accessCode)) return "Informe/salve o Access Code LAN antes do teste.";
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(25));
        try
        {
            using var ftp = new ImplicitFtpsClient(host.Trim());
            await ftp.ConnectAsync("bblp", accessCode, timeout.Token);
            var report = new List<string> { "FTPS: conexão e autenticação concluídas (porta 990/TLS)." };
            int found = 0;
            foreach (var dir in new[] { "/", "/cache", "/model" })
            {
                try
                {
                    var names = await ftp.ListAsync(dir, timeout.Token);
                    var files = names.Where(n => n.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase)).Take(8).ToList();
                    found += files.Count;
                    report.Add($"{dir}: {files.Count} arquivo(s) .3mf" + (files.Count > 0 ? " — " + string.Join(", ", files.Select(f => Path.GetFileName(f))) : ""));
                }
                catch (Exception ex) { report.Add($"{dir}: não foi possível listar ({ex.Message})"); }
            }
            report.Add(found > 0 ? $"Teste aprovado: {found} arquivo(s) visíveis." : "Conectou, mas nenhum .3mf foi listado nas pastas verificadas.");
            return string.Join(Environment.NewLine, report);
        }
        catch (Exception ex) { return $"Falha no teste FTPS: {ex.Message}"; }
    }

    private async Task<string?> FindRemoteFileAsync(string host, string accessCode, string jobName, CancellationToken ct)
    {
        using var ftp = new ImplicitFtpsClient(host);
        await ftp.ConnectAsync("bblp", accessCode, ct);
        var key = Normalize(jobName);
        var candidates = new List<(string Path, DateTime? Modified)>();
        foreach (var dir in new[] { "/", "/cache", "/model" })
        {
            List<string> names;
            try { names = await ftp.ListAsync(dir, ct); } catch { continue; }
            foreach (var name in names.Where(n => n.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase)))
            {
                var path = name.StartsWith('/') ? name : dir.TrimEnd('/') + "/" + name;
                if (Normalize(Path.GetFileName(name)) == key) return path;
                var normalized = Normalize(Path.GetFileName(name));
                // Correspondência aproximada conservadora: só aceita relação forte entre os nomes.
                if (normalized.Length >= 5 && key.Length >= 5 &&
                    (normalized.Contains(key, StringComparison.OrdinalIgnoreCase) || key.Contains(normalized, StringComparison.OrdinalIgnoreCase)))
                    candidates.Add((path, await ftp.GetModifiedTimeAsync(path, ct)));
                else
                    candidates.Add((path, await ftp.GetModifiedTimeAsync(path, ct)));
            }
        }

        // Fallback temporal: só considera arquivos modificados recentemente; evita associar arquivo antigo.
        var recent = candidates.Where(c => c.Modified.HasValue && (DateTime.UtcNow - c.Modified.Value.ToUniversalTime()).TotalMinutes is >= -2 and <= 20)
            .OrderByDescending(c => c.Modified).ToList();
        // Alguns servidores FTPS não implementam MDTM. Nesse caso, só usa fallback se houver um único .3mf visível.
        if (recent.Count == 0)
        {
            var withoutTime = candidates.Where(c => !c.Modified.HasValue).ToList();
            if (withoutTime.Count == 1) return withoutTime[0].Path;
            return null;
        }
        // Se dois arquivos têm timestamps praticamente iguais, a associação é ambígua: não escolhe aleatoriamente.
        if (recent.Count > 1 && Math.Abs((recent[0].Modified!.Value - recent[1].Modified!.Value).TotalSeconds) < 8)
        {
            _logger.Warn("Gcode", $"Fallback FTPS ambíguo para '{jobName}': {string.Join(", ", recent.Take(4).Select(x => Path.GetFileName(x.Path)))}");
            return null;
        }
        return recent[0].Path;
    }

    /// <summary>Cliente FTPS implícito mínimo (porta 990) usado pelas impressoras Bambu em modo LAN.</summary>
    private sealed class ImplicitFtpsClient : IDisposable
    {
        private readonly string _host;
        private TcpClient? _tcp;
        private SslStream? _ssl;
        private StreamReader? _reader;
        private StreamWriter? _writer;

        public ImplicitFtpsClient(string host) => _host = host;

        private static bool AcceptAny(object s, System.Security.Cryptography.X509Certificates.X509Certificate? c,
            System.Security.Cryptography.X509Certificates.X509Chain? ch, SslPolicyErrors e) => true; // certificado autoassinado da impressora

        private async Task<SslStream> TlsAsync(Stream inner, CancellationToken ct)
        {
            var ssl = new SslStream(inner, false);
            await ssl.AuthenticateAsClientAsync(new SslClientAuthenticationOptions
            {
                TargetHost = _host,
                EnabledSslProtocols = SslProtocols.Tls12 | SslProtocols.Tls13,
                RemoteCertificateValidationCallback = AcceptAny
            }, ct);
            return ssl;
        }

        public async Task ConnectAsync(string user, string pass, CancellationToken ct)
        {
            _tcp = new TcpClient();
            await _tcp.ConnectAsync(_host, 990, ct);
            _ssl = await TlsAsync(_tcp.GetStream(), ct);
            _reader = new StreamReader(_ssl, Encoding.ASCII);
            _writer = new StreamWriter(_ssl, Encoding.ASCII) { NewLine = "\r\n", AutoFlush = true };

            await ReadReplyAsync(ct);                       // 220
            Expect(await SendAsync($"USER {user}", ct), 331, 230);
            Expect(await SendAsync($"PASS {pass}", ct), 230);
            await SendAsync("PBSZ 0", ct);
            await SendAsync("PROT P", ct);
            await SendAsync("TYPE I", ct);
        }

        private static void Expect((int Code, string Text) r, params int[] codes)
        {
            if (!codes.Contains(r.Code)) throw new IOException($"FTP: resposta inesperada {r.Code}");
        }

        private async Task<(int Code, string Text)> ReadReplyAsync(CancellationToken ct)
        {
            var line = await _reader!.ReadLineAsync(ct) ?? throw new IOException("Conexão FTP encerrada.");
            if (line.Length >= 4 && line[3] == '-')
            {
                var code = line[..3];
                string? l;
                while ((l = await _reader.ReadLineAsync(ct)) != null)
                {
                    line += "\n" + l;
                    if (l.StartsWith(code + " ")) break;
                }
            }
            int.TryParse(line.AsSpan(0, Math.Min(3, line.Length)), out var c);
            return (c, line);
        }

        private async Task<(int Code, string Text)> SendAsync(string cmd, CancellationToken ct)
        {
            await _writer!.WriteLineAsync(cmd.AsMemory(), ct);
            return await ReadReplyAsync(ct);
        }

        private async Task<(TcpClient, SslStream)> OpenDataAsync(CancellationToken ct)
        {
            var r = await SendAsync("PASV", ct);
            var m = Regex.Match(r.Text, @"\((\d+),(\d+),(\d+),(\d+),(\d+),(\d+)\)");
            if (r.Code != 227 || !m.Success) throw new IOException("FTP: PASV falhou.");
            int port = int.Parse(m.Groups[5].Value) * 256 + int.Parse(m.Groups[6].Value);

            var data = new TcpClient();
            await data.ConnectAsync(_host, port, ct);
            var ssl = await TlsAsync(data.GetStream(), ct);
            return (data, ssl);
        }

        public async Task<List<string>> ListAsync(string dir, CancellationToken ct)
        {
            var (tcp, ssl) = await OpenDataAsync(ct);
            using (tcp) using (ssl)
            {
                var r = await SendAsync($"NLST {dir}", ct);
                if (r.Code is not (125 or 150)) throw new IOException($"FTP: NLST {r.Code}");
                var list = new List<string>();
                using (var sr = new StreamReader(ssl, Encoding.UTF8))
                {
                    string? l;
                    while ((l = await sr.ReadLineAsync(ct)) != null)
                        if (!string.IsNullOrWhiteSpace(l)) list.Add(l.Trim());
                }
                await ReadReplyAsync(ct); // 226
                return list;
            }
        }

        public async Task<DateTime?> GetModifiedTimeAsync(string remotePath, CancellationToken ct)
        {
            try
            {
                var r = await SendAsync($"MDTM {remotePath}", ct);
                if (r.Code != 213) return null;
                var m = Regex.Match(r.Text, @"(\d{14})");
                return m.Success && DateTime.TryParseExact(m.Groups[1].Value, "yyyyMMddHHmmss",
                    System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.AssumeUniversal, out var dt)
                    ? DateTime.SpecifyKind(dt, DateTimeKind.Utc) : null;
            }
            catch { return null; }
        }

        public async Task DownloadAsync(string remotePath, string localPath, CancellationToken ct)
        {
            var (tcp, ssl) = await OpenDataAsync(ct);
            using (tcp) using (ssl)
            {
                var r = await SendAsync($"RETR {remotePath}", ct);
                if (r.Code is not (125 or 150)) throw new IOException($"FTP: RETR {r.Code}");
                await using (var fs = File.Create(localPath))
                    await ssl.CopyToAsync(fs, 81920, ct);
                await ReadReplyAsync(ct); // 226
            }
        }

        public void Dispose()
        {
            try { _writer?.WriteLine("QUIT"); } catch { /* ignora */ }
            _reader?.Dispose();
            _writer?.Dispose();
            _ssl?.Dispose();
            _tcp?.Dispose();
        }
    }
}
