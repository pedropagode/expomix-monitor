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
    private readonly PrinterFilamentAssignments _assignments;

    [ObservableProperty] private int selectedFilamentSlot;
    [ObservableProperty] private VooltProduct? selectedSlotFilament;
    [ObservableProperty] private VooltProduct? selectedSecondColor;
    [ObservableProperty] private string gcodeColorAlias = "";
    [ObservableProperty] private string slotStatus = "";
    [ObservableProperty] private string slotSearch = "";
    public ObservableCollection<VooltProduct> SlotProducts { get; } = [];

    partial void OnSlotSearchChanged(string value) => LoadSlotProducts();
    partial void OnSelectedFilamentSlotChanged(int value) => LoadSlotAssignment();

    private void LoadSlotProducts()
    {
        var query = SlotSearch.Trim();
        var selected = SelectedSlotFilament;
        var second = SelectedSecondColor;
        SlotProducts.Clear();
        foreach (var p in _assignments.Products().Where(p => p == selected || p == second ||
            p.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) || p.Sku.Contains(query, StringComparison.OrdinalIgnoreCase)))
            SlotProducts.Add(p);
        SelectedSlotFilament = selected;
        SelectedSecondColor = second;
    }

    private void LoadSlotAssignment()
    {
        if (Printer is not { } printer || SelectedFilamentSlot <= 0) return;
        var custom = _assignments.Get(printer, SelectedFilamentSlot);
        var native = printer.AmsSlots.FirstOrDefault(s => s.SlotIndex == SelectedFilamentSlot);
        SelectedSlotFilament = custom?.Primary;
        SelectedSecondColor = custom?.Secondary;
        GcodeColorAlias = custom?.GcodeHex ?? "";
        LoadSlotProducts();
        SlotStatus = $"Bambu: {native?.Material ?? "—"} · {native?.ReportedColorHex ?? "cor não informada"}" +
            (custom == null ? "" : $" | Cadastro local: {custom.Primary.Color}" +
                (custom.Secondary == null ? "" : $" / {custom.Secondary.Color}"));
    }

    [RelayCommand]
    private void SaveSlotAssignment()
    {
        if (Printer == null || SelectedFilamentSlot <= 0 || SelectedSlotFilament == null ||
            App.Accounts?.AllowAdmin("identificar filamento na impressora") != true) return;
        var alias = FilamentProfiles.Hex(GcodeColorAlias);
        if (!string.IsNullOrWhiteSpace(GcodeColorAlias) && alias == null)
        {
            _store.NotifyToast("A cor do G-code deve estar em hexadecimal, por exemplo #FEC600.", true);
            return;
        }
        try
        {
            _assignments.Set(Printer, SelectedFilamentSlot, SelectedSlotFilament, SelectedSecondColor, alias);
            LoadSlotAssignment();
            _store.NotifyToast("Identificação de filamento salva neste aplicativo.");
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException) { _store.NotifyToast(ex.Message, true); }
    }

    [RelayCommand]
    private void RestoreSlotAssignment()
    {
        if (Printer == null || SelectedFilamentSlot <= 0 ||
            App.Accounts?.AllowAdmin("restaurar identificação do filamento") != true) return;
        try
        {
            _assignments.Set(Printer, SelectedFilamentSlot, null, null);
            LoadSlotAssignment();
        }
        catch (InvalidOperationException ex) { _store.NotifyToast(ex.Message, true); }
    }

    [RelayCommand]
    private void ClearSecondColor() => SelectedSecondColor = null;

    [ObservableProperty] private PrinterModel? printer;
    [ObservableProperty] private string editName = string.Empty;
    [ObservableProperty] private string editTagCode = string.Empty;
    [ObservableProperty] private string editModel = string.Empty;
    [ObservableProperty] private string editIp = string.Empty;
    [ObservableProperty] private string editSerial = string.Empty;
    [ObservableProperty] private string editNewAccessCode = string.Empty;
    [ObservableProperty] private string editAccentHex = "#3B82F6";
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
    private readonly ObservableCollection<double> _nozzleValues = [];
    private readonly ObservableCollection<double> _bedValues = [];
    private DateTime _lastTempPoint = DateTime.MinValue;
    private string _tempPrinterId = string.Empty;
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
        JobAnalysisService jobAnalysis, PrinterFilamentAssignments assignments)
    {
        _store = store;
        _mqtt = mqtt;
        _secrets = secrets;
        _jobAnalysis = jobAnalysis;
        _assignments = assignments;
        _store.StateTicked += RefreshLiveSection;
    }

    public void LoadPrinter(PrinterModel target)
    {
        Printer = target;
        SelectedFilamentSlot = 0;
        SlotStatus = "";
        SelectedSlotFilament = null;
        SelectedSecondColor = null;
        GcodeColorAlias = "";
        LoadSlotProducts();
        EditName = target.Name;
        EditTagCode = target.TagCode;
        EditModel = target.Model;
        EditIp = target.IpAddress;
        EditSerial = target.SerialNumber;
        EditNewAccessCode = string.Empty;
        EditAccentHex = target.AccentColorHex;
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
        if (SelectedFilamentSlot == 0) SelectedFilamentSlot = AmsSlots.FirstOrDefault()?.SlotIndex ?? 0;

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
        foreach (var removed in AmsSlots.Where(s => !Printer.AmsSlots.Any(p => p.SlotIndex == s.SlotIndex)).ToList())
            AmsSlots.Remove(removed);
        foreach (var slot in Printer.AmsSlots)
        {
            var current = AmsSlots.FirstOrDefault(s => s.SlotIndex == slot.SlotIndex);
            if (current == null) { AmsSlots.Add(slot); continue; }
            current.Material = slot.Material;
            current.ColorName = slot.ColorName;
            current.ColorHex = slot.ColorHex;
            current.RemainingPercent = slot.RemainingPercent;
            current.IsActive = slot.IsActive;
            current.IsAvailable = slot.IsAvailable;
            current.ReportedColorHex = slot.ReportedColorHex;
        }
        if (SelectedFilamentSlot == 0) SelectedFilamentSlot = AmsSlots.FirstOrDefault()?.SlotIndex ?? 0;
        var pal = _store.Settings.Palette;
        var textColor = ToSkColor(pal.TextMuted);
        var borderColor = ToSkColor(pal.Border);
        var points = Printer.RecentTelemetry.OrderBy(x => x.Timestamp).TakeLast(120).ToList();
        if (points.Count == 0) return;

        // Uma série persistente por impressora; telemetria nova só acrescenta pontos.
        if (TempChartSeries.Length != 2 || _tempPrinterId != Printer.Id)
        {
            _nozzleValues.Clear(); _bedValues.Clear();
            _lastTempPoint = DateTime.MinValue;
            _tempPrinterId = Printer.Id;
            TempChartSeries =
            [
                new LineSeries<double> { Name = "Bico (°C)", Values = _nozzleValues,
                    Stroke = new SolidColorPaint(ToSkColor(pal.StatusError), 2.3f), Fill = null, GeometrySize = 0, LineSmoothness = 0.45 },
                new LineSeries<double> { Name = "Mesa (°C)", Values = _bedValues,
                    Stroke = new SolidColorPaint(ToSkColor(pal.Secondary), 2.3f), Fill = null, GeometrySize = 0, LineSmoothness = 0.45 }
            ];
            TempChartYAxes = [ChartAxes.Value(textColor, borderColor)];
        }

        foreach (var point in points.Where(x => x.Timestamp > _lastTempPoint))
        {
            _nozzleValues.Add(point.NozzleTemp ?? 0);
            _bedValues.Add(point.BedTemp ?? 0);
            _lastTempPoint = point.Timestamp;
        }
        while (_nozzleValues.Count > 120) _nozzleValues.RemoveAt(0);
        while (_bedValues.Count > 120) _bedValues.RemoveAt(0);
    }

    [RelayCommand]
    private async Task SaveSettingsAsync()
    {
        if (App.Accounts?.AllowAdmin("salvar ajustes da impressora") != true) return;
        App.Accounts.Audit("Ação solicitada · salvar ajustes da impressora");
       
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
        if (App.Accounts?.AllowAdmin("test lan connection") != true) return;
        App.Accounts.Audit("Ação solicitada · test lan connection");
       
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
        if (App.Accounts?.AllowAdmin("test ftps connection") != true) return;
        App.Accounts.Audit("Ação solicitada · test ftps connection");
       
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
