using System.Text.RegularExpressions;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Wpf.Ui.Controls;
using Wpf.Ui.Extensions;
using Brushes = System.Windows.Media.Brushes;
using FontFamily = System.Windows.Media.FontFamily;
using FlowDirection = System.Windows.FlowDirection;
using Point = System.Windows.Point;

namespace Clauderoo.Tray;

/// <summary>
/// One icon of WPF-UI's Fluent System Icons (regular style), by its name without the size: "FolderOpen" for FolderOpen16,
/// FolderOpen20, FolderOpen24…. <see cref="Symbol"/> is the design shown in lists (24 px where there is one).
/// </summary>
internal sealed record FluentIcon(string Name, SymbolRegular Symbol, IReadOnlyList<string> Words)
{
    /// <summary>The name in words, for screen readers and tooltips: "Folder open".</summary>
    public string Spoken => Words.Count == 0 ? Name : char.ToUpperInvariant(Words[0][0]) + string.Join(" ", Words)[1..];
}

/// <summary>
/// Every Fluent System Icon once (one size per name), search over their names, the key a desktop shortcut stores for one
/// (<c>fluent:FolderOpen</c>), and the white picture of one drawn for a shortcut's tile (<see cref="RenderPicture"/>),
/// with the font WPF-UI ships, so it works offline.
/// </summary>
internal static partial class FluentIcons
{
    /// <summary>The prefix of a stored choice: <c>fluent:</c> and the icon's name (never one of the quick-pick ids).</summary>
    public const string KeyPrefix = "fluent:";

    // The designs' sizes, as the enum names end; a name's own digits (Keyboard123, Document100) stay in the name.
    private static readonly int[] DesignSizes = [10, 12, 16, 20, 24, 28, 32, 48];

    [GeneratedRegex(@"^(?<name>.+?)(?<size>10|12|16|20|24|28|32|48)$")]
    private static partial Regex SizedName();

    [GeneratedRegex(@"[A-Z][a-z]*|[a-z]+|\d+")]
    private static partial Regex WordParts();

    private static readonly Lazy<(IReadOnlyList<FluentIcon> All, Dictionary<string, FluentIcon> ByName,
        Dictionary<string, SortedDictionary<int, SymbolRegular>> Sizes)> Catalogue = new(Build);

    /// <summary>Every icon once, by name (A to Z).</summary>
    public static IReadOnlyList<FluentIcon> All => Catalogue.Value.All;

    private static (IReadOnlyList<FluentIcon>, Dictionary<string, FluentIcon>, Dictionary<string, SortedDictionary<int, SymbolRegular>>) Build()
    {
        var sizes = new Dictionary<string, SortedDictionary<int, SymbolRegular>>(StringComparer.Ordinal);
        // By name, from GetNames (one per name; GetValues pairs them in the same order): a value's ToString could name
        // another member sharing its number.
        var names = Enum.GetNames<SymbolRegular>();
        var values = Enum.GetValues<SymbolRegular>();
        for (var i = 0; i < names.Length; i++)
        {
            var symbol = values[i];
            var m = SizedName().Match(names[i]);
            if (!m.Success) continue; // Empty
            var name = m.Groups["name"].Value;
            if (!sizes.TryGetValue(name, out var bySize)) sizes[name] = bySize = [];
            bySize[int.Parse(m.Groups["size"].Value, System.Globalization.CultureInfo.InvariantCulture)] = symbol;
        }
        var all = sizes.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)
            .Select(kv => new FluentIcon(kv.Key, Preferred(kv.Value, 24), SplitWords(kv.Key)))
            .ToList();
        return (all, all.ToDictionary(i => i.Name, StringComparer.Ordinal), sizes); // Reorder and ReOrder are two icons
    }

    /// <summary>The design nearest <paramref name="size"/>: exactly it, else the next larger, else the largest smaller.</summary>
    private static SymbolRegular Preferred(SortedDictionary<int, SymbolRegular> bySize, int size)
    {
        if (bySize.TryGetValue(size, out var exact)) return exact;
        var larger = bySize.Keys.Where(s => s > size).ToList();
        return larger.Count > 0 ? bySize[larger.Min()] : bySize[bySize.Keys.Max()];
    }

    /// <summary>"FolderOpen" → folder, open; "Keyboard123" → keyboard, 123.</summary>
    internal static IReadOnlyList<string> SplitWords(string name) =>
        WordParts().Matches(name).Select(m => m.Value.ToLowerInvariant()).ToList();

    public static bool TryGet(string name, out FluentIcon icon) => Catalogue.Value.ByName.TryGetValue(name, out icon!);

    /// <summary>The icon of a symbol of any size (FolderOpen20 → FolderOpen).</summary>
    public static FluentIcon? Of(SymbolRegular symbol)
    {
        var m = SizedName().Match(symbol.ToString());
        return m.Success && TryGet(m.Groups["name"].Value, out var icon) ? icon : null;
    }

    // ---------- search ----------

    /// <summary>
    /// The icons whose name matches every word of <paramref name="query"/>, best first. A word matches where one of the
    /// name's words starts with it, or where it runs on over the next ones: "folder open", "folderopen", "open" and
    /// "FolderOpen24" all find FolderOpen (a size at the end is ignored). An empty query is every icon.
    /// </summary>
    public static IReadOnlyList<FluentIcon> Search(string? query)
    {
        var terms = Terms(query);
        if (terms.Count == 0) return All;
        var joined = string.Concat(terms);
        return All.Where(i => terms.All(t => Matches(i, t)))
            .OrderBy(i => Rank(i, joined))
            .ThenBy(i => i.Words.Count)
            .ThenBy(i => i.Name, StringComparer.OrdinalIgnoreCase)
            .ToList();
    }

    private static List<string> Terms(string? query)
    {
        var terms = new List<string>();
        foreach (var raw in Regex.Split(query ?? "", @"[^A-Za-z0-9]+"))
        {
            if (raw.Length == 0) continue;
            var term = raw.ToLowerInvariant();
            // A size typed after a name ("folder24", "FolderOpen20"): the sizes are one icon here.
            var m = SizedName().Match(term);
            if (m.Success && char.IsLetter(m.Groups["name"].Value[^1])) term = m.Groups["name"].Value;
            else if (DesignSizes.Contains(int.TryParse(term, out var n) ? n : -1) && terms.Count > 0)
                continue; // "folder 24"
            terms.Add(term);
        }
        return terms;
    }

    private static bool Matches(FluentIcon icon, string term)
    {
        for (var i = 0; i < icon.Words.Count; i++)
        {
            if (icon.Words[i].StartsWith(term, StringComparison.Ordinal)) return true;
            if (term.StartsWith(icon.Words[i], StringComparison.Ordinal) && string.Concat(icon.Words.Skip(i)).StartsWith(term, StringComparison.Ordinal))
                return true;
        }
        return false;
    }

    // 0: the name itself; 1: the name starts with the query; 2: anything else that matched.
    private static int Rank(FluentIcon icon, string joined)
    {
        var name = icon.Name.ToLowerInvariant();
        return name == joined ? 0 : name.StartsWith(joined, StringComparison.Ordinal) ? 1 : 2;
    }

    // ---------- the stored key ----------

    public static string Key(FluentIcon icon) => KeyPrefix + icon.Name;

    public static bool IsKey(string? picture) => picture?.StartsWith(KeyPrefix, StringComparison.Ordinal) == true;

    /// <summary>The icon a stored <c>fluent:Name</c> key names; false for anything else, or a name this build doesn't have.</summary>
    public static bool TryParseKey(string? key, out FluentIcon icon)
    {
        icon = null!;
        return IsKey(key) && TryGet(key![KeyPrefix.Length..], out icon);
    }

    // ---------- the shortcut tile's picture ----------

    /// <summary>
    /// The white picture of <paramref name="icon"/> for a shortcut tile of <paramref name="size"/> pixels, placed as the
    /// quick-pick pictures are (ShortcutIcons' PNG contract): centred on the front square (x 4–46, y 18–60 of 64) and as
    /// large as they draw (about 46 % of the tile at 256). At the small sizes it is drawn a little larger, at a design's own
    /// size (12 at 16 px, else 10; 16 at 24; 20 at 32; 28 at 48) with its corner on a whole pixel, so its strokes land on
    /// whole pixels, as the quick picks thicken theirs there. Drawn by WPF from WPF-UI's bundled font: offline, on the calling (STA) thread.
    /// </summary>
    public static System.Drawing.Bitmap RenderPicture(FluentIcon icon, int size)
    {
        var bySize = Catalogue.Value.Sizes[icon.Name];
        // The em box: 56 % of a large tile (a 24 design's ink is ~20/24 of it, so the ink is ~46 %). A small tile takes the
        // design made for the size it gets, drawn at exactly that size so its strokes fall on whole pixels: 12 for 16 px
        // (else 10), 16 for 24, 20 for 32, 28 for 48. An icon without it is scaled from its nearest larger design.
        var (target, fallback) = size switch { <= 16 => (12, 10), <= 24 => (16, 0), <= 32 => (20, 0), <= 48 => (28, 0), _ => (0, 0) };
        int design;
        double em;
        if (target == 0)
        {
            em = size * 0.56;
            design = DesignSizes.Where(bySize.ContainsKey).OrderBy(s => Math.Abs(s - em)).ThenByDescending(s => s).First();
        }
        else if (bySize.ContainsKey(target) || bySize.ContainsKey(fallback))
            em = design = bySize.ContainsKey(target) ? target : fallback;
        else
        {
            em = target;
            design = DesignSizes.Where(bySize.ContainsKey).OrderBy(s => s < target ? 1 : 0).ThenBy(s => Math.Abs(s - target)).First();
        }
        var symbol = bySize[design];
        var typeface = new Typeface(IconFont.Value, FontStyles.Normal, FontWeights.Normal, FontStretches.Normal);
        // Never a stand-in from another font: the icon font must have the glyph.
        if (!typeface.TryGetGlyphTypeface(out var glyphs) || !glyphs.CharacterToGlyphMap.ContainsKey((int)symbol))
            throw new InvalidOperationException($"The icon font has no {symbol}.");
        var text = new FormattedText(DecorativeSymbol.GlyphOf(symbol), System.Globalization.CultureInfo.InvariantCulture, FlowDirection.LeftToRight,
            typeface, em, Brushes.White, 1.0);
        var glyph = text.BuildGeometry(new Point(0, 0));
        var ink = glyph.Bounds;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            if (!ink.IsEmpty)
            {
                // Centred on the front square's centre (25, 39 of 64), the quick picks' centre too: the ink at the large
                // size; at the small ones the em box (the design's pixel grid, which the icon is centred in), with its corner
                // on a whole pixel, so a design drawn at its own size has its grid, and its strokes, on the bitmap's pixels.
                // The em box's top is the baseline less one em; its left is the origin.
                double cx = size * 25 / 64.0, cy = size * 39 / 64.0, dx, dy;
                if (size <= 48)
                {
                    dx = Math.Round(cx - em / 2);
                    dy = Math.Round(cy - em / 2) - (text.Baseline - em);
                }
                else (dx, dy) = (cx - (ink.Left + ink.Width / 2), cy - (ink.Top + ink.Height / 2));
                dc.PushTransform(new TranslateTransform(dx, dy));
                dc.DrawGeometry(Brushes.White, null, glyph);
                dc.Pop();
            }
        }
        var bitmap = new RenderTargetBitmap(size, size, 96, 96, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var stream = new MemoryStream();
        encoder.Save(stream);
        stream.Position = 0;
        using var decoded = new System.Drawing.Bitmap(stream);
        return new System.Drawing.Bitmap(decoded); // detached from the stream
    }

    // WPF-UI's own copy of the Fluent System Icons font: its Resources/Fonts.xaml's FluentSystemIcons, the font every
    // SymbolIcon draws with, loaded from WPF-UI's assembly (no network, no installed font).
    private static readonly Lazy<FontFamily> IconFont = new(() =>
    {
        _ = System.IO.Packaging.PackUriHelper.UriSchemePack; // registers pack:// where no WPF Application has yet
        var fonts = new ResourceDictionary { Source = new Uri("pack://application:,,,/Wpf.Ui;component/Resources/Fonts.xaml") };
        return fonts["FluentSystemIcons"] as FontFamily
            ?? throw new InvalidOperationException("WPF-UI's FluentSystemIcons font is missing.");
    });
}
