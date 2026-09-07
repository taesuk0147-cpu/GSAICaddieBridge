using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using GSAICaddieBridge.Models;

namespace GSAICaddieBridge.UI;

/// <summary>Maps a TimelineLevel to the text color used in the Event Timeline (spec section 12:
/// gray = plain log, blue = context update, green = SHOT_READY/AI data, red = error).</summary>
public sealed class TimelineLevelToBrushConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => value switch
    {
        TimelineLevel.ContextUpdate => new SolidColorBrush(Color.FromRgb(0x3B, 0x82, 0xF6)),
        TimelineLevel.ShotReady => new SolidColorBrush(Color.FromRgb(0x22, 0xC5, 0x5E)),
        TimelineLevel.Error => new SolidColorBrush(Color.FromRgb(0xEF, 0x44, 0x44)),
        TimelineLevel.Info => new SolidColorBrush(Color.FromRgb(0xA8, 0x55, 0xF7)),
        _ => new SolidColorBrush(Color.FromRgb(0x8B, 0x8B, 0x8B))
    };

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

/// <summary>true -> a short-lived highlight background, false -> transparent. Used for the
/// value-changed flash on Current Round Context fields (spec section 13).</summary>
public sealed class FlashToBrushConverter : IValueConverter
{
    private static readonly SolidColorBrush FlashBrush = new(Color.FromArgb(0x55, 0xFB, 0xBF, 0x24));

    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true ? FlashBrush : Brushes.Transparent;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class NullToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is null ? Visibility.Collapsed : Visibility.Visible;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class BoolToVisibilityConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is true ? Visibility.Visible : Visibility.Collapsed;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}

public sealed class SourceLinesToTextConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture)
        => value is IEnumerable<string> lines ? string.Join(Environment.NewLine, lines) : string.Empty;

    public object ConvertBack(object value, Type targetType, object parameter, CultureInfo culture)
        => throw new NotSupportedException();
}
