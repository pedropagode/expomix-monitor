using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using BambuMonitor.Models;
using BambuMonitor.Services;
using Application = System.Windows.Application;
using Binding = System.Windows.Data.Binding;
using Color = System.Windows.Media.Color;

namespace BambuMonitor.Converters;

public sealed class HexToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var hex = value as string;
        if (string.IsNullOrWhiteSpace(hex)) return new SolidColorBrush(Colors.Gray);
        return new SolidColorBrush(ThemeService.ParseColor(hex));
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class StatusKeyToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var key = value as string ?? "StatusOffline";
        var suffix = parameter as string == "Soft" ? "SoftBrush" : "Brush";
        var resKey = key + suffix;
        if (Application.Current?.Resources[resKey] is SolidColorBrush b)
            return b;
        return new SolidColorBrush(Colors.SlateGray);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool flag = value switch
        {
            bool b => b,
            int count => count > 0,
            _ => value != null
        };
        if (parameter as string == "Invert") flag = !flag;
        return flag ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is Visibility v && v == Visibility.Visible;
}

public sealed class NullOrEmptyToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        bool hasValue = value is string s ? !string.IsNullOrWhiteSpace(s) : value != null;
        if (parameter as string == "Invert") hasValue = !hasValue;
        return hasValue ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class AlertSeverityToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var sev = value is AlertSeverity s ? s : AlertSeverity.Info;
        var key = sev switch
        {
            AlertSeverity.Critical => "StatusErrorBrush",
            AlertSeverity.Warning => "StatusPausedBrush",
            _ => "StatusIdleBrush"
        };
        return Application.Current?.Resources[key] as SolidColorBrush ?? new SolidColorBrush(Colors.SteelBlue);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class StockAlertToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var level = value is StockAlertLevel l ? l : StockAlertLevel.Normal;
        var key = level switch
        {
            StockAlertLevel.OutOfStock => "StatusErrorBrush",
            StockAlertLevel.AlmostEmpty or StockAlertLevel.LowStock => "StatusPausedBrush",
            _ => "StatusOnlineBrush"
        };
        return Application.Current?.Resources[key] as SolidColorBrush ?? new SolidColorBrush(Colors.SeaGreen);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class MaintenanceDueToBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var status = value is MaintenanceDueStatus s ? s : MaintenanceDueStatus.Ok;
        var key = status switch
        {
            MaintenanceDueStatus.Overdue => "StatusErrorBrush",
            MaintenanceDueStatus.DueSoon => "StatusPausedBrush",
            _ => "StatusOnlineBrush"
        };
        return Application.Current?.Resources[key] as SolidColorBrush ?? new SolidColorBrush(Colors.SeaGreen);
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        Binding.DoNothing;
}

public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is Visibility v && v != Visibility.Visible;
}

public sealed class PercentToWidthConverter : IMultiValueConverter
{
    // values[0] = percent (0..100), values[1] = container width
    public object Convert(object[] values, Type targetType, object parameter, CultureInfo culture)
    {
        if (values.Length < 2 || values[0] is not double pct || values[1] is not double width) return 0.0;
        return Math.Max(0, Math.Min(100, pct)) / 100.0 * width;
    }

    public object[] ConvertBack(object value, Type[] targetTypes, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class BoolToChevronConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? "▲ Ocultar detalhes" : "▼ Ver detalhes";
    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) => Binding.DoNothing;
}
