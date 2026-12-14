using System.Text.RegularExpressions;
using BambuMonitor.Models;

namespace BambuMonitor.Services;

public static class FilamentProfiles
{
    public static string Profile(string? name)
    {
        var text = (name ?? "").Trim().ToUpperInvariant();
        if (text.Contains("SUPPORT") && (text.Contains("PA/PET") || text.Contains("PA PET"))) return "Support For PA/PET";
        if (text.Contains("SUPPORT")) return "Support For PLA";
        if (Regex.IsMatch(text, @"\bPAHT[- ]?CF\b")) return "PAHT-CF";
        if (Regex.IsMatch(text, @"\bPETG[- ]?CF\b")) return "PETG-CF";
        if (Regex.IsMatch(text, @"\bPLA[- ]?CF\b")) return "PLA-CF";
        if (Regex.IsMatch(text, @"\bPA[- ]?CF\b")) return "PA-CF";
        if (text.Contains("TPU")) return text.Contains("HF") ? "TPU 95A HF" : "TPU 95A";
        if (text.Contains("PETG")) return Regex.IsMatch(text, @"\bHF\b|HIGH FLUIDITY") ? "PETG HF" :
            text == "PETG" ? "PETG" : "PETG Basic";
        if (!text.Contains("PLA"))
            return Regex.Match(text, @"\b(ABS|ASA|PC)\b").Value;
        if (text.Contains("SILK")) return "PLA Silk";
        if (text.Contains("MARBLE") || text.Contains("STONE")) return "PLA Marble";
        if (text.Contains("METAL")) return "PLA Metal";
        if (text.Contains("SPARKLE") || text.Contains("GLITTER")) return "PLA Sparkle";
        if (text.Contains("TOUGH")) return "PLA Tough";
        if (text.Contains("MATTE") || text.Contains("VELVET")) return "PLA Matte";
        return text == "PLA" ? "PLA" : "PLA Basic";
    }

    public static string CatalogProfile(VooltProduct product) =>
        Profile($"{product.Material} {product.Line} {product.Name}");

    public static string Family(string? profile) => Profile(profile) switch
    {
        "PLA Basic" or "PLA Matte" or "PLA Silk" or "PLA Marble" or "PLA Metal" or "PLA Sparkle" or "PLA Tough" => "PLA",
        "PETG Basic" or "PETG HF" => "PETG",
        var other => other
    };

    public static string? Hex(string? raw)
    {
        var text = (raw ?? "").Trim().TrimStart('#');
        return Regex.IsMatch(text, @"^(?:[0-9A-Fa-f]{6}|[0-9A-Fa-f]{8})$")
            ? "#" + text[..6].ToUpperInvariant() : null;
    }

    public static bool Compatible(string? requested, string? offered)
    {
        var left = Profile(requested);
        var right = Profile(offered);
        return left.Length > 0 && right.Length > 0 &&
            (left == right || (Family(left) == Family(right) && (left is "PLA" or "PETG" || right is "PLA" or "PETG")));
    }

    public static VooltProduct? Closest(IEnumerable<VooltProduct> catalog, string profile, string? hex)
    {
        if (Hex(hex) is not { } color) return null;
        var candidates = catalog.Where(p => Compatible(profile, CatalogProfile(p)) && Hex(p.Hex) != null);
        return candidates.MinBy(p => ColorDistance(color, p.Hex!));
    }

    private static int ColorDistance(string x, string y)
    {
        int R(string s, int i) => Convert.ToInt32(s.Substring(i, 2), 16);
        int Sq(int x) => x * x;
        return Sq(R(x, 1) - R(y, 1)) + Sq(R(x, 3) - R(y, 3)) + Sq(R(x, 5) - R(y, 5));
    }
}