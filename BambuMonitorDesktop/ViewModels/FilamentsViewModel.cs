using System.Collections.ObjectModel;
using System.Net.Http;
using System.Windows;
using CommunityToolkit.Mvvm.ComponentModel;
using CommunityToolkit.Mvvm.Input;
using BambuMonitor.Models;
using BambuMonitor.Data.Repositories;
using BambuMonitor.Services;
using MessageBox = System.Windows.MessageBox;

namespace BambuMonitor.ViewModels;

public partial class FilamentsViewModel : ObservableObject
{
    private readonly AppWorkspaceStore _store;
    private readonly JsonStoreRepository _json;
    private readonly FilamentAccountingService _accounting;
    private List<VooltProduct> _catalog;
    [ObservableProperty] private string catalogQuery = "";
    [ObservableProperty] private string catalogMaterial = "Todos";
    [ObservableProperty] private string catalogStatus = "";
    [ObservableProperty] private VooltProduct? selectedCatalogProduct;
    [ObservableProperty] private string formSku = "";
    [ObservableProperty] private string formLine = "";
    [ObservableProperty] private int replenishRolls = 1;
    public string[] CatalogMaterials { get; } = ["Todos", "PLA", "PETG"];
    public ObservableCollection<VooltProduct> CatalogProducts { get; } = [];

    partial void OnCatalogQueryChanged(string value) => FilterCatalog();
    partial void OnCatalogMaterialChanged(string value) => FilterCatalog();

    private void FilterCatalog()
    {
        var query = CatalogQuery.Trim();
        CatalogProducts.Clear();
        foreach (var product in _catalog.Where(p => (CatalogMaterial == "Todos" || p.Material == CatalogMaterial) &&
            (p.Name.Contains(query, StringComparison.CurrentCultureIgnoreCase) ||
             p.Sku.Contains(query, StringComparison.OrdinalIgnoreCase))))
            CatalogProducts.Add(product);
    }

    [RelayCommand]
    private async Task SyncCatalogAsync()
    {
        if (App.Accounts?.AllowAdmin("sincronizar catálogo da Voolt3D") != true) return;
        CatalogStatus = "Consultando o catálogo da Voolt3D…";
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromMinutes(4));
            var (products, failed) = await VooltCatalog.FetchAsync(timeout.Token);
            if (products.Count == 0) throw new InvalidOperationException("A loja não retornou fichas válidas.");
            _catalog = failed == 0 ? products : products.Concat(_catalog).DistinctBy(p => p.Url)
                .OrderBy(p => p.Material).ThenBy(p => p.Color).ToList();
            _json.Save("voolt-catalog", _catalog);
            _accounting.RefreshCatalog();
            FilterCatalog();
            CatalogStatus = failed == 0 ? $"{_catalog.Count} itens sincronizados." :
                $"{products.Count} itens atualizados; {failed} fichas indisponíveis. O catálogo anterior foi preservado.";
            App.Accounts.Audit($"Atualizou o catálogo Voolt3D ({products.Count} itens).");
        }
        catch (Exception ex) when (ex is HttpRequestException or System.IO.IOException or InvalidOperationException or OperationCanceledException)
        {
            CatalogStatus = "Não foi possível sincronizar agora. O catálogo salvo continua disponível.";
        }
    }

    [RelayCommand]
    private void UseCatalogProduct()
    {
        if (SelectedCatalogProduct is not { } item || App.Accounts?.AllowAdmin("editar estoque") != true) return;
        var existing = string.IsNullOrEmpty(item.Sku) ? null : _store.Filaments.FirstOrDefault(f => f.CatalogSku == item.Sku);
        if (existing != null) { LoadForEdit(existing); return; }
        var editing = EditingId != null;
        FormSku = item.Sku;
        FormLine = item.Line;
        FormMaterial = item.Material;
        FormColorName = item.Color;
        FormBrand = "Voolt3D";
        if (item.Hex != null) FormColorHex = item.Hex;
        else if (!editing) FormColorHex = "";
        FormInitialGrams = item.Grams;
        if (!editing) FormRemainingGrams = item.Grams * FormRollsCount;
        if (item.Hex == null) CatalogStatus = "Informe a cor visual deste produto. A loja não fornece um código HEX oficial.";
    }

    [RelayCommand]
    private void Replenish(FilamentRollModel? roll)
    {
        if (roll == null || App.Accounts?.AllowAdmin("repor estoque") != true) return;
        if (ReplenishRolls is < 1 or > 1000)
        {
            _store.NotifyToast("Informe de 1 a 1.000 rolos para repor.", isError: true);
            return;
        }
        using var change = ChangeJournal.Begin($"Repor {ReplenishRolls} rolo(s) de {roll.ColorName}");
        roll.RemainingGrams += roll.InitialGramsPerRoll * ReplenishRolls;
        roll.RollsCount += ReplenishRolls;
        _store.SaveFilament(roll);
        Refresh();
    }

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
    [ObservableProperty] private double formPricePerKg;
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

    public FilamentsViewModel(AppWorkspaceStore store, JsonStoreRepository json, FilamentAccountingService accounting)
    {
        _store = store;
        _json = json;
        _accounting = accounting;
        _store.FilamentStockChanged += Refresh;
        _catalog = json.Load("voolt-catalog", VooltCatalog.Initial);
        CatalogStatus = $"{_catalog.Count} itens · cores de referência";
        FilterCatalog();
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
                    || f.ColorHex.Contains(SearchQuery, StringComparison.OrdinalIgnoreCase)
                    || f.CatalogSku.Contains(SearchQuery, StringComparison.OrdinalIgnoreCase)
                    || f.CatalogLine.Contains(SearchQuery, StringComparison.OrdinalIgnoreCase);
            }
            return true;
        });

        foreach (var f in items) FilteredFilaments.Add(f);
    }

    [RelayCommand]
    private void SaveFilament()
    {
        if (App.Accounts?.AllowAdmin("salvar filamento") != true) return;
        if (!double.IsFinite(FormInitialGrams) || !double.IsFinite(FormRemainingGrams) ||
            !double.IsFinite(FormPricePerKg) || FormInitialGrams <= 0 || FormRemainingGrams < 0 || FormRollsCount < 0 ||
            FormRemainingGrams > FormInitialGrams * FormRollsCount)
        {
            _store.NotifyToast("Confira o peso por rolo, a quantidade e o peso restante total.", isError: true);
            return;
        }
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

        roll.CatalogSku = FormSku;
        roll.CatalogLine = FormLine;
        roll.Material = FormMaterial.Trim().ToUpperInvariant();
        roll.ColorName = FormColorName.Trim();
        roll.ColorHex = normHex;
        roll.Brand = FormBrand.Trim();
        roll.InitialGramsPerRoll = Math.Max(50, FormInitialGrams);
        roll.RemainingGrams = Math.Max(0, FormRemainingGrams);
        roll.RollsCount = Math.Max(0, FormRollsCount);
        roll.PricePerKg = Math.Max(0, FormPricePerKg);
        roll.DiameterMm = double.IsFinite(FormDiameterMm) && FormDiameterMm > 0 ? FormDiameterMm : 1.75;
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
        FormSku = roll.CatalogSku;
        FormLine = roll.CatalogLine;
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
        FormSku = string.Empty;
        FormLine = string.Empty;
        FormMaterial = "PLA";
        FormColorName = string.Empty;
        FormColorHex = "#22C55E";
        FormBrand = string.Empty;
        FormInitialGrams = 1000;
        FormRemainingGrams = 1000;
        FormRollsCount = 1;
        FormPricePerKg = 0;
        FormDiameterMm = 1.75;
        FormAcquiredDate = DateTime.Today;
        FormNotes = string.Empty;
    }

    [RelayCommand]
    private void DeductConsumption(FilamentRollModel? roll)
    {
        if (roll == null) return;
        if (App.Accounts?.AllowAdmin("dar baixa no estoque") != true) return;
        if (!double.IsFinite(DeductGramsInput) || DeductGramsInput <= 0 || DeductGramsInput > roll.RemainingGrams)
        {
            _store.NotifyToast("Informe um peso positivo dentro do saldo disponível.", isError: true);
            return;
        }
        using var change = ChangeJournal.Begin($"Dar baixa de {DeductGramsInput:0.##} g de {roll.ColorName}");
        var amount = DeductGramsInput;
        roll.RemainingGrams = Math.Max(0, Math.Round(roll.RemainingGrams - amount, 1));
        if (roll.RemainingGrams == 0) roll.RollsCount = 0;


        _store.SaveFilament(roll);
        Refresh();
    }

    [RelayCommand]
    private void DeleteRoll(FilamentRollModel? roll)
    {
        if (roll == null) return;
        if (App.Accounts?.AllowAdmin("excluir filamento") != true) return;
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
