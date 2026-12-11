using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace iPhonePhotoTransfer.Converters;

/// <summary>Visible when value.ToString() equals any of the "a|b|c" values in the parameter.</summary>
public sealed class EqVisConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var options = (parameter?.ToString() ?? "").Split('|');
        bool match = options.Any(o => string.Equals(o, value?.ToString(), StringComparison.OrdinalIgnoreCase));
        return match ? Visibility.Visible : Visibility.Collapsed;
    }
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

/// <summary>Collapsed when value.ToString() equals any of the "a|b|c" values in the parameter.</summary>
public sealed class NotEqVisConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
    {
        var options = (parameter?.ToString() ?? "").Split('|');
        bool match = options.Any(o => string.Equals(o, value?.ToString(), StringComparison.OrdinalIgnoreCase));
        return match ? Visibility.Collapsed : Visibility.Visible;
    }
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class InvBoolVisConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value is true ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}

public sealed class NotNullVisConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
        value == null ? Visibility.Collapsed : Visibility.Visible;
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => throw new NotSupportedException();
}
