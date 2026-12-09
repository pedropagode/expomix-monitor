namespace BambuMonitor.Models;

public enum ThemePreset
{
    DarkPremium,
    OledBlack,
    Light,
    Graphite,
    IndustrialGreen,
    MidnightBlue,
    PurpleNeon,
    Custom
}

public enum LayoutDensity
{
    Compact,
    Comfortable,
    Expanded
}

public class ThemePalette
{
    public string Name { get; set; } = "Dark Premium";
    public string Primary { get; set; } = "#22C55E";
    public string Secondary { get; set; } = "#3B82F6";
    public string Background { get; set; } = "#0B0F14";
    public string Surface { get; set; } = "#131922";
    public string SurfaceElevated { get; set; } = "#1A222E";
    public string Border { get; set; } = "#263142";
    public string TextPrimary { get; set; } = "#F1F5F9";
    public string TextMuted { get; set; } = "#94A3B8";
    public string StatusOnline { get; set; } = "#22C55E";
    public string StatusIdle { get; set; } = "#3B82F6";
    public string StatusPaused { get; set; } = "#F59E0B";
    public string StatusError { get; set; } = "#EF4444";
    public string StatusOffline { get; set; } = "#64748B";
    public string ChartPrimary { get; set; } = "#22C55E";
    public string ChartSecondary { get; set; } = "#38BDF8";
    public string ButtonBg { get; set; } = "#1E293B";
    public string SelectionBg { get; set; } = "#1D4ED8";

    public ThemePalette Clone() => (ThemePalette)MemberwiseClone();
}

public class DashboardCardConfig
{
    public string CardId { get; set; } = string.Empty;
    public string Title { get; set; } = string.Empty;
    public bool IsVisible { get; set; } = true;
    public int Order { get; set; }
    public int ColumnSpan { get; set; } = 1; // 1 = half width, 2 = full width
}

public class DashboardLayoutConfig
{
    public LayoutDensity Density { get; set; } = LayoutDensity.Comfortable;
    public bool ShowKpiTotal { get; set; } = true;
    public bool ShowKpiOnline { get; set; } = true;
    public bool ShowKpiOffline { get; set; } = true;
    public bool ShowKpiPrinting { get; set; } = true;
    public bool ShowKpiPaused { get; set; } = true;
    public bool ShowKpiFault { get; set; } = true;
    public bool ShowKpiCompletedToday { get; set; } = true;
    public bool ShowKpiPendingAlerts { get; set; } = true;

    public List<DashboardCardConfig> Cards { get; set; } =
    [
        new() { CardId = "PrintersGrid", Title = "Impressoras Monitoradas", IsVisible = true, Order = 0, ColumnSpan = 2 },
        new() { CardId = "ChartsStatusAndMaterials", Title = "Distribuição de Status e Materiais", IsVisible = true, Order = 1, ColumnSpan = 1 },
        new() { CardId = "ChartsTemperatures", Title = "Temperaturas em Tempo Real", IsVisible = true, Order = 2, ColumnSpan = 1 },
        new() { CardId = "ChartsProduction", Title = "Produção e Consumo por Período", IsVisible = true, Order = 3, ColumnSpan = 2 },
        new() { CardId = "RecentAlerts", Title = "Alertas Recentes", IsVisible = true, Order = 4, ColumnSpan = 1 },
        new() { CardId = "UpcomingMaintenance", Title = "Manutenções Próximas", IsVisible = true, Order = 5, ColumnSpan = 1 }
    ];
}

public class CostSettings
{
    public double EnergyPricePerKwh { get; set; } = 0.92;
    public double OperationalCostPerHour { get; set; } = 2.50;
    public double DefaultPrinterWatts { get; set; } = 120.0;
    /// <summary>Consumo médio com a impressora ligada porém parada (W). Valor configurável, não oficial.</summary>
    public double DefaultIdleWatts { get; set; } = 10.0;
    /// <summary>Quando verdadeiro, o custo de energia também considera o tempo ligado sem imprimir.</summary>
    public bool CountIdleEnergy { get; set; } = true;
    public Dictionary<string, double> MaterialPricesPerKg { get; set; } = new(StringComparer.OrdinalIgnoreCase)
    {
        ["PLA"] = 105.0,
        ["PETG"] = 120.0,
        ["ABS"] = 130.0,
        ["TPU"] = 165.0,
        ["ASA"] = 155.0,
        ["PA"] = 260.0
    };
}

public class NotificationPreferences
{
    public bool EnableWindowsNotifications { get; set; } = true;
    public bool NotifyOnDisconnect { get; set; } = true;
    public bool NotifyOnPrintFailed { get; set; } = true;
    public bool NotifyOnPrintPaused { get; set; } = true;
    public bool NotifyOnJobCompleted { get; set; } = true;
    public bool NotifyOnAbnormalTemp { get; set; } = true;
    public bool NotifyOnLowStock { get; set; } = true;
    public bool NotifyOnMaintenanceDue { get; set; } = true;
    public int DedupeCooldownMinutes { get; set; } = 15;
}

public class WindowsPreferences
{
    public bool StartWithWindows { get; set; }
    public bool StartMinimized { get; set; }
    public bool StartInTray { get; set; }
    public bool MinimizeToTrayOnClose { get; set; } = true;
    public bool MonitorInBackground { get; set; } = true;
}

public class AppSettings
{
    public string AppTitle { get; set; } = "EXPOMIX BAMBU";
    public ThemePreset ActiveThemePreset { get; set; } = ThemePreset.DarkPremium;
    public ThemePalette Palette { get; set; } = new();
    public List<ThemePalette> SavedCustomThemes { get; set; } = [];
    public int RefreshIntervalSeconds { get; set; } = 2;
    public bool DemoModeEnabled { get; set; } = true;
    public bool DemoSeededOnce { get; set; }
    public bool SidebarCollapsed { get; set; }
    public bool AutoCollapseSidebar { get; set; } = true;
    public DashboardLayoutConfig Layout { get; set; } = new();
    public CostSettings Costs { get; set; } = new();
    public NotificationPreferences Notifications { get; set; } = new();
    public WindowsPreferences Windows { get; set; } = new();
}
