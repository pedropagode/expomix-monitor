using System.ComponentModel;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Animation;
using System.Runtime.InteropServices;
using System.Windows.Interop;
using BambuMonitor.Models;
using BambuMonitor.Services;
using BambuMonitor.ViewModels;
using BambuMonitor.Views;
using Microsoft.Extensions.DependencyInjection;
using Button = System.Windows.Controls.Button;
using KeyEventArgs = System.Windows.Input.KeyEventArgs;
using RadioButton = System.Windows.Controls.RadioButton;

namespace BambuMonitor;

public partial class MainWindow : Window
{
    private const double SidebarExpanded = 232;
    private const double SidebarCollapsedWidth = 64;
    private const double AutoCollapseBelow = 1180;

    private readonly MainViewModel _vm;
    private readonly AppWorkspaceStore _store;
    private readonly IServiceProvider _services;
    private bool _allowRealClose;
    private bool _sidebarCollapsed;
    private bool _autoCollapsed;

    public MainWindow(MainViewModel vm, AppWorkspaceStore store, IServiceProvider services)
    {
        InitializeComponent();
        _vm = vm;
        _store = store;
        _services = services;
        DataContext = _vm;
        if (App.Accounts is { } accounts)
        {
            void UpdateAccount() => AccountButton.Content = accounts.DisplayName;
            accounts.Changed += UpdateAccount;
            Closed += (_, _) => accounts.Changed -= UpdateAccount;
            UpdateAccount();
        }

        _vm.WallModeRequested += OpenWallMode;
        _vm.PropertyChanged += OnVmPropertyChanged;
        _vm.PropertyChanged += (_, e) => { if (e.PropertyName == nameof(MainViewModel.HasPendingAlerts)) UpdateAlertDot(); };

        SourceInitialized += (_, _) => InstallWorkAreaMaximizeFix();
        Loaded += (_, _) =>
        {
            SetSidebarCollapsed(_store.Settings.SidebarCollapsed, animate: false);
            Window_SizeChanged(this, null!);
        };
    }

    private void Account_Click(object sender, RoutedEventArgs e)
    {
        if (App.Accounts is not { } accounts) return;
        _vm.CurrentSection = "Accounts";
        _vm.CurrentViewModel = new AccountsView(accounts);
    }

    private void OpenLog_Click(object sender, RoutedEventArgs e)
    {
        _vm.CurrentSection = "Activity";
        _vm.CurrentViewModel = new ActivityView(_services);
    }

    // ------------------------------------------------------------ Menu lateral

    private void SidebarToggle_Click(object sender, RoutedEventArgs e)
    {
        _autoCollapsed = false;
        SetSidebarCollapsed(!_sidebarCollapsed, animate: true);
        if (App.Accounts?.IsAdmin == true)
        {
            _store.Settings.SidebarCollapsed = _sidebarCollapsed;
            _store.SaveSettingsQuiet();
            App.Accounts.Audit("Alterou a preferência do menu lateral.");
        }
    }

    private IEnumerable<RadioButton> NavItems => new[]
    {
        NavDashboard, NavPrinters, NavFilaments, NavHistory, NavCosts, NavProjects, NavMaintenance, NavAlerts, NavSettings
    };

    private void SetNavLabels(bool visible)
    {
        var vis = visible ? Visibility.Visible : Visibility.Collapsed;
        foreach (var rb in NavItems)
            if (rb.Content is Grid g)
                foreach (var t in g.Children.OfType<TextBlock>()) t.Visibility = vis;
        SaveLabel.Visibility = vis;
    }

    private void UpdateAlertDot()
    {
        AlertDot.Visibility = _sidebarCollapsed && _vm.HasPendingAlerts ? Visibility.Visible : Visibility.Collapsed;
    }

    private void SetSidebarCollapsed(bool collapsed, bool animate)
    {
        _sidebarCollapsed = collapsed;
        double target = collapsed ? SidebarCollapsedWidth : SidebarExpanded;

        // Recolhido: somente ícones, cada um com seu próprio seletor (quadrado de 44 px).
        if (collapsed) SetNavLabels(false);

        if (animate)
        {
            var anim = new DoubleAnimation(target, TimeSpan.FromMilliseconds(220))
            {
                EasingFunction = new CubicEase { EasingMode = EasingMode.EaseInOut }
            };
            if (!collapsed) anim.Completed += (_, _) => { if (!_sidebarCollapsed) SetNavLabels(true); };
            SidebarHost.BeginAnimation(WidthProperty, anim);
        }
        else
        {
            SidebarHost.BeginAnimation(WidthProperty, null);
            SidebarHost.Width = target;
            if (!collapsed) SetNavLabels(true);
        }

        var vis = collapsed ? Visibility.Collapsed : Visibility.Visible;
        SecMonitor.Visibility = vis;
        SecSystem.Visibility = vis;
        FooterCard.Visibility = vis;
        SecDivider.Margin = collapsed ? new Thickness(10, 8, 10, 8) : new Thickness(8, 12, 8, 12);
        SidebarToggleBtn.ToolTip = collapsed ? "Expandir menu lateral (Ctrl+B)" : "Recolher menu lateral (Ctrl+B)";
        UpdateAlertDot();
    }

    private void Window_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        RootFrame?.InvalidateMeasure();
        ViewHost?.InvalidateMeasure();
        if (!_store.Settings.AutoCollapseSidebar) return;

        if (ActualWidth < AutoCollapseBelow && !_sidebarCollapsed)
        {
            _autoCollapsed = true;
            SetSidebarCollapsed(true, animate: true);
        }
        else if (ActualWidth >= AutoCollapseBelow && _autoCollapsed && !_store.Settings.SidebarCollapsed)
        {
            _autoCollapsed = false;
            SetSidebarCollapsed(false, animate: true);
        }
    }

    // --------------------------------------------------------- Transição de telas

    private void OnVmPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(MainViewModel.CurrentViewModel)) return;

        // Fade + leve deslocamento ao trocar de tela (percepção de carregamento mais fluida).
        ViewHost.Opacity = 0;
        var fade = new DoubleAnimation(1, TimeSpan.FromMilliseconds(220)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } };
        ViewHost.BeginAnimation(OpacityProperty, fade);

        if (ViewHost.RenderTransform is TranslateTransform t)
        {
            t.Y = 10;
            t.BeginAnimation(TranslateTransform.YProperty,
                new DoubleAnimation(0, TimeSpan.FromMilliseconds(240)) { EasingFunction = new CubicEase { EasingMode = EasingMode.EaseOut } });
        }
    }

    // ------------------------------------------------------------------- Geral

    public void ForceCloseApplication()
    {
        _allowRealClose = true;
        Close();
    }

    public void RestoreFromTray()
    {
        Show();
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
    }

    public void NavigateAndHighlight(string section)
    {
        _vm.Navigate(section);
        SyncRadioSelection(section);
    }

    private void SyncRadioSelection(string section)
    {
        NavDashboard.IsChecked = section == "Dashboard";
        NavPrinters.IsChecked = section == "Printers";
        NavFilaments.IsChecked = section == "Filaments";
        NavHistory.IsChecked = section == "History";
        NavCosts.IsChecked = section == "Costs";
        NavProjects.IsChecked = section == "Projects";
        NavMaintenance.IsChecked = section == "Maintenance";
        NavAlerts.IsChecked = section == "Alerts";
        NavSettings.IsChecked = section == "Settings";
    }

    private void Nav_Click(object sender, RoutedEventArgs e)
    {
        if (sender is RadioButton { Tag: string section })
            _vm.Navigate(section);
    }

    private void Search_GotFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        SearchRing.BeginAnimation(OpacityProperty, new DoubleAnimation(1, TimeSpan.FromMilliseconds(140)));
        if (!string.IsNullOrWhiteSpace(_vm.GlobalSearchQuery)) _vm.ReopenSearch();
    }

    private void Search_LostFocus(object sender, KeyboardFocusChangedEventArgs e)
    {
        SearchRing.BeginAnimation(OpacityProperty, new DoubleAnimation(0, TimeSpan.FromMilliseconds(220)));
        // os resultados usam Focusable=False, então o foco só sai daqui se o usuário clicar fora
        _vm.CloseSearch();
    }

    private void Search_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape)
        {
            if (string.IsNullOrEmpty(_vm.GlobalSearchQuery)) Keyboard.ClearFocus();
            else _vm.GlobalSearchQuery = string.Empty;
            e.Handled = true;
        }
        else if (e.Key == Key.Enter)
        {
            var first = _vm.SearchHits.FirstOrDefault();
            if (first != null)
            {
                _vm.SelectSearchHit(first);
                SyncRadioSelection(_vm.CurrentSection);
            }
            e.Handled = true;
        }
    }

    private void ClearSearch_Click(object sender, RoutedEventArgs e)
    {
        _vm.GlobalSearchQuery = string.Empty;
        GlobalSearchBox.Focus();
    }

    private void Toast_Click(object sender, MouseButtonEventArgs e)
    {
        if (_vm.ToastAlert is { } alert && _vm.ToastHasTarget)
            OpenAlert(alert);
    }

    /// <summary>Abre o destino de um alerta (usado por toast, notificação do Windows e central de alertas).</summary>
    public void OpenAlert(AlertItem alert)
    {
        _vm.OpenAlert(alert);
        SyncRadioSelection(_vm.CurrentSection);
    }

    private void SearchHit_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: GlobalSearchHit hit })
        {
            _vm.SelectSearchHit(hit);
            SyncRadioSelection(_vm.CurrentSection);
        }
    }

    private void OpenWallMode()
    {
        var wallVm = _services.GetRequiredService<WallModeViewModel>();
        var wall = new WallModeWindow(wallVm) { Owner = this };
        wall.Show();
    }

    private void Minimize_Click(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;

    private void MaximizeRestore_Click(object sender, RoutedEventArgs e)
    {
        WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();

    private void Window_StateChanged(object? sender, EventArgs e)
    {
        RootFrame.Padding = new Thickness(0);
        bool max = WindowState == WindowState.Maximized;
        // WindowChrome/WM_GETMINMAXINFO podem atualizar a área externa antes do layout WPF.
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
        {
            RootFrame.InvalidateMeasure();
            RootFrame.InvalidateArrange();
            ViewHost.InvalidateMeasure();
            ViewHost.InvalidateArrange();
            UpdateLayout();
        }));
        MaxIcon.Visibility = max ? Visibility.Collapsed : Visibility.Visible;
        RestoreIcon.Visibility = max ? Visibility.Visible : Visibility.Collapsed;
    }


    // WindowStyle=None + WindowChrome pode maximizar até além da área de trabalho em alguns
    // monitores/escalações. WM_GETMINMAXINFO limita a maximização à área útil do monitor ativo.
    private const int WmGetMinMaxInfo = 0x0024;
    private const uint MonitorDefaultToNearest = 0x00000002;

    [StructLayout(LayoutKind.Sequential)]
    private struct NativePoint { public int X; public int Y; }
    [StructLayout(LayoutKind.Sequential)]
    private struct NativeRect { public int Left; public int Top; public int Right; public int Bottom; }
    [StructLayout(LayoutKind.Sequential)]
    private struct MinMaxInfo
    {
        public NativePoint Reserved;
        public NativePoint MaxSize;
        public NativePoint MaxPosition;
        public NativePoint MinTrackSize;
        public NativePoint MaxTrackSize;
    }
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Auto)]
    private struct MonitorInfo
    {
        public int Size;
        public NativeRect Monitor;
        public NativeRect Work;
        public uint Flags;
    }

    [DllImport("user32.dll")] private static extern IntPtr MonitorFromWindow(IntPtr hwnd, uint flags);
    [DllImport("user32.dll", CharSet = CharSet.Auto)] private static extern bool GetMonitorInfo(IntPtr monitor, ref MonitorInfo info);

    private void InstallWorkAreaMaximizeFix()
    {
        var source = HwndSource.FromHwnd(new WindowInteropHelper(this).Handle);
        source?.AddHook(WindowProc);
    }

    private IntPtr WindowProc(IntPtr hwnd, int msg, IntPtr wParam, IntPtr lParam, ref bool handled)
    {
        if (msg != WmGetMinMaxInfo) return IntPtr.Zero;
        var monitor = MonitorFromWindow(hwnd, MonitorDefaultToNearest);
        if (monitor == IntPtr.Zero) return IntPtr.Zero;
        var info = new MonitorInfo { Size = Marshal.SizeOf<MonitorInfo>() };
        if (!GetMonitorInfo(monitor, ref info)) return IntPtr.Zero;
        var mmi = Marshal.PtrToStructure<MinMaxInfo>(lParam);
        mmi.MaxPosition = new NativePoint
        {
            X = info.Work.Left - info.Monitor.Left,
            Y = info.Work.Top - info.Monitor.Top
        };
        mmi.MaxSize = new NativePoint
        {
            X = info.Work.Right - info.Work.Left,
            Y = info.Work.Bottom - info.Work.Top
        };

        Marshal.StructureToPtr(mmi, lParam, true);
        handled = true;
        return IntPtr.Zero;
    }

    private void Window_Closing(object? sender, CancelEventArgs e)
    {
        if (System.Windows.Application.Current is not App { SavingSuppressed: true }) _store.SaveAll(quiet: true);

        if (!_allowRealClose && _store.Settings.Windows.MinimizeToTrayOnClose)
        {
            e.Cancel = true;
            Hide();
            _store.NotifyToast("EXPOMIX BAMBU continua monitorando na bandeja do Windows.");
        }
    }

    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (Keyboard.Modifiers != ModifierKeys.Control) return;

        switch (e.Key)
        {
            case Key.K: GlobalSearchBox.Focus(); e.Handled = true; break;
            case Key.S: _store.SaveAll(); e.Handled = true; break;
            case Key.B: SidebarToggle_Click(this, e); e.Handled = true; break;
            case Key.D1: NavigateAndHighlight("Dashboard"); e.Handled = true; break;
            case Key.D2: NavigateAndHighlight("Printers"); e.Handled = true; break;
            case Key.D3: NavigateAndHighlight("Filaments"); e.Handled = true; break;
            case Key.D4: NavigateAndHighlight("History"); e.Handled = true; break;
            case Key.D5: NavigateAndHighlight("Costs"); e.Handled = true; break;
            case Key.D6: NavigateAndHighlight("Projects"); e.Handled = true; break;
            case Key.D7: NavigateAndHighlight("Maintenance"); e.Handled = true; break;
            case Key.D8: NavigateAndHighlight("Alerts"); e.Handled = true; break;
            case Key.D9: NavigateAndHighlight("Settings"); e.Handled = true; break;
        }
    }
}
