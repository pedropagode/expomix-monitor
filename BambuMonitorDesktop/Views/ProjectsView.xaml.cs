using System.IO;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using BambuMonitor.Models;
using BambuMonitor.ViewModels;
using Microsoft.Win32;
using SaveFileDialog = Microsoft.Win32.SaveFileDialog;
using UserControl = System.Windows.Controls.UserControl;

namespace BambuMonitor.Views;

public partial class ProjectsView : UserControl
{
    private void Ready_SourceUpdated(object sender, System.Windows.Data.DataTransferEventArgs e)
    {
        if (sender is System.Windows.FrameworkElement { DataContext: BambuMonitor.Models.ProjectLot lot } &&
            DataContext is BambuMonitor.ViewModels.ProjectsViewModel vm)
            App.Accounts?.Audit($"Editou '{lot.Name}' em '{vm.SelectedProject?.Name}' para {lot.Ready} peças prontas.");
    }

    public ProjectsView()
    {
        InitializeComponent();
        DataContextChanged += (_, _) => SyncPreviewTheme();
        Loaded += (_, _) => SyncPreviewTheme();
    }

    private ProjectsViewModel? Vm => DataContext as ProjectsViewModel;

    private void SyncPreviewTheme()
    {
        if (Vm?.SelectedProject != null)
            Preview.ApplyPalette(Vm.SelectedProject.ExportLightTheme);
        if (Vm != null)
        {
            Vm.PropertyChanged -= OnVmChanged;
            Vm.PropertyChanged += OnVmChanged;
        }
    }

    private void OnVmChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(ProjectsViewModel.Summary) && Vm?.SelectedProject != null)
            Preview.ApplyPalette(Vm.SelectedProject.ExportLightTheme);
    }

    /// <summary>Renderiza o resumo numa instância própria (largura fixa) em alta resolução.</summary>
    private BitmapSource? RenderCard()
    {
        var summary = Vm?.Summary;
        if (summary == null) return null;

        var card = new ProjectSummaryCard { DataContext = summary };
        card.ApplyPalette(summary.LightTheme);

        card.Measure(new System.Windows.Size(card.Width, double.PositiveInfinity));
        card.Arrange(new Rect(0, 0, card.Width, card.DesiredSize.Height));
        card.UpdateLayout();

        const double scale = 2.5; // ~1900 px de largura
        int pw = (int)Math.Ceiling(card.Width * scale);
        int ph = (int)Math.Ceiling(card.DesiredSize.Height * scale);
        var bmp = new RenderTargetBitmap(pw, ph, 96 * scale, 96 * scale, PixelFormats.Pbgra32);
        bmp.Render(card);
        bmp.Freeze();
        return bmp;
    }

    private void ExportPng_Click(object sender, RoutedEventArgs e)
    {
        var bmp = RenderCard();
        if (bmp == null) return;

        var safeName = string.Concat((Vm!.SelectedProject!.Name).Select(c => Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var dlg = new SaveFileDialog
        {
            Filter = "Imagem PNG (*.png)|*.png",
            FileName = $"Resumo - {safeName}.png"
        };
        if (dlg.ShowDialog() != true) return;

        try
        {
            var encoder = new PngBitmapEncoder();
            encoder.Frames.Add(BitmapFrame.Create(bmp));
            using var fs = File.Create(dlg.FileName);
            encoder.Save(fs);
            Vm.Notify($"Resumo exportado: {Path.GetFileName(dlg.FileName)}");
        }
        catch (Exception ex)
        {
            Vm.Notify($"Falha ao exportar PNG: {ex.Message}", true);
        }
    }

    private void CopyImage_Click(object sender, RoutedEventArgs e)
    {
        var bmp = RenderCard();
        if (bmp == null) return;
        try
        {
            System.Windows.Clipboard.SetImage(bmp);
            Vm?.Notify("Imagem copiada para a área de transferência.");
        }
        catch (Exception ex)
        {
            Vm?.Notify($"Não foi possível copiar: {ex.Message}", true);
        }
    }
}
