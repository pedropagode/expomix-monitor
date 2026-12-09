using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Media.Animation;
using Application = System.Windows.Application;
using Border = System.Windows.Controls.Border;
using Color = System.Windows.Media.Color;

namespace BambuMonitor.Controls;

/// <summary>
/// Efeito de hover suave para cartões (elevação + transição de cor da borda).
/// Funciona com qualquer tema porque lê as cores atuais dos recursos no momento do hover.
/// </summary>
public static class HoverFx
{
    public static readonly DependencyProperty LiftProperty =
        DependencyProperty.RegisterAttached("Lift", typeof(bool), typeof(HoverFx),
            new PropertyMetadata(false, OnLiftChanged));

    public static bool GetLift(DependencyObject d) => (bool)d.GetValue(LiftProperty);
    public static void SetLift(DependencyObject d, bool v) => d.SetValue(LiftProperty, v);

    private static readonly Duration InDuration = new(TimeSpan.FromMilliseconds(150));
    private static readonly Duration OutDuration = new(TimeSpan.FromMilliseconds(240));
    private static readonly IEasingFunction Ease = new CubicEase { EasingMode = EasingMode.EaseOut };

    private static void OnLiftChanged(DependencyObject d, DependencyPropertyChangedEventArgs e)
    {
        if (d is not FrameworkElement fe) return;
        fe.MouseEnter -= OnEnter;
        fe.MouseLeave -= OnLeave;
        if ((bool)e.NewValue)
        {
            fe.MouseEnter += OnEnter;
            fe.MouseLeave += OnLeave;
        }
    }

    private static Color ResColor(string key, Color fallback)
    {
        if (Application.Current?.Resources[key] is SolidColorBrush b) return b.Color;
        return fallback;
    }

    private static TranslateTransform EnsureTransform(FrameworkElement fe)
    {
        if (fe.RenderTransform is TranslateTransform { IsFrozen: false } t) return t;
        var nt = new TranslateTransform();
        fe.RenderTransform = nt;
        return nt;
    }

    private static void OnEnter(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is not FrameworkElement fe) return;

        var t = EnsureTransform(fe);
        t.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(-2, InDuration) { EasingFunction = Ease });

        if (fe is Border b)
        {
            var from = (b.BorderBrush as SolidColorBrush)?.Color ?? ResColor("BorderBrush", Colors.Gray);
            var to = ResColor("PrimaryBrush", Colors.SeaGreen);
            var brush = new SolidColorBrush(from);
            b.BorderBrush = brush;
            brush.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(to, InDuration) { EasingFunction = Ease });

            var bgFrom = (b.Background as SolidColorBrush)?.Color ?? ResColor("SurfaceBrush", Colors.Black);
            var bgTo = ResColor("SurfaceElevatedBrush", bgFrom);
            var bg = new SolidColorBrush(bgFrom);
            b.Background = bg;
            bg.BeginAnimation(SolidColorBrush.ColorProperty, new ColorAnimation(bgTo, InDuration) { EasingFunction = Ease });
        }
    }

    private static void OnLeave(object sender, System.Windows.Input.MouseEventArgs e)
    {
        if (sender is not FrameworkElement fe) return;

        var t = EnsureTransform(fe);
        t.BeginAnimation(TranslateTransform.YProperty,
            new DoubleAnimation(0, OutDuration) { EasingFunction = Ease });

        if (fe is Border b)
        {
            if (b.BorderBrush is SolidColorBrush { IsFrozen: false } brush)
            {
                var anim = new ColorAnimation(ResColor("BorderBrush", Colors.Gray), OutDuration) { EasingFunction = Ease };
                anim.Completed += (_, _) =>
                {
                    if (!b.IsMouseOver) b.ClearValue(Border.BorderBrushProperty); // volta ao valor do estilo (tema dinâmico)
                };
                brush.BeginAnimation(SolidColorBrush.ColorProperty, anim);
            }
            if (b.Background is SolidColorBrush { IsFrozen: false } bg)
            {
                var anim = new ColorAnimation(ResColor("SurfaceBrush", Colors.Black), OutDuration) { EasingFunction = Ease };
                anim.Completed += (_, _) =>
                {
                    if (!b.IsMouseOver) b.ClearValue(Border.BackgroundProperty);
                };
                bg.BeginAnimation(SolidColorBrush.ColorProperty, anim);
            }
        }
    }
}
