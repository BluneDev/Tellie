using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;

namespace Tellie.App.Infrastructure;

public sealed class BoolToVisibility : IValueConverter
{
    public bool Invert { get; set; }
    public object Convert(object value, Type t, object p, CultureInfo c) => (value is true) ^ Invert ? Visibility.Visible : Visibility.Collapsed;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public sealed class NullToVisibility : IValueConverter
{
    public bool Invert { get; set; }
    public object Convert(object value, Type t, object p, CultureInfo c)
    {
        var has = value is not null && !(value is string s && s.Length == 0) && !(value is int i && i == 0);
        return has ^ Invert ? Visibility.Visible : Visibility.Collapsed;
    }
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public sealed class MsToClock : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c)
    {
        var ms = value switch { long l => l, int i => i, double d => (long)d, _ => 0L };
        var ts = TimeSpan.FromMilliseconds(Math.Max(0, ms));
        return ts.TotalHours >= 1 ? $"{(int)ts.TotalHours}:{ts.Minutes:00}:{ts.Seconds:00}" : $"{ts.Minutes}:{ts.Seconds:00}";
    }
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public sealed class BytesToText : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => Format(value is long l ? l : 0);
    public static string Format(long b) => b switch
    {
        < 1024 => b + " B",
        < 1024 * 1024 => (b / 1024.0).ToString("0.#", CultureInfo.CurrentCulture) + " KB",
        < 1024L * 1024 * 1024 => (b / 1048576.0).ToString("0.#", CultureInfo.CurrentCulture) + " MB",
        _ => (b / 1073741824.0).ToString("0.##", CultureInfo.CurrentCulture) + " GB",
    };
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public sealed class UnixMsToLocal : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c)
    {
        if (value is not long ms || ms <= 0) return "";
        var d = DateTimeOffset.FromUnixTimeMilliseconds(ms).ToLocalTime();
        return (p as string) switch { "time" => d.ToString("t", c), "date" => d.ToString("ddd d MMM", c), _ => d.ToString("ddd d MMM  t", c) };
    }
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

/// <summary>"#RRGGBB" to a brush, for team colours and similar.</summary>
public sealed class HexToBrush : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => new SolidColorBrush(ThemeService.Parse(value as string ?? "#808080", Colors.Gray));
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}

public sealed class InverseBool : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => value is not true;
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => value is not true;
}

public sealed class LeftMargin : IValueConverter
{
    public object Convert(object value, Type t, object p, CultureInfo c) => new Thickness(value is double d ? d : 0, 0, 0, 0);
    public object ConvertBack(object value, Type t, object p, CultureInfo c) => throw new NotSupportedException();
}
