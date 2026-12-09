using System.Collections.ObjectModel;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BambuMonitor.Models;
using BambuMonitor.Services;
using MessageBox = System.Windows.MessageBox;

namespace BambuMonitor.ViewModels;

public partial class FilamentsViewModel : ObservableObject
{
    private readonly AppWorkspaceStore _store;

    [ObservableProperty] private string searchQuery = string.Empty;
    [ObservableProperty] private string filterMaterial = "Todos";
    [ObservableProperty] private string filterBrand = "Todas";
    [ObservableProperty] private bool onlyLowStock;

    // Add / Edit form
    [ObservableProperty] private string? editingId;
    [ObservableProperty] private string formMaterial = "PLA";
    [ObservableProperty] private string formColorName = string.Empty;
    [ObservableProperty] private string formColorHex = "#22C55E";
    [ObservableProperty] private string formBrand = string.Empty;
    [ObservableProperty] private double formInitialGrams = 1000;
    [ObservableProperty] private double formRemainingGrams = 1000;
    [ObservableProperty] private int formRollsCount = 1;
    [ObservableProperty] private double formPricePerKg = 110;
    [ObservableProperty] private double formDiameterMm = 1.75;
    [ObservableProperty] private DateTime formAcquiredDate = DateTime.Today;
    [ObservableProperty] private string formNotes = string.Empty;
    [ObservableProperty] private double deductGramsInput = 50;

    // Color Swap Assistant
    [ObservableProperty] private string desiredSwapHex = "#2563EB";
    [ObservableProperty] private string desiredSwapMaterial = "Qualquer";
    [ObservableProperty] private string desiredSwapPrinterId = string.Empty;

    [ObservableProperty] private int totalRollsCount;
    [ObservableProperty] private double totalKgAvailable;
    [ObservableProperty] private double totalStockValueBrl;
    [ObservableProperty] private int lowStockCount;

    public ObservableCollection<FilamentRollModel> FilteredFilaments { get; } = [];
    public ObservableCollection<ColorMatchSuggestion> SwapSuggestions { get; } = [];
    public ObservableCollection<string> BrandOptions { get; } = ["Todas"];
    public ObservableCollection<PrinterModel> Printers => _store.Printers;

    public string[] MaterialFilterOptions { get; } = ["Todos", "PLA", "PETG", "ABS", "TPU", "ASA", "PA", "Outro"];
    public string[] MaterialEditOptions { get; } = ["PLA", "PETG", "ABS", "TPU", "ASA", "PA", "Outro"];
    public string[] SwapMaterialOptions { get; } = ["Qualquer", "PLA", "PETG", "ABS", "TPU", "ASA", "PA"];

    public FilamentsViewModel(AppWorkspaceStore store)
    {
        _store = store;
        _store.CollectionsReloaded += Refresh;
    }

    partial void OnSearchQueryChanged(string value) => ApplyFilter();
    partial void OnFilterMaterialChanged(string value) => ApplyFilter();
    partial void OnFilterBrandChanged(string value) => ApplyFilter();
    partial void OnOnlyLowStockChanged(bool value) => ApplyFilter();
    partial void OnDesiredSwapHexChanged(string value) => UpdateColorSwapAssistant();
    partial void OnDesiredSwapMaterialChanged(string value) => UpdateColorSwapAssistant();
    partial void OnDesiredSwapPrinterIdChanged(string value) => UpdateColorSwapAssistant();

    public void Refresh()
    {
        var brands = _store.Filaments
            .Select(f => f.Brand)
            .Where(b => !string.IsNullOrWhiteSpace(b))
            .Distinct(StringComparer.OrdinalIgnoreCase)
            .OrderBy(b => b)
            .ToList();

        BrandOptions.Clear();
        BrandOptions.Add("Todas");
        foreach (var b in brands) BrandOptions.Add(b);
        if (!BrandOptions.Contains(FilterBrand)) FilterBrand = "Todas";

        TotalRollsCount = _store.Filaments.Sum(f => f.RollsCount);
        TotalKgAvailable = Math.Round(_store.Filaments.Sum(f => f.RemainingGrams) / 1000.0, 2);
        TotalStockValueBrl = Math.Round(_store.Filaments.Sum(f => f.TotalValueBrl), 2);
        LowStockCount = _store.Filaments.Count(f => f.AlertLevel != StockAlertLevel.Normal);

        ApplyFilter();
        UpdateColorSwapAssistant();
    }

    private void ApplyFilter()
    {
        FilteredFilaments.Clear();
        var items = _store.Filaments.Where(f =>
        {
            if (FilterMaterial != "Todos" && !f.Material.Equals(FilterMaterial, StringComparison.OrdinalIgnoreCase))
                return false;
            if (FilterBrand != "Todas" && !f.Brand.Equals(FilterBrand, StringComparison.OrdinalIgnoreCase))
                return false;
            if (OnlyLowStock && f.AlertLevel == StockAlertLevel.Normal)
                return false;
            if (!string.IsNullOrWhiteSpace(SearchQuery))
            {
                return f.ColorName.Contains(SearchQuery, StringComparison.OrdinalIgnoreCase)
                    || f.Material.Contains(SearchQuery, StringComparison.OrdinalIgnoreCase)
                    || f.Brand.Contains(SearchQuery, StringComparison.OrdinalIgnoreCase)
                    || f.ColorHex.Contains(SearchQuery, StringComparison.OrdinalIgnoreCase);
            }
            return true;
        });

        foreach (var f in items) FilteredFilaments.Add(f);
    }

    [RelayCommand]
    private void SaveFilament()
    {
        if (string.IsNullOrWhiteSpace(FormColorName))
        {
            _store.NotifyToast("Informe o nome da cor do filamento.", isError: true);
            return;
        }
        if (!ThemeService.TryNormalizeHex(FormColorHex, out var normHex))
        {
            _store.NotifyToast("Código HEX inválido. Use formato #RRGGBB.", isError: true);
            return;
        }

        var roll = EditingId != null
            ? _store.Filaments.FirstOrDefault(x => x.Id == EditingId) ?? new FilamentRollModel()
            : new FilamentRollModel();

        roll.Material = FormMaterial.Trim().ToUpperInvariant();
        roll.ColorName = FormColorName.Trim();
        roll.ColorHex = normHex;
        roll.Brand = FormBrand.Trim();
        roll.InitialGramsPerRoll = Math.Max(50, FormInitialGrams);
        roll.RemainingGrams = Math.Max(0, FormRemainingGrams);
        roll.RollsCount = Math.Max(0, FormRollsCount);
        roll.PricePerKg = Math.Max(0, FormPricePerKg);
        roll.DiameterMm = FormDiameterMm > 0 ? FormDiameterMm : 1.75;
        roll.AcquiredDate = FormAcquiredDate;
        roll.Notes = FormNotes.Trim();

        _store.SaveFilament(roll);
        ClearForm();
        Refresh();
    }

    [RelayCommand]
    private void LoadForEdit(FilamentRollModel? roll)
    {
        if (roll == null) return;
        EditingId = roll.Id;
        FormMaterial = roll.Material;
        FormColorName = roll.ColorName;
        FormColorHex = roll.ColorHex;
        FormBrand = roll.Brand;
        FormInitialGrams = roll.InitialGramsPerRoll;
        FormRemainingGrams = roll.RemainingGrams;
        FormRollsCount = roll.RollsCount;
        FormPricePerKg = roll.PricePerKg;
        FormDiameterMm = roll.DiameterMm;
        FormAcquiredDate = roll.AcquiredDate;
        FormNotes = roll.Notes;
    }

    [RelayCommand]
    private void ClearForm()
    {
        EditingId = null;
        FormMaterial = "PLA";
        FormColorName = string.Empty;
        FormColorHex = "#22C55E";
        FormBrand = string.Empty;
        FormInitialGrams = 1000;
        FormRemainingGrams = 1000;
        FormRollsCount = 1;
        FormPricePerKg = 110;
        FormDiameterMm = 1.75;
        FormAcquiredDate = DateTime.Today;
        FormNotes = string.Empty;
    }

    [RelayCommand]
    private void DeductConsumption(FilamentRollModel? roll)
    {
        if (roll == null) return;
        var amount = Math.Max(1, DeductGramsInput);
        roll.RemainingGrams = Math.Max(0, Math.Round(roll.RemainingGrams - amount, 1));
        if (roll.RemainingGrams == 0) roll.RollsCount = 0;
        else roll.RollsCount = Math.Max(1, (int)Math.Ceiling(roll.RemainingGrams / Math.Max(100, roll.InitialGramsPerRoll)));

        _store.SaveFilament(roll);
        Refresh();
    }

    [RelayCommand]
    private void DeleteRoll(FilamentRollModel? roll)
    {
        if (roll == null) return;
        var res = MessageBox.Show($"Excluir '{roll.Material} {roll.ColorName}' do estoque?",
            "Confirmar exclusão", MessageBoxButton.YesNo, MessageBoxImage.Question);
        if (res != MessageBoxResult.Yes) return;
        _store.DeleteFilament(roll);
        Refresh();
    }

    [RelayCommand]
    private void UpdateColorSwapAssistant()
    {
        SwapSuggestions.Clear();
        if (!ThemeService.TryNormalizeHex(DesiredSwapHex, out var normTarget))
            return;

        var targetColor = ThemeService.ParseColor(normTarget);
        var selectedPrinter = _store.Printers.FirstOrDefault(p => p.Id == DesiredSwapPrinterId);

        var candidates = _store.Filaments
            .Where(f => f.RemainingGrams > 0 && f.RollsCount > 0)
            .Where(f => DesiredSwapMaterial == "Qualquer" || f.Material.Equals(DesiredSwapMaterial, StringComparison.OrdinalIgnoreCase))
            .Select(f =>
            {
                var c = ThemeService.ParseColor(f.ColorHex);
                double dist = Math.Sqrt(Math.Pow(c.R - targetColor.R, 2) + Math.Pow(c.G - targetColor.G, 2) + Math.Pow(c.B - targetColor.B, 2));
                double maxDist = 441.67; // sqrt(255^2 * 3)
                double similarity = Math.Round((1.0 - Math.Min(1.0, dist / maxDist)) * 100.0, 0);

                string note = "Pronto no estoque";
                if (selectedPrinter != null && selectedPrinter.AmsSlots.Count > 0)
                {
                    var freeSlot = selectedPrinter.AmsSlots.FirstOrDefault(s => !s.IsAvailable);
                    var sameMatSlot = selectedPrinter.AmsSlots.FirstOrDefault(s => s.Material.Equals(f.Material, StringComparison.OrdinalIgnoreCase));
                    note = freeSlot != null
                        ? $"Slot AMS {freeSlot.SlotIndex} livre em {selectedPrinter.Name}"
                        : (sameMatSlot != null ? $"Compatível com slot {sameMatSlot.SlotIndex} ({sameMatSlot.Material})" : $"Substituir um dos 4 slots de {selectedPrinter.Name}");
                }

                return new ColorMatchSuggestion
                {
                    Roll = f,
                    ColorDistance = dist,
                    SimilarityPercent = similarity,
                    CompatibilityNote = note
                };
            })
            .OrderBy(x => x.ColorDistance)
            .Take(6);

        foreach (var c in candidates) SwapSuggestions.Add(c);
    }
}
