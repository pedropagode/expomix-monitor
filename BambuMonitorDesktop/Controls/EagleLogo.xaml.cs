using System.Windows;
using System.Windows.Media;
using Brush = System.Windows.Media.Brush;
using UserControl = System.Windows.Controls.UserControl;

namespace BambuMonitor.Controls;

public partial class EagleLogo : UserControl
{
    public static readonly DependencyProperty LogoBrushProperty =
        DependencyProperty.Register(
            nameof(LogoBrush),
            typeof(Brush),
            typeof(EagleLogo),
            new PropertyMetadata(null));

    public Brush? LogoBrush
    {
        get => (Brush?)GetValue(LogoBrushProperty);
        set => SetValue(LogoBrushProperty, value);
    }

    public EagleLogo()
    {
        InitializeComponent();
        if (LogoBrush == null)
        {
            SetResourceReference(LogoBrushProperty, "PrimaryBrush");
        }
    }
}
