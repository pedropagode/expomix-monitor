using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Windows;
using System.Windows.Forms;
using BambuMonitor.Models;
using Microsoft.Win32;
using Application = System.Windows.Application;

namespace BambuMonitor.Services;

public enum StartupState
{
    Disabled,        // não registrado
    Enabled,         // registrado e aprovado pelo Windows
    BlockedByWindows,// registrado, mas desativado em Configurações > Aplicativos > Inicialização
    PathOutdated,    // registrado apontando para outro executável (pasta movida)
    Error
}

public sealed class WindowsIntegrationService : IDisposable
{
    private const string RunRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedRegistryPath = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string AppRunValueName = "ExpomixBambu";
    private const string LegacyRunValueName = "BambuMonitorDesktop";

    private readonly LoggingService _logger;
    private NotifyIcon? _trayIcon;

    public event Action? OpenRequested;
    public event Action<string>? NavigateRequested;
    public event Action? WallModeRequested;
    public event Action? SaveRequested;
    public event Action? ExitRequested;
    /// <summary>Usuário clicou na notificação do Windows (tag = objeto associado, ex.: AlertItem).</summary>
    public event Action<object?>? NotificationClicked;
    private object? _lastBalloonTag;

    public WindowsIntegrationService(LoggingService logger)
    {
        _logger = logger;
    }

    // ------------------------------------------------------------------ Bandeja

    public void InitializeTray()
    {
        if (_trayIcon != null) return;

        Icon? appIcon = LoadEagleIcon();
        var menu = new ContextMenuStrip
        {
            Renderer = new DarkMenuRenderer(),
            ShowImageMargin = false,
            Font = new Font("Segoe UI", 9.5f),
            BackColor = Color.FromArgb(19, 25, 34),
            ForeColor = Color.FromArgb(241, 245, 249)
        };

        AddItem(menu, "Abrir EXPOMIX BAMBU", () => OpenRequested?.Invoke());
        AddItem(menu, "Monitoramento (Visão geral)", () => NavigateRequested?.Invoke("Dashboard"));
        AddItem(menu, "Modo Parede", () => WallModeRequested?.Invoke());
        AddItem(menu, "Configurações", () => NavigateRequested?.Invoke("Settings"));
        menu.Items.Add(new ToolStripSeparator());
        AddItem(menu, "Salvar dados agora", () => SaveRequested?.Invoke());
        AddItem(menu, "Sair", () => ExitRequested?.Invoke());

        _trayIcon = new NotifyIcon
        {
            Icon = appIcon ?? SystemIcons.Application,
            Text = "EXPOMIX BAMBU — Monitoramento 3D",
            Visible = true,
            ContextMenuStrip = menu
        };

        _trayIcon.DoubleClick += (_, _) => OpenRequested?.Invoke();
        _trayIcon.BalloonTipClicked += (_, _) => NotificationClicked?.Invoke(_lastBalloonTag);
    }

    private static void AddItem(ContextMenuStrip menu, string text, Action action)
    {
        var item = new ToolStripMenuItem(text) { Padding = new Padding(6, 5, 6, 5) };
        item.Click += (_, _) => action();
        menu.Items.Add(item);
    }

    public void ShowBalloonNotification(string title, string message, AlertSeverity severity, object? tag = null)
    {
        if (_trayIcon == null) return;
        try
        {
            var icon = severity switch
            {
                AlertSeverity.Critical => ToolTipIcon.Error,
                AlertSeverity.Warning => ToolTipIcon.Warning,
                _ => ToolTipIcon.Info
            };
            _lastBalloonTag = tag;
            _trayIcon.ShowBalloonTip(6000, title, message, icon);
        }
        catch (Exception ex)
        {
            _logger.Warn("Tray", $"Falha ao exibir notificação do Windows: {ex.Message}");
        }
    }

    // ------------------------------------------------------- Inicialização com o Windows

    private static string BuildCommand(WindowsPreferences prefs, string exePath)
    {
        var arg = prefs.StartInTray ? " --tray" : (prefs.StartMinimized ? " --minimized" : "");
        return $"\"{exePath}\"{arg}";
    }

    /// <summary>
    /// Registra/remove a inicialização automática no escopo do usuário atual (HKCU).
    /// Não exige administrador. O Windows é o responsável por manter StartupApproved;
    /// o aplicativo nunca força a reativação de uma entrada que o usuário desabilitou.
    /// </summary>
    public StartupState ApplyStartupPreference(WindowsPreferences prefs)
    {
        try
        {
            using var run = Registry.CurrentUser.CreateSubKey(RunRegistryPath, writable: true);
            if (run == null) return StartupState.Error;

            // remove a entrada antiga (nome anterior do app) para não iniciar duas vezes
            if (run.GetValue(LegacyRunValueName) != null) run.DeleteValue(LegacyRunValueName, throwOnMissingValue: false);

            if (prefs.StartWithWindows)
            {
                var exePath = Environment.ProcessPath;
                if (string.IsNullOrWhiteSpace(exePath) || !File.Exists(exePath))
                {
                    _logger.Warn("Startup", "Caminho do executável indisponível; inicialização automática não registrada.");
                    return StartupState.Error;
                }

                run.SetValue(AppRunValueName, BuildCommand(prefs, exePath), RegistryValueKind.String);
                _logger.Info("Startup", "Entrada de inicialização do usuário registrada. O Windows controla se ela está habilitada.");
            }
            else
            {
                if (run.GetValue(AppRunValueName) != null)
                    run.DeleteValue(AppRunValueName, throwOnMissingValue: false);
                _logger.Info("Startup", "Inicialização automática com o Windows desativada.");
            }
        }
        catch (UnauthorizedAccessException ex)
        {
            _logger.Error("Startup", "Acesso negado ao registrar a inicialização no perfil atual do Windows", ex);
            return StartupState.Error;
        }
        catch (Exception ex)
        {
            _logger.Error("Startup", "Erro ao atualizar registro de inicialização do Windows", ex);
            return StartupState.Error;
        }

        return GetStartupState();
    }

    /// <summary>Chamado a cada abertura do app: se a pasta do executável mudou, corrige o caminho registrado.</summary>
    public void RepairStartupIfNeeded(WindowsPreferences prefs)
    {
        if (!prefs.StartWithWindows) return;
        var state = GetStartupState();
        if (state is StartupState.Disabled or StartupState.PathOutdated)
            ApplyStartupPreference(prefs);
    }

    public StartupState GetStartupState()
    {
        try
        {
            using var run = Registry.CurrentUser.OpenSubKey(RunRegistryPath, writable: false);
            var value = run?.GetValue(AppRunValueName) as string;
            if (string.IsNullOrWhiteSpace(value)) return StartupState.Disabled;

            var exe = Environment.ProcessPath ?? string.Empty;
            if (!string.IsNullOrEmpty(exe) &&
                value.IndexOf(exe, StringComparison.OrdinalIgnoreCase) < 0)
                return StartupState.PathOutdated;

            return IsApproved() ? StartupState.Enabled : StartupState.BlockedByWindows;
        }
        catch
        {
            return StartupState.Error;
        }
    }

    public bool IsStartupRegistered() => GetStartupState() is StartupState.Enabled or StartupState.BlockedByWindows;

    public static string DescribeState(StartupState state) => state switch
    {
        StartupState.Enabled => "Ativa — o EXPOMIX BAMBU abrirá ao entrar no Windows.",
        StartupState.BlockedByWindows => "Registrada, mas o Windows a mantém desativada. Abra \"Aplicativos de inicialização\" e ative o EXPOMIX BAMBU.",
        StartupState.PathOutdated => "Registrada com um caminho antigo. Será corrigida ao salvar.",
        StartupState.Error => "Não foi possível ler/gravar o registro do Windows.",
        _ => "Desativada."
    };

    public void OpenWindowsStartupSettings()
    {
        try
        {
            Process.Start(new ProcessStartInfo("ms-settings:startupapps") { UseShellExecute = true });
        }
        catch (Exception ex)
        {
            _logger.Warn("Startup", $"Não foi possível abrir as configurações de inicialização: {ex.Message}");
        }
    }

    // StartupApproved: REG_BINARY de 12 bytes. Primeiro byte par (02/06) = habilitado, ímpar (03) = desabilitado.
    private static bool IsApproved()
    {
        using var key = Registry.CurrentUser.OpenSubKey(ApprovedRegistryPath, writable: false);
        if (key?.GetValue(AppRunValueName) is not byte[] data || data.Length == 0)
            return true; // sem registro de aprovação = padrão do Windows é habilitado
        return (data[0] & 0x01) == 0; // bit 0 limpo = habilitado
    }

    // ------------------------------------------------------------------ Ícone

    private Icon? LoadEagleIcon()
    {
        try
        {
            var uri = new Uri("pack://application:,,,/Assets/eagle.ico", UriKind.Absolute);
            var streamInfo = Application.GetResourceStream(uri);
            if (streamInfo?.Stream != null)
            {
                return new Icon(streamInfo.Stream, SystemInformation.SmallIconSize);
            }
        }
        catch (Exception ex)
        {
            _logger.Warn("Tray", $"Falha ao carregar Assets/eagle.ico: {ex.Message}");
        }
        return null;
    }

    public void Dispose()
    {
        if (_trayIcon != null)
        {
            _trayIcon.Visible = false;
            _trayIcon.Dispose();
            _trayIcon = null;
        }
    }

    // ------------------------------------------------------- Menu escuro da bandeja

    private sealed class DarkMenuRenderer : ToolStripProfessionalRenderer
    {
        public DarkMenuRenderer() : base(new DarkColors()) { RoundedEdges = false; }

        protected override void OnRenderItemText(ToolStripItemTextRenderEventArgs e)
        {
            e.TextColor = Color.FromArgb(241, 245, 249);
            base.OnRenderItemText(e);
        }
    }

    private sealed class DarkColors : ProfessionalColorTable
    {
        public override Color ToolStripDropDownBackground => Color.FromArgb(19, 25, 34);
        public override Color MenuBorder => Color.FromArgb(37, 48, 65);
        public override Color MenuItemBorder => Color.FromArgb(34, 197, 94);
        public override Color MenuItemSelected => Color.FromArgb(30, 41, 56);
        public override Color MenuItemSelectedGradientBegin => Color.FromArgb(30, 41, 56);
        public override Color MenuItemSelectedGradientEnd => Color.FromArgb(30, 41, 56);
        public override Color ImageMarginGradientBegin => Color.FromArgb(19, 25, 34);
        public override Color ImageMarginGradientMiddle => Color.FromArgb(19, 25, 34);
        public override Color ImageMarginGradientEnd => Color.FromArgb(19, 25, 34);
        public override Color SeparatorDark => Color.FromArgb(37, 48, 65);
        public override Color SeparatorLight => Color.FromArgb(37, 48, 65);
    }
}
