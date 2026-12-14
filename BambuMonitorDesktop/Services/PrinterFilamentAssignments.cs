using BambuMonitor.Data.Repositories;
using BambuMonitor.Models;

namespace BambuMonitor.Services;

public sealed record SlotProduct(int Slot, VooltProduct Primary, VooltProduct? Secondary, string? ReportedHex, string ReportedMaterial, string? GcodeHex = null);

public sealed class PrinterFilamentAssignments(JsonStoreRepository json)
{
    private const string Key = "printer-filaments-v1";

    public void ReloadFromDatabase() => _assignments = null;

    public List<VooltProduct> Products() => json.Load("voolt-catalog", VooltCatalog.Initial);

    private Dictionary<string, List<SlotProduct>> Load() =>
        json.Load<Dictionary<string, List<SlotProduct>>>(Key, () => []);

    private Dictionary<string, List<SlotProduct>>? _assignments;
    private Dictionary<string, List<SlotProduct>> Assignments => _assignments ??= Load();

    public SlotProduct? Get(PrinterModel printer, int slot) =>
        Assignments.GetValueOrDefault(printer.Id)?.FirstOrDefault(x => x.Slot == slot);

    public void Set(PrinterModel printer, int slot, VooltProduct? primary, VooltProduct? secondary, string? gcodeHex = null)
    {
        if (App.Accounts?.IsAdmin != true) throw new InvalidOperationException("Apenas Admin pode ajustar filamentos da impressora.");
        var original = printer.AmsSlots.FirstOrDefault(s => s.SlotIndex == slot);
        if (original == null) throw new InvalidOperationException("A impressora ainda não informou este slot.");
        if (primary != null && secondary != null && primary.Material != secondary.Material)
            throw new ArgumentException("As cores do mesmo rolo devem ter o mesmo material.");
        var next = (Assignments.GetValueOrDefault(printer.Id) ?? []).Where(x => x.Slot != slot).ToList();
        if (primary != null) next.Add(new(slot, primary, secondary, original.ReportedColorHex, original.Material, gcodeHex));
        var updated = new Dictionary<string, List<SlotProduct>>(Assignments) { [printer.Id] = next };
        using var change = ChangeJournal.Begin(primary == null ? "Restaurar filamento original" : "Ajustar filamento usado");
        json.Save(Key, updated, strict: true);
        _assignments = updated;
        App.Accounts.Audit(primary == null
            ? $"Restaurou a identificação original de {printer.Name}, slot {slot}."
            : $"Identificou {printer.Name}, slot {slot}, como {primary.Name}.");
    }

    public List<FilamentSlotIdentity> Snapshot(PrinterModel printer) => printer.AmsSlots
        .Where(slot => slot.IsAvailable)
        .Select(slot =>
        {
            var custom = Get(printer, slot.SlotIndex);
            var rawHex = slot.ReportedColorHex;
            // An AMS replacement with different reported properties invalidates the old local label.
            if (custom != null && (custom.ReportedHex != rawHex || custom.ReportedMaterial != slot.Material))
                custom = null;
            return new FilamentSlotIdentity(slot.SlotIndex, slot.Material, rawHex,
                custom == null ? null : FilamentProfiles.CatalogProfile(custom.Primary),
                custom?.Primary.Sku, custom?.Primary.Name, custom?.Primary.Hex, custom?.Secondary?.Hex, slot.IsActive, custom?.GcodeHex);
        }).ToList();
}