using System.Collections.Concurrent;
using System.Globalization;
using System.Windows;
using System.Windows.Data;
using System.Windows.Media;
using Color = System.Windows.Media.Color;
using ColorConverter = System.Windows.Media.ColorConverter;
using Clauderoo.Core;

namespace Clauderoo.Tray;

/// <summary>
/// A profile's own colour for its avatar: the colour of its Windows Terminal tab (<see cref="WtFragment.TabColor"/>),
/// the same for a name every time. It is data, not a theme colour, so it is the same in both themes. In high contrast
/// the system highlight is used instead. In XAML:
/// <code>Background="{Binding Profile, Converter={x:Static local:ProfileColors.Converter}}"</code>
/// </summary>
internal static class ProfileColors
{
    private static readonly ConcurrentDictionary<string, SolidColorBrush> Cache = new(StringComparer.Ordinal);

    /// <summary>The frozen brush for <paramref name="profile"/> (the system highlight in high contrast).</summary>
    public static System.Windows.Media.Brush Brush(string profile)
    {
        if (ThemeService.HighContrast()) return System.Windows.SystemColors.HighlightBrush;
        return Cache.GetOrAdd(profile, p =>
        {
            var b = new SolidColorBrush((Color)ColorConverter.ConvertFromString(WtFragment.TabColor(p)));
            b.Freeze();
            return b;
        });
    }

    /// <summary>A profile name to its brush; no name leaves the avatar's own (theme accent) background.</summary>
    public static IValueConverter Converter { get; } = new BrushConverter();

    private sealed class BrushConverter : IValueConverter
    {
        public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) =>
            value is string { Length: > 0 } name ? Brush(name) : DependencyProperty.UnsetValue;

        public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => System.Windows.Data.Binding.DoNothing;
    }
}
