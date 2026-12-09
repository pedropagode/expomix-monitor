using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Input;
using System.Windows.Media;
using BambuMonitor.Services;
using Binding = System.Windows.Data.Binding;
using Color = System.Windows.Media.Color;
using Cursors = System.Windows.Input.Cursors;
using FontFamily = System.Windows.Media.FontFamily;
using HorizontalAlignment = System.Windows.HorizontalAlignment;
using UserControl = System.Windows.Controls.UserControl;

namespace BambuMonitor.Controls;

/// <summary>
/// Botão compacto que mostra a cor atual e abre a roda de cores num popup ao clicar.
/// Substitui os campos onde o usuário precisava digitar o HEX.
/// </summary>
public sealed class ColorPickerButton : UserControl
{
    public static readonly DependencyProperty SelectedHexProperty =
        DependencyProperty.Register(
            nameof(SelectedHex),
            typeof(string),
            typeof(ColorPickerButton),
            new FrameworkPropertyMetadata("#22C55E", FrameworkPropertyMetadataOptions.BindsTwoWayByDefault, OnSelectedHexChanged));

    public string SelectedHex
    {
        get => (string)GetValue(SelectedHexProperty);
        set => SetValue(SelectedHexProperty, value);
    }

    private readonly Border _face;
    private readonly Border _swatch;
    private readonly TextBlock _label;
    private readonly Popup _popup;
    private DateTime _closedAtUtc = DateTime.MinValue;

    public ColorPickerButton()
    {
        _swatch = new Border
        {
            Width = 22,
            Height = 22,
            CornerRadius = new CornerRadius(5),
            BorderThickness = new Thickness(1),
            Margin = new Thickness(4, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        _swatch.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");

        var chevron = new TextBlock
        {
            Text = "\u25BE",
            Margin = new Thickness(0, 0, 8, 0),
            VerticalAlignment = VerticalAlignment.Center
        };
        chevron.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");

        _label = new TextBlock
        {
            FontFamily = new FontFamily("Consolas"),
            FontSize = 12,
            VerticalAlignment = VerticalAlignment.Center
        };
        _label.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");

        var row = new DockPanel { LastChildFill = true };
        DockPanel.SetDock(_swatch, Dock.Left);
        DockPanel.SetDock(chevron, Dock.Right);
        row.Children.Add(_swatch);
        row.Children.Add(chevron);
        row.Children.Add(_label);

        _face = new Border
        {
            Height = 30,
            CornerRadius = new CornerRadius(6),
            BorderThickness = new Thickness(1),
            Cursor = Cursors.Hand,
            Child = row,
            ToolTip = "Clique para escolher a cor"
        };
        _face.SetResourceReference(Border.BackgroundProperty, "SurfaceElevatedBrush");
        _face.SetResourceReference(Border.BorderBrushProperty, "BorderBrush");
        _face.MouseLeftButtonUp += Face_MouseLeftButtonUp;

        var wheel = new ColorWheelPicker { Margin = new Thickness(0, 4, 0, 0) };
        wheel.SetBinding(ColorWheelPicker.SelectedHexProperty,
            new Binding(nameof(SelectedHex)) { Source = this, Mode = BindingMode.TwoWay });

        _popup = new Popup
        {
            PlacementTarget = _face,
            Placement = PlacementMode.Bottom,
            StaysOpen = false,
            AllowsTransparency = true,
            PopupAnimation = PopupAnimation.Fade,
            Child = wheel
        };
        _popup.Closed += (_, _) => _closedAtUtc = DateTime.UtcNow;

        var grid = new Grid();
        grid.Children.Add(_face);
        grid.Children.Add(_popup);
        Content = grid;

        UpdateVisual();
    }

    private static void OnSelectedHexChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is ColorPickerButton b) b.UpdateVisual();
    }

    private void UpdateVisual()
    {
        var hex = ThemeService.TryNormalizeHex(SelectedHex, out var norm) ? norm : "#22C55E";
        _swatch.Background = new SolidColorBrush(ThemeService.ParseColor(hex));
        _label.Text = hex;
    }

    private void Face_MouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        // Clicar no botão com o popup aberto fecha o popup (StaysOpen=false);
        // sem este intervalo ele reabriria imediatamente.
        if ((DateTime.UtcNow - _closedAtUtc).TotalMilliseconds < 250) return;
        _popup.IsOpen = true;
    }
}
