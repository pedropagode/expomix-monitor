using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Windows.Threading;
using System.Diagnostics;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BambuMonitor.Data;
using BambuMonitor.Models;
using BambuMonitor.Services;
using MessageBox = System.Windows.MessageBox;
using OpenFileDialog = Microsoft.Win32.OpenFileDialog;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;

namespace BambuMonitor.ViewModels;

public sealed class ThemePresetChoice
{
    public ThemePreset Preset { get; init; }
    public string Title { get; init; } = string.Empty;
    public string PrimaryHex { get; init; } = string.Empty;
    public string BgHex { get; init; } = string.Empty;
    public string SurfaceHex { get; init; } = string.Empty;
}

public partial class SettingsViewModel : ObservableObject
{
    private readonly AppWorkspaceStore _store;
    private readonly ThemeService _themeService;
    private readonly BambuLanMqttService _mqtt;
    private readonly WindowsIntegrationService _windows;
    private readonly AppDbContext _db;
    private readonly LoggingService _logger;
    private bool _suppressLiveApply;
    public bool CanEditSettings => App.Accounts?.IsAdmin == true;
    [ObservableProperty] private string diagnosticsSummary = "Verifique o banco de dados, as conexões e o histórico.";

    [RelayCommand]
    private void RunDiagnostics()
    {
        var lines = new List<string>();
        try
        {
            using var connection = _db.CreateConnection();
            using var command = connection.CreateCommand();
            command.CommandText = "PRAGMA quick_check(1);";
            lines.Add(string.Equals(command.ExecuteScalar()?.ToString(), "ok", StringComparison.OrdinalIgnoreCase)
                ? "Banco de dados íntegro." : "O SQLite detectou um problema de integridade.");
        }
        catch (Exception ex)
        {
            _logger.Error("Diagnóstico", "Falha ao verificar integridade.", ex);
            lines.Add("Não foi possível verificar o banco. Veja o Registro para detalhes.");
        }
        if (_store.Printers.Count == 0) lines.Add("Nenhuma impressora cadastrada.");
        foreach (var printer in _store.Printers)
        {
            var completed = _store.Jobs.Where(job => job.PrinterId == printer.Id && job.Outcome == JobOutcome.Completed).ToList();
            var missingTravel = completed.Count(job => !job.AxisXMillimeters.HasValue);
            var missingWeight = completed.Count(job => job.FilamentGrams <= 0);
            lines.Add($"{printer.Name} · {printer.LanStateLabel} · {completed.Count} concluídas · {missingTravel} sem percurso · {missingWeight} sem peso");
        }
        DiagnosticsSummary = string.Join(Environment.NewLine, lines);
        App.Accounts?.Audit("Executou diagnóstico local.");
    }
    private readonly HashSet<string> _pendingChangedSettings = new(StringComparer.Ordinal);
    private readonly DispatcherTimer _autoSave = new() { Interval = TimeSpan.FromMilliseconds(600) };

    private static readonly HashSet<string> AutoSaveProps =
    [
        nameof(AppTitle), nameof(RefreshIntervalSeconds), nameof(AutoCollapseSidebar), nameof(ShowFullHistory),
        nameof(StartWithWindows), nameof(StartMinimized), nameof(StartInTray), nameof(MinimizeToTrayOnClose), nameof(MonitorInBackground),
        nameof(EnableWindowsNotifications), nameof(NotifyOnDisconnect), nameof(NotifyOnPrintFailed), nameof(NotifyOnPrintPaused),
        nameof(NotifyOnJobCompleted), nameof(NotifyOnAbnormalTemp), nameof(NotifyOnLowStock), nameof(NotifyOnMaintenanceDue),
        nameof(DedupeCooldownMinutes)
    ];

    protected override void OnPropertyChanged(PropertyChangedEventArgs e)
    {
        base.OnPropertyChanged(e);
        if (App.Accounts?.IsAdmin != true || _suppressLiveApply || e.PropertyName == null || !AutoSaveProps.Contains(e.PropertyName)) return;
        _pendingChangedSettings.Add(e.PropertyName);
        AutoSaveStatus = "Salvando...";
        _autoSave.Stop();
        _autoSave.Start();
    }

    /// <summary>Aplica e grava imediatamente (com debounce) qualquer ajuste geral, do Windows ou de notificações.</summary>
    private void ApplyAutoSave()
    {
        if (App.Accounts?.IsAdmin != true) { _pendingChangedSettings.Clear(); return; }
        var s = _store.Settings;
        s.AppTitle = string.IsNullOrWhiteSpace(AppTitle) ? "EXPOMIX BAMBU" : AppTitle.Trim();
        s.RefreshIntervalSeconds = Math.Clamp(RefreshIntervalSeconds, 1, 60);
        s.AutoCollapseSidebar = AutoCollapseSidebar;
        s.ShowFullHistory = ShowFullHistory;

        s.Windows.StartWithWindows = StartWithWindows;
        s.Windows.StartMinimized = StartMinimized;
        s.Windows.StartInTray = StartInTray;
        s.Windows.MinimizeToTrayOnClose = MinimizeToTrayOnClose;
        s.Windows.MonitorInBackground = MonitorInBackground;

        s.Notifications.EnableWindowsNotifications = EnableWindowsNotifications;
        s.Notifications.NotifyOnDisconnect = NotifyOnDisconnect;
        s.Notifications.NotifyOnPrintFailed = NotifyOnPrintFailed;
        s.Notifications.NotifyOnPrintPaused = NotifyOnPrintPaused;
        s.Notifications.NotifyOnJobCompleted = NotifyOnJobCompleted;
        s.Notifications.NotifyOnAbnormalTemp = NotifyOnAbnormalTemp;
        s.Notifications.NotifyOnLowStock = NotifyOnLowStock;
        s.Notifications.NotifyOnMaintenanceDue = NotifyOnMaintenanceDue;
        s.Notifications.DedupeCooldownMinutes = Math.Clamp(DedupeCooldownMinutes, 1, 240);

        var state = _windows.ApplyStartupPreference(s.Windows);
        UpdateStartupStatus(state);

        _store.SaveSettings(quiet: true);
        if (_pendingChangedSettings.Count > 0)
        {
            App.Accounts.Audit("Alterou configurações · " + string.Join(", ", _pendingChangedSettings.OrderBy(x => x)));
            _pendingChangedSettings.Clear();
        }
        AutoSaveStatus = $"Salvo automaticamente às {DateTime.Now:HH:mm:ss}";
    }

    private void UpdateStartupStatus(StartupState? state = null)
    {
        var st = state ?? _windows.GetStartupState();
        StartupStatus = WindowsIntegrationService.DescribeState(st);
        StartupNeedsAttention = st is StartupState.BlockedByWindows or StartupState.Error;
    }

    [RelayCommand]
    private void OpenWindowsStartupSettings()
    {
        if (App.Accounts?.AllowAdmin("open windows startup settings") != true) return;
        App.Accounts.Audit("Ação solicitada · open windows startup settings");
        _windows.OpenWindowsStartupSettings();
    }

    [RelayCommand]
    private void RecheckStartup() => UpdateStartupStatus();

    [ObservableProperty] private int selectedTabIndex;

    // General
    [ObservableProperty] private string appTitle = "EXPOMIX BAMBU";
    [ObservableProperty] private int refreshIntervalSeconds = 2;

    // Personalization - Theme & HEX Color Picker
    [ObservableProperty] private ThemePreset activeThemePreset = ThemePreset.DarkPremium;
    [ObservableProperty] private string selectedColorTarget = "Cor Principal";
    [ObservableProperty] private string activePickerHex = "#22C55E";
    [ObservableProperty] private string customThemeName = "Meu Tema";

    // Personalization - Layout
    [ObservableProperty] private LayoutDensity selectedDensity = LayoutDensity.Comfortable;
    [ObservableProperty] private bool showKpiTotal = true;
    [ObservableProperty] private bool showKpiOnline = true;
    [ObservableProperty] private bool showKpiOffline = true;
    [ObservableProperty] private bool showKpiPrinting = true;
    [ObservableProperty] private bool showKpiPaused = true;
    [ObservableProperty] private bool showKpiFault = true;
    [ObservableProperty] private bool showKpiCompletedToday = true;
    [ObservableProperty] private bool showKpiPendingAlerts = true;

    // Connections & Pairing (Separate from visual settings)
    [ObservableProperty] private PrinterModel? selectedConnectionPrinter;
    [ObservableProperty] private string connName = string.Empty;
    [ObservableProperty] private string connModel = "Bambu Lab A1";
    [ObservableProperty] private string connIp = string.Empty;
    [ObservableProperty] private string connSerial = string.Empty;
    [ObservableProperty] private string connAccessCode = string.Empty;
    [ObservableProperty] private string connType = "LAN (MQTT/TLS)";
    [ObservableProperty] private string connTestFeedback = "Nenhuma conexão testada nesta sessão.";
    [ObservableProperty] private bool isTestingConnection;

    // Windows & Notifications
    [ObservableProperty] private bool startWithWindows;
    [ObservableProperty] private bool startMinimized;
    [ObservableProperty] private bool startInTray;
    [ObservableProperty] private bool minimizeToTrayOnClose = true;
    [ObservableProperty] private bool monitorInBackground = true;

    [ObservableProperty] private bool showFullHistory;
    [ObservableProperty] private bool autoCollapseSidebar = true;
    [ObservableProperty] private string startupStatus = string.Empty;
    [ObservableProperty] private bool startupNeedsAttention;
    [ObservableProperty] private string autoSaveStatus = "As alterações são salvas automaticamente.";

    [ObservableProperty] private bool enableWindowsNotifications = true;
    [ObservableProperty] private bool notifyOnDisconnect = true;
    [ObservableProperty] private bool notifyOnPrintFailed = true;
    [ObservableProperty] private bool notifyOnPrintPaused = true;
    [ObservableProperty] private bool notifyOnJobCompleted = true;
    [ObservableProperty] private bool notifyOnAbnormalTemp = true;
    [ObservableProperty] private bool notifyOnLowStock = true;
    [ObservableProperty] private bool notifyOnMaintenanceDue = true;
    [ObservableProperty] private int dedupeCooldownMinutes = 15;

    public ObservableCollection<ThemePresetChoice> ThemePresets { get; } = [];
    public ObservableCollection<ThemePalette> SavedCustomThemes { get; } = [];
    public ObservableCollection<DashboardCardConfig> LayoutCards { get; } = [];
    public ObservableCollection<PrinterModel> RealPrinters { get; } = [];

    public string[] ColorTargets { get; } =
    [
        "Cor Principal",
        "Cor Secundária",
        "Fundo",
        "Cartões",
        "Cartões Elevados",
        "Bordas",
        "Texto Principal",
        "Texto Secundário",
        "Status Online",
        "Status Ociosa",
        "Status Pausada",
        "Status Erro",
        "Status Desconectada",
        "Gráfico Principal",
        "Gráfico Secundário",
        "Botões",
        "Seleções"
    ];

    public LayoutDensity[] DensityOptions { get; } = [LayoutDensity.Compact, LayoutDensity.Comfortable, LayoutDensity.Expanded];
    public string[] PrinterModels { get; } = ["Bambu Lab A1"];
    public string[] ConnectionTypes { get; } = ["LAN (MQTT/TLS)"];

    public SettingsViewModel(
        AppWorkspaceStore store,
        ThemeService themeService,
        BambuLanMqttService mqtt,
        WindowsIntegrationService windows,
        AppDbContext db,
        LoggingService logger)
    {
        _store = store;
        _themeService = themeService;
        _mqtt = mqtt;
        _windows = windows;
        _db = db;
        _logger = logger;

        foreach (ThemePreset preset in Enum.GetValues<ThemePreset>())
        {
            var pal = ThemeService.GetPresetPalette(preset);
            ThemePresets.Add(new ThemePresetChoice
            {
                Preset = preset,
                Title = preset == ThemePreset.Custom ? "Tema Personalizado" : pal.Name,
                PrimaryHex = pal.Primary,
                BgHex = pal.Background,
                SurfaceHex = pal.Surface
            });
        }

        _store.CollectionsReloaded += RefreshConnectionsList;
        _autoSave.Tick += (_, _) => { _autoSave.Stop(); ApplyAutoSave(); };
        if (App.Accounts is { } accounts)
            accounts.Changed += () =>
            {
                _autoSave.Stop();
                _pendingChangedSettings.Clear();
                OnPropertyChanged(nameof(CanEditSettings));
            };
    }

    public void Refresh()
    {
        _suppressLiveApply = true;
        var s = _store.Settings;
        AppTitle = s.AppTitle;
        RefreshIntervalSeconds = s.RefreshIntervalSeconds;
        ActiveThemePreset = s.ActiveThemePreset;

        SavedCustomThemes.Clear();
        foreach (var ct in s.SavedCustomThemes) SavedCustomThemes.Add(ct);

        SyncPickerFromCurrentTarget();
        LoadLayoutControls();

        // Windows & Notifications
        AutoCollapseSidebar = s.AutoCollapseSidebar;
        ShowFullHistory = s.ShowFullHistory;
        UpdateStartupStatus();
        StartWithWindows = s.Windows.StartWithWindows;
        StartMinimized = s.Windows.StartMinimized;
        StartInTray = s.Windows.StartInTray;
        MinimizeToTrayOnClose = s.Windows.MinimizeToTrayOnClose;
        MonitorInBackground = s.Windows.MonitorInBackground;

        EnableWindowsNotifications = s.Notifications.EnableWindowsNotifications;
        NotifyOnDisconnect = s.Notifications.NotifyOnDisconnect;
        NotifyOnPrintFailed = s.Notifications.NotifyOnPrintFailed;
        NotifyOnPrintPaused = s.Notifications.NotifyOnPrintPaused;
        NotifyOnJobCompleted = s.Notifications.NotifyOnJobCompleted;
        NotifyOnAbnormalTemp = s.Notifications.NotifyOnAbnormalTemp;
        NotifyOnLowStock = s.Notifications.NotifyOnLowStock;
        NotifyOnMaintenanceDue = s.Notifications.NotifyOnMaintenanceDue;
        DedupeCooldownMinutes = s.Notifications.DedupeCooldownMinutes;

        RefreshConnectionsList();
        _suppressLiveApply = false;
    }

    private void RefreshConnectionsList()
    {
        RealPrinters.Clear();
        foreach (var p in _store.Printers.Where(x => !x.IsDemo))
            RealPrinters.Add(p);
    }

    partial void OnSelectedColorTargetChanged(string value)
    {
        _suppressLiveApply = true;
        SyncPickerFromCurrentTarget();
        _suppressLiveApply = false;
    }

    partial void OnActivePickerHexChanged(string value)
    {
        if (_suppressLiveApply || !CanEditSettings) return;
        if (!ThemeService.TryNormalizeHex(value, out var norm)) return;

        SetTargetHex(_store.Settings.Palette, SelectedColorTarget, norm);
        _store.Settings.ActiveThemePreset = ThemePreset.Custom;
        _store.Settings.Palette.Name = "Tema Personalizado";
        ActiveThemePreset = ThemePreset.Custom;
        _themeService.ApplyPalette(_store.Settings.Palette);
        _store.SaveSettings();
    }

    partial void OnSelectedConnectionPrinterChanged(PrinterModel? value)
    {
        if (value == null) return;
        ConnName = value.Name;
        ConnModel = value.Model;
        ConnIp = value.IpAddress;
        ConnSerial = value.SerialNumber;
        ConnAccessCode = string.Empty;
        ConnType = value.ConnectionType;
        ConnTestFeedback = value.HasAccessCode
            ? $"Estado: {value.LanStateLabel} · Código de acesso protegido (DPAPI). Informe novo código apenas para alterar."
            : $"Estado: {value.LanStateLabel} · Nenhum código de acesso salvo.";
    }

    [RelayCommand]
    private void SelectPresetTheme(ThemePresetChoice? choice)
    {
        if (App.Accounts?.AllowAdmin("select preset theme") != true) return;
        App.Accounts.Audit("Ação solicitada · select preset theme");
       
        if (choice == null) return;
        if (choice.Preset == ThemePreset.Custom)
        {
            _store.Settings.ActiveThemePreset = ThemePreset.Custom;
            ActiveThemePreset = ThemePreset.Custom;
            _store.SaveSettings();
            return;
        }

        var pal = ThemeService.GetPresetPalette(choice.Preset);
        _store.Settings.ActiveThemePreset = choice.Preset;
        _store.Settings.Palette = pal;
        ActiveThemePreset = choice.Preset;

        _suppressLiveApply = true;
        SyncPickerFromCurrentTarget();
        _suppressLiveApply = false;

        _themeService.ApplyPalette(pal);
        _store.SaveSettings();
        _store.NotifyToast($"Tema '{pal.Name}' aplicado!");
    }

    [RelayCommand]
    private void SaveCustomTheme()
    {
        if (App.Accounts?.AllowAdmin("save custom theme") != true) return;
        App.Accounts.Audit("Ação solicitada · save custom theme");
       
        var name = string.IsNullOrWhiteSpace(CustomThemeName) ? $"Tema {SavedCustomThemes.Count + 1}" : CustomThemeName.Trim();
        var clone = _store.Settings.Palette.Clone();
        clone.Name = name;
        _store.Settings.SavedCustomThemes.RemoveAll(x => x.Name.Equals(name, StringComparison.OrdinalIgnoreCase));
        _store.Settings.SavedCustomThemes.Add(clone);
        _store.SaveSettings();

        SavedCustomThemes.Clear();
        foreach (var ct in _store.Settings.SavedCustomThemes) SavedCustomThemes.Add(ct);
        _store.NotifyToast($"Tema personalizado '{name}' salvo.");
    }

    [RelayCommand]
    private void ApplySavedCustomTheme(ThemePalette? pal)
    {
        if (App.Accounts?.AllowAdmin("apply saved custom theme") != true) return;
        App.Accounts.Audit("Ação solicitada · apply saved custom theme");
       
        if (pal == null) return;
        _store.Settings.Palette = pal.Clone();
        _store.Settings.ActiveThemePreset = ThemePreset.Custom;
        ActiveThemePreset = ThemePreset.Custom;

        _suppressLiveApply = true;
        SyncPickerFromCurrentTarget();
        _suppressLiveApply = false;

        _themeService.ApplyPalette(_store.Settings.Palette);
        _store.SaveSettings();
    }

    [RelayCommand]
    private void RestoreDefaultTheme()
    {
        if (App.Accounts?.AllowAdmin("restore default theme") != true) return;
        App.Accounts.Audit("Ação solicitada · restore default theme");
       
        var pal = ThemeService.GetPresetPalette(ThemePreset.DarkPremium);
        _store.Settings.ActiveThemePreset = ThemePreset.DarkPremium;
        _store.Settings.Palette = pal;
        ActiveThemePreset = ThemePreset.DarkPremium;

        _suppressLiveApply = true;
        SyncPickerFromCurrentTarget();
        _suppressLiveApply = false;

        _themeService.ApplyPalette(pal);
        _store.SaveSettings();
        _store.NotifyToast("Tema padrão restaurado.");
    }

    [RelayCommand]
    private void SaveLayoutPreferences()
    {
        if (App.Accounts?.AllowAdmin("save layout preferences") != true) return;
        App.Accounts.Audit("Ação solicitada · save layout preferences");
       
        var l = _store.Settings.Layout;
        l.Density = SelectedDensity;
        l.ShowKpiTotal = ShowKpiTotal;
        l.ShowKpiOnline = ShowKpiOnline;
        l.ShowKpiOffline = ShowKpiOffline;
        l.ShowKpiPrinting = ShowKpiPrinting;
        l.ShowKpiPaused = ShowKpiPaused;
        l.ShowKpiFault = ShowKpiFault;
        l.ShowKpiCompletedToday = ShowKpiCompletedToday;
        l.ShowKpiPendingAlerts = ShowKpiPendingAlerts;
        _store.SaveSettings();
        _store.ReloadAllCollections();
        _store.NotifyToast("Layout do dashboard salvo.");
    }

    [RelayCommand]
    private void MoveLayoutCardUp(DashboardCardConfig? card)
    {
        if (App.Accounts?.AllowAdmin("move layout card up") != true) return;
        App.Accounts.Audit("Ação solicitada · move layout card up");
       
        if (card == null) return;
        var list = _store.Settings.Layout.Cards.OrderBy(c => c.Order).ToList();
        int idx = list.IndexOf(card);
        if (idx <= 0) return;
        (list[idx - 1].Order, list[idx].Order) = (list[idx].Order, list[idx - 1].Order);
        _store.SaveSettings();
        LoadLayoutControls();
        _store.ReloadAllCollections();
    }

    [RelayCommand]
    private void MoveLayoutCardDown(DashboardCardConfig? card)
    {
        if (App.Accounts?.AllowAdmin("move layout card down") != true) return;
        App.Accounts.Audit("Ação solicitada · move layout card down");
       
        if (card == null) return;
        var list = _store.Settings.Layout.Cards.OrderBy(c => c.Order).ToList();
        int idx = list.IndexOf(card);
        if (idx < 0 || idx >= list.Count - 1) return;
        (list[idx + 1].Order, list[idx].Order) = (list[idx].Order, list[idx + 1].Order);
        _store.SaveSettings();
        LoadLayoutControls();
        _store.ReloadAllCollections();
    }

    [RelayCommand]
    private void ToggleLayoutCardSpan(DashboardCardConfig? card)
    {
        if (App.Accounts?.AllowAdmin("toggle layout card span") != true) return;
        App.Accounts.Audit("Ação solicitada · toggle layout card span");
       
        if (card == null) return;
        card.ColumnSpan = card.ColumnSpan == 2 ? 1 : 2;
        _store.SaveSettings();
        LoadLayoutControls();
        _store.ReloadAllCollections();
    }

    [RelayCommand]
    private void RestoreDefaultLayout()
    {
        if (App.Accounts?.AllowAdmin("restore default layout") != true) return;
        App.Accounts.Audit("Ação solicitada · restore default layout");
       
        _store.Settings.Layout = new DashboardLayoutConfig();
        _store.SaveSettings();
        LoadLayoutControls();
        _store.ReloadAllCollections();
        _store.NotifyToast("Layout original restaurado.");
    }

    [RelayCommand]
    private void SaveGeneralSettings()
    {
        if (App.Accounts?.AllowAdmin("salvar preferências gerais") != true) return;
        App.Accounts.Audit("Ação solicitada · salvar preferências gerais");
       
        _store.Settings.AppTitle = string.IsNullOrWhiteSpace(AppTitle) ? "EXPOMIX BAMBU" : AppTitle.Trim();
        _store.Settings.RefreshIntervalSeconds = Math.Clamp(RefreshIntervalSeconds, 1, 60);
        _store.SaveSettings();
        _store.ReloadAllCollections();
    }


    // Connections & Pairing commands
    [RelayCommand]
    private void NewRealPrinterForm()
    {
        SelectedConnectionPrinter = null;
        ConnName = string.Empty;
        ConnModel = "Bambu Lab A1";
        ConnIp = string.Empty;
        ConnSerial = string.Empty;
        ConnAccessCode = string.Empty;
        ConnTestFeedback = "Preencha IP, Serial e Código de Acesso LAN da impressora real.";
    }

    [RelayCommand]
    private async Task TestLanConnectionAsync()
    {
        if (App.Accounts?.AllowAdmin("test lan connection") != true) return;
        App.Accounts.Audit("Ação solicitada · test lan connection");
       
        IsTestingConnection = true;
        ConnTestFeedback = "Testando conexão TLS/MQTT (porta 8883, somente leitura)...";
        try
        {
            var secret = string.IsNullOrWhiteSpace(ConnAccessCode)
                ? SelectedConnectionPrinter?.EncryptedAccessCode ?? ""
                : ConnAccessCode;
            var (state, msg, _) = await _mqtt.TestConnectionAsync(ConnIp, ConnSerial, secret);
            ConnTestFeedback = $"[{state}] {msg}";
        }
        finally
        {
            IsTestingConnection = false;
        }
    }

    [RelayCommand]
    private async Task SaveRealConnectionAsync()
    {
        if (App.Accounts?.AllowAdmin("salvar conexão LAN") != true) return;
        App.Accounts.Audit("Ação solicitada · salvar conexão LAN");
       
        if (string.IsNullOrWhiteSpace(ConnName) || string.IsNullOrWhiteSpace(ConnIp) || string.IsNullOrWhiteSpace(ConnSerial))
        {
            _store.NotifyToast("Informe Nome, IP e Número de Série para cadastrar a impressora real.", isError: true);
            return;
        }

        var target = SelectedConnectionPrinter ?? new PrinterModel { IsDemo = false };
        target.Name = ConnName.Trim();
        target.Model = ConnModel;
        target.IpAddress = ConnIp.Trim();
        target.SerialNumber = ConnSerial.Trim();
        target.ConnectionType = ConnType;
        target.IsDemo = false;

        await _store.SavePrinterAsync(target, string.IsNullOrWhiteSpace(ConnAccessCode) ? null : ConnAccessCode);
        ConnAccessCode = string.Empty;
        SelectedConnectionPrinter = target;
    }

    [RelayCommand]
    private async Task ReconnectPrinterAsync(PrinterModel? printer)
    {
        if (App.Accounts?.AllowAdmin("reconnect printer") != true) return;
        App.Accounts.Audit("Ação solicitada · reconnect printer");
       
        var p = printer ?? SelectedConnectionPrinter;
        if (p == null || p.IsDemo) return;
        p.IsMonitoringEnabled = true;
        await _mqtt.StartMonitoringAsync(p);
        _store.NotifyToast($"Reconectando a '{p.Name}'...");
    }

    [RelayCommand]
    private async Task DisconnectPrinterAsync(PrinterModel? printer)
    {
        if (App.Accounts?.AllowAdmin("disconnect printer") != true) return;
        App.Accounts.Audit("Ação solicitada · disconnect printer");
       
        var p = printer ?? SelectedConnectionPrinter;
        if (p == null || p.IsDemo) return;
        await _mqtt.StopMonitoringAsync(p.Id);
        p.LanState = LanConnectionState.Disconnected;
        p.LanStateLabel = "Desconectado";
        p.Status = PrinterStatus.Disconnected;
        p.StatusLabel = "Desconectada";
        p.RefreshFormattedFields();
        _store.NotifyToast($"'{p.Name}' desconectada.");
    }

    [RelayCommand]
    private async Task RemoveRealPrinterAsync(PrinterModel? printer)
    {
        if (App.Accounts?.AllowAdmin("remove real printer") != true) return;
        App.Accounts.Audit("Ação solicitada · remove real printer");
       
        var p = printer ?? SelectedConnectionPrinter;
        if (p == null || p.IsDemo) return;
        var res = MessageBox.Show($"Remover impressora real '{p.Name}'?", "Confirmar remoção",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (res != MessageBoxResult.Yes) return;
        await _store.DeletePrinterAsync(p);
        NewRealPrinterForm();
    }

    // Windows & Database Backup
    [RelayCommand]
    private void SaveWindowsAndNotificationPreferences()
    {
        if (App.Accounts?.AllowAdmin("save windows and notification preferences") != true) return;
        App.Accounts.Audit("Ação solicitada · save windows and notification preferences");
       
        var s = _store.Settings;
        s.Windows.StartWithWindows = StartWithWindows;
        s.Windows.StartMinimized = StartMinimized;
        s.Windows.StartInTray = StartInTray;
        s.Windows.MinimizeToTrayOnClose = MinimizeToTrayOnClose;
        s.Windows.MonitorInBackground = MonitorInBackground;

        s.Notifications.EnableWindowsNotifications = EnableWindowsNotifications;
        s.Notifications.NotifyOnDisconnect = NotifyOnDisconnect;
        s.Notifications.NotifyOnPrintFailed = NotifyOnPrintFailed;
        s.Notifications.NotifyOnPrintPaused = NotifyOnPrintPaused;
        s.Notifications.NotifyOnJobCompleted = NotifyOnJobCompleted;
        s.Notifications.NotifyOnAbnormalTemp = NotifyOnAbnormalTemp;
        s.Notifications.NotifyOnLowStock = NotifyOnLowStock;
        s.Notifications.NotifyOnMaintenanceDue = NotifyOnMaintenanceDue;
        s.Notifications.DedupeCooldownMinutes = Math.Clamp(DedupeCooldownMinutes, 1, 240);

        UpdateStartupStatus(_windows.ApplyStartupPreference(s.Windows));
        _store.SaveSettings();
    }

    [RelayCommand]
    private void BackupDatabase()
    {
        if (App.Accounts?.AllowAdmin("criar backup") != true) return;
        App.Accounts.Audit("Ação solicitada · criar backup");
       
        var dlg = new SaveFileDialog
        {
            Filter = "Banco SQLite (*.db)|*.db",
            FileName = $"bambumonitor-backup-{DateTime.Now:yyyyMMdd-HHmmss}.db"
        };
        if (dlg.ShowDialog() == true)
        {
            var path = _db.CreateBackup(dlg.FileName);
            _store.NotifyToast($"Backup salvo em {System.IO.Path.GetFileName(path)}");
        }
    }

    [RelayCommand]
    private void RestoreDatabase()
    {
        if (App.Accounts?.AllowAdmin("restaurar banco de dados") != true) return;
        App.Accounts.Audit("Ação solicitada · restaurar banco de dados");
       
        var dlg = new OpenFileDialog
        {
            Filter = "Banco SQLite (*.db)|*.db"
        };
        if (dlg.ShowDialog() != true) return;

        var res = MessageBox.Show(
"Restaurar o backup substituirá os dados atuais e fechará o aplicativo. Uma cópia de segurança será criada. Abra o app novamente após a restauração. Continuar?",
            "Restaurar Banco",
            MessageBoxButton.YesNo,
            MessageBoxImage.Warning);

        if (res != MessageBoxResult.Yes) return;
        try
        {
            _db.RestoreBackup(dlg.FileName);
            App.Accounts?.Audit("Restaurou o banco de dados a partir de um backup local.");
            if (System.Windows.Application.Current is App app)
            {
                app.ExitAfterRestoringDatabase();
                return;
            }
            _store.NotifyToast("Banco restaurado com sucesso.");
        }
        catch (Exception ex)
        {
            _store.NotifyToast("Falha ao restaurar backup: " + ex.Message, isError: true);
        }
    }

    [RelayCommand]
    private void OpenLogsFolder()
    {
        if (App.Accounts?.AllowAdmin("open logs folder") != true) return;
        App.Accounts.Audit("Ação solicitada · open logs folder");
       
        try
        {
            Process.Start(new ProcessStartInfo
            {
                FileName = _logger.LogDirectory,
                UseShellExecute = true
            });
        }
        catch { }
    }

    private void LoadLayoutControls()
    {
        var l = _store.Settings.Layout;
        SelectedDensity = l.Density;
        ShowKpiTotal = l.ShowKpiTotal;
        ShowKpiOnline = l.ShowKpiOnline;
        ShowKpiOffline = l.ShowKpiOffline;
        ShowKpiPrinting = l.ShowKpiPrinting;
        ShowKpiPaused = l.ShowKpiPaused;
        ShowKpiFault = l.ShowKpiFault;
        ShowKpiCompletedToday = l.ShowKpiCompletedToday;
        ShowKpiPendingAlerts = l.ShowKpiPendingAlerts;

        LayoutCards.Clear();
        foreach (var c in l.Cards.OrderBy(x => x.Order))
            LayoutCards.Add(c);
    }

    private void SyncPickerFromCurrentTarget()
    {
        var pal = _store.Settings.Palette;
        ActivePickerHex = SelectedColorTarget switch
        {
            "Cor Principal" => pal.Primary,
            "Cor Secundária" => pal.Secondary,
            "Fundo" => pal.Background,
            "Cartões" => pal.Surface,
            "Cartões Elevados" => pal.SurfaceElevated,
            "Bordas" => pal.Border,
            "Texto Principal" => pal.TextPrimary,
            "Texto Secundário" => pal.TextMuted,
            "Status Online" => pal.StatusOnline,
            "Status Ociosa" => pal.StatusIdle,
            "Status Pausada" => pal.StatusPaused,
            "Status Erro" => pal.StatusError,
            "Status Desconectada" => pal.StatusOffline,
            "Gráfico Principal" => pal.ChartPrimary,
            "Gráfico Secundário" => pal.ChartSecondary,
            "Botões" => pal.ButtonBg,
            "Seleções" => pal.SelectionBg,
            _ => pal.Primary
        };
    }

    private static void SetTargetHex(ThemePalette pal, string target, string hex)
    {
        switch (target)
        {
            case "Cor Principal": pal.Primary = hex; break;
            case "Cor Secundária": pal.Secondary = hex; break;
            case "Fundo": pal.Background = hex; break;
            case "Cartões": pal.Surface = hex; break;
            case "Cartões Elevados": pal.SurfaceElevated = hex; break;
            case "Bordas": pal.Border = hex; break;
            case "Texto Principal": pal.TextPrimary = hex; break;
            case "Texto Secundário": pal.TextMuted = hex; break;
            case "Status Online": pal.StatusOnline = hex; break;
            case "Status Ociosa": pal.StatusIdle = hex; break;
            case "Status Pausada": pal.StatusPaused = hex; break;
            case "Status Erro": pal.StatusError = hex; break;
            case "Status Desconectada": pal.StatusOffline = hex; break;
            case "Gráfico Principal": pal.ChartPrimary = hex; break;
            case "Gráfico Secundário": pal.ChartSecondary = hex; break;
            case "Botões": pal.ButtonBg = hex; break;
            case "Seleções": pal.SelectionBg = hex; break;
        }
    }
}
