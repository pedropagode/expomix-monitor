using System.Collections.ObjectModel;
using System.Collections.Specialized;
using System.ComponentModel;
using System.Text.Json;
using System.Windows;
using System.Windows.Threading;
using BambuMonitor.Models;
using BambuMonitor.Services;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using MessageBox = System.Windows.MessageBox;

namespace BambuMonitor.ViewModels;

public partial class ProjectsViewModel : ObservableObject
{
    private readonly AppWorkspaceStore _store;
    private readonly ProjectTrackingService _tracking;
    private readonly ProjectCalculationService _calc;
    private readonly DispatcherTimer _saveDebounce = new() { Interval = TimeSpan.FromMilliseconds(700) };

    public ObservableCollection<ProjectModel> Projects => _tracking.Projects;
    public ObservableCollection<PrinterModel> Printers => _store.Printers;

    [ObservableProperty] private ProjectModel? selectedProject;
    [ObservableProperty] private ProjectSummary? summary;
    [ObservableProperty] private string saveStatus = "Salvo automaticamente";

    // formulário de novo vínculo
    [ObservableProperty] private PrinterModel? linkPrinter;
    [ObservableProperty] private ProjectLot? linkLot;
    [ObservableProperty] private string linkFileFilter = string.Empty;
    [ObservableProperty] private int linkPiecesPerJob;

    public ProjectsViewModel(AppWorkspaceStore store, ProjectTrackingService tracking, ProjectCalculationService calc)
    {
        _store = store;
        _tracking = tracking;
        _calc = calc;
        _saveDebounce.Tick += (_, _) => { _saveDebounce.Stop(); Persist(); };
    }

    public void Refresh()
    {
        _tracking.Start();
        if (SelectedProject == null || !Projects.Contains(SelectedProject))
            SelectedProject = Projects.FirstOrDefault();
        else Recalculate();
        LinkPrinter ??= Printers.FirstOrDefault();
    }

    partial void OnSelectedProjectChanged(ProjectModel? oldValue, ProjectModel? newValue)
    {
        if (oldValue != null) Detach(oldValue);
        if (newValue != null)
        {
            Attach(newValue);
            LinkLot = newValue.Lots.FirstOrDefault();
            LinkPiecesPerJob = newValue.PiecesPerPlate;
        }
        Recalculate();
    }

    private void Attach(ProjectModel p)
    {
        p.PropertyChanged += OnProjectChanged;
        p.Lots.CollectionChanged += OnLotsChanged;
        p.PrintLinks.CollectionChanged += OnLinksChanged;
        foreach (var l in p.Lots) l.PropertyChanged += OnProjectChanged;
        foreach (var l in p.PrintLinks) l.PropertyChanged += OnLinkChanged;
    }

    private void Detach(ProjectModel p)
    {
        p.PropertyChanged -= OnProjectChanged;
        p.Lots.CollectionChanged -= OnLotsChanged;
        p.PrintLinks.CollectionChanged -= OnLinksChanged;
        foreach (var l in p.Lots) l.PropertyChanged -= OnProjectChanged;
        foreach (var l in p.PrintLinks) l.PropertyChanged -= OnLinkChanged;
    }

    private void OnLotsChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null) foreach (ProjectLot l in e.OldItems) l.PropertyChanged -= OnProjectChanged;
        if (e.NewItems != null) foreach (ProjectLot l in e.NewItems) l.PropertyChanged += OnProjectChanged;
        Recalculate();
        QueueSave();
    }

    private void OnLinksChanged(object? sender, NotifyCollectionChangedEventArgs e)
    {
        if (e.OldItems != null) foreach (ProjectPrintLink l in e.OldItems) l.PropertyChanged -= OnLinkChanged;
        if (e.NewItems != null) foreach (ProjectPrintLink l in e.NewItems) l.PropertyChanged += OnLinkChanged;
        QueueSave();
    }

    private void OnProjectChanged(object? sender, PropertyChangedEventArgs e)
    {
        Recalculate();
        QueueSave();
    }

    // Só grava quando o usuário muda configuração do vínculo (estado ao vivo não persiste).
    private void OnLinkChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(ProjectPrintLink.IsActive) or nameof(ProjectPrintLink.FileFilter)
            or nameof(ProjectPrintLink.PiecesPerJob) or nameof(ProjectPrintLink.JobsCounted) or nameof(ProjectPrintLink.JobsFailed))
            QueueSave();
    }

    private void Recalculate()
    {
        if (SelectedProject == null) { Summary = null; return; }
        Summary = _calc.Calculate(SelectedProject, _store.Settings.Costs);
    }

    private void QueueSave()
    {
        SaveStatus = "Salvando...";
        _saveDebounce.Stop();
        _saveDebounce.Start();
    }

    public void Persist()
    {
        _tracking.Save();
        SaveStatus = $"Salvo automaticamente às {DateTime.Now:HH:mm:ss}";
    }

    // ------------------------------------------------------------ Projetos

    [RelayCommand]
    private void NewProject()
    {
        var p = new ProjectModel
        {
            Name = $"Projeto {Projects.Count + 1}",
            Lots = [new ProjectLot { Name = "Lote 1", Quantity = 50, Ready = 0 }]
        };
        Projects.Add(p);
        SelectedProject = p;
        QueueSave();
    }

    [RelayCommand]
    private void DuplicateProject()
    {
        if (SelectedProject == null) return;
        var copy = JsonSerializer.Deserialize<ProjectModel>(JsonSerializer.Serialize(SelectedProject));
        if (copy == null) return;
        copy.Id = Guid.NewGuid().ToString("N");
        copy.Name += " (cópia)";
        copy.PrintLinks.Clear(); // vínculos não são copiados para não contar a mesma impressão duas vezes
        copy.Log.Clear();
        foreach (var l in copy.Lots) { l.Id = Guid.NewGuid().ToString("N"); l.Ready = 0; }
        Projects.Add(copy);
        SelectedProject = copy;
        QueueSave();
    }

    [RelayCommand]
    private void DeleteProject()
    {
        if (SelectedProject == null) return;
        var res = MessageBox.Show($"Excluir o projeto '{SelectedProject.Name}'?", "Confirmar exclusão",
            MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (res != MessageBoxResult.Yes) return;
        var doomed = SelectedProject;
        Projects.Remove(doomed);
        SelectedProject = Projects.FirstOrDefault();
        Persist();
    }

    // ------------------------------------------------------------ Lotes

    [RelayCommand]
    private void AddLot()
    {
        SelectedProject?.Lots.Add(new ProjectLot { Name = $"Lote {SelectedProject.Lots.Count + 1}", Quantity = 10 });
        if (LinkLot == null) LinkLot = SelectedProject?.Lots.FirstOrDefault();
    }

    [RelayCommand]
    private void RemoveLot(ProjectLot? lot)
    {
        if (lot == null || SelectedProject == null) return;
        foreach (var link in SelectedProject.PrintLinks.Where(l => l.LotId == lot.Id).ToList())
            SelectedProject.PrintLinks.Remove(link);
        SelectedProject.Lots.Remove(lot);
    }

    [RelayCommand] private void LotPlus(ProjectLot? lot) { if (lot != null && SelectedProject != null) _tracking.Adjust(SelectedProject, lot, 1, "Ajuste manual"); }
    [RelayCommand] private void LotMinus(ProjectLot? lot) { if (lot != null && SelectedProject != null) _tracking.Adjust(SelectedProject, lot, -1, "Ajuste manual (peça com defeito)"); }
    [RelayCommand] private void LotPlusPlate(ProjectLot? lot) { if (lot != null && SelectedProject != null) _tracking.Adjust(SelectedProject, lot, Math.Max(1, SelectedProject.PiecesPerPlate), "Placa contada manualmente"); }
    [RelayCommand] private void LotMinusPlate(ProjectLot? lot) { if (lot != null && SelectedProject != null) _tracking.Adjust(SelectedProject, lot, -Math.Max(1, SelectedProject.PiecesPerPlate), "Placa descartada (falha)"); }

    [RelayCommand]
    private void CompleteLot(ProjectLot? lot)
    {
        if (lot == null || SelectedProject == null) return;
        _tracking.Adjust(SelectedProject, lot, lot.Quantity - lot.Ready, "Lote marcado como completo");
    }

    // ------------------------------------------------------------ Vínculos de impressão

    [RelayCommand]
    private void AddLink()
    {
        if (SelectedProject == null) return;
        if (LinkPrinter == null || LinkLot == null)
        {
            _store.NotifyToast("Escolha a impressora e o lote para vincular.", true);
            return;
        }
        if (SelectedProject.PrintLinks.Any(l => l.PrinterId == LinkPrinter.Id && l.LotId == LinkLot.Id &&
                                                 string.Equals(l.FileFilter, LinkFileFilter.Trim(), StringComparison.OrdinalIgnoreCase)))
        {
            _store.NotifyToast("Esse vínculo já existe neste projeto.", true);
            return;
        }

        SelectedProject.PrintLinks.Add(new ProjectPrintLink
        {
            PrinterId = LinkPrinter.Id,
            LotId = LinkLot.Id,
            FileFilter = LinkFileFilter.Trim(),
            PiecesPerJob = LinkPiecesPerJob > 0 ? LinkPiecesPerJob : Math.Max(1, SelectedProject.PiecesPerPlate),
            LinkedAt = DateTime.Now
        });
        LinkFileFilter = string.Empty;
        _store.NotifyToast($"{LinkPrinter.Name} vinculada a \"{LinkLot.Name}\". Impressões concluídas sem erro serão contabilizadas.");
        Persist();
    }

    [RelayCommand]
    private void RemoveLink(ProjectPrintLink? link)
    {
        if (link == null || SelectedProject == null) return;
        SelectedProject.PrintLinks.Remove(link);
        Persist();
    }

    [RelayCommand]
    private void RevertLog(ProjectLogEntry? entry)
    {
        if (entry != null && SelectedProject != null) _tracking.Revert(SelectedProject, entry);
    }

    public void Notify(string message, bool error = false) => _store.NotifyToast(message, error);
}
