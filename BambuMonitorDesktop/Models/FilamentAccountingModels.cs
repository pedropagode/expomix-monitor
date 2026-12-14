namespace BambuMonitor.Models;

public sealed record FilamentUsage(int Tool, string Profile, string? Hex, double Grams, bool Estimated);

public sealed record FilamentSlotIdentity(int Slot, string Material, string? OriginalHex, string? Profile,
    string? ProductSku, string? ProductName, string? PrimaryHex, string? SecondaryHex, bool Active, string? GcodeHex = null);

public sealed record FilamentCharge(int Tool, string Description, string Profile, string? Hex, double Grams,
    double? PricePerKg, double? Cost, double StockDeductedGrams, string MatchSource, bool Estimated);