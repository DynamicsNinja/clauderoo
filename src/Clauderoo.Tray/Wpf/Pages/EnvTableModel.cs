using System.Collections.ObjectModel;
using System.ComponentModel;
using Clauderoo.Core;

namespace Clauderoo.Tray;

/// <summary>One line of the Environment table: a name, a value and the problem with the name (empty for none).</summary>
internal sealed class EnvRow : INotifyPropertyChanged
{
    private string _name = "";
    private string _value = "";
    private string _error = "";

    public EnvRow() { }

    public EnvRow(string name, string value)
    {
        _name = name;
        _value = value;
    }

    public string Name
    {
        get => _name;
        set { if (_name != value) { _name = value ?? ""; Raise(nameof(Name)); Raise(nameof(IsBlank)); } }
    }

    public string Value
    {
        get => _value;
        set { if (_value != value) { _value = value ?? ""; Raise(nameof(Value)); Raise(nameof(IsBlank)); } }
    }

    /// <summary>Why the name can't be used ("" for none); set by <see cref="EnvTableModel.Validate"/>.</summary>
    public string Error
    {
        get => _error;
        set { if (_error != value) { _error = value; Raise(nameof(Error)); Raise(nameof(HasError)); } }
    }

    public bool HasError => _error.Length > 0;

    /// <summary>Nothing typed: the empty last row for adding, or a row that was cleared. It isn't saved.</summary>
    public bool IsBlank => Name.Trim().Length == 0 && Value.Length == 0;

    public event PropertyChangedEventHandler? PropertyChanged;

    /// <summary>False for the empty last row, which only adds (the ✕ isn't shown).</summary>
    public bool IsRemovable
    {
        get => _removable;
        set { if (_removable != value) { _removable = value; Raise(nameof(IsRemovable)); } }
    }

    private bool _removable;

    private void Raise(string name) => PropertyChanged?.Invoke(this, new PropertyChangedEventArgs(name));
}

/// <summary>
/// The Environment tab without the UI: the rows (always ending with one empty row for adding), the old window's
/// validation with its exact messages, the dirty state against what was loaded, and the rows as a dictionary to save.
/// </summary>
internal sealed class EnvTableModel
{
    /// <summary>The hint above the table (the old tab's text).</summary>
    internal const string Hint = "clauderoo sets the provider's own variables for you; add only extras here (e.g. HTTPS_PROXY).";

    /// <summary>The plain-text warning (the old window's, which it shows when exporting).</summary>
    internal const string PlainTextWarning = "Environment variables are saved as plain text in the file. Check it before sharing it.";

    private List<(string Name, string Value)> _saved = [];

    public ObservableCollection<EnvRow> Rows { get; } = [];

    /// <summary>Raised when the rows or what's in them changed (the dirty state may have changed).</summary>
    public event Action? Changed;

    /// <summary>Shows <paramref name="saved"/> (sorted by name, as the old tab) and takes it as the clean state.</summary>
    public void Load(IEnumerable<KeyValuePair<string, string>> saved)
    {
        Detach();
        foreach (var kv in saved.OrderBy(kv => kv.Key, StringComparer.OrdinalIgnoreCase)) Add(new EnvRow(kv.Key, kv.Value));
        Add(new EnvRow());
        _saved = Entries();
        Notify();
    }

    /// <summary>Shows exactly these rows (an empty one is added) without touching what counts as clean.</summary>
    public void Replace(IEnumerable<(string Name, string Value)> rows)
    {
        Detach();
        foreach (var (n, v) in rows) Add(new EnvRow(n, v));
        Add(new EnvRow());
        Notify();
    }

    /// <summary>Throws the edits away: the loaded rows again.</summary>
    public void Revert()
    {
        var keep = _saved;
        Detach();
        foreach (var (n, v) in keep) Add(new EnvRow(n, v));
        Add(new EnvRow());
        Notify();
    }

    public bool IsDirty => !Entries().SequenceEqual(_saved);

    /// <summary>Takes the rows as shown as the clean state (after a save that left them as they are).</summary>
    public void MarkClean()
    {
        _saved = Entries();
        Notify();
    }

    public void Remove(EnvRow row)
    {
        if (row.IsBlank && ReferenceEquals(Rows.LastOrDefault(), row)) return; // the row for adding stays
        row.PropertyChanged -= OnRowChanged;
        Rows.Remove(row);
        RowsRemoved();
    }

    /// <summary>Names follow the rules, aren't provider-managed, aren't listed twice. Marks the bad rows; the first message, or null.</summary>
    public string? Validate()
    {
        string? first = null;
        var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var r in Rows)
        {
            var name = r.Name.Trim();
            var value = r.Value;
            string? error = null;
            if (name.Length == 0)
            {
                if (value.Length > 0) error = "Give this variable a name.";
            }
            else if (ProviderOverlay.ReservedEnv.Contains(name))
                error = $"{name} is set by the provider above and can't be set here.";
            else
            {
                try { ProviderOverlay.ValidateEnvName(name); }
                catch (ClauderooException) { error = $"'{name}' isn't a valid name: use letters, digits and _, not starting with a digit."; }
                if (error == null && !seen.Add(name)) error = $"{name} is listed twice.";
            }
            r.Error = error ?? "";
            first ??= error;
        }
        return first;
    }

    /// <summary>The rows to save: names trimmed, rows with neither a name nor a value left out.</summary>
    public List<(string Name, string Value)> Entries()
    {
        var rows = new List<(string, string)>();
        foreach (var r in Rows)
        {
            if (r.IsBlank) continue;
            rows.Add((r.Name.Trim(), r.Value));
        }
        return rows;
    }

    /// <summary>The rows as the dictionary <c>ProfileManager.ReplaceEnv</c> takes (a later row of the same name wins, as before).</summary>
    public Dictionary<string, string> ToDictionary()
    {
        var env = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (n, v) in Entries()) env[n] = v;
        return env;
    }

    // ---------- rows ----------

    private void Notify()
    {
        for (var i = 0; i < Rows.Count; i++) Rows[i].IsRemovable = i < Rows.Count - 1;
        Changed?.Invoke();
    }

    /// <summary>Drops rows that were cleared (neither a name nor a value) except the last, which is for adding.</summary>
    public void TrimBlanks()
    {
        var any = false;
        for (var i = Rows.Count - 2; i >= 0; i--)
            if (Rows[i].IsBlank)
            {
                Rows[i].PropertyChanged -= OnRowChanged;
                Rows.RemoveAt(i);
                any = true;
            }
        if (any) Notify();
    }

    private void Add(EnvRow r)
    {
        r.PropertyChanged += OnRowChanged;
        Rows.Add(r);
    }

    private void Detach()
    {
        foreach (var r in Rows) r.PropertyChanged -= OnRowChanged;
        Rows.Clear();
    }

    private void OnRowChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(EnvRow.Name) or nameof(EnvRow.Value))
        {
            // Typing in the last row starts the next empty one.
            if (Rows.Count == 0 || !Rows[^1].IsBlank) Add(new EnvRow());
            Notify();
        }
    }

    /// <summary>After a row was removed (✕, Delete): keeps the empty row last, and tells the page.</summary>
    public void RowsRemoved()
    {
        if (Rows.Count == 0 || !Rows[^1].IsBlank) Add(new EnvRow());
        Notify();
    }
}
