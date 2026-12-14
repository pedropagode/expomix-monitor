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

public partial class DashboardViewModel : ObservableObject
{
    private readonly AppWorkspaceStore _store;
    private readonly ThemeService _themeService;
    private string _lastStatusSignature = string.Empty;
    private string _lastTempSignature = string.Empty;
    private string _lastProdSignature = string.Empty;
    private string _layoutSignature = string.Empty;
    private readonly Dictionary<string, ObservableCollection<double>> _liveLineValues = [];
    private readonly Dictionary<string, DateTime> _liveLineLastTimestamp = [];
    private string _liveLineMode = string.Empty;

    [ObservableProperty] private int totalPrinters;
    [ObservableProperty] private int onlinePrinters;
    [ObservableProperty] private int offlinePrinters;
    [ObservableProperty] private int printingPrinters;
    [ObservableProperty] private int pausedPrinters;
    [ObservableProperty] private int faultPrinters;
    [ObservableProperty] private int completedToday;
    [ObservableProperty] private int pendingAlerts;

    [ObservableProperty] private string selectedPeriod = "7 dias";
    [ObservableProperty] private string selectedPieMode = "Status das Impressoras";
    [ObservableProperty] private string selectedLineMode = "Temperatura do Bico (°C)";
    [ObservableProperty] private string selectedBarMode = "Produção Diária (trabalhos)";
    [ObservableProperty] private bool isEditLayoutMode;

    // Layout visibility flags
    [ObservableProperty] private bool showKpiTotal = true;
    [ObservableProperty] private bool showKpiOnline = true;
    [ObservableProperty] private bool showKpiOffline = true;
    [ObservableProperty] private bool showKpiPrinting = true;
    [ObservableProperty] private bool showKpiPaused = true;
    [ObservableProperty] private bool showKpiFault = true;
    [ObservableProperty] private bool showKpiCompletedToday = true;
    [ObservableProperty] private bool showKpiPendingAlerts = true;

    [ObservableProperty] private bool showPrintersSection = true;
    [ObservableProperty] private bool showPieSection = true;
    [ObservableProperty] private bool showTempSection = true;
    [ObservableProperty] private bool showProductionSection = true;
    [ObservableProperty] private bool showAlertsSection = true;
    [ObservableProperty] private bool showMaintSection = true;
    [ObservableProperty] private double cardPaddingValue = 16;

    // LiveCharts2 Series & Axes
    [ObservableProperty] private ISeries[] pieSeries = [];
    [ObservableProperty] private ISeries[] lineSeries = [];
    [ObservableProperty] private Axis[] lineXAxes = [new Axis()];
    [ObservableProperty] private Axis[] lineYAxes = [new Axis()];
    [ObservableProperty] private ISeries[] barSeries = [];
    [ObservableProperty] private Axis[] barXAxes = [new Axis()];
    [ObservableProperty] private Axis[] barYAxes = [new Axis()];

    public ObservableCollection<PrinterModel> Printers => _store.Printers;
    public ObservableCollection<AlertItem> RecentAlerts { get; } = [];
    public ObservableCollection<MaintenanceTask> UpcomingMaintenance { get; } = [];
    public ObservableCollection<DashboardCardConfig> OrderedCards { get; } = [];

    public string[] PeriodOptions { get; } = ["7 dias", "14 dias", "30 dias"];
    public string[] PieModeOptions { get; } = ["Status das Impressoras", "Conclusão de Trabalhos", "Materiais Utilizados", "Consumo de Filamento (g)"];
    public string[] LineModeOptions { get; } = ["Temperatura do Bico (°C)", "Temperatura da Mesa (°C)", "Consumo Diário (g)"];
    public string[] BarModeOptions { get; } = ["Produção Diária (trabalhos)", "Consumo por Impressora (g)", "Custos por Impressora (R$)"];

    public event Action<PrinterModel>? PrinterSelected;

    public DashboardViewModel(AppWorkspaceStore store, ThemeService themeService)
    {
        _store = store;
        _themeService = themeService;
        _store.StateTicked += () => RefreshAll(forceCharts: false);
        _store.CollectionsReloaded += () => RefreshAll(forceCharts: true);
        _themeService.ThemeChanged += _ => RefreshAll(forceCharts: true);
    }

    partial void OnSelectedPeriodChanged(string value) => RefreshAll(forceCharts: true);
    partial void OnSelectedPieModeChanged(string value) { _lastStatusSignature = ""; RefreshAll(forceCharts: true); }
    partial void OnSelectedLineModeChanged(string value) { _lastTempSignature = ""; RefreshAll(forceCharts: true); }
    partial void OnSelectedBarModeChanged(string value) { _lastProdSignature = ""; RefreshAll(forceCharts: true); }

    [RelayCommand]
    private void OpenPrinter(PrinterModel? printer)
    {
        if (printer != null) PrinterSelected?.Invoke(printer);
    }

    [RelayCommand]
    private void ToggleEditLayout()
    {
        if (App.Accounts?.AllowAdmin("toggle edit layout") != true) return;
        App.Accounts.Audit("Ação solicitada · toggle edit layout");
        IsEditLayoutMode = !IsEditLayoutMode;
    }

    [RelayCommand]
    private void MoveCardUp(DashboardCardConfig? card)
    {
        if (App.Accounts?.AllowAdmin("move card up") != true) return;
        App.Accounts.Audit("Ação solicitada · move card up");
       
        if (card == null) return;
        var list = _store.Settings.Layout.Cards.OrderBy(c => c.Order).ToList();
        var idx = list.IndexOf(card);
        if (idx <= 0) return;
        (list[idx - 1].Order, list[idx].Order) = (list[idx].Order, list[idx - 1].Order);
        _store.SaveSettings();
        SyncLayoutVisibility();
    }

    [RelayCommand]
    private void MoveCardDown(DashboardCardConfig? card)
    {
        if (App.Accounts?.AllowAdmin("move card down") != true) return;
        App.Accounts.Audit("Ação solicitada · move card down");
       
        if (card == null) return;
        var list = _store.Settings.Layout.Cards.OrderBy(c => c.Order).ToList();
        var idx = list.IndexOf(card);
        if (idx < 0 || idx >= list.Count - 1) return;
        (list[idx + 1].Order, list[idx].Order) = (list[idx].Order, list[idx + 1].Order);
        _store.SaveSettings();
        SyncLayoutVisibility();
    }

    [RelayCommand]
    private void ToggleCardVisibility(DashboardCardConfig? card)
    {
        if (App.Accounts?.AllowAdmin("toggle card visibility") != true) return;
        App.Accounts.Audit("Ação solicitada · toggle card visibility");
       
        if (card == null) return;
        card.IsVisible = !card.IsVisible;
        _store.SaveSettings();
        SyncLayoutVisibility();
    }

    public void SyncLayoutVisibility()
    {
        var l = _store.Settings.Layout;
        var layoutSig = $"{l.Density}|{l.ShowKpiTotal}|{l.ShowKpiOnline}|{l.ShowKpiOffline}|{l.ShowKpiPrinting}|{l.ShowKpiPaused}|{l.ShowKpiFault}|{l.ShowKpiCompletedToday}|{l.ShowKpiPendingAlerts}|" + string.Join(";", l.Cards.OrderBy(c => c.Order).Select(c => $"{c.CardId}:{c.Order}:{c.IsVisible}"));
        if (layoutSig == _layoutSignature) return;
        _layoutSignature = layoutSig;
        ShowKpiTotal = l.ShowKpiTotal;
        ShowKpiOnline = l.ShowKpiOnline;
        ShowKpiOffline = l.ShowKpiOffline;
        ShowKpiPrinting = l.ShowKpiPrinting;
        ShowKpiPaused = l.ShowKpiPaused;
        ShowKpiFault = l.ShowKpiFault;
        ShowKpiCompletedToday = l.ShowKpiCompletedToday;
        ShowKpiPendingAlerts = l.ShowKpiPendingAlerts;

        CardPaddingValue = l.Density switch
        {
            LayoutDensity.Compact => 10,
            LayoutDensity.Expanded => 22,
            _ => 16
        };

        OrderedCards.Clear();
        foreach (var c in l.Cards.OrderBy(x => x.Order))
        {
            OrderedCards.Add(c);
            switch (c.CardId)
            {
                case "PrintersGrid": ShowPrintersSection = c.IsVisible; break;
                case "ChartsStatusAndMaterials": ShowPieSection = c.IsVisible; break;
                case "ChartsTemperatures": ShowTempSection = c.IsVisible; break;
                case "ChartsProduction": ShowProductionSection = c.IsVisible; break;
                case "RecentAlerts": ShowAlertsSection = c.IsVisible; break;
                case "UpcomingMaintenance": ShowMaintSection = c.IsVisible; break;
            }
        }
    }

    public void RefreshAll(bool forceCharts)
    {
        SyncLayoutVisibility();

        var all = _store.Printers;
        TotalPrinters = all.Count;
        // A sessão MQTT/TLS em WaitingData já confirmou conexão com a impressora.
        // Não deixar a impressora fora dos KPIs Online/Offline enquanto aguarda o primeiro payload.
        var nowUtc = DateTime.UtcNow;
        bool IsOnline(PrinterModel p) => p.IsDemo
            ? p.Status is PrinterStatus.Printing or PrinterStatus.Idle or PrinterStatus.Paused or PrinterStatus.Preparing
            : p.LanState is LanConnectionState.Connected or LanConnectionState.WaitingData
                || p.LastCommunicationUtc is { } last && (nowUtc - last).TotalSeconds <= 45;
        OnlinePrinters = all.Count(IsOnline);
        // Online e Offline são mutuamente exclusivos e refletem a conexão LAN, não o estado do trabalho.
        OfflinePrinters = all.Count(p => !IsOnline(p));
        PrintingPrinters = all.Count(p => p.Status is PrinterStatus.Printing or PrinterStatus.Preparing);
        PausedPrinters = all.Count(p => p.Status == PrinterStatus.Paused);
        FaultPrinters = all.Count(p => p.Status == PrinterStatus.Fault);
        CompletedToday = _store.Jobs.Count(j => j.Outcome == JobOutcome.Completed && j.StartedAt.Date == DateTime.Today);
        PendingAlerts = _store.Alerts.Count(a => !a.IsAcknowledged);

        RecentAlerts.Clear();
        foreach (var a in _store.Alerts.Where(x => !x.IsAcknowledged).Take(5))
            RecentAlerts.Add(a);

        UpcomingMaintenance.Clear();
        foreach (var m in _store.MaintenanceTasks
            .OrderByDescending(x => x.DueStatus)
            .ThenBy(x => x.NextDueDate ?? DateTime.MaxValue)
            .Take(5))
            UpcomingMaintenance.Add(m);

        var palette = _store.Settings.Palette;
        var textColor = ToSkColor(palette.TextMuted);
        var borderColor = ToSkColor(palette.Border);

        UpdatePieChartIfChanged(forceCharts, palette, textColor);
        UpdateLineChartIfChanged(forceCharts, palette, textColor, borderColor);
        UpdateBarChartIfChanged(forceCharts, palette, textColor, borderColor);
    }

    private void UpdatePieChartIfChanged(bool force, ThemePalette pal, SKColor textColor)
    {
        var statusSig = SelectedPieMode + "|" + string.Join(",", _store.Printers.Select(p => $"{p.Id}:{p.Status}")) + "|" + _store.Jobs.Count;
        if (!force && statusSig == _lastStatusSignature) return;
        _lastStatusSignature = statusSig;

        if (SelectedPieMode == "Status das Impressoras")
        {
            var items = new (string Label, int Count, string Hex)[]
            {
                ("Imprimindo", PrintingPrinters, pal.StatusOnline),
                ("Ociosas", _store.Printers.Count(p => p.Status == PrinterStatus.Idle), pal.StatusIdle),
                ("Pausadas", PausedPrinters, pal.StatusPaused),
                ("Falhas", FaultPrinters, pal.StatusError),
                ("Aguardando dados", _store.Printers.Count(p => p.Status is PrinterStatus.WaitingData or PrinterStatus.Connecting), pal.StatusPaused),
                ("Desconectadas", OfflinePrinters, pal.StatusOffline)
            };

            PieSeries = items.Where(x => x.Count > 0)
                .Select(x => (ISeries)new PieSeries<int>
                {
                    Name = x.Label,
                    Values = [x.Count],
                    InnerRadius = 48,
                    Fill = new SolidColorPaint(ToSkColor(x.Hex))
                }).ToArray();
        }
        else if (SelectedPieMode == "Conclusão de Trabalhos")
        {
            var jobs = FilterJobsByPeriod();
            var items = new (string Label, int Count, string Hex)[]
            {
                ("Concluídos", jobs.Count(j => j.Outcome == JobOutcome.Completed), pal.StatusOnline),
                ("Cancelados", jobs.Count(j => j.Outcome == JobOutcome.Cancelled), pal.StatusPaused),
                ("Falhas", jobs.Count(j => j.Outcome == JobOutcome.Failed), pal.StatusError)
            };
            PieSeries = items.Where(x => x.Count > 0)
                .Select(x => (ISeries)new PieSeries<int>
                {
                    Name = x.Label,
                    Values = [x.Count],
                    InnerRadius = 48,
                    Fill = new SolidColorPaint(ToSkColor(x.Hex))
                }).ToArray();
        }
        else if (SelectedPieMode == "Materiais Utilizados")
        {
            var jobs = FilterJobsByPeriod();
            var colors = new[] { pal.Primary, pal.Secondary, pal.StatusPaused, "#A855F7", "#EC4899" };
            PieSeries = jobs.GroupBy(j => j.Material)
                .Select((g, i) => (ISeries)new PieSeries<int>
                {
                    Name = g.Key,
                    Values = [g.Count()],
                    InnerRadius = 48,
                    Fill = new SolidColorPaint(ToSkColor(colors[i % colors.Length]))
                }).ToArray();
        }
        else
        {
            var jobs = FilterJobsByPeriod();
            var colors = new[] { pal.ChartPrimary, pal.ChartSecondary, pal.StatusPaused, "#A855F7", "#EC4899" };
            PieSeries = jobs.GroupBy(j => j.Material)
                .Select((g, i) => (ISeries)new PieSeries<double>
                {
                    Name = $"{g.Key} (g)",
                    Values = [Math.Round(g.Sum(x => x.FilamentGrams), 1)],
                    InnerRadius = 48,
                    Fill = new SolidColorPaint(ToSkColor(colors[i % colors.Length]))
                }).ToArray();
        }
    }

    private void UpdateLineChartIfChanged(bool force, ThemePalette pal, SKColor textColor, SKColor borderColor)
    {
        if (SelectedLineMode == "Consumo Diário (g)")
        {
            var signature = SelectedLineMode + "|" + _store.Jobs.Count + "|" + DateTime.Today;
            if (!force && signature == _lastTempSignature) return;
            _lastTempSignature = signature;
            int days = GetPeriodDays();
            var labels = new List<string>();
            var values = new List<double>();
            for (int d = days - 1; d >= 0; d--)
            {
                var date = DateTime.Today.AddDays(-d);
                labels.Add(date.ToString("dd/MM"));
                values.Add(Math.Round(_store.Jobs.Where(j => j.StartedAt.Date == date).Sum(j => j.FilamentGrams), 1));
            }
            LineSeries = [new LineSeries<double>
            {
                Name = "Consumo (g)", Values = values,
                Stroke = new SolidColorPaint(ToSkColor(pal.ChartPrimary), 2.5f),
                Fill = new SolidColorPaint(ToSkColor(pal.ChartPrimary).WithAlpha(45)), GeometrySize = 6
            }];
            LineXAxes = [ChartAxes.Category(labels, textColor)];
            LineYAxes = [ChartAxes.Value(textColor, borderColor)];
            _liveLineValues.Clear();
            _liveLineLastTimestamp.Clear();
            _liveLineMode = string.Empty;
            return;
        }

        bool isNozzle = SelectedLineMode == "Temperatura do Bico (°C)";
        var printers = _store.Printers.Take(5).Where(p => p.RecentTelemetry.Count > 0).ToList();
        bool rebuild = force || _liveLineMode != SelectedLineMode ||
            !_liveLineValues.Keys.OrderBy(x => x).SequenceEqual(printers.Select(p => p.Id).OrderBy(x => x));

        if (rebuild)
        {
            _liveLineValues.Clear();
            _liveLineLastTimestamp.Clear();
            var colors = new[] { pal.ChartPrimary, pal.ChartSecondary, pal.StatusPaused, pal.StatusError, "#A855F7" };
            var series = new List<ISeries>();
            int ci = 0;
            foreach (var printer in printers)
            {
                var points = printer.RecentTelemetry.OrderBy(t => t.Timestamp).TakeLast(120).ToList();
                var values = new ObservableCollection<double>(points.Select(t => isNozzle ? (t.NozzleTemp ?? 0) : (t.BedTemp ?? 0)));
                _liveLineValues[printer.Id] = values;
                _liveLineLastTimestamp[printer.Id] = points.LastOrDefault()?.Timestamp ?? DateTime.MinValue;
                var color = ToSkColor(colors[ci++ % colors.Length]);
                series.Add(new LineSeries<double>
                {
                    Name = printer.Name, Values = values, Stroke = new SolidColorPaint(color, 2.2f),
                    Fill = null, GeometrySize = 0, LineSmoothness = 0.45
                });
            }
            LineSeries = series.ToArray();
            LineXAxes = [new Axis { ShowSeparatorLines = false, LabelsPaint = new SolidColorPaint(textColor), IsVisible = false }];
            LineYAxes = [ChartAxes.Value(textColor, borderColor)];
            _liveLineMode = SelectedLineMode;
        }
        else
        {
            // Preserva as séries e acrescenta somente os novos pontos à direita.
            foreach (var printer in printers)
            {
                var last = _liveLineLastTimestamp.GetValueOrDefault(printer.Id, DateTime.MinValue);
                foreach (var point in printer.RecentTelemetry.Where(t => t.Timestamp > last).OrderBy(t => t.Timestamp))
                {
                    var values = _liveLineValues[printer.Id];
                    values.Add(isNozzle ? (point.NozzleTemp ?? 0) : (point.BedTemp ?? 0));
                    while (values.Count > 120) values.RemoveAt(0);
                    _liveLineLastTimestamp[printer.Id] = point.Timestamp;
                }
            }
        }
        _lastTempSignature = SelectedLineMode + "|" +
            string.Join(",", printers.Select(p => p.Id + ":" + (p.RecentTelemetry.LastOrDefault()?.Timestamp.Ticks ?? 0)));
    }

    private void UpdateBarChartIfChanged(bool force, ThemePalette pal, SKColor textColor, SKColor borderColor)
    {
        var sig = SelectedBarMode + "|" + SelectedPeriod + "|" + _store.Jobs.Count;
        if (!force && sig == _lastProdSignature) return;
        _lastProdSignature = sig;

        var jobs = FilterJobsByPeriod();

        if (SelectedBarMode == "Produção Diária (trabalhos)")
        {
            int days = GetPeriodDays();
            var labels = new List<string>();
            var values = new List<int>();
            for (int d = days - 1; d >= 0; d--)
            {
                var date = DateTime.Today.AddDays(-d);
                labels.Add(date.ToString("dd/MM"));
                values.Add(jobs.Count(j => j.StartedAt.Date == date));
            }

            BarSeries =
            [
                new ColumnSeries<int>
                {
                    Name = "Trabalhos",
                    Values = values,
                    Fill = new SolidColorPaint(ToSkColor(pal.ChartPrimary)),
                    MaxBarWidth = 28
                }
            ];
            BarXAxes = [ChartAxes.Category(labels, textColor)];
        }
        else if (SelectedBarMode == "Consumo por Impressora (g)")
        {
            var grouped = jobs.GroupBy(j => j.PrinterName).ToList();
            BarSeries =
            [
                new ColumnSeries<double>
                {
                    Name = "Filamento (g)",
                    Values = grouped.Select(g => Math.Round(g.Sum(x => x.FilamentGrams), 1)).ToArray(),
                    Fill = new SolidColorPaint(ToSkColor(pal.ChartSecondary)),
                    MaxBarWidth = 34
                }
            ];
            BarXAxes = [ChartAxes.Category(grouped.Select(g => g.Key).ToList(), textColor)];
        }
        else
        {
            var grouped = jobs.GroupBy(j => j.PrinterName).ToList();
            BarSeries =
            [
                new ColumnSeries<double>
                {
                    Name = "Custo Total (R$)",
                    Values = grouped.Select(g => Math.Round(g.Sum(x => x.TotalCostBrl), 2)).ToArray(),
                    Fill = new SolidColorPaint(ToSkColor(pal.Primary)),
                    MaxBarWidth = 34
                }
            ];
            BarXAxes = [ChartAxes.Category(grouped.Select(g => g.Key).ToList(), textColor)];
        }

        BarYAxes = [ChartAxes.Value(textColor, borderColor)];
    }

    private int GetPeriodDays() => SelectedPeriod switch
    {
        "14 dias" => 14,
        "30 dias" => 30,
        _ => 7
    };

    private List<PrintJobRecord> FilterJobsByPeriod()
    {
        var cutoff = DateTime.Today.AddDays(-(GetPeriodDays() - 1));
        return _store.Jobs.Where(j => j.StartedAt >= cutoff).ToList();
    }

    private static SKColor ToSkColor(string hex)
    {
        var c = ThemeService.ParseColor(hex);
        return new SKColor(c.R, c.G, c.B, c.A);
    }
}
