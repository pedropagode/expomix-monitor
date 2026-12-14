using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using BambuMonitor.Data.Repositories;
using BambuMonitor.Models;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Application = System.Windows.Application;

namespace BambuMonitor.Services;

public sealed partial class ThemeService
{
    private readonly SettingsRepository _settingsRepo;

    public event Action<ThemePalette>? ThemeChanged;

    /// <summary>Disparado depois de qualquer troca de paleta (usado para sincronizar gráficos e controles).</summary>
    public static event Action<ThemePalette>? PaletteApplied;

    public ThemeService(SettingsRepository settingsRepo)
    {
        _settingsRepo = settingsRepo;
    }

    public static ThemePalette GetPresetPalette(ThemePreset preset) => preset switch
    {
        ThemePreset.DarkPremium => new ThemePalette
        {
            Name = "Escuro Premium",
            Primary = "#22C55E",
            Secondary = "#3B82F6",
            Background = "#0B0F14",
            Surface = "#131922",
            SurfaceElevated = "#1A222E",
            Border = "#253041",
            TextPrimary = "#F1F5F9",
            TextMuted = "#94A3B8",
            StatusOnline = "#22C55E",
            StatusIdle = "#3B82F6",
            StatusPaused = "#F59E0B",
            StatusError = "#EF4444",
            StatusOffline = "#64748B",
            ChartPrimary = "#22C55E",
            ChartSecondary = "#38BDF8",
            ButtonBg = "#1E293B",
            SelectionBg = "#1D4ED8"
        },
        ThemePreset.OledBlack => new ThemePalette
        {
            Name = "Preto OLED",
            Primary = "#10B981",
            Secondary = "#60A5FA",
            Background = "#000000",
            Surface = "#090B0E",
            SurfaceElevated = "#12151B",
            Border = "#1F242D",
            TextPrimary = "#F8FAFC",
            TextMuted = "#8A94A6",
            StatusOnline = "#10B981",
            StatusIdle = "#60A5FA",
            StatusPaused = "#F59E0B",
            StatusError = "#F43F5E",
            StatusOffline = "#525866",
            ChartPrimary = "#10B981",
            ChartSecondary = "#60A5FA",
            ButtonBg = "#141820",
            SelectionBg = "#059669"
        },
        ThemePreset.Light => new ThemePalette
        {
            Name = "Claro",
            Primary = "#16A34A",
            Secondary = "#2563EB",
            Background = "#F4F6F9",
            Surface = "#FFFFFF",
            SurfaceElevated = "#EEF2F6",
            Border = "#D8E0EA",
            TextPrimary = "#0F172A",
            TextMuted = "#475569",
            StatusOnline = "#16A34A",
            StatusIdle = "#2563EB",
            StatusPaused = "#D97706",
            StatusError = "#DC2626",
            StatusOffline = "#64748B",
            ChartPrimary = "#16A34A",
            ChartSecondary = "#2563EB",
            ButtonBg = "#E2E8F0",
            SelectionBg = "#2563EB"
        },
        ThemePreset.Graphite => new ThemePalette
        {
            Name = "Grafite",
            Primary = "#38BDF8",
            Secondary = "#818CF8",
            Background = "#141619",
            Surface = "#1C1F24",
            SurfaceElevated = "#252930",
            Border = "#323842",
            TextPrimary = "#ECEFF4",
            TextMuted = "#9CA3AF",
            StatusOnline = "#34D399",
            StatusIdle = "#38BDF8",
            StatusPaused = "#FBBF24",
            StatusError = "#F87171",
            StatusOffline = "#6B7280",
            ChartPrimary = "#38BDF8",
            ChartSecondary = "#818CF8",
            ButtonBg = "#2A2F38",
            SelectionBg = "#0284C7"
        },
        ThemePreset.IndustrialGreen => new ThemePalette
        {
            Name = "Verde Industrial",
            Primary = "#78D69B",
            Secondary = "#34D399",
            Background = "#0E1410",
            Surface = "#16201A",
            SurfaceElevated = "#1E2B23",
            Border = "#2E4235",
            TextPrimary = "#E8F0EA",
            TextMuted = "#95A89B",
            StatusOnline = "#4ADE80",
            StatusIdle = "#38BDF8",
            StatusPaused = "#F59E0B",
            StatusError = "#EF4444",
            StatusOffline = "#64748B",
            ChartPrimary = "#78D69B",
            ChartSecondary = "#38BDF8",
            ButtonBg = "#24352B",
            SelectionBg = "#15803D"
        },
        ThemePreset.MidnightBlue => new ThemePalette
        {
            Name = "Azul Noturno",
            Primary = "#3B82F6",
            Secondary = "#06B6D4",
            Background = "#080E1E",
            Surface = "#0F172A",
            SurfaceElevated = "#17233D",
            Border = "#233554",
            TextPrimary = "#E2E8F0",
            TextMuted = "#8FA3C0",
            StatusOnline = "#22C55E",
            StatusIdle = "#38BDF8",
            StatusPaused = "#F59E0B",
            StatusError = "#F43F5E",
            StatusOffline = "#64748B",
            ChartPrimary = "#3B82F6",
            ChartSecondary = "#06B6D4",
            ButtonBg = "#1E293B",
            SelectionBg = "#2563EB"
        },
        ThemePreset.PurpleNeon => new ThemePalette
        {
            Name = "Roxo Neon",
            Primary = "#A855F7",
            Secondary = "#EC4899",
            Background = "#0C0914",
            Surface = "#151024",
            SurfaceElevated = "#1E1733",
            Border = "#312554",
            TextPrimary = "#F3E8FF",
            TextMuted = "#A799C7",
            StatusOnline = "#22C55E",
            StatusIdle = "#38BDF8",
            StatusPaused = "#F59E0B",
            StatusError = "#FB7185",
            StatusOffline = "#71717A",
            ChartPrimary = "#A855F7",
            ChartSecondary = "#EC4899",
            ButtonBg = "#261D40",
            SelectionBg = "#7E22CE"
        },
        ThemePreset.Sakura => new ThemePalette
        {
            Name = "Sakura · Rosa & Ameixa", Primary = "#F472B6", Secondary = "#C084FC",
            Background = "#170D18", Surface = "#241526", SurfaceElevated = "#332037", Border = "#50334F",
            TextPrimary = "#FFF1F7", TextMuted = "#C7A8BC", StatusOnline = "#86EFAC", StatusIdle = "#93C5FD",
            StatusPaused = "#FCD34D", StatusError = "#FB7185", StatusOffline = "#8B7A89",
            ChartPrimary = "#F472B6", ChartSecondary = "#C084FC", ButtonBg = "#3A2440", SelectionBg = "#BE185D"
        },
        ThemePreset.Arctic => new ThemePalette
        {
            Name = "Ártico · Gelo & Ciano", Primary = "#22D3EE", Secondary = "#818CF8",
            Background = "#07131D", Surface = "#0D202D", SurfaceElevated = "#153143", Border = "#24495B",
            TextPrimary = "#E8FAFF", TextMuted = "#9ABBC9", StatusOnline = "#4ADE80", StatusIdle = "#38BDF8",
            StatusPaused = "#FBBF24", StatusError = "#FB7185", StatusOffline = "#647C89",
            ChartPrimary = "#22D3EE", ChartSecondary = "#818CF8", ButtonBg = "#19394B", SelectionBg = "#0E7490"
        },
        ThemePreset.Copper => new ThemePalette
        {
            Name = "Cobre · Oficina", Primary = "#F59E0B", Secondary = "#FB7185",
            Background = "#17120D", Surface = "#241B14", SurfaceElevated = "#33271D", Border = "#59402B",
            TextPrimary = "#FFF7ED", TextMuted = "#C6AD91", StatusOnline = "#84CC16", StatusIdle = "#38BDF8",
            StatusPaused = "#FBBF24", StatusError = "#F87171", StatusOffline = "#817568",
            ChartPrimary = "#F59E0B", ChartSecondary = "#FB7185", ButtonBg = "#44301E", SelectionBg = "#B45309"
        },
        _ => GetPresetPalette(ThemePreset.DarkPremium)
    };

    public void ApplyPalette(ThemePalette palette)
    {
        var res = Application.Current?.Resources;
        if (res == null) return;

        SetBrush(res, "PrimaryBrush", palette.Primary);
        SetBrush(res, "SecondaryBrush", palette.Secondary);
        SetBrush(res, "BgBrush", palette.Background);
        SetBrush(res, "SurfaceBrush", palette.Surface);
        SetBrush(res, "SurfaceElevatedBrush", palette.SurfaceElevated);
        SetBrush(res, "BorderBrush", palette.Border);
        SetBrush(res, "TextPrimaryBrush", palette.TextPrimary);
        SetBrush(res, "TextMutedBrush", palette.TextMuted);
        SetBrush(res, "StatusOnlineBrush", palette.StatusOnline);
        SetBrush(res, "StatusIdleBrush", palette.StatusIdle);
        SetBrush(res, "StatusPausedBrush", palette.StatusPaused);
        SetBrush(res, "StatusErrorBrush", palette.StatusError);
        SetBrush(res, "StatusOfflineBrush", palette.StatusOffline);
        SetBrush(res, "ChartPrimaryBrush", palette.ChartPrimary);
        SetBrush(res, "ChartSecondaryBrush", palette.ChartSecondary);
        SetBrush(res, "ButtonBgBrush", palette.ButtonBg);
        SetBrush(res, "SelectionBgBrush", palette.SelectionBg);

        // Derived subtle tint brushes for cards & badges
        SetBrush(res, "PrimarySoftBrush", WithAlpha(palette.Primary, 0x24));
        SetBrush(res, "SecondarySoftBrush", WithAlpha(palette.Secondary, 0x24));
        SetBrush(res, "StatusOnlineSoftBrush", WithAlpha(palette.StatusOnline, 0x22));
        SetBrush(res, "StatusIdleSoftBrush", WithAlpha(palette.StatusIdle, 0x22));
        SetBrush(res, "StatusPausedSoftBrush", WithAlpha(palette.StatusPaused, 0x22));
        SetBrush(res, "StatusErrorSoftBrush", WithAlpha(palette.StatusError, 0x22));
        SetBrush(res, "StatusOfflineSoftBrush", WithAlpha(palette.StatusOffline, 0x22));

        SetBrush(res, "HoverOverlayBrush", WithAlpha(palette.TextPrimary, 0x16));

        ThemeChanged?.Invoke(palette);
        PaletteApplied?.Invoke(palette);
    }

    public static bool TryNormalizeHex(string? input, out string normalized)
    {
        normalized = string.Empty;
        if (string.IsNullOrWhiteSpace(input)) return false;
        var s = input.Trim();
        if (!s.StartsWith('#')) s = "#" + s;
        if (!HexRegex().IsMatch(s)) return false;
        normalized = s.ToUpperInvariant();
        return true;
    }

    public static Color ParseColor(string hex, string fallback = "#3B82F6")
    {
        try
        {
            return (Color)ColorConverter.ConvertFromString(hex);
        }
        catch
        {
            return (Color)ColorConverter.ConvertFromString(fallback);
        }
    }

    private static string WithAlpha(string hex, byte alpha)
    {
        var c = ParseColor(hex);
        return $"#{alpha:X2}{c.R:X2}{c.G:X2}{c.B:X2}";
    }

    private static void SetBrush(ResourceDictionary res, string key, string hex)
    {
        var color = ParseColor(hex);
        if (res[key] is SolidColorBrush existing && !existing.IsFrozen)
        {
            existing.Color = color;
        }
        else
        {
            res[key] = new SolidColorBrush(color);
        }
    }

    [GeneratedRegex("^#[0-9A-Fa-f]{6}$")]
    private static partial Regex HexRegex();
}
