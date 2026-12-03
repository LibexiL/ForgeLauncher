using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using ForgeLauncher.ViewModels;

namespace ForgeLauncher.App;

public sealed class InverseBoolToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

/// <summary>ConverterParameter "yes|no" picks the text for true|false.</summary>
public sealed class BoolToTextConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var parts = (parameter as string ?? "").Split('|');
        var yes = parts.Length > 0 ? parts[0] : "";
        var no = parts.Length > 1 ? parts[1] : "";
        return value is true ? yes : no;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class ZeroToAnyConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is int i && i > 0 ? $"{i} {parameter}".TrimEnd() : "Any";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}

public sealed class ModStatusToBrushConverter : IValueConverter
{
    private static readonly Brush Ok = Frozen("#22C55E");
    private static readonly Brush Warn = Frozen("#EAB308");
    private static readonly Brush Bad = Frozen("#EF4444");
    private static readonly Brush Muted = Frozen("#8B929C");

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) => value switch
    {
        ModStatus.Ready => Ok,
        ModStatus.NeedsUpdate or ModStatus.Downloading => Warn,
        ModStatus.NotInstalled => Bad,
        _ => Muted,
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();

    private static Brush Frozen(string hex)
    {
        var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(hex));
        b.Freeze();
        return b;
    }
}

/// <summary>Visible when a count is zero (empty-state hints).</summary>
public sealed class ZeroCountToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture) =>
        value is int i && i == 0 ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture) =>
        throw new NotSupportedException();
}
