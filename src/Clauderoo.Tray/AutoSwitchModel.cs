using System.Globalization;
using Clauderoo.Core;

namespace Clauderoo.Tray;

/// <summary>The Auto-switch page's order list. Pure.</summary>
internal static class AutoSwitchOrder
{
    /// <summary>
    /// The profiles the engine can switch to: those in <paramref name="order"/> first (ticked, in that order), then the
    /// rest (unticked) in list order. Names no longer in the list are dropped.
    /// </summary>
    public static List<(string Name, bool Checked)> Items(IReadOnlyList<string> order, IEnumerable<(string Name, string Provider)> profiles)
    {
        var all = profiles.Where(p => p.Provider is Providers.Login or Providers.Vertex or Providers.ApiKey).Select(p => p.Name).ToList();
        var listed = order.Where(all.Contains).Distinct().ToList();
        return [.. listed.Select(n => (n, true)), .. all.Where(n => !listed.Contains(n)).Select(n => (n, false))];
    }

    /// <summary>The ticked names, in order. None ticked is an empty order: every Claude-login profile, in list order.</summary>
    public static List<string> ToOrder(IEnumerable<(string Name, bool Checked)> items) =>
        items.Where(i => i.Checked).Select(i => i.Name).ToList();

    /// <summary>Moves the item at <paramref name="index"/> by <paramref name="delta"/>; returns its new index.</summary>
    public static int Move(List<(string Name, bool Checked)> items, int index, int delta)
    {
        var to = index + delta;
        if (index < 0 || index >= items.Count || to < 0 || to >= items.Count) return Math.Clamp(index, 0, Math.Max(0, items.Count - 1));
        (items[index], items[to]) = (items[to], items[index]);
        return to;
    }
}

/// <summary>
/// What the Auto-switch page edits, without any UI: on/off, the threshold (6–100, as a text the way it's typed) and the
/// order list. <see cref="IsDirty"/> compares with the saved settings; <see cref="Build"/> is what Save writes.
/// </summary>
internal sealed class AutoSwitchModel
{
    public const int MinThreshold = 6;
    public const int MaxThreshold = 100;

    /// <summary>What Save says when the threshold isn't a number.</summary>
    public const string ThresholdProblem = "Switch at must be a whole number from 6 to 100.";

    /// <summary>The explanation under the Order heading.</summary>
    public const string OrderHint =
        "Tick the profiles to switch to, in order. With none ticked, every Claude-login profile is tried in list order. " +
        "Google Vertex AI and API-key profiles have no limits to check, so they're used only when ticked.";

    private readonly Dictionary<string, string> _providers;
    private readonly IReadOnlyList<(string Name, string Provider)> _profiles;
    private AutoSwitchSettings _saved;
    private List<string> _savedOrder;

    public AutoSwitchModel(AutoSwitchSettings saved, IReadOnlyList<(string Name, string Provider)> profiles)
    {
        _profiles = profiles;
        _providers = profiles.ToDictionary(p => p.Name, p => p.Provider);
        _saved = saved;
        _savedOrder = [];
        Items = [];
        Revert();
    }

    public bool Enabled { get; set; }
    public string ThresholdText { get; set; } = "";
    public List<(string Name, bool Checked)> Items { get; private set; }

    /// <summary>The list row's text: "name — Claude login".</summary>
    public string Display(string name) => name + " — " + Provider(name);

    /// <summary>The provider's name as the Account tab says it.</summary>
    public string Provider(string name) => TrayText.ProviderName(_providers.GetValueOrDefault(name, Providers.Login));

    /// <summary>
    /// A number (a decimal rounds to a whole one, as the old spin box did); one outside 6 to 100 is brought into the
    /// range. False: not a number.
    /// </summary>
    public static bool TryThreshold(string? text, out int value)
    {
        value = 0;
        if (!decimal.TryParse(text?.Trim(), NumberStyles.Number, CultureInfo.InvariantCulture, out var n)) return false;
        value = (int)Math.Clamp(Math.Round(n, MidpointRounding.AwayFromZero), MinThreshold, MaxThreshold);
        return true;
    }

    /// <summary>The user changed the on/off switch since the saved settings.</summary>
    public bool EnabledChanged => Enabled != _saved.Enabled;

    /// <summary>The user changed the threshold (or typed something that isn't a number).</summary>
    public bool ThresholdChanged =>
        !TryThreshold(ThresholdText, out var t) || t != Math.Clamp(_saved.Threshold, MinThreshold, MaxThreshold);

    /// <summary>The user changed which profiles are ticked, or their order.</summary>
    public bool OrderChanged => !AutoSwitchOrder.ToOrder(Items).SequenceEqual(_savedOrder);

    public void SetChecked(int index, bool on)
    {
        if (index >= 0 && index < Items.Count) Items[index] = (Items[index].Name, on);
    }

    /// <summary>Moves the row; returns where it is now.</summary>
    public int Move(int index, int delta) => AutoSwitchOrder.Move(Items, index, delta);

    public bool IsDirty => EnabledChanged || ThresholdChanged || OrderChanged;

    /// <summary>The settings to save, or null when the threshold isn't a number (<see cref="ThresholdProblem"/>).</summary>
    public AutoSwitchSettings? Build() =>
        TryThreshold(ThresholdText, out var t)
            ? new AutoSwitchSettings { Enabled = Enabled, Threshold = t, Order = AutoSwitchOrder.ToOrder(Items) }
            : null;

    /// <summary>These are now the saved settings: the page is clean.</summary>
    public void Accept(AutoSwitchSettings saved)
    {
        _saved = saved;
        _savedOrder = AutoSwitchOrder.ToOrder(Items);
        ThresholdText = Math.Clamp(saved.Threshold, MinThreshold, MaxThreshold).ToString(CultureInfo.InvariantCulture);
    }

    /// <summary>Back to the saved settings.</summary>
    public void Revert()
    {
        Enabled = _saved.Enabled;
        ThresholdText = Math.Clamp(_saved.Threshold, MinThreshold, MaxThreshold).ToString(CultureInfo.InvariantCulture);
        Items = AutoSwitchOrder.Items(_saved.Order, _profiles);
        _savedOrder = AutoSwitchOrder.ToOrder(Items);
    }
}
