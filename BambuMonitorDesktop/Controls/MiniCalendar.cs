using System.Globalization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using Border = System.Windows.Controls.Border;
using Button = System.Windows.Controls.Button;
using Color = System.Windows.Media.Color;
using Control = System.Windows.Controls.Control;
using HorizontalAlignment = System.Windows.HorizontalAlignment;

namespace BambuMonitor.Controls;

/// <summary>Calendário compacto totalmente temático (substitui o calendário branco padrão do Windows).</summary>
public sealed class MiniCalendar : Border
{
    private readonly TextBlock _title = new() { FontWeight = FontWeights.SemiBold, VerticalAlignment = VerticalAlignment.Center, HorizontalAlignment = HorizontalAlignment.Center };
    private readonly UniformGrid _grid = new() { Columns = 7, Rows = 6 };
    private DateTime _month = new(DateTime.Today.Year, DateTime.Today.Month, 1);
    private DateTime? _selected;

    public event EventHandler<DateTime>? DateSelected;

    public MiniCalendar()
    {
        Width = 252;
        var root = new StackPanel();

        var header = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        var prev = Nav("‹", -1);
        var next = Nav("›", 1);
        DockPanel.SetDock(prev, Dock.Left);
        DockPanel.SetDock(next, Dock.Right);
        header.Children.Add(prev);
        header.Children.Add(next);
        header.Children.Add(_title);
        root.Children.Add(header);

        var week = new UniformGrid { Columns = 7, Margin = new Thickness(0, 0, 0, 2) };
        foreach (var d in new[] { "D", "S", "T", "Q", "Q", "S", "S" })
        {
            var t = new TextBlock { Text = d, FontSize = 10.5, HorizontalAlignment = HorizontalAlignment.Center };
            t.SetResourceReference(TextBlock.ForegroundProperty, "TextMutedBrush");
            week.Children.Add(t);
        }
        root.Children.Add(week);
        root.Children.Add(_grid);
        Child = root;

        Loaded += (_, _) => Render();
    }

    public DateTime? SelectedDate
    {
        get => _selected;
        set
        {
            _selected = value?.Date;
            _month = value.HasValue
                ? new DateTime(value.Value.Year, value.Value.Month, 1)
                : new DateTime(DateTime.Today.Year, DateTime.Today.Month, 1);
            Render();
        }
    }

    private Button Nav(string glyph, int delta)
    {
        var b = new Button { Content = glyph, Width = 30, Height = 28, MinHeight = 0, Padding = new Thickness(0), FontSize = 16 };
        b.SetResourceReference(FrameworkElement.StyleProperty, "GhostButton");
        b.Click += (_, _) => { _month = _month.AddMonths(delta); Render(); };
        return b;
    }

    private void Render()
    {
        var pt = CultureInfo.GetCultureInfo("pt-BR");
        _title.Text = pt.TextInfo.ToTitleCase(_month.ToString("MMMM yyyy", pt));
        _grid.Children.Clear();

        var start = _month.AddDays(-(int)_month.DayOfWeek);
        for (int i = 0; i < 42; i++)
        {
            var date = start.AddDays(i);
            bool inMonth = date.Month == _month.Month;
            bool isToday = date == DateTime.Today;
            bool isSel = _selected.HasValue && _selected.Value == date;

            var b = new Button
            {
                Content = date.Day.ToString(),
                Width = 32, Height = 30, MinHeight = 0, Padding = new Thickness(0), Margin = new Thickness(1),
                FontSize = 12, Opacity = inMonth ? 1 : 0.38, Tag = date
            };
            b.SetResourceReference(FrameworkElement.StyleProperty, "GhostButton");
            if (isSel)
            {
                b.SetResourceReference(Control.BackgroundProperty, "PrimaryBrush");
                b.SetResourceReference(Control.BorderBrushProperty, "PrimaryBrush");
                b.Foreground = new SolidColorBrush(Color.FromRgb(0x08, 0x11, 0x0B));
                b.FontWeight = FontWeights.Bold;
            }
            else if (isToday)
            {
                b.SetResourceReference(Control.BackgroundProperty, "PrimarySoftBrush");
                b.SetResourceReference(Control.BorderBrushProperty, "PrimaryBrush");
                b.FontWeight = FontWeights.SemiBold;
            }
            b.Click += (_, _) =>
            {
                _selected = date;
                DateSelected?.Invoke(this, date);
                Render();
            };
            _grid.Children.Add(b);
        }
    }
}
