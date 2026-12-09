using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Effects;
using System.Windows.Media.Imaging;
using System.Windows.Shapes;
using BambuMonitor.Services;
using Brushes = System.Windows.Media.Brushes;
using Color = System.Windows.Media.Color;
using Cursors = System.Windows.Input.Cursors;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using Image = System.Windows.Controls.Image;
using Point = System.Windows.Point;
using UserControl = System.Windows.Controls.UserControl;

namespace BambuMonitor.Controls;

/// <summary>
/// Roda de cores (matiz + saturação) com barra de brilho.
/// A cor é escolhida clicando/arrastando; o código HEX é apenas exibido (somente leitura).
/// </summary>
public sealed class ColorWheelPicker : UserControl
{
    private const int WheelSize = 200;
    private const double Radius = WheelSize / 2.0;
    private const double ThumbWidth = 8;

    private static ImageSource? _wheelImage;

    private static readonly string[] PresetSwatches =
    [
        "#22C55E", "#10B981", "#78D69B", "#3B82F6", "#38BDF8", "#818CF8", "#A855F7", "#EC4899",
        "#F59E0B", "#EF4444", "#0B0F14", "#131922", "#1E293B", "#334155", "#E2E8F0", "#FFFFFF"
    ];

    public static readonly DependencyProperty SelectedHexProperty =
        DependencyProperty.Register(
            nameof(SelectedHex),
            typeof(string),
            typeof(ColorWheelPicker),
            new FrameworkPropertyMetadata("#22C55E", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSelectedHexChanged));

    public string SelectedHex
    {
        get => (string)GetValue(SelectedHexProperty);
        set => SetValue(SelectedHexProperty, value);
    }

    private double _h;          // 0..360
    private double _s = 0.8;    // 0..1
    private double _v = 0.8;    // 0..1
    private bool _internal;
    private bool _dragWheel;
    private bool _dragBright;

    private readonly Canvas _wheelCanvas;
    private readonly Ellipse _dim;
    private readonly Ellipse _wheelMarker;
    private readonly Canvas _brightCanvas;
    private readonly Border _brightThumb;
    private readonly GradientStop _brightEnd;
    private readonly Border _preview;
    private readonly TextBlock _hexLabel;

    public ColorWheelPicker()
    {
        // ---------- Roda ----------
        var wheelImage = new Image
        {
            Source = GetWheelImage(),
            Width = WheelSize,
            Height = WheelSize,
            IsHitTestVisible = false
        };
        RenderOptions.SetBitmapScalingMode(wheelImage, BitmapScalingMode.HighQuality);

        _dim = new Ellipse { Width = WheelSize, Height = WheelSize, Fill = Brushes.Black, Opacity = 0, IsHitTestVisible = false };

        _wheelMarker = new Ellipse
        {
            Width = 16,
            Height = 16,
            Stroke = Brushes.White,
            StrokeThickness = 2.5,
            Fill = Brushes.Transparent,
            IsHitTestVisible = false,
            Effect = new DropShadowEffect { BlurRadius = 4, ShadowDepth = 0, Color = Colors.Black, Opacity = 0.8 }
        };

        _wheelCanvas = new Canvas { Width = WheelSize, Height = WheelSize, Background = Brushes.Transparent, Cursor = Cursors.Cross };
        _wheelCanvas.Children.Add(_wheelMarker);
        _wheelCanvas.MouseLeftButtonDown += (_, e) => { _dragWheel = true; _wheelCanvas.CaptureMouse(); HandleWheel(e.GetPosition(_wheelCanvas)); };
        _wheelCanvas.MouseMove += (_, e) => { if (_dragWheel) HandleWheel(e.GetPosition(_wheelCanvas)); };
        _wheelCanvas.MouseLeftButtonUp += (_, _) => { _dragWheel = false; _wheelCanvas.ReleaseMouseCapture(); };

        var wheelGrid = new Grid { Width = WheelSize, Height = WheelSize };
        wheelGrid.Children.Add(wheelImage);
        wheelGrid.Children.Add(_dim);
        wheelGrid.Children.Add(_wheelCanvas);

        // ---------- Barra de brilho ----------
        _brightEnd = new GradientStop(Colors.White, 1);
        var brightBrush = new LinearGradientBrush { StartPoint = new Point(0, 0), EndPoint = new Point(1, 0) };
        brightBrush.GradientStops.Add(new GradientStop(Colors.Black, 0));
        brightBrush.GradientStops.Add(_brightEnd);

        var brightTrack = new Border { Height = 16, CornerRadius = new CornerRadius(8), Background = brightBrush };

        _brightThumb = new Border
        {
            Width = ThumbWidth,
            Height = 20,
            CornerRadius = new CornerRadius(3),
            Background = Brushes.White,
            BorderBrush = new SolidColorBrush(Color.FromRgb(0x11, 0x18, 0x27)),
            BorderThickness = new Thickness(1.5),
            IsHitTestVisible = false
        };
        Canvas.SetTop(_brightThumb, -2);

        _brightCanvas = new Canvas { Height = 16, Background = Brushes.Transparent, Cursor = Cursors.Hand };
        _brightCanvas.Children.Add(_brightThumb);
        _brightCanvas.MouseLeftButtonDown += (_, e) => { _dragBright = true; _brightCanvas.CaptureMouse(); HandleBright(e.GetPosition(_brightCanvas)); };
        _brightCanvas.MouseMove += (_, e) => { if (_dragBright) HandleBright(e.GetPosition(_brightCanvas)); };
        _brightCanvas.MouseLeftButtonUp += (_, _) => { _dragBright = false; _brightCanvas.ReleaseMouseCapture(); };

        var brightGrid = new Grid { Height = 16, Margin = new Thickness(0, 14, 0, 0) };
        brightGrid.Children.Add(brightTrack);
        brightGrid.Children.Add(_brightCanvas);

        // ---------- Prévia + código (somente leitura) ----------
        _preview = new Border
        {
            Width = 30,
            Height = 30,
            CornerRadius = new CornerRadius(7),
            BorderThickness = new Thickness(1)
        };
        _preview.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");

        _hexLabel = new TextBlock
        {
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12.5,
            VerticalAlignment = VerticalAlignment.Center,
            Margin = new Thickness(10, 0, 0, 0)
        };
        _hexLabel.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");

        var previewRow = new DockPanel { Margin = new Thickness(0, 12, 0, 0), LastChildFill = true };
        DockPanel.SetDock(_preview, Dock.Left);
        previewRow.Children.Add(_preview);
        previewRow.Children.Add(_hexLabel);

        // ---------- Cores rápidas ----------
        var swatches = new UniformGrid { Columns = 8, Margin = new Thickness(-2, 10, -2, 0) };
        foreach (var hex in PresetSwatches)
        {
            var sw = new Border
            {
                Height = 20,
                Margin = new Thickness(2),
                CornerRadius = new CornerRadius(5),
                BorderThickness = new Thickness(1),
                Background = new SolidColorBrush(ThemeService.ParseColor(hex)),
                Cursor = Cursors.Hand,
                Tag = hex
            };
            sw.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
            sw.MouseLeftButtonUp += Swatch_Click;
            swatches.Children.Add(sw);
        }

        // ---------- Container ----------
        var stack = new StackPanel { Width = WheelSize };
        stack.Children.Add(wheelGrid);
        stack.Children.Add(brightGrid);
        stack.Children.Add(previewRow);
        stack.Children.Add(swatches);

        var root = new Border
        {
            CornerRadius = new CornerRadius(10),
            BorderThickness = new Thickness(1),
            Padding = new Thickness(12),
            Child = stack
        };
        root.SetResourceReference(Border.BackgroundProperty, "SurfaceElevatedBrush");
        root.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");

        Content = root;
        HorizontalAlignment = HorizontalAlignment.Left;

        SyncFromHex(SelectedHex);
    }

    // ===================== Sincronização =====================

    private static void OnSelectedHexChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ColorWheelPicker p && !p._internal)
            p.SyncFromHex(e.NewValue as string);
    }

    private void SyncFromHex(string? hex)
    {
        if (!ThemeService.TryNormalizeHex(hex, out var norm)) return;

        // Mantém o matiz atual quando o valor externo é o que já estamos mostrando.
        if (!string.Equals(norm, CurrentHex(), StringComparison.OrdinalIgnoreCase))
        {
            var c = ThemeService.ParseColor(norm);
            RgbToHsv(c.R, c.G, c.B, out _h, out _s, out _v);
        }
        Refresh();
    }

    private string CurrentHex()
    {
        var c = HsvToRgb(_h, _s, _v);
        return $"#{c.R:X2}{c.G:X2}{c.B:X2}";
    }

    private void Commit()
    {
        Refresh();
        _internal = true;
        try { SelectedHex = CurrentHex(); }
        finally { _internal = false; }
    }

    private void Refresh()
    {
        var current = HsvToRgb(_h, _s, _v);
        _preview.Background = new SolidColorBrush(current);
        _hexLabel.Text = $"#{current.R:X2}{current.G:X2}{current.B:X2}";
        _brightEnd.Color = HsvToRgb(_h, _s, 1.0);
        _dim.Opacity = 1.0 - _v;

        var rad = _h * Math.PI / 180.0;
        var dist = _s * Radius;
        Canvas.SetLeft(_wheelMarker, Radius + dist * Math.Cos(rad) - _wheelMarker.Width / 2);
        Canvas.SetTop(_wheelMarker, Radius + dist * Math.Sin(rad) - _wheelMarker.Height / 2);

        Canvas.SetLeft(_brightThumb, _v * (WheelSize - ThumbWidth));
    }

    // ===================== Interação =====================

    private void HandleWheel(Point p)
    {
        var dx = p.X - Radius;
        var dy = p.Y - Radius;
        var dist = Math.Sqrt(dx * dx + dy * dy);
        var h = Math.Atan2(dy, dx) * 180.0 / Math.PI;
        if (h < 0) h += 360.0;

        _h = h;
        _s = Math.Min(dist / Radius, 1.0);
        Commit();
    }

    private void HandleBright(Point p)
    {
        _v = Math.Clamp(p.X / WheelSize, 0.0, 1.0);
        Commit();
    }

    private void Swatch_Click(object sender, MouseButtonEventArgs e)
    {
        if (sender is FrameworkElement { Tag: string hex } && ThemeService.TryNormalizeHex(hex, out var norm))
        {
            var c = ThemeService.ParseColor(norm);
            RgbToHsv(c.R, c.G, c.B, out _h, out _s, out _v);
            Commit();
        }
    }

    // ===================== Imagem da roda =====================

    private static ImageSource GetWheelImage()
    {
        if (_wheelImage != null) return _wheelImage;

        var wb = new WriteableBitmap(WheelSize, WheelSize, 96, 96, PixelFormats.Bgra32, null);
        var pixels = new byte[WheelSize * WheelSize * 4];

        for (var y = 0; y < WheelSize; y++)
        {
            for (var x = 0; x < WheelSize; x++)
            {
                var dx = x + 0.5 - Radius;
                var dy = y + 0.5 - Radius;
                var dist = Math.Sqrt(dx * dx + dy * dy);
                var alpha = Math.Clamp(Radius - dist + 0.5, 0.0, 1.0);
                if (alpha <= 0) continue;

                var h = Math.Atan2(dy, dx) * 180.0 / Math.PI;
                if (h < 0) h += 360.0;
                var c = HsvToRgb(h, Math.Min(dist / Radius, 1.0), 1.0);

                var i = (y * WheelSize + x) * 4;
                pixels[i] = c.B;
                pixels[i + 1] = c.G;
                pixels[i + 2] = c.R;
                pixels[i + 3] = (byte)Math.Round(alpha * 255);
            }
        }

        wb.WritePixels(new Int32Rect(0, 0, WheelSize, WheelSize), pixels, WheelSize * 4, 0);
        wb.Freeze();
        _wheelImage = wb;
        return wb;
    }

    // ===================== Conversões =====================

    private static Color HsvToRgb(double h, double s, double v)
    {
        h %= 360.0;
        if (h < 0) h += 360.0;

        var c = v * s;
        var x = c * (1 - Math.Abs((h / 60.0) % 2 - 1));
        var m = v - c;
        double r1 = 0, g1 = 0, b1 = 0;

        if (h < 60) { r1 = c; g1 = x; }
        else if (h < 120) { r1 = x; g1 = c; }
        else if (h < 180) { g1 = c; b1 = x; }
        else if (h < 240) { g1 = x; b1 = c; }
        else if (h < 300) { r1 = x; b1 = c; }
        else { r1 = c; b1 = x; }

        return Color.FromRgb(
            (byte)Math.Round((r1 + m) * 255),
            (byte)Math.Round((g1 + m) * 255),
            (byte)Math.Round((b1 + m) * 255));
    }

    private static void RgbToHsv(byte rByte, byte gByte, byte bByte, out double h, out double s, out double v)
    {
        double r = rByte / 255.0, g = gByte / 255.0, b = bByte / 255.0;
        var max = Math.Max(r, Math.Max(g, b));
        var min = Math.Min(r, Math.Min(g, b));
        var d = max - min;

        h = 0;
        if (d > 0.0001)
        {
            if (max == r) h = 60 * (((g - b) / d) % 6);
            else if (max == g) h = 60 * (((b - r) / d) + 2);
            else h = 60 * (((r - g) / d) + 4);
            if (h < 0) h += 360;
        }
        s = max <= 0 ? 0 : d / max;
        v = max;
    }
}
