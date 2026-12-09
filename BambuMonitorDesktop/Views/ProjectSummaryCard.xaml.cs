using System.Windows.Media;
using BambuMonitor.Services;
using Color = System.Windows.Media.Color;
using UserControl = System.Windows.Controls.UserControl;

namespace BambuMonitor.Views;

public partial class ProjectSummaryCard : UserControl
{
    public ProjectSummaryCard()
    {
        InitializeComponent();
        ApplyPalette(true);
    }

    /// <summary>Paleta fixa do cartão: clara (cliente/impressão) ou escura.</summary>
    public void ApplyPalette(bool light)
    {
        void Set(string key, string hex) => Resources[key] = new SolidColorBrush(ThemeService.ParseColor(hex));
        if (light)
        {
            Set("ExpBg", "#FFFFFF"); Set("ExpCard", "#F1F5F9"); Set("ExpText", "#0F172A");
            Set("ExpMuted", "#64748B"); Set("ExpTrack", "#E2E8F0"); Set("ExpAccent", "#16A34A");
        }
        else
        {
            Set("ExpBg", "#0B0F14"); Set("ExpCard", "#161D27"); Set("ExpText", "#F1F5F9");
            Set("ExpMuted", "#94A3B8"); Set("ExpTrack", "#253041"); Set("ExpAccent", "#22C55E");
        }
    }
}
