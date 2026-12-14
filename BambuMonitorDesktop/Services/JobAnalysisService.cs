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
public sealed partial class JobAnalysisService
{
    private const string StoreKey = "gcode-analysis";
    private static readonly Regex ChangeRx = new(@"^M620\s+S(\d+)A", RegexOptions.Compiled);

    private static readonly Regex FilamentComment = new(
        @"^\s*;\s*(?:(total)\s+)?(?:filament\s+used|filament_used)\s*(?:\[(g|mm)\])\s*[:=]\s*([0-9.,; ]+)",
        RegexOptions.Compiled | RegexOptions.IgnoreCase);
    private static readonly Regex AxisWordRx = new(@"([XYZEIJ])\s*([-+]?(?:\d+(?:\.\d*)?|\.\d+))", RegexOptions.Compiled | RegexOptions.IgnoreCase);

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

    public async Task RefreshSavedFilesAsync()
    {
        foreach (var analysis in Analyses.Where(a => a.ParserVersion < 3).ToList())
        {
            if (!File.Exists(analysis.LocalFilePath)) continue;
            try
            {
                var refreshed = await Task.Run(() => ReadAnalysis(analysis.LocalFilePath, analysis.Source,
                    analysis.AssociatedJobName, analysis.PrinterId, analysis.JobId, analysis.PlateFileName));
                refreshed.PreviewImagePath = analysis.PreviewImagePath;
                Store(refreshed);
            }
            catch (Exception ex)
            {
                _logger.Error("Gcode", $"Falha ao reprocessar {analysis.FileName}.", ex);
            }
        }
    }

    public static string Normalize(string? name)
    {
        var n = (name ?? string.Empty).Trim().ToLowerInvariant();
        foreach (var ext in new[] { ".gcode.3mf", ".3mf", ".gcode" })
            if (n.EndsWith(ext)) { n = n[..^ext.Length]; break; }
        return n.Replace('_', ' ').Trim();
    }

    public GcodeAnalysis? TryGet(PrintJobRecord job) => TryGetForPrint(job.Id, job.JobName, job.PrinterId);

    public GcodeAnalysis? TryGetLinked(string jobId) => Analyses.FirstOrDefault(a => a.JobId == jobId);

    public GcodeAnalysis? TryGetForPrint(string jobId, string jobName, string printerId) =>
        Analyses.FirstOrDefault(a => a.JobId == jobId && a.PrinterId == printerId) ?? TryGet(jobName, printerId);


    public GcodeAnalysis? TryGet(string? jobName, string? printerId = null)
    {
        var key = Normalize(jobName);
        if (key.Length == 0 || key is "—" or "-") return null;
        bool Matches(GcodeAnalysis a)
        {
            if (a.JobId.Length > 0) return false;
            if (a.Key == key || Normalize(a.AssociatedJobName) == key) return true;
            var pattern = FileMatchKey(jobName);
            if (pattern.Length > 0 && (FileMatchKey(a.FileName) == pattern ||
                FileMatchKey(a.AssociatedJobName) == pattern)) return true;
            // Arquivos exportados/baixados pelo Bambu Studio podem ter data e hora antes do nome
            // do trabalho (ex.: 20261210_114112_Toróide.003.gcode.3mf).
            var fileKey = Normalize(a.FileName);
            return fileKey.EndsWith(" " + key, StringComparison.OrdinalIgnoreCase);
        }
        if (!string.IsNullOrWhiteSpace(printerId))
        {
            var scoped = Analyses.FirstOrDefault(a => string.Equals(a.PrinterId, printerId, StringComparison.OrdinalIgnoreCase) && Matches(a));
            if (scoped != null) return scoped;
        }
        return Analyses.FirstOrDefault(a => string.IsNullOrWhiteSpace(a.PrinterId) && Matches(a));
    }

    private void Store(GcodeAnalysis a)
    {
        void Apply()
        {
            var old = Analyses.FirstOrDefault(x => (a.JobId.Length > 0 ? x.JobId == a.JobId : x.JobId.Length == 0 && x.Key == a.Key && x.PrinterId == a.PrinterId));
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

    private static bool HasSlicedGcode(string path)
    {
        try
        {
            using var archive = ZipFile.OpenRead(path);
            return archive.Entries.Any(e =>
                e.FullName.StartsWith("Metadata/", StringComparison.OrdinalIgnoreCase) &&
                Regex.IsMatch(e.FullName, @"^Metadata/plate_\d+\.gcode$", RegexOptions.IgnoreCase));
        }
        catch (InvalidDataException) { return false; }
        catch (IOException) { return false; }
    }

    public GcodeAnalysis AnalyzeFile(string path, string source, string? associatedJobName = null, string? printerId = null, string? jobId = null)
    {
        try
        {
            var analysis = ReadAnalysis(path, source, associatedJobName, printerId, jobId, plateFileName: null);
            Store(analysis);
            return analysis;
        }
        catch (Exception ex)
        {
            _logger.Error("Gcode", $"Falha ao importar {Path.GetFileName(path)}.", ex);
            throw;
        }
    }

    private GcodeAnalysis ReadAnalysis(string path, string source, string? associatedJobName,
        string? printerId, string? jobId, string? plateFileName)
    {
        var a = new GcodeAnalysis
        {
            ParserVersion = 3, JobId = jobId ?? string.Empty,
            FileName = Path.GetFileName(path),
            Key = Normalize(Path.GetFileName(path)),
            Source = source,
            AssociatedJobName = associatedJobName ?? string.Empty,
            PrinterId = printerId ?? string.Empty, LocalFilePath = path
        };

        if (path.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase))
        {
            using var zip = ZipFile.OpenRead(path);
            var platesWithGcode = zip.Entries
                .Where(e => Regex.IsMatch(e.FullName, @"^Metadata/plate_\d+\.gcode$", RegexOptions.IgnoreCase))
                .OrderBy(e => e.FullName, StringComparer.OrdinalIgnoreCase).ToList();
            var gcodeEntry = platesWithGcode.FirstOrDefault(e =>
                e.Name.Equals(Path.GetFileName(plateFileName?.Replace('\\','/')), StringComparison.OrdinalIgnoreCase)) ?? platesWithGcode.FirstOrDefault();
            if (gcodeEntry == null) throw new InvalidDataException("O arquivo .3mf não contém um G-code fatiado (Metadata/plate_N.gcode).");

            a.AccountingPlateConfirmed = platesWithGcode.Count == 1 ||
                gcodeEntry.Name.Equals(Path.GetFileName(plateFileName?.Replace('\\','/')), StringComparison.OrdinalIgnoreCase);
            a.PlateFileName = a.AccountingPlateConfirmed ? gcodeEntry.Name : null;
            using (var s = gcodeEntry.Open()) ScanGcode(s, a);

            var info = zip.GetEntry("Metadata/slice_info.config");
            if (info != null)
            {
                using var r = new StreamReader(info.Open());
                try
                {
                    using var xmlReader = System.Xml.XmlReader.Create(r, new System.Xml.XmlReaderSettings
                    {
                        DtdProcessing = System.Xml.DtdProcessing.Prohibit
                    });
                    var xml = System.Xml.Linq.XDocument.Load(xmlReader);
                    var plateNumber = Path.GetFileNameWithoutExtension(gcodeEntry.Name).Split('_')[^1];
                    var plates = xml.Descendants("plate").ToList();
                    var plate = plates.FirstOrDefault(p => p.Elements("metadata").Any(m =>
                        (string?)m.Attribute("key") == "index" && (string?)m.Attribute("value") == plateNumber));
                    if (plate == null && plates.Count == 1) plate = plates[0];
                    var filaments = (plate?.Elements("filament") ?? xml.Root?.Elements("filament") ??
                        Enumerable.Empty<System.Xml.Linq.XElement>()).ToList();
                    if (filaments.Count > 0) a.Colors = filaments.Count;
                    var metadataGrams = filaments.Sum(f => ParsePositive((string?)f.Attribute("used_g")));
                    if (metadataGrams > 0)
                    {
                        a.TotalGrams = metadataGrams;
                        a.FilamentEstimated = false;
                        var perTool = new List<FilamentUsage>();
                        foreach (var filament in filaments)
                        {
                            if (!int.TryParse((string?)filament.Attribute("id"), out var id) || id < 1) continue;
                            var grams = ParsePositive((string?)filament.Attribute("used_g"));
                            if (grams <= 0) continue;
                            var previous = a.FilamentUsage.FirstOrDefault(u => u.Tool == id - 1);
                            var type = (string?)filament.Attribute("type") ?? "";
                            var profile = previous?.Profile is { Length: > 0 } p &&
                                FilamentProfiles.Family(p) == FilamentProfiles.Family(type) ? p : FilamentProfiles.Profile(type);
                            perTool.Add(new(id - 1, profile, FilamentProfiles.Hex((string?)filament.Attribute("color")) ?? previous?.Hex, grams, false));
                        }
                        if (perTool.Count > 0 && Math.Abs(perTool.Sum(u => u.Grams) - metadataGrams) < 0.01)
                            a.FilamentUsage = perTool;
                    }
                }
                catch (System.Xml.XmlException ex)
                {
                    _logger.Warn("Gcode", $"Metadados .3mf inválidos em {a.FileName}: {ex.Message}");
                }
            }
        }
        else
        {
            using var fs = File.OpenRead(path);
            ScanGcode(fs, a);
        }

        if (a.Colors == 0) a.Colors = 1;

        _logger.Info("Gcode", $"Arquivo analisado: {a.FileName} — {a.Summary}");
        return a;
    }

    private static double ParsePositive(string? value) =>
        double.TryParse(value?.Replace(',', '.'), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture, out var parsed) && double.IsFinite(parsed) && parsed > 0
            ? parsed : 0;

    private static void ScanGcode(Stream stream, GcodeAnalysis a)
    {
        var filamentMeta = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        int changes = 0, afterFirstLayer = 0, layers = 0;
        var tools = new HashSet<int>();
        // G-code Bambu: G90/G91 definem coordenadas absolutas/relativas; G20/G21 definem unidades.
        bool absolute = true;
        bool? absoluteExtrusion = null;
        double totalWeight = 0, spoolWeights = 0, length = 0, extrusion = 0, retraction = 0, e = 0;
        double diameter = 1.75, density = 1.24;
        double unit = 1.0;
        double x = 0, y = 0, z = 0;
        double dxTotal = 0, dyTotal = 0, dzTotal = 0;
        using var reader = new StreamReader(stream, Encoding.UTF8, false, 1 << 16);
        string? line;
        while ((line = reader.ReadLine()) != null)
        {
            if (line.StartsWith(';'))
            {
                var field = Regex.Match(line,
                    @"^;\s*(filament_(?:type|colour|color|settings_id|density|diameter)|filament used \[(?:g|mm)\]|total filament (?:weight \[g\]|length \[mm\]))\s*[:=]\s*(.*)$",
                    RegexOptions.IgnoreCase);
                if (field.Success) filamentMeta[field.Groups[1].Value] = field.Groups[2].Value.Trim();
            }
            var metadata = FilamentComment.Match(line);
            if (metadata.Success)
            {
                var text = metadata.Groups[3].Value.Trim();
                var values = text.Contains(';') ? text.Split(';') : text.Split(',');
                var sum = values.Sum(ParsePositive);
                if (metadata.Groups[2].Value.Equals("mm", StringComparison.OrdinalIgnoreCase))
                    length = Math.Max(length, sum);
                else if (metadata.Groups[1].Success)
                    totalWeight = Math.Max(totalWeight, ParsePositive(text));
                else
                    spoolWeights = Math.Max(spoolWeights, sum);
            }
            if (line.TrimStart().StartsWith(';'))
            {
                var setting = line.TrimStart(' ', ';').Split('=', 2, StringSplitOptions.TrimEntries);
                if (setting.Length == 2)
                {
                    var value = ParsePositive(setting[1].Split(';')[0]);
                    if (value > 0 && setting[0] == "filament_diameter") diameter = value;
                    if (value > 0 && setting[0] == "filament_density") density = value;
                }
            }

            if (line.StartsWith("; CHANGE_LAYER") || line.StartsWith(";LAYER_CHANGE") || line.StartsWith("; LAYER_CHANGE")) layers++;
            if (line.Length < 2) continue;
            var code = line.Split(';', 2)[0].Trim();
            if (code.Length == 0) continue;
            code = Regex.Replace(code, @"^N\d+\s*", "", RegexOptions.IgnoreCase);
            if (Regex.IsMatch(code, @"^(?:N\d+\s*)?M8[23](?=\s|$)", RegexOptions.IgnoreCase))
            {
                absoluteExtrusion = Regex.IsMatch(code, @"M82", RegexOptions.IgnoreCase);
                continue;
            }
            // Aceita linhas numeradas (N123 G1...) e ignora comandos que não movimentam os eixos.
            if (Regex.IsMatch(code, @"(?:^|\s)G90(?:\s|$)", RegexOptions.IgnoreCase)) { absolute = true; continue; }
            if (Regex.IsMatch(code, @"(?:^|\s)G91(?:\s|$)", RegexOptions.IgnoreCase)) { absolute = false; continue; }
            if (Regex.IsMatch(code, @"(?:^|\s)G20(?:\s|$)", RegexOptions.IgnoreCase)) { unit = 25.4; continue; }
            if (Regex.IsMatch(code, @"(?:^|\s)G21(?:\s|$)", RegexOptions.IgnoreCase)) { unit = 1.0; continue; }
            if (Regex.IsMatch(code, @"(?:^|\s)G92(?=\s|[XYZE]|$)", RegexOptions.IgnoreCase))
            {
                foreach (Match w in AxisWordRx.Matches(code))
                {
                    var v = double.Parse(w.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) * unit;
                    switch (w.Groups[1].Value.ToUpperInvariant()) { case "X": x=v; break; case "Y": y=v; break; case "Z": z=v; break; case "E": e=v; break; }
                }
                continue;
            }
            if (Regex.IsMatch(code, @"(?:^|\s)G28(?=\s|[XYZE]|$)", RegexOptions.IgnoreCase))
            {
                // Homing reposiciona a referência; não contabilizamos a distância desconhecida até os fins de curso.
                if (Regex.IsMatch(code, @"(?:^|\s)X(?=\s|[-+]?\d|$)", RegexOptions.IgnoreCase)) x=0;
                if (Regex.IsMatch(code, @"(?:^|\s)Y(?=\s|[-+]?\d|$)", RegexOptions.IgnoreCase)) y=0;
                if (Regex.IsMatch(code, @"(?:^|\s)Z(?=\s|[-+]?\d|$)", RegexOptions.IgnoreCase)) z=0;
                if (!Regex.IsMatch(code, @"(?:^|\s)[XYZ](?=\s|[-+]?\d|$)", RegexOptions.IgnoreCase)) x=y=z=0;
                continue;
            }

            // Alguns exportadores omitem o espaço entre o comando e o primeiro eixo (G1X10).
            var motion = Regex.Match(code, @"^G0?([0-3])(?=\s|[XYZEFIJ]|$)", RegexOptions.IgnoreCase);
            var previousX = x;
            var previousY = y;
            double i = 0, j = 0;
            if (motion.Success)
            {
                foreach (Match w in AxisWordRx.Matches(code))
                {
                    var axis = w.Groups[1].Value.ToUpperInvariant();
                    var value = double.Parse(w.Groups[2].Value, System.Globalization.CultureInfo.InvariantCulture) * unit;
                    switch (axis)
                    {
                        case "I": i = value; break;
                        case "J": j = value; break;
                        case "E":
                        {
                            var delta = (absoluteExtrusion ?? absolute) ? value - e : value;
                            e += delta;
                            if (delta < 0) retraction -= delta;
                            else
                            {
                                var recovered = Math.Min(delta, retraction);
                                retraction -= recovered;
                                extrusion += delta - recovered;
                            }
                            break;
                        }
                        case "X": { var next = absolute ? value : x + value; dxTotal += Math.Abs(next-x); x=next; break; }
                        case "Y": { var next = absolute ? value : y + value; dyTotal += Math.Abs(next-y); y=next; break; }
                        case "Z": { var next = absolute ? value : z + value; dzTotal += Math.Abs(next-z); z=next; break; }
                    }
                }
            }

            if (motion.Success && motion.Groups[1].Value is "2" or "3" && (i != 0 || j != 0))
            {
                var (travelX, travelY) = ArcTravel(previousX, previousY, x, y, i, j, motion.Groups[1].Value == "2");
                dxTotal += travelX - Math.Abs(x - previousX);
                dyTotal += travelY - Math.Abs(y - previousY);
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
        a.TotalGrams = totalWeight > 0 ? totalWeight : spoolWeights;
        a.FilamentEstimated = a.TotalGrams <= 0;
        if (a.FilamentEstimated)
            a.TotalGrams = (length > 0 ? length : extrusion) * Math.PI * Math.Pow(diameter / 2, 2) * density / 1000;
        a.FilamentUsage = ReadFilamentUsage(filamentMeta);
        if (a.FilamentUsage.Count > 0)
        {
            a.TotalGrams = a.FilamentUsage.Sum(u => u.Grams);
            a.FilamentEstimated = a.FilamentUsage.Any(u => u.Estimated);
        }
        a.FilamentChanges = changes;
        a.Cuts = layers > 0 ? afterFirstLayer : Math.Max(0, changes - 1);
        a.Layers = layers;
        a.Colors = tools.Count;
        a.AxisXMillimeters = Math.Round(dxTotal, 2);
        a.AxisYMillimeters = Math.Round(dyTotal, 2);
        a.AxisZMillimeters = Math.Round(dzTotal, 2);
    }

    internal static List<FilamentUsage> ReadFilamentUsage(IReadOnlyDictionary<string, string> metadata)
    {
        string[] List(params string[] keys)
        {
            var value = keys.Select(k => metadata.GetValueOrDefault(k)).FirstOrDefault(v => !string.IsNullOrWhiteSpace(v));
            return value?.Split(value.Contains(';') ? ';' : ',', StringSplitOptions.TrimEntries)
                .Select(s => s.Trim('"')).ToArray() ?? [];
        }

        var weights = List("total filament weight [g]", "filament used [g]");
        var lengths = List("total filament length [mm]", "filament used [mm]");
        var types = List("filament_type");
        var profiles = List("filament_settings_id");
        var colors = List("filament_colour", "filament_color");
        var densities = List("filament_density");
        var diameters = List("filament_diameter");
        var result = new List<FilamentUsage>();
        if (types.Length == 0 && profiles.Length == 0 && colors.Length == 0) return result;
        bool useLength = weights.Length == 0;
        var values = useLength ? lengths : weights;
        // A single whole-job total cannot be allocated among multiple sliced materials.
        if (values.Length == 1 && Math.Max(types.Length, colors.Length) > 1) return result;
        for (int i = 0; i < values.Length; i++)
        {
            var grams = ParsePositive(values[i]);
            if (grams <= 0) continue;
            var type = FilamentProfiles.Profile(types.ElementAtOrDefault(i));
            var profile = FilamentProfiles.Profile(profiles.ElementAtOrDefault(i));
            if (profile.Length == 0 || (type.Length > 0 && FilamentProfiles.Family(profile) != FilamentProfiles.Family(type))) profile = type;
            if (useLength)
            {
                var density = ParsePositive(densities.ElementAtOrDefault(i) ?? densities.FirstOrDefault());
                var diameter = ParsePositive(diameters.ElementAtOrDefault(i) ?? diameters.FirstOrDefault());
                grams *= Math.PI * Math.Pow((diameter > 0 ? diameter : 1.75) / 2, 2) *
                    (density > 0 ? density : FilamentProfiles.Family(profile) == "PETG" ? 1.27 : 1.24) / 1000;
            }
            result.Add(new(i, profile, FilamentProfiles.Hex(colors.ElementAtOrDefault(i)), grams, useLength));
        }
        return result;
    }

    private static (double X, double Y) ArcTravel(double x0, double y0, double x1, double y1,
        double i, double j, bool clockwise)
    {
        var centerX = x0 + i;
        var centerY = y0 + j;
        var radius = Math.Sqrt(i * i + j * j);
        var start = Math.Atan2(-j, -i);
        var end = Math.Atan2(y1 - centerY, x1 - centerX);
        var direction = clockwise ? -1 : 1;
        static double Positive(double angle) => (angle % Math.Tau + Math.Tau) % Math.Tau;
        var sweep = Positive(direction * (end - start));
        if (sweep < 1e-10) sweep = Math.Tau;

        double totalX = 0, totalY = 0;
        var previousX = x0;
        var previousY = y0;
        var extrema = Enumerable.Range(0, 4).Select(n => n * Math.PI / 2)
            .Select(angle => (Angle: angle, Offset: Positive(direction * (angle - start))))
            .Where(point => point.Offset > 1e-10 && point.Offset < sweep)
            .OrderBy(point => point.Offset);
        foreach (var point in extrema)
        {
            var x = centerX + radius * Math.Cos(point.Angle);
            var y = centerY + radius * Math.Sin(point.Angle);
            totalX += Math.Abs(x - previousX);
            totalY += Math.Abs(y - previousY);
            previousX = x;
            previousY = y;
        }
        return (totalX + Math.Abs(x1 - previousX), totalY + Math.Abs(y1 - previousY));
    }

    public Task<GcodeAnalysis> AnalyzeFileAsync(string path, string source, string? associatedJobName = null, string? printerId = null, string? jobId = null) =>
        Task.Run(() => AnalyzeFile(path, source, associatedJobName, printerId, jobId));

    // ---------------------------------------------------------- Obtenção automática (FTPS)

    /// <summary>Tenta baixar o arquivo da impressora e analisá-lo. Em caso de falha só registra no log.</summary>
    public async Task TryAutoAnalyzeAsync(PrinterModel printer, string jobName, string? gcodeFileName = null, bool forceRetry = false, string? jobId = null)
    {
        var key = Normalize(jobName);

        if (key.Length == 0 || key is "—" or "-" || (!forceRetry && (jobId == null ? TryGet(jobName, printer.Id) != null : Analyses.Any(a => a.JobId == jobId))) || printer.IsDemo) return;
        if (string.IsNullOrWhiteSpace(printer.IpAddress) || string.IsNullOrWhiteSpace(printer.EncryptedAccessCode)) return;

        var attemptKey = printer.Id + "|" + key + "|" + jobId;
        lock (_running)
        {
            if (_running.Contains(attemptKey)) return;
            // Retentativas automáticas respeitam intervalo; ação manual no histórico ignora o bloqueio.
            if (!forceRetry && _lastAttempt.TryGetValue(attemptKey, out var last) && (DateTime.Now - last).TotalMinutes < 4) return;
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
                remote = await FindRemoteFileAsync(printer.IpAddress, code, jobName, gcodeFileName, cts.Token);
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
            if (!File.Exists(temp) || new FileInfo(temp).Length == 0)
                throw new InvalidDataException("O arquivo localizado está vazio ou incompleto.");

            // Confirma ZIP + G-code fatiado real. A extensão do nome não é prova de conteúdo.
            if (!HasSlicedGcode(temp))
                throw new InvalidDataException($"O arquivo remoto '{Path.GetFileName(remote)}' é .3mf, mas não contém Metadata/plate_N.gcode.");
            var cacheDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "EXPOMIX BAMBU", "Jobs", printer.Id);
            Directory.CreateDirectory(cacheDir);
            var cachedPath = Path.Combine(cacheDir, $"{DateTime.Now:yyyyMMdd_HHmmss}_{safeName}.gcode.3mf");
            File.Copy(temp, cachedPath, overwrite: true);
            var result = await Task.Run(() => ReadAnalysis(cachedPath, "Impressora (FTPS)", jobName, printer.Id, jobId, gcodeFileName));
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
                    else _ = dispatcher.BeginInvoke((Action)ApplyPreview);
                }
            }
            catch (Exception ex) { _logger.Warn("Gcode", $"Prévia do projeto indisponível: {ex.Message}"); }
            await Task.Run(() => SharedPrintArchive.Publish(cachedPath, printer.Id, _logger));
            Store(result);
            _logger.Info("Gcode", $"Captura automática concluída: '{Path.GetFileName(remote)}' associado ao trabalho '{jobName}' ({printer.Name}). Cópia: {cachedPath}");
        }
        catch (Exception ex)
        {
            _logger.Error("Gcode", $"Análise automática falhou para '{jobName}' em {printer.Name}; arquivo remoto/caminho deve ser conferido.", ex);
        }
        finally
        {
            lock (_running) _running.Remove(attemptKey);
            try { if (temp != null && File.Exists(temp)) File.Delete(temp); } catch { }
        }
    }

    /// <summary>Garante uma cópia local válida do projeto; se ausente, recupera o .3mf via FTPS.</summary>
    public async Task<string> EnsureLocalProjectAsync(GcodeAnalysis analysis, PrinterModel printer, string jobName, CancellationToken ct = default)
    {
        if (!string.IsNullOrWhiteSpace(analysis.LocalFilePath) && File.Exists(analysis.LocalFilePath) &&
            HasSlicedGcode(analysis.LocalFilePath))
            return analysis.LocalFilePath;

        if (printer.IsDemo) throw new InvalidOperationException("Impressora DEMO não permite recuperar arquivos reais.");
        if (string.IsNullOrWhiteSpace(printer.IpAddress) || string.IsNullOrWhiteSpace(printer.EncryptedAccessCode))
            throw new InvalidOperationException("Configure o IP e o Access Code LAN da impressora antes de recuperar o projeto.");

        var accessCode = _secrets.Unprotect(printer.EncryptedAccessCode);
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(150));
        var remote = await FindRemoteFileAsync(printer.IpAddress, accessCode, jobName, analysis.FileName, timeout.Token);
        if (remote == null)
            throw new FileNotFoundException($"Nenhum .gcode.3mf ou .3mf compatível foi localizado no FTPS para '{jobName}'.");

        var cacheDir = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData),
            "EXPOMIX BAMBU", "Jobs", printer.Id);
        Directory.CreateDirectory(cacheDir);
        var safeName = string.Concat(Path.GetFileNameWithoutExtension(remote)
            .Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var local = Path.Combine(cacheDir, $"{DateTime.Now:yyyyMMdd_HHmmss}_{safeName}.3mf");
        using (var ftp = new ImplicitFtpsClient(printer.IpAddress))
        {
            await ftp.ConnectAsync("bblp", accessCode, timeout.Token);
            await ftp.DownloadAsync(remote, local, timeout.Token);
        }

        if (!HasSlicedGcode(local))
        {
            try { File.Delete(local); } catch { }
            throw new InvalidDataException($"O arquivo '{Path.GetFileName(remote)}' foi baixado, mas não possui Metadata/plate_N.gcode.");
        }

        await Task.Run(() => SharedPrintArchive.Publish(local, printer.Id, _logger));
        analysis.LocalFilePath = local;
        analysis.FileName = Path.GetFileName(remote);
        analysis.Source = "Impressora (FTPS — recuperação sob demanda)";
        analysis.AnalyzedAt = DateTime.Now;
        _json.Save(StoreKey, Analyses.ToList());
        _logger.Info("Gcode", $"Projeto recuperado para abertura no Bambu Studio: remoto='{remote}', local='{local}', impressora='{printer.Name}'.");
        return local;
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
                    var files = names.Where(IsSupported3mfName).Take(8).ToList();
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

    private static bool IsSupported3mfName(string name) =>
        name.EndsWith(".gcode.3mf", StringComparison.OrdinalIgnoreCase) ||
        name.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase);

    private async Task<string?> FindRemoteFileAsync(string host, string accessCode, string jobName, string? gcodeFileName, CancellationToken ct)
    {
        using var ftp = new ImplicitFtpsClient(host);
        await ftp.ConnectAsync("bblp", accessCode, ct);
        var candidates = new List<string>();
        foreach (var dir in new[] { "/cache", "/model", "/" })
        {
            List<string> names;
            try { names = await ftp.ListAsync(dir, ct); }
            catch (IOException) { continue; }
            foreach (var rawName in names)
            {
                var name = rawName.Trim().Trim('"');
                if (!IsSupported3mfName(name) || name.Contains('\r') || name.Contains('\n')) continue;
                candidates.Add(name.StartsWith('/') ? name : dir.TrimEnd('/') + "/" + name);
            }
        }
        return MatchRemoteFile(candidates, jobName, gcodeFileName);
    }

    internal static string? MatchRemoteFile(IEnumerable<string> files, string jobName, string? fileHint)
    {
        var paths = files.Distinct(StringComparer.Ordinal).ToList();
        var hint = (fileHint ?? "").Replace('\\', '/').Trim();
        if (hint.StartsWith('/') && paths.Contains(hint, StringComparer.Ordinal)) return hint;
        var keys = new[] { FileMatchKey(hint), FileMatchKey(jobName) }
            .Where(key => key.Length > 0 && !Regex.IsMatch(key, @"^plate \d+$")).Distinct().ToList();
        foreach (var key in keys)
        {
            var matches = paths.Where(path => FileMatchKey(path) == key).ToList();
            if (matches.Count == 1) return matches[0];
            if (matches.Count > 1) return null;
        }
        return null;
    }

    private static string FileMatchKey(string? name)
    {
        var value = Path.GetFileName((name ?? "").Replace('\\', '/')).Trim();
        while (value.EndsWith(".3mf", StringComparison.OrdinalIgnoreCase) ||
               value.EndsWith(".gcode", StringComparison.OrdinalIgnoreCase))
            value = Path.GetFileNameWithoutExtension(value);
        value = Regex.Replace(value, @"^\d{8}[_ -]\d{6}[_ -]+", "");
        value = Regex.Replace(value, @"[ _-]+", " ");
        value = string.Concat(value.Normalize(NormalizationForm.FormD)
            .Where(ch => System.Globalization.CharUnicodeInfo.GetUnicodeCategory(ch) != System.Globalization.UnicodeCategory.NonSpacingMark));
        return value.Trim().ToLowerInvariant();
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
            _reader = new StreamReader(_ssl, new UTF8Encoding(false), false);
            _writer = new StreamWriter(_ssl, new UTF8Encoding(false)) { NewLine = "\r\n", AutoFlush = true };

            await ReadReplyAsync(ct);                       // 220
            Expect(await SendAsync($"USER {user}", ct), 331, 230);
            Expect(await SendAsync($"PASS {pass}", ct), 230);
            await SendAsync("PBSZ 0", ct);
            await SendAsync("PROT P", ct);
            await SendAsync("TYPE I", ct);
            // Bambu pode listar nomes UTF-8 (acentos); habilita a codificação no canal de controle.
            try { await SendAsync("OPTS UTF8 ON", ct); } catch { /* alguns firmwares não implementam OPTS UTF8 */ }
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

        public async Task<DateTime?> Modified(string path,CancellationToken ct)
        {
            if(path.Any(char.IsControl))return null;
            var r=await SendAsync("MDTM "+path,ct);
            return r.Code==213 && r.Text.Length>=18 && DateTime.TryParseExact(r.Text.Substring(4,14),
                "yyyyMMddHHmmss",System.Globalization.CultureInfo.InvariantCulture,
                System.Globalization.DateTimeStyles.AssumeUniversal|System.Globalization.DateTimeStyles.AdjustToUniversal,out var dt)?dt:null;
        }

        public async Task DownloadAsync(string remotePath, string localPath, CancellationToken ct)
        {
            var (tcp, ssl) = await OpenDataAsync(ct);
            using (tcp) using (ssl)
            {
                var r = await SendAsync($"RETR {remotePath}", ct);
                if (r.Code is not (125 or 150)) throw new IOException($"FTP: RETR {r.Code} para caminho remoto '{remotePath}'. Verifique codificação UTF-8, diretório e permissões do arquivo.");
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
