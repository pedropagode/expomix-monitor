using System.Collections.ObjectModel;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BambuMonitor.Models;
using BambuMonitor.Services;
using LiveChartsCore;
using LiveChartsCore.SkiaSharpView;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;

namespace BambuMonitor.ViewModels;

public partial class PrinterDetailViewModel : ObservableObject
{
    private readonly AppWorkspaceStore _store;
    private readonly BambuLanMqttService _mqtt;
    private readonly SecretProtectionService _secrets;
    private readonly JobAnalysisService _jobAnalysis;

    [ObservableProperty] private PrinterModel? printer;
    [ObservableProperty] private string editName = string.Empty;
    [ObservableProperty] private string editTagCode = string.Empty;
    [ObservableProperty] private string editModel = string.Empty;
    [ObservableProperty] private string editIp = string.Empty;
    [ObservableProperty] private string editSerial = string.Empty;
    [ObservableProperty] private string editNewAccessCode = string.Empty;
    [ObservableProperty] private string editAccentHex = "#3B82F6";
    [ObservableProperty] private double editFilamentCostKg = 110;
    [ObservableProperty] private string editDefaultMaterial = "PLA";
    [ObservableProperty] private double editPowerWatts = 120;
    [ObservableProperty] private int editDisconnectSec = 60;
    [ObservableProperty] private int editPauseMin = 20;
    [ObservableProperty] private double editMaxNozzleTemp = 305;
    [ObservableProperty] private double editMaxBedTemp = 105;
    [ObservableProperty] private int editMaintDays = 15;
    [ObservableProperty] private int editMaintHours = 50;
    [ObservableProperty] private bool editMonitoringEnabled = true;
    [ObservableProperty] private bool editNotificationsEnabled = true;
    [ObservableProperty] private string connectionTestResult = string.Empty;

    [ObservableProperty] private ISeries[] tempChartSeries = [];
    [ObservableProperty] private Axis[] tempChartXAxes = [new Axis { IsVisible = false }];
    [ObservableProperty] private Axis[] tempChartYAxes = [new Axis()];

    public ObservableCollection<AmsSlotModel> AmsSlots { get; } = [];
    public ObservableCollection<PrintJobRecord> PrinterJobs { get; } = [];
    public ObservableCollection<PrinterEventRecord> PrinterEvents { get; } = [];
    public ObservableCollection<MaintenanceTask> PrinterMaintenances { get; } = [];
    public ObservableCollection<AlertItem> PrinterAlerts { get; } = [];

    public string[] MaterialOptions { get; } = ["PLA", "PETG", "ABS", "TPU", "ASA", "PA"];

    public PrinterDetailViewModel(
        AppWorkspaceStore store,
        BambuLanMqttService mqtt,
        SecretProtectionService secrets,
        JobAnalysisService jobAnalysis)
    {
        _store = store;
        _mqtt = mqtt;
        _secrets = secrets;
        _jobAnalysis = jobAnalysis;
        _store.StateTicked += RefreshLiveSection;
    }

    public void LoadPrinter(PrinterModel target)
    {
        Printer = target;
        EditName = target.Name;
        EditTagCode = target.TagCode;
        EditModel = target.Model;
        EditIp = target.IpAddress;
        EditSerial = target.SerialNumber;
        EditNewAccessCode = string.Empty;
        EditAccentHex = target.AccentColorHex;
        EditFilamentCostKg = target.DefaultFilamentCostPerKg;
        EditDefaultMaterial = target.DefaultMaterial;
        EditPowerWatts = target.PowerWatts;
        EditDisconnectSec = target.DisconnectAlertSeconds;
        EditPauseMin = target.PauseAlertMinutes;
        EditMaxNozzleTemp = target.MaxNozzleTempAlert;
        EditMaxBedTemp = target.MaxBedTempAlert;
        EditMaintDays = target.DefaultMaintenanceIntervalDays;
        EditMaintHours = target.DefaultMaintenanceIntervalHours;
        EditMonitoringEnabled = target.IsMonitoringEnabled;
        EditNotificationsEnabled = target.NotificationsEnabled;
        ConnectionTestResult = target.IsDemo
            ? "Modo demonstração simulado (não envia comandos reais)."
            : (target.HasAccessCode ? "Código de acesso protegido por DPAPI configurado." : "Código de acesso não configurado.");

        RefreshLists();
        RefreshLiveSection();
    }

    private void RefreshLists()
    {
        if (Printer == null) return;

        AmsSlots.Clear();
        foreach (var s in Printer.AmsSlots) AmsSlots.Add(s);

        PrinterJobs.Clear();
        foreach (var j in _store.Jobs.Where(x => x.PrinterId == Printer.Id).Take(60))
            PrinterJobs.Add(j);

        PrinterEvents.Clear();
        foreach (var e in _store.Events.Where(x => x.PrinterId == Printer.Id).Take(60))
            PrinterEvents.Add(e);

        PrinterMaintenances.Clear();
        foreach (var m in _store.MaintenanceTasks.Where(x => x.PrinterId == Printer.Id))
            PrinterMaintenances.Add(m);

        PrinterAlerts.Clear();
        foreach (var a in _store.Alerts.Where(x => x.PrinterId == Printer.Id).Take(30))
            PrinterAlerts.Add(a);
    }

    private void RefreshLiveSection()
    {
        if (Printer == null) return;

        var pal = _store.Settings.Palette;
        var textColor = ToSkColor(pal.TextMuted);
        var borderColor = ToSkColor(pal.Border);

        var pts = Printer.RecentTelemetry;
        if (pts.Count > 0)
        {
            TempChartSeries =
            [
                new LineSeries<double>
                {
                    Name = "Bico (°C)",
                    Values = pts.Select(x => x.NozzleTemp ?? 0).ToArray(),
                    Stroke = new SolidColorPaint(ToSkColor(pal.StatusError), 2.3f),
                    Fill = null,
                    GeometrySize = 0
                },
                new LineSeries<double>
                {
                    Name = "Mesa (°C)",
                    Values = pts.Select(x => x.BedTemp ?? 0).ToArray(),
                    Stroke = new SolidColorPaint(ToSkColor(pal.Secondary), 2.3f),
                    Fill = null,
                    GeometrySize = 0
                }
            ];
            TempChartYAxes = [ChartAxes.Value(textColor, borderColor)];
        }
    }

    [RelayCommand]
    private async Task SaveSettingsAsync()
    {
        if (Printer == null) return;
        if (string.IsNullOrWhiteSpace(EditName))
        {
            _store.NotifyToast("O nome não pode ficar vazio.", isError: true);
            return;
        }

        Printer.Name = EditName.Trim();
        Printer.TagCode = EditTagCode.Trim();
        Printer.Model = EditModel.Trim();
        Printer.IpAddress = EditIp.Trim();
        Printer.SerialNumber = EditSerial.Trim();
        if (ThemeService.TryNormalizeHex(EditAccentHex, out var norm))
            Printer.AccentColorHex = norm;
        Printer.DefaultFilamentCostPerKg = Math.Max(0, EditFilamentCostKg);
        Printer.DefaultMaterial = EditDefaultMaterial;
        Printer.PowerWatts = Math.Max(10, EditPowerWatts);
        Printer.DisconnectAlertSeconds = Math.Clamp(EditDisconnectSec, 10, 3600);
        Printer.PauseAlertMinutes = Math.Clamp(EditPauseMin, 1, 1440);
        Printer.MaxNozzleTempAlert = Math.Clamp(EditMaxNozzleTemp, 150, 350);
        Printer.MaxBedTempAlert = Math.Clamp(EditMaxBedTemp, 40, 140);
        Printer.DefaultMaintenanceIntervalDays = Math.Max(1, EditMaintDays);
        Printer.DefaultMaintenanceIntervalHours = Math.Max(1, EditMaintHours);
        Printer.IsMonitoringEnabled = EditMonitoringEnabled;
        Printer.NotificationsEnabled = EditNotificationsEnabled;

        await _store.SavePrinterAsync(Printer, string.IsNullOrWhiteSpace(EditNewAccessCode) ? null : EditNewAccessCode);
        EditNewAccessCode = string.Empty;
        Printer.RefreshFormattedFields();
    }

    [RelayCommand]
    private async Task TestLanConnectionAsync()
    {
        if (Printer == null) return;
        if (Printer.IsDemo)
        {
            ConnectionTestResult = "Impressora DEMO: conexão real desabilitada nesta unidade simulada.";
            return;
        }

        ConnectionTestResult = "Testando handshake TLS/MQTT na porta 8883...";
        var secret = string.IsNullOrWhiteSpace(EditNewAccessCode) ? Printer.EncryptedAccessCode : EditNewAccessCode;
        var (state, msg, _) = await _mqtt.TestConnectionAsync(EditIp, EditSerial, secret);
        ConnectionTestResult = $"[{state}] {msg}";
    }

    [RelayCommand]
    private async Task TestFtpsConnectionAsync()
    {
        if (Printer == null) return;
        if (Printer.IsDemo)
        {
            ConnectionTestResult = "Impressora DEMO: teste FTPS real desabilitado.";
            return;
        }

        try
        {
            ConnectionTestResult = "Testando FTPS (porta 990/TLS) e listando arquivos...";
            var encryptedOrPlain = string.IsNullOrWhiteSpace(EditNewAccessCode)
                ? Printer.EncryptedAccessCode : EditNewAccessCode;
            var code = string.IsNullOrWhiteSpace(EditNewAccessCode)
                ? (string.IsNullOrWhiteSpace(encryptedOrPlain) ? string.Empty : _secrets.Unprotect(encryptedOrPlain))
                : encryptedOrPlain;
            ConnectionTestResult = await _jobAnalysis.TestFtpsAsync(EditIp, code);
        }
        catch (Exception ex)
        {
            ConnectionTestResult = $"Falha no teste FTPS: {ex.Message}";
        }
    }

    private static SKColor ToSkColor(string hex)
    {
        var c = ThemeService.ParseColor(hex);
        return new SKColor(c.R, c.G, c.B, c.A);
    }
}
