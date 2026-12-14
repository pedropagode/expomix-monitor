using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BambuMonitor.Models;
using BambuMonitor.Services;
using MessageBox = System.Windows.MessageBox;

namespace BambuMonitor.ViewModels;

public partial class PrintersViewModel : ObservableObject
{
    private readonly AppWorkspaceStore _store;

    [ObservableProperty] private string searchText = string.Empty;

    // Quick add form
    [ObservableProperty] private string newName = string.Empty;
    [ObservableProperty] private string newModel = "Bambu Lab A1";
    [ObservableProperty] private string newIp = string.Empty;
    [ObservableProperty] private string newSerial = string.Empty;
    [ObservableProperty] private string newAccessCode = string.Empty;

    public ObservableCollection<PrinterModel> Printers => _store.Printers;
    public ObservableCollection<PrinterModel> FilteredPrinters { get; } = [];
    public string[] ModelOptions { get; } = ["Bambu Lab A1"];

    public event Action<PrinterModel>? PrinterSelected;
    public event Action? NavigateToConnectionsRequested;

    public PrintersViewModel(AppWorkspaceStore store)
    {
        _store = store;
        _store.CollectionsReloaded += Refresh;
        _store.StateTicked += RefreshFilterKeepSelection;
    }

    partial void OnSearchTextChanged(string value) => Refresh();

    public void Refresh()
    {
        FilteredPrinters.Clear();
        var items = _store.Printers.Where(p =>
        {
            if (!string.IsNullOrWhiteSpace(SearchText))
            {
                return p.Name.Contains(SearchText, StringComparison.OrdinalIgnoreCase)
                    || p.IpAddress.Contains(SearchText, StringComparison.OrdinalIgnoreCase)
                    || p.SerialNumber.Contains(SearchText, StringComparison.OrdinalIgnoreCase);
            }
            return true;
        });

        foreach (var p in items) FilteredPrinters.Add(p);
    }

    private void RefreshFilterKeepSelection()
    {
        // Bound items update automatically via ObservableObject properties
    }

    [RelayCommand]
    private async Task AddPrinterAsync()
    {
        if (App.Accounts?.AllowAdmin("add printer") != true) return;
        App.Accounts.Audit("Ação solicitada · add printer");
       
        if (string.IsNullOrWhiteSpace(NewName))
        {
            _store.NotifyToast("Informe o nome da impressora.", isError: true);
            return;
        }

        if (!System.Net.IPAddress.TryParse(NewIp.Trim(), out _) ||
            string.IsNullOrWhiteSpace(NewSerial) || string.IsNullOrWhiteSpace(NewAccessCode))
        {
            _store.NotifyToast("Informe o IP local, o número de série e o código de acesso LAN.", isError: true);
            return;
        }

        var printer = new PrinterModel
        {
            Name = NewName.Trim(),
            Model = NewModel,
            IpAddress = NewIp.Trim(),
            SerialNumber = NewSerial.Trim(),
            ConnectionType = "LAN (MQTT/TLS)",
            Status = PrinterStatus.Disconnected,
            StatusLabel = "Aguardando conexão",
            LanState = LanConnectionState.Disconnected,
            LanStateLabel = "Desconectado"
        };

        await _store.SavePrinterAsync(printer, NewAccessCode);
        NewName = string.Empty;
        NewIp = string.Empty;
        NewSerial = string.Empty;
        NewAccessCode = string.Empty;
        Refresh();
    }

    [RelayCommand]
    private void OpenDetail(PrinterModel? printer)
    {
        if (printer != null) PrinterSelected?.Invoke(printer);
    }

    [RelayCommand]
    private void OpenConnectionsSettings() => NavigateToConnectionsRequested?.Invoke();

    [RelayCommand]
    private async Task DeletePrinterAsync(PrinterModel? printer)
    {
        if (App.Accounts?.AllowAdmin("delete printer") != true) return;
        App.Accounts.Audit("Ação solicitada · delete printer");
       
        if (printer == null) return;
        var res = MessageBox.Show(
            $"Deseja realmente excluir a impressora '{printer.Name}'?",
            "Confirmar exclusão",
            MessageBoxButton.YesNo,
            MessageBoxImage.Question);

        if (res != MessageBoxResult.Yes) return;
        await _store.DeletePrinterAsync(printer);
        Refresh();
    }
}
