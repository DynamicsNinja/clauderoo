using TextBox = System.Windows.Controls.TextBox;
using DataGrid = System.Windows.Controls.DataGrid;
using DataGridCell = System.Windows.Controls.DataGridCell;
using Button = System.Windows.Controls.Button;
using System.Windows;
using System.Windows.Automation.Peers;
using System.Windows.Automation.Provider;
using System.Windows.Controls;
using System.Windows.Input;
using Clauderoo.Tray;

namespace Clauderoo.Core.Tests;

// The Environment tab of the main window. Replaces the old Profiles window's environment grid: its validation and
// messages, Save and Revert, the write gate, and that an unsaved row survives a refresh of the list.
[Collection(WpfCollection.Name)]
public class EnvironmentPageTests
{
    static readonly DateTime Now = new(2026, 11, 19, 10, 0, 0);

    static (ProfileManager, TempHome) Make()
    {
        var home = new TempHome();
        var pm = new ProfileManager(home.Paths, new FakeEnv(), () => Now, new FakeSecretStore(), new FakeGcloud(), new FakeSecretStore())
        { HelperExe = @"C:\x\clauderoo.exe" };
        pm.Init();
        pm.Add("work");
        pm.SetDefault("personal");
        return (pm, home);
    }

    static ShellServices Services(ProfileManager pm, WriteGate? gate = null) =>
        new(pm) { TryRunning = _ => [], Gate = gate };

    /// <summary>A page on <paramref name="profile"/> that reports its errors to <paramref name="errors"/>.</summary>
    static EnvironmentPage Page(ShellServices s, string profile, List<string>? errors = null)
    {
        var p = new EnvironmentPage(s) { ShowError = (errors ?? []).Add };
        p.Load(profile);
        return p;
    }

    static void Fill(EnvironmentPage p, int row, string name, string value)
    {
        p.Model.Rows[row].Name = name;
        p.Model.Rows[row].Value = value;
    }

    // ---------- the rows (no window) ----------

    [Fact]
    public void Load_ShowsSavedSortedByName_AndAnEmptyLastRow() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        pm.ReplaceEnv("work", new Dictionary<string, string> { ["b_var"] = "2", ["A_VAR"] = "1" });
        var p = Page(Services(pm), "work");

        Assert.Equal([("A_VAR", "1"), ("b_var", "2"), ("", "")], p.Model.Rows.Select(r => (r.Name, r.Value)));
        Assert.True(p.Model.Rows[^1].IsBlank);
        Assert.False(p.Model.Rows[^1].IsRemovable); // the row for adding has no ✕
        Assert.True(p.Model.Rows[0].IsRemovable);
        Assert.False(p.IsDirty);
        Assert.Equal("Environment", p.Title);
    });

    [Fact]
    public void Typing_InTheLastRow_StartsTheNextEmptyRow_AndClearedRowsGo() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var p = Page(Services(pm), "work");
        Assert.Single(p.Model.Rows);

        Fill(p, 0, "A", "");
        Assert.Equal(2, p.Model.Rows.Count);
        Assert.True(p.Model.Rows[1].IsBlank);

        // Cleared again: the empty row stays one.
        p.Model.Rows[0].Name = "";
        p.Model.TrimBlanks();
        Assert.Single(p.Model.Rows);
        Assert.False(p.IsDirty);
    });

    [Fact]
    public void Validation_HasTheOldMessages()
    {
        var m = new EnvTableModel();
        m.Load([]);

        void Check(string name, string value, string? expected, params (string, string)[] before)
        {
            m.Replace([.. before, (name, value)]);
            Assert.Equal(expected, m.Validate());
        }

        Check("", "x", "Give this variable a name.");
        Check("   ", "", null); // nothing typed is no row
        Check("HTTPS_PROXY", "http://p", null);
        Check("1BAD", "x", "'1BAD' isn't a valid name: use letters, digits and _, not starting with a digit.");
        Check("my var", "x", "'my var' isn't a valid name: use letters, digits and _, not starting with a digit.");
        Check("ANTHROPIC_API_KEY", "x", "ANTHROPIC_API_KEY is set by the provider above and can't be set here.");
        // Windows names don't care about case: the provider's are reserved in every case.
        Check("claude_code_oauth_token", "x", "claude_code_oauth_token is set by the provider above and can't be set here.");
        Check("CLAUDE_CODE_USE_VERTEX", "1", "CLAUDE_CODE_USE_VERTEX is set by the provider above and can't be set here.");
        // Twice: ordinal, so a different case is another name.
        Check("A", "2", "A is listed twice.", ("A", "1"));
        Check("a", "2", null, ("A", "1"));
        // The names are trimmed first.
        Check(" A ", "2", "A is listed twice.", ("A", "1"));

        // The bad row is marked, the others aren't.
        m.Replace([("OK", "1"), ("1BAD", "2")]);
        m.Validate();
        Assert.False(m.Rows[0].HasError);
        Assert.True(m.Rows[1].HasError);
    }

    [Fact]
    public void Entries_AreTrimmed_AndSkipEmptyRows()
    {
        var m = new EnvTableModel();
        m.Load([]);
        m.Replace([(" A ", " 1 "), ("", ""), ("  ", ""), ("B", "")]);
        Assert.Equal([("A", " 1 "), ("B", "")], m.Entries());
        var env = m.ToDictionary();
        Assert.Equal(" 1 ", env["A"]); // the value is kept as typed
        Assert.Equal("", env["B"]);
    }

    [Fact]
    public void Page_ShowsTheHintAndThePlainTextWarning() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var p = Page(Services(pm), "work");
        var texts = MainShellTests.Visible<TextBlock>(p, needLoaded: false).Select(t => t.Text).ToList();
        Assert.Contains("clauderoo sets the provider's own variables for you; add only extras here (e.g. HTTPS_PROXY).", texts);
        Assert.Contains("Environment variables are saved as plain text in the file. Check it before sharing it.", texts);
    });

    [Fact]
    public void Home_HasNoTable_AndIsNeverDirty() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var p = Page(Services(pm), "personal");
        Assert.False(p.IsDirty);
        Assert.True(p.Save()); // nothing to save
        Assert.Equal(Visibility.Collapsed, ((FrameworkElement)p.FindName("TableBorder")!).Visibility);
    });

    // ---------- dirty, Save, Revert ----------

    [Fact]
    public void Env_IsDirty_AfterEdit_AndCleanAfterSaveOrRevert() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var p = Page(Services(pm), "work");
        var raised = 0;
        p.DirtyChanged += () => raised++;
        Assert.False(p.IsDirty);

        // A new row, an edited value, a removed row: each is dirty; going back is clean again.
        Fill(p, 0, "HTTPS_PROXY", "http://p");
        Assert.True(p.IsDirty);
        Assert.True(raised > 0);
        p.Revert();
        Assert.False(p.IsDirty);
        Assert.Single(p.Model.Rows);

        Fill(p, 0, "HTTPS_PROXY", "http://p");
        Assert.True(p.Save());
        Assert.False(p.IsDirty);
        Assert.Equal("http://p", pm.GetEnv("work")["HTTPS_PROXY"]);

        p.Model.Rows[0].Value = "http://q";
        Assert.True(p.IsDirty);
        p.Model.Rows[0].Value = "http://p"; // typed back
        Assert.False(p.IsDirty);

        p.Model.Remove(p.Model.Rows[0]);
        Assert.True(p.IsDirty);
        p.Revert();
        Assert.Equal("http://p", p.Model.Rows[0].Value);
        Assert.False(p.IsDirty);
    });

    [Fact]
    public void Save_WritesTheRows_AndShowsWhatIsSaved() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var s = Services(pm);
        var p = Page(s, "work");
        Fill(p, 0, "  B  ", "2");
        Fill(p, 1, "A", "1");
        Assert.True(p.Save());

        Assert.Equal(new Dictionary<string, string> { ["A"] = "1", ["B"] = "2" }, pm.GetEnv("work"));
        // Reloaded as saved: sorted, trimmed, with an empty last row.
        Assert.Equal([("A", "1"), ("B", "2"), ("", "")], p.Model.Rows.Select(r => (r.Name, r.Value)));
        Assert.StartsWith("Saved.", p.ResultLine);

        // Removing every row saves an empty set.
        foreach (var r in p.Model.Rows.Where(r => r.IsRemovable).ToList()) p.Model.Remove(r);
        Assert.True(p.Save());
        Assert.Empty(pm.GetEnv("work"));
    });

    [Fact]
    public void Save_Invalid_WritesNothing_AndSaysSo() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        pm.ReplaceEnv("work", new Dictionary<string, string> { ["KEEP"] = "1" });
        var p = Page(Services(pm), "work");
        Fill(p, 1, "ANTHROPIC_API_KEY", "x");

        Assert.False(p.Save());
        Assert.Equal("ANTHROPIC_API_KEY is set by the provider above and can't be set here.", p.ErrorLine);
        Assert.Equal("Not saved: fix the fields marked above first.", p.ResultLine);
        Assert.Equal(["KEEP"], pm.GetEnv("work").Keys);
        Assert.True(p.IsDirty); // the rows stay to fix

        p.Model.Rows[1].Name = "FIXED";
        Assert.Equal("", p.ErrorLine); // follows the typing
        Assert.True(p.Save());
        Assert.Equal(["FIXED", "KEEP"], pm.GetEnv("work").Keys.Order());
    });

    [Fact]
    public void Save_GateBusy_SaysBusy_KeepsTheRows_ThenSaves() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var gate = new WriteGate();
        var errors = new List<string>();
        var p = Page(Services(pm, gate), "work", errors);
        Fill(p, 0, "A", "1");

        using (gate.TryEnter())
        {
            Assert.False(p.Save());
            Assert.Equal([TrayText.Busy], errors);
            Assert.Empty(pm.GetEnv("work"));
            Assert.True(p.IsDirty);
            Assert.Equal("A", p.Model.Rows[0].Name);
        }

        Assert.True(p.Save()); // the retry goes through
        Assert.Equal("1", pm.GetEnv("work")["A"]);
    });

    // ---------- the table ----------

    [Fact]
    public void RemoveButton_RemovesTheRow_AndTheLastRowHasNone() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        pm.ReplaceEnv("work", new Dictionary<string, string> { ["A"] = "1", ["B"] = "2" });
        var w = NewWindow(pm);
        try
        {
            MainShellTests.Show(w);
            w.Open("work");
            w.Model.SelectTab("env");
            Sta.DoEvents();
            var page = (EnvironmentPage)w.Model.Page!;
            var buttons = MainShellTests.Visible<Button>(page.TableForTest)
                .Where(b => MainShellTests.AutomationProperties(b).StartsWith("Remove variable", StringComparison.Ordinal)).ToList();
            // A and B, each named for its variable; the empty last row has no ✕.
            Assert.Equal(["Remove variable A", "Remove variable B"], buttons.Select(MainShellTests.AutomationProperties));
            Assert.Equal(Visibility.Visible, page.RemoveButtonForTest.Visibility);
            MainShellTests.Invoke(buttons[0]);

            Assert.Equal(["B", ""], page.Model.Rows.Select(r => r.Name));
            Assert.True(page.IsDirty);
            Assert.True(w.Model.SaveRevertVisible);

            // No variable left: nothing for "Remove variable" to do, so it goes.
            page.Model.Remove(page.Model.Rows[0]);
            Sta.DoEvents();
            Assert.Equal(Visibility.Collapsed, page.RemoveButtonForTest.Visibility);

            // The home profile has no table, and no "Remove variable".
            var homePage = new EnvironmentPage(new ShellServices(pm) { TryRunning = _ => [] });
            homePage.Load("personal");
            Assert.Equal(Visibility.Collapsed, homePage.RemoveButtonForTest.Visibility);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Delete_RemovesTheCurrentRow_NotWhileTyping() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        pm.ReplaceEnv("work", new Dictionary<string, string> { ["A"] = "1", ["B"] = "2" });
        var w = NewWindow(pm);
        try
        {
            MainShellTests.Show(w);
            w.Open("work");
            w.Model.SelectTab("env");
            Sta.DoEvents();
            var page = (EnvironmentPage)w.Model.Page!;
            var grid = page.TableForTest;

            // Typing in the cell: Delete is the text box's.
            var tb = EditCell(w, page, 0, 0);
            MainShellTests.Press(Key.Delete);
            Assert.Equal(3, page.Model.Rows.Count); // the key deleted the letter, not the row
            Assert.Equal("", page.Model.Rows[0].Name);
            page.Revert();
            Sta.DoEvents();

            // On the cell, not typing: Delete removes the row.
            grid.CommitEdit(DataGridEditingUnit.Cell, true);
            Sta.DoEvents();
            MainShellTests.FocusIn(w, FocusCell(grid, 0, 0));
            MainShellTests.Press(Key.Delete);
            Assert.Equal(["B", ""], page.Model.Rows.Select(r => r.Name));
        }
        finally { w.Close(); }
    });


    [Fact]
    public void Cells_AreMonospace_ThroughTheMonoFontToken() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        pm.ReplaceEnv("work", new Dictionary<string, string> { ["A"] = "1" });
        var w = NewWindow(pm);
        try
        {
            MainShellTests.Show(w);
            w.Open("work");
            w.Model.SelectTab("env");
            Sta.DoEvents();
            var page = (EnvironmentPage)w.Model.Page!;
            var mono = (System.Windows.Media.FontFamily)System.Windows.Application.Current.FindResource("MonoFont");
            var cells = MainShellTests.Visible<TextBlock>(page.TableForTest).Where(t => t.Text is "A" or "1").ToList();
            Assert.Equal(2, cells.Count);
            Assert.All(cells, c => Assert.Equal(mono.Source, c.FontFamily.Source));
        }
        finally { w.Close(); }
    });

    [Fact]
    public void RemoveVariable_AccessKey_RemovesTheSelectedRows() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        pm.ReplaceEnv("work", new Dictionary<string, string> { ["A"] = "1", ["B"] = "2", ["C"] = "3" });
        var w = NewWindow(pm);
        try
        {
            MainShellTests.Show(w);
            w.Open("work");
            w.Model.SelectTab("env");
            Sta.DoEvents();
            var page = (EnvironmentPage)w.Model.Page!;
            var grid = page.TableForTest;
            Assert.Equal("Remove varia_ble", page.RemoveButtonForTest.Content);

            // Two cells in two rows selected, focus in the table: Alt+B removes both rows, as the old button did.
            grid.SelectedCells.Clear();
            grid.SelectedCells.Add(new DataGridCellInfo(grid.Items[0], grid.Columns[0]));
            grid.SelectedCells.Add(new DataGridCellInfo(grid.Items[2], grid.Columns[1]));
            Sta.DoEvents();
            var src = PresentationSource.FromVisual(w);
            Assert.True(AccessKeyManager.IsKeyRegistered(src, "B"));
            AccessKeyManager.ProcessKey(src, "B", false);
            Sta.DoEvents();

            Assert.Equal(["B", ""], page.Model.Rows.Select(r => r.Name));
            Assert.True(page.IsDirty);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Save_WhileACellIsBeingEdited_WritesTheTypedText() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        pm.ReplaceEnv("work", new Dictionary<string, string> { ["A"] = "1" });
        var w = NewWindow(pm);
        try
        {
            MainShellTests.Show(w);
            w.Open("work");
            w.Model.SelectTab("env");
            Sta.DoEvents();
            var page = (EnvironmentPage)w.Model.Page!;
            var tb = EditCell(w, page, 0, 1);
            tb.Text = "typed"; // still in the cell: no Enter, no click away
            Assert.True(page.Save());
            Assert.Equal("typed", pm.GetEnv("work")["A"]);
            Assert.False(page.IsDirty);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void LeavingWhileACellIsBeingEdited_Asks_AndSaveKeepsTheEdit() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        pm.ReplaceEnv("work", new Dictionary<string, string> { ["A"] = "1" });
        var w = NewWindow(pm);
        var asked = new List<string>();
        var answer = LeaveAnswer.Cancel;
        w.AskLeave = q => { asked.Add(q); return answer; };
        try
        {
            MainShellTests.Show(w);
            w.Open("work");
            w.Model.SelectTab("env");
            Sta.DoEvents();
            var page = (EnvironmentPage)w.Model.Page!;
            EditCell(w, page, 0, 1).Text = "typed";

            // Cancel: stays, edit kept.
            Assert.False(w.Model.SelectTab("account"));
            Assert.Equal(["Save changes to work?"], asked);
            Assert.Equal("env", w.Model.TabKey);
            Assert.Equal("1", pm.GetEnv("work")["A"]);

            // Save: written, and the tab changes.
            answer = LeaveAnswer.Save;
            Assert.True(w.Model.SelectTab("account"));
            Assert.Equal("typed", pm.GetEnv("work")["A"]);
            Assert.Equal("account", w.Model.TabKey);
        }
        finally { w.Close(); }
    });

    // ---------- Enter ----------

    [Fact]
    public void Enter_InACell_CommitsIt_AndTheShellDoesNotSave() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        pm.ReplaceEnv("work", new Dictionary<string, string> { ["A"] = "1", ["B"] = "2" });
        var w = NewWindow(pm);
        try
        {
            MainShellTests.Show(w);
            w.Open("work");
            w.Model.SelectTab("env");
            Sta.DoEvents();
            var page = (EnvironmentPage)w.Model.Page!;
            var grid = page.TableForTest;

            // Typing a value in a cell: the page is dirty, and Enter commits the cell, as the old grid's Enter did.
            var tb = EditCell(w, page, 0, 1);
            tb.Text = "edited";
            Assert.True(page.IsDirty);
            MainShellTests.Press(Key.Enter);
            Assert.Equal("edited", page.Model.Rows[0].Value);
            Assert.False(IsEditing(grid, 0, 1)); // committed: the cell isn't being edited any more
            // Not saved: still dirty, nothing written.
            Assert.True(page.IsDirty);
            Assert.Equal("1", pm.GetEnv("work")["A"]);
            Assert.True(w.Model.SaveRevertVisible);

            // Enter on a cell that isn't being edited is the grid's too (it moves; it doesn't save).
            MainShellTests.FocusIn(w, FocusCell(grid, 1, 0));
            MainShellTests.Press(Key.Enter);
            Assert.True(page.IsDirty);
            Assert.Equal("1", pm.GetEnv("work")["A"]);
        }
        finally { w.Close(); }
    });

    // ---------- the shell ----------

    [Fact]
    public void UnsavedRow_SurvivesARefreshOfTheList() => Sta.RunWpf(() =>
    {
        // Ported from the old window's RefreshList_Dirty test: an unsaved variable stays when the list refreshes.
        var (pm, home) = Make();
        using var _h = home;
        var w = NewWindow(pm);
        try
        {
            MainShellTests.Show(w);
            w.Open("work");
            w.Model.SelectTab("env");
            Sta.DoEvents();
            var page = (EnvironmentPage)w.Model.Page!;
            Fill(page, 0, "MY_VAR", "1");

            pm.SetDefault("work"); // e.g. auto-switch, or the tray's own Set default
            w.RefreshList();
            Sta.DoEvents();

            Assert.Same(page, w.Model.Page);
            Assert.Contains(page.Model.Rows, r => r.Name == "MY_VAR");
            Assert.True(page.IsDirty);
            Assert.True(w.Model.Profiles.Single(p => p.Name == "work").IsDefault);
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Shell_SavesThroughTheFooter_AndTheCaptionCounts() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        var w = NewWindow(pm);
        try
        {
            MainShellTests.Show(w);
            w.Open("work");
            w.Model.SelectTab("env");
            Sta.DoEvents();
            var page = (EnvironmentPage)w.Model.Page!;
            Fill(page, 0, "HTTPS_PROXY", "http://p");
            Assert.True(w.Model.SaveRevertVisible);
            Assert.True(w.Model.Save());
            Assert.Equal("http://p", pm.GetEnv("work")["HTTPS_PROXY"]);
            Assert.False(w.Model.SaveRevertVisible);
            Assert.Contains(w.Model.Tabs, t => t.Key == "env" && t.Caption.Contains('1'));
        }
        finally { w.Close(); }
    });

    [Fact]
    public void Env_BothThemes_Render() => Sta.RunWpf(() =>
    {
        var (pm, home) = Make();
        using var _h = home;
        pm.ReplaceEnv("work", new Dictionary<string, string> { ["HTTPS_PROXY"] = "http://proxy.corp:8080", ["NODE_EXTRA_CA_CERTS"] = @"C:\certs\corp-root.pem" });
        foreach (var theme in new[] { AppTheme.Light, AppTheme.Dark })
        {
            ThemeService.Apply(theme);
            var w = NewWindow(pm);
            try
            {
                MainShellTests.Show(w);
                w.Open("work");
                w.Model.SelectTab("env");
                Sta.DoEvents();
                var page = (EnvironmentPage)w.Model.Page!;
                Assert.True(page.ActualWidth > 0 && page.ActualHeight > 0);
                Assert.True(page.TableForTest.ActualHeight > 0);
                Fill(page, 2, "1BAD", "x"); // an error row draws too
                Sta.DoEvents();
                Assert.NotEqual("", page.ErrorLine);
            }
            finally { w.Close(); }
        }
        ThemeService.Apply(AppTheme.Light);
    });

    // ---------- helpers ----------

    // Closing a window with unsaved rows asks; the test answers Discard (never a real dialog).
    static MainWindow NewWindow(ProfileManager pm)
    {
        var w = MainShellTests.NewWindow(pm);
        w.AskLeave = _ => LeaveAnswer.Discard;
        return w;
    }

    static TextBox EditCell(MainWindow w, EnvironmentPage page, int row, int col)
    {
        var grid = page.TableForTest;
        grid.CurrentCell = new DataGridCellInfo(page.Model.Rows[row], grid.Columns[col]);
        grid.Focus();
        Assert.True(grid.BeginEdit());
        Sta.DoEvents();
        var tb = MainShellTests.Visible<TextBox>(grid).Single();
        MainShellTests.FocusIn(w, tb);
        return tb;
    }

    static DataGridCell FocusCell(DataGrid grid, int row, int col)
    {
        grid.CurrentCell = new DataGridCellInfo(grid.Items[row], grid.Columns[col]);
        grid.UpdateLayout();
        var cell = MainShellTests.Visible<DataGridCell>(grid)
            .Single(c => c.Column == grid.Columns[col] && ReferenceEquals(c.DataContext, grid.Items[row]));
        return cell;
    }

    static bool IsEditing(DataGrid grid, int row, int col) =>
        MainShellTests.Visible<DataGridCell>(grid)
            .Single(c => c.Column == grid.Columns[col] && ReferenceEquals(c.DataContext, grid.Items[row])).IsEditing;
}
