using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using KeyMapADB.Core;

namespace KeyMapADB.Converters;

public sealed class InverseBooleanConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is bool b ? !b : true;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => value is bool b ? !b : false;
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var visible = value is not null;
        if (Invert)
        {
            visible = !visible;
        }

        return visible ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class EmptyStringToVisibilityConverter : IValueConverter
{
    public bool Invert { get; set; }

    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var hasText = value is string s && !string.IsNullOrWhiteSpace(s);
        if (Invert)
        {
            hasText = !hasText;
        }

        return hasText ? Visibility.Visible : Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class DeviceStateBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var key = value is DeviceState state
            ? state switch
            {
                DeviceState.Online => "SuccessBrush",
                DeviceState.Unauthorized => "WarningBrush",
                DeviceState.Offline => "DangerBrush",
                DeviceState.NoPermissions => "DangerBrush",
                _ => "TextMutedBrush"
            }
            : "TextMutedBrush";

        return Application.Current.TryFindResource(key) as Brush ?? Brushes.Gray;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class DeviceStateBackgroundConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var key = value is DeviceState state
            ? state switch
            {
                DeviceState.Online => "SuccessSoftBrush",
                DeviceState.Unauthorized => "WarningSoftBrush",
                DeviceState.Offline => "DangerSoftBrush",
                DeviceState.NoPermissions => "DangerSoftBrush",
                _ => "SurfaceAltBrush"
            }
            : "SurfaceAltBrush";

        return Application.Current.TryFindResource(key) as Brush ?? Brushes.Transparent;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class ConnectionGlyphConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
        => value is ConnectionKind kind
            ? kind switch
            {
                ConnectionKind.Usb => "\uE88E",
                ConnectionKind.Wireless => "\uE703",
                ConnectionKind.Emulator => "\uE7F8",
                _ => "\\uE772"
            }
            : "\\uE772";

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class LogLevelBrushConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var key = value is LogLevel level
            ? level switch
            {
                LogLevel.Success => "SuccessBrush",
                LogLevel.Warning => "WarningBrush",
                LogLevel.Error => "DangerBrush",
                LogLevel.Debug => "TextMutedBrush",
                _ => "AccentBrush"
            }
            : "AccentBrush";

        return Application.Current.TryFindResource(key) as Brush ?? Brushes.Gray;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class LogLevelBackgroundConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        var key = value is LogLevel level
            ? level switch
            {
                LogLevel.Success => "SuccessSoftBrush",
                LogLevel.Warning => "WarningSoftBrush",
                LogLevel.Error => "DangerSoftBrush",
                LogLevel.Debug => "SurfaceAltBrush",
                _ => "AccentSoftBrush"
            }
            : "AccentSoftBrush";

        return Application.Current.TryFindResource(key) as Brush ?? Brushes.Transparent;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}

public sealed class CountToVisibilityConverter : IValueConverter
{
    public object Convert(object value, Type targetType, object parameter, CultureInfo culture)
    {
        if (value is int count)
        {
            return count > 0 ? Visibility.Collapsed : Visibility.Visible;
        }

        return Visibility.Collapsed;
    }

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => Binding.DoNothing;
}
