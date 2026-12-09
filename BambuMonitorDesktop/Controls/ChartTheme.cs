using System.Reflection;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using BambuMonitor.Services;
using LiveChartsCore.SkiaSharpView.Painting;
using SkiaSharp;
using Application = System.Windows.Application;
using Control = System.Windows.Controls.Control;
using Color = System.Windows.Media.Color;

namespace BambuMonitor.Controls;

/// <summary>
/// Sincroniza gráficos LiveCharts com o tema ativo: fundo (antes ficava branco fixo),
/// cor da legenda e do tooltip. Uso: fx:ChartTheme.Sync="True" no gráfico.
/// As propriedades de legenda/tooltip são aplicadas por reflexão para tolerar
/// diferenças de versão da biblioteca sem quebrar a compilação.
/// </summary>
public static class ChartTheme
{
    public static readonly DependencyProperty SyncProperty =
        DependencyProperty.RegisterAttached("Sync", typeof(bool), typeof(ChartTheme),
            new PropertyMetadata(false, OnSyncChanged));

    public static bool GetSync(DependencyObject d) => (bool)d.GetValue(SyncProperty);
    public static void SetSync(DependencyObject d, bool v) => d.SetValue(SyncProperty, v);

    private static readonly List<WeakReference<FrameworkElement>> Charts = [];

    static ChartTheme()
    {
        ThemeService.PaletteApplied += _ =>
        {
            Application.Current?.Dispatcher.BeginInvoke(ApplyAll);
        };
    }

    private static void OnSyncChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe || e.NewValue is not true) return;
        lock (Charts) Charts.Add(new WeakReference<FrameworkElement>(fe));
        Apply(fe);
        fe.Loaded += (_, _) => Apply(fe);
    }

    private static void ApplyAll()
    {
        List<FrameworkElement> live = [];
        lock (Charts)
        {
            Charts.RemoveAll(w => !w.TryGetTarget(out _));
            foreach (var w in Charts)
                if (w.TryGetTarget(out var t)) live.Add(t);
        }
        foreach (var fe in live) Apply(fe);
    }

    private static Color Res(string key, Color fallback) =>
        Application.Current?.Resources[key] is SolidColorBrush b ? b.Color : fallback;

    private static SKColor Sk(Color c) => new(c.R, c.G, c.B, c.A);

    public static void Apply(FrameworkElement fe)
    {
        try
        {
            var surface = Res("SurfaceBrush", Colors.Black);
            var elevated = Res("SurfaceElevatedBrush", Colors.DimGray);
            var text = Res("TextPrimaryBrush", Colors.White);

            if (fe is Control c)
            {
                var bg = new SolidColorBrush(surface);
                bg.Freeze();
                c.Background = bg;
            }

            TrySet(fe, "LegendTextPaint", new SolidColorPaint(Sk(text)));
            TrySet(fe, "TooltipTextPaint", new SolidColorPaint(Sk(text)));
            TrySet(fe, "TooltipBackgroundPaint", new SolidColorPaint(Sk(elevated)));
            TrySet(fe, "LegendBackgroundPaint", new SolidColorPaint(SKColors.Transparent));
        }
        catch
        {
            // O tema do gráfico nunca deve derrubar a interface.
        }
    }

    private static void TrySet(object target, string property, object value)
    {
        try
        {
            var p = target.GetType().GetProperty(property, BindingFlags.Public | BindingFlags.Instance);
            if (p is { CanWrite: true } && p.PropertyType.IsInstanceOfType(value))
                p.SetValue(target, value);
        }
        catch
        {
            // propriedade inexistente nesta versão: ignora
        }
    }
}
