using System.Collections;
using System.Windows;
using System.Windows.Media;
using BambuMonitor.Models;
using BambuMonitor.Services;
using Brush = System.Windows.Media.Brush;
using FrameworkElement = System.Windows.FrameworkElement;

namespace BambuMonitor.Controls;

/// <summary>Barra empilhada desenhada via OnRender (sem LiveCharts), segura para exportar como PNG.</summary>
public sealed class SegmentBar : FrameworkElement
{
    public static readonly DependencyProperty SegmentsProperty =
        DependencyProperty.Register(nameof(Segments), typeof(IEnumerable), typeof(SegmentBar),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public static readonly DependencyProperty TrackBrushProperty =
        DependencyProperty.Register(nameof(TrackBrush), typeof(Brush), typeof(SegmentBar),
            new FrameworkPropertyMetadata(null, FrameworkPropertyMetadataOptions.AffectsRender));

    public IEnumerable? Segments
    {
        get => (IEnumerable?)GetValue(SegmentsProperty);
        set => SetValue(SegmentsProperty, value);
    }

    public Brush? TrackBrush
    {
        get => (Brush?)GetValue(TrackBrushProperty);
        set => SetValue(TrackBrushProperty, value);
    }

    protected override void OnRender(DrawingContext dc)
    {
        double w = ActualWidth, h = ActualHeight;
        if (w <= 0 || h <= 0) return;

        dc.PushClip(new RectangleGeometry(new Rect(0, 0, w, h), h / 2, h / 2));
        dc.DrawRectangle(TrackBrush ?? System.Windows.Media.Brushes.Gray, null, new Rect(0, 0, w, h));

        var list = Segments?.OfType<ProjectCostSegment>().Where(s => s.Value > 0).ToList() ?? [];
        double total = list.Sum(s => s.Value);
        if (total > 0)
        {
            double x = 0;
            foreach (var s in list)
            {
                double sw = w * s.Value / total;
                var brush = new SolidColorBrush(ThemeService.ParseColor(s.Hex));
                dc.DrawRectangle(brush, null, new Rect(x, 0, Math.Max(0, sw - 2), h));
                x += sw;
            }
        }
        dc.Pop();
    }
}
