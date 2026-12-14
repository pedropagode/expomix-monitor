Attempting to perform the InitializeDefaultDrives operation on the 'FileSystem' provider failed.
using System.Globalization;
using System.Windows;
using System.Windows.Markup;
using BambuMonitor.Data;
using BambuMonitor.Data.Repositories;
using BambuMonitor.Services;
using BambuMonitor.ViewModels;
using BambuMonitor.Views;
using Microsoft.Extensions.DependencyInjection;
using Application = System.Windows.Application;

namespace BambuMonitor;

public partial class App : Application
{
    internal static AccountSession? Accounts { get; private set; }
    private ServiceProvider? _serviceProvider;
    private MainWindow? _mainWindow;
    private Mutex? _singleInstanceMutex;
    private bool _ownsSingleInstanceMutex;
    internal bool SavingSuppressed { get; private set; }

    internal void ExitAfterRestoringDatabase()
    {
        SavingSuppressed = true;
        _mainWindow?.ForceCloseApplication();
        Shutdown();
    }

    protected override async void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        bool centralMode=false;
        bool clientMode=e.Args.Contains("--cliente");
        bool testing=false;
#if DEBUG
        testing=e.Args.Contains("--teste-rede");
#endif
        if(!testing && !clientMode && !e.Args.Contains("--local"))
        {
            try { centralMode=await Task.Run(()=>CentralDiscovery.Default.IsCentral()); }
            catch(Exception ex)
            {
                System.Windows.MessageBox.Show("Não foi possível identificar a central. Verifique a pasta compartilhada e abra novamente.\n"+ex.Message,"EXPOMIX BAMBU");
                Shutdown(1);
                return;
            }
            clientMode=!centralMode;
        }
        if (clientMode)
        {
            MainWindow = new NetworkClientWindow();
            MainWindow.Closed += (_,_) => Shutdown();
            MainWindow.Show();
            return;
        }
        var updateReceipt = Environment.GetEnvironmentVariable("EXPOMIX_UPDATE_RECEIPT");
        var skipUpdate = !string.IsNullOrWhiteSpace(updateReceipt) || e.Args.Contains("--skip-update");

        // Impede duas instâncias simultâneas para o mesmo usuário do Windows.
        // O mutex permanece vivo durante toda a execução do aplicativo.
        var mutexName = "Local\\EXPOMIX_BAMBU_SINGLE_INSTANCE";
        _singleInstanceMutex = new Mutex(initiallyOwned: true, name: mutexName, createdNew: out bool createdNew);
        if (!createdNew)
        {
            _singleInstanceMutex.Dispose();
            _singleInstanceMutex = null;
            System.Windows.MessageBox.Show(
                "O EXPOMIX BAMBU já está aberto. Verifique o ícone próximo ao relógio do Windows.",
                "EXPOMIX BAMBU — já em execução", MessageBoxButton.OK, MessageBoxImage.Information);
            Shutdown();
            return;
        }
        _ownsSingleInstanceMutex = true;

        // Datas/números sempre no formato pt-BR (vírgula decimal, dd/MM/yyyy) em todos os bindings.
        var culture = CultureInfo.GetCultureInfo("pt-BR");
        CultureInfo.DefaultThreadCurrentCulture = culture;
        CultureInfo.DefaultThreadCurrentUICulture = culture;
        Thread.CurrentThread.CurrentCulture = culture;
        Thread.CurrentThread.CurrentUICulture = culture;
        FrameworkElement.LanguageProperty.OverrideMetadata(typeof(FrameworkElement),
            new FrameworkPropertyMetadata(XmlLanguage.GetLanguage(culture.IetfLanguageTag)));

        var services = new ServiceCollection();
        ConfigureServices(services);
#if DEBUG
        if(e.Args.Contains("--teste-rede"))
        {
            services.AddSingleton<AppDbContext>(s=>new AppDbContext(s.GetRequiredService<LoggingService>(),System.IO.Directory.CreateTempSubdirectory().FullName));
            using var testProvider=services.BuildServiceProvider();
            Accounts=testProvider.GetRequiredService<AccountSession>();
            try { await NetworkCheck.Run(testProvider); Shutdown(0); }
            catch(Exception ex){Console.Error.WriteLine(ex);Shutdown(9);}
            return;
        }
#endif
        _serviceProvider = services.BuildServiceProvider();

        var logger = _serviceProvider.GetRequiredService<LoggingService>();
        DispatcherUnhandledException += (_, ex) =>
        {
            logger.Error("UI", "Exceção não tratada na interface", ex.Exception);
            System.Windows.MessageBox.Show($"Ocorreu um erro inesperado:\n{ex.Exception.Message}", "EXPOMIX BAMBU",
                MessageBoxButton.OK, MessageBoxImage.Error);
            ex.Handled = true;
        };

        bool startInTray = e.Args.Any(a => a.Equals("--tray", StringComparison.OrdinalIgnoreCase));
        bool startMinimized = e.Args.Any(a => a.Equals("--minimized", StringComparison.OrdinalIgnoreCase));

        SplashWindow? splash = null;
        if (!startInTray)
        {
            splash = new SplashWindow();
            splash.Show();
        }

        try
        {
            var store = _serviceProvider.GetRequiredService<AppWorkspaceStore>();
            splash?.SetStatus("Abrindo banco de dados...");
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Render);
            await store.InitializeAsync();
            Accounts = _serviceProvider.GetRequiredService<AccountSession>();
            Accounts.Initialize();

            // Verifica a release mais recente antes de iniciar os módulos de monitoramento.
            // Uma impressão ativa (inclusive pausada/preparando) sempre adia a atualização.
            splash?.SetStatus("Verificando atualizações...");
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Render);
            bool printingInProgress = store.Printers.Any(p => p.Status is
                BambuMonitor.Models.PrinterStatus.Printing or
                BambuMonitor.Models.PrinterStatus.Preparing or
                BambuMonitor.Models.PrinterStatus.Paused);
            var updateProgress = new Progress<string>(message =>
            {
                if (splash is not null && splash.IsVisible)
                    splash.SetStatus(message);
            });
            if (!skipUpdate && await _serviceProvider.GetRequiredService<UpdateService>()
                .TryInstallUpdateAsync(printingInProgress, updateProgress))
                return;

            splash?.SetStatus("Preparando módulos...");
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Render);
            _serviceProvider.GetRequiredService<ComponentHealthService>().Start();
            _serviceProvider.GetRequiredService<EnergyTrackingService>().Start();
            var analyses = _serviceProvider.GetRequiredService<JobAnalysisService>();
            analyses.Start();
            await analyses.RefreshSavedFilesAsync();
            _serviceProvider.GetRequiredService<JobRecorderService>().Start();
            _serviceProvider.GetRequiredService<ProjectTrackingService>().Start();

            var windowsIntegration = _serviceProvider.GetRequiredService<WindowsIntegrationService>();
            windowsIntegration.InitializeTray();
            windowsIntegration.RepairStartupIfNeeded(store.Settings.Windows);
            splash?.SetStatus("Montando a interface...");
            await System.Windows.Threading.Dispatcher.Yield(System.Windows.Threading.DispatcherPriority.Render);

            var mainVm = _serviceProvider.GetRequiredService<MainViewModel>();
            mainVm.OnInitialized();

            _mainWindow = new MainWindow(mainVm, store, _serviceProvider);

            windowsIntegration.NotificationClicked += tag => Dispatcher.Invoke(() =>
            {
                if (Accounts.Current == null && !Accounts.Prompt()) return;
                _mainWindow.RestoreFromTray();
                if (tag is BambuMonitor.Models.AlertItem alert) _mainWindow.OpenAlert(alert);
            });
            windowsIntegration.OpenRequested += () => Dispatcher.Invoke(() =>
            {
                if (Accounts.Current != null || Accounts.Prompt()) _mainWindow.RestoreFromTray();
            });
            windowsIntegration.NavigateRequested += section => Dispatcher.Invoke(() =>
            {
                if (Accounts.Current == null && !Accounts.Prompt()) return;
                _mainWindow.RestoreFromTray();
                _mainWindow.NavigateAndHighlight(section);
            });
            windowsIntegration.WallModeRequested += () => Dispatcher.Invoke(() =>
            {
                if (Accounts.Current == null && !Accounts.Prompt()) return;
                var wallVm = _serviceProvider.GetRequiredService<WallModeViewModel>();
                new WallModeWindow(wallVm).Show();
            });
            windowsIntegration.SaveRequested += () => Dispatcher.Invoke(() => store.SaveAll());
            windowsIntegration.ExitRequested += () => Dispatcher.Invoke(() =>
            {
                store.SaveAll();
                _mainWindow.ForceCloseApplication();
                Shutdown();
            });

            MainWindow = _mainWindow;
            if (centralMode)
            {
                var central = _serviceProvider.GetRequiredService<NetworkCentral>();
                central.Start();
                _mainWindow.Title += " • Central";
            }
            if (!string.IsNullOrWhiteSpace(updateReceipt))
                System.IO.File.WriteAllText(updateReceipt, Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            if (!startInTray && !(store.Settings.Windows.StartInTray && startMinimized))
            {
                splash?.Close();
                splash = null;
                if (!Accounts.Prompt()) { Shutdown(); return; }
            }
            if (startInTray || store.Settings.Windows.StartInTray && startMinimized)
            {
                // Keep hidden in tray
            }
            else
            {
                // Abertura normal, centralizada e em primeiro plano; a opção de bandeja continua respeitada.
                _mainWindow.WindowStartupLocation = WindowStartupLocation.CenterScreen;
                _mainWindow.WindowState = WindowState.Normal;
                _mainWindow.Show();
                _mainWindow.Activate();
                _mainWindow.Topmost = true;
                _mainWindow.Topmost = false;
                _mainWindow.Focus();
            }

        }
        catch (Exception ex)
        {
            logger.Error("Startup", "Falha fatal na inicialização", ex);
            System.Windows.MessageBox.Show($"Erro ao iniciar o EXPOMIX BAMBU:\n{ex.Message}", "EXPOMIX BAMBU",
                MessageBoxButton.OK, MessageBoxImage.Error);
            Shutdown(1);
        }
        finally
        {
            splash?.Close();
        }
    }

    private static void ConfigureServices(IServiceCollection services)
    {
        services.AddSingleton<LoggingService>();
        services.AddSingleton<NetworkCentral>();
        services.AddSingleton<AccountSession>();
        services.AddSingleton<ChangeJournal>();
        services.AddSingleton<UpdateService>();
        services.AddSingleton<SecretProtectionService>();
        services.AddSingleton<AppDbContext>();
        services.AddSingleton<SettingsRepository>();
        services.AddSingleton<PrinterRepository>();
        services.AddSingleton<FilamentRepository>();
        services.AddSingleton<JobHistoryRepository>();
        services.AddSingleton<AlertRepository>();
        services.AddSingleton<MaintenanceRepository>();

        services.AddSingleton<ThemeService>();
        services.AddSingleton<CostCalculationService>();
        services.AddSingleton<PrinterFilamentAssignments>();
        services.AddSingleton<FilamentAccountingService>();
        services.AddSingleton<ProjectCalculationService>();
        services.AddSingleton<JobAnalysisService>();
        services.AddSingleton<AxisTravelService>();
        services.AddSingleton<JobRecorderService>();
        services.AddSingleton<ProjectTrackingService>();
        services.AddSingleton<JsonStoreRepository>();
        services.AddSingleton<EnergyTrackingService>();
        services.AddSingleton<ComponentHealthService>();
        services.AddSingleton<AlertService>();
        services.AddSingleton<ExportService>();
        services.AddSingleton<WindowsIntegrationService>();
        services.AddSingleton<BambuLanMqttService>();
        services.AddSingleton<AppWorkspaceStore>();

        services.AddSingleton<DashboardViewModel>();
        services.AddSingleton<WallModeViewModel>();
        services.AddSingleton<PrintersViewModel>();
        services.AddSingleton<PrinterDetailViewModel>();
        services.AddSingleton<FilamentsViewModel>();
        services.AddSingleton<HistoryViewModel>();
        services.AddSingleton<CostsViewModel>();
        services.AddSingleton<ProjectsViewModel>();
        services.AddSingleton<MaintenanceViewModel>();
        services.AddSingleton<AlertsViewModel>();
        services.AddSingleton<SettingsViewModel>();
        services.AddSingleton<MainViewModel>();
    }

    protected override void OnExit(ExitEventArgs e)
    {
        if (_serviceProvider != null)
        {
            if (!SavingSuppressed)
            {
                _serviceProvider.GetService<EnergyTrackingService>()?.Flush();
                _serviceProvider.GetService<ComponentHealthService>()?.Save();
                _serviceProvider.GetService<ProjectTrackingService>()?.Save();
                _serviceProvider.GetService<AppWorkspaceStore>()?.SaveAll(quiet: true);
            }
            _serviceProvider.GetService<WindowsIntegrationService>()?.Dispose();
            _serviceProvider.Dispose();
        }
        if (_ownsSingleInstanceMutex) _singleInstanceMutex?.ReleaseMutex();
        _singleInstanceMutex?.Dispose();
        _singleInstanceMutex = null;
        base.OnExit(e);
    }
}

