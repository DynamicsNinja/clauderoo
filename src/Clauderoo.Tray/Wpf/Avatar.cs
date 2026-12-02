using System.Globalization;
using System.Windows;
using System.Windows.Data;

namespace Clauderoo.Tray;

/// <summary>An avatar's size: <see cref="Small"/> in lists and tiles, <see cref="Large"/> in a page's header.</summary>
internal enum AvatarSize { Small, Large }

/// <summary>
/// The profile avatar (Styles.xaml's <c>Avatar</c> style, on a ContentControl whose Content is the profile's name).
/// Light: a circle with the name's first letter, 28 px (Small) or 44 px (Large). Dark: a rounded square with no letter,
/// 10 px (Small) or 14 px (Large), as in the mockups' <c>.tc .av</c> and <c>.tc .hd .av</c>.
/// <code>&lt;ContentControl Style="{StaticResource Avatar}" local:Avatar.Size="Large" Content="{Binding Name}" /&gt;</code>
/// </summary>
internal static class Avatar
{
    public static readonly DependencyProperty SizeProperty = DependencyProperty.RegisterAttached(
        "Size", typeof(AvatarSize), typeof(Avatar), new FrameworkPropertyMetadata(AvatarSize.Small));

    public static AvatarSize GetSize(DependencyObject d) => (AvatarSize)d.GetValue(SizeProperty);
    public static void SetSize(DependencyObject d, AvatarSize value) => d.SetValue(SizeProperty, value);

    /// <summary>The avatar's shape: a circle, or a rounded square in Dark (set by the style).</summary>
    public static readonly DependencyProperty CornerRadiusProperty = DependencyProperty.RegisterAttached(
        "CornerRadius", typeof(CornerRadius), typeof(Avatar), new FrameworkPropertyMetadata(default(CornerRadius)));

    public static CornerRadius GetCornerRadius(DependencyObject d) => (CornerRadius)d.GetValue(CornerRadiusProperty);
    public static void SetCornerRadius(DependencyObject d, CornerRadius value) => d.SetValue(CornerRadiusProperty, value);

    /// <summary>
    /// The one letter an avatar shows: the name's first letter or digit (the first character when it has none),
    /// upper-case. Empty for an empty name.
    /// </summary>
    public static string Initial(string? name)
    {
        var s = name?.Trim() ?? "";
        if (s.Length == 0) return "";
        var elements = StringInfo.GetTextElementEnumerator(s);
        string? first = null;
        while (elements.MoveNext())
        {
            var e = (string)elements.Current;
            first ??= e;
            if (char.IsLetterOrDigit(e, 0)) return e.ToUpperInvariant();
        }
        return first!.ToUpperInvariant();
    }
}

/// <summary>A name to its avatar letter (<see cref="Avatar.Initial"/>); Styles.xaml's <c>AvatarInitial</c>.</summary>
internal sealed class AvatarInitialConverter : IValueConverter
{
    public object Convert(object? value, Type targetType, object? parameter, CultureInfo culture) => Avatar.Initial(value?.ToString());
    public object ConvertBack(object? value, Type targetType, object? parameter, CultureInfo culture) => System.Windows.Data.Binding.DoNothing;
}
