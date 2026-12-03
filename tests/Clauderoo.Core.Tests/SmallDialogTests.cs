using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Media;
using System.Windows.Threading;
using Clauderoo.Cli;
using Clauderoo.Tray;
using Clauderoo.Tray.Themed;
using Keys = System.Windows.Forms.Keys;
using WpfButton = System.Windows.Controls.Button;
using ButtonBase = System.Windows.Controls.Primitives.ButtonBase;
using Color = System.Windows.Media.Color;
using Application = System.Windows.Application;
using Message = Clauderoo.Tray.Themed.Message;

namespace Clauderoo.Core.Tests;

/// <summary>The hotkey, input and use-from-Claude dialogs and the themed message box (the WPF small dialogs, part 1).</summary>
[Collection(WpfCollection.Name)]
public class SmallDialogTests
{
    private static Exception? _failure;

    /// <summary>
    /// Runs <paramref name="a"/> once the modal window being opened is up (the nested message loop runs it). A failure in it
    /// closes the open windows, so the test fails instead of hanging in the dialog, and is rethrown by <see cref="Run"/>.
    /// </summary>
    private static void Later(Action a) =>
        Application.Current.Dispatcher.BeginInvoke(DispatcherPriority.Background, () =>
        {
            try { a(); }
            catch (Exception e)
            {
                _failure = e;
                foreach (var w in Application.Current.Windows.OfType<Window>().Where(w => w.IsVisible).ToList()) w.Close();
            }
        });

    private static void Run(Action body) => Sta.RunWpf(() =>
    {
        _failure = null;
        body();
        if (_failure is { } e) System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(e).Throw();
    });

    private static T Open<T>() where T : Window => Application.Current.Windows.OfType<T>().Single(w => w.IsVisible);

    private static void Click(ButtonBase b) => b.RaiseEvent(new RoutedEventArgs(ButtonBase.ClickEvent));

    /// <summary>Presses the button as the user does (runs its Cancel or Default behaviour too, which Click does not).</summary>
    private static void Press(WpfButton b) =>
        ((System.Windows.Automation.Provider.IInvokeProvider)new System.Windows.Automation.Peers.ButtonAutomationPeer(b)
            .GetPattern(System.Windows.Automation.Peers.PatternInterface.Invoke)!).Invoke();

    private static Color Brush(object? brush) => Assert.IsType<SolidColorBrush>(brush).Color;

    private static Color Token(string key) => Brush(Application.Current.FindResource(key));

    private static string Name(DependencyObject o) => System.Windows.Automation.AutomationProperties.GetName(o);

    // ---------- message box ----------

    [Fact]
    public void Message_UsesTheme_AndKeepsDefaultButton() => Run(() =>
    {
        ThemeService.Apply(AppTheme.Dark);
        var w = new MessageWindow("Delete it?", "Delete", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        WpfHost.ShowModeless(w, Backdrop.None);
        Sta.DoEvents();
        var (yes, no) = (w.ButtonList[0].Button, w.ButtonList[1].Button);
        // The default button is the one asked for: it takes Enter and has the focus, but keeps the plain style. The
        // accent marks the affirmative answer, Yes, on the right (the design review's rule).
        Assert.False(yes.IsDefault);
        Assert.True(no.IsDefault);
        Assert.True(no.IsKeyboardFocused || no.IsFocused);
        Assert.Equal(Token("Acc"), Brush(yes.Background));
        Assert.Equal(Token("Surf2"), Brush(no.Background));
        Assert.Equal(Token("Tx"), Brush(w.TextBlock.Foreground));
        Assert.Equal(Token("Warn"), Brush(w.IconGlyph.Foreground));
        Assert.Equal(Visibility.Visible, w.IconBadge.Visibility);
        var darkAcc = Token("Acc");

        // The tokens, not copies of them: a theme change recolours the open window.
        ThemeService.Apply(AppTheme.Light);
        Sta.DoEvents();
        Assert.NotEqual(darkAcc, Token("Acc"));
        Assert.Equal(Token("Acc"), Brush(yes.Background));
        Assert.Equal(Token("Tx"), Brush(w.TextBlock.Foreground));
        w.Close();
    });

    [Theory]
    [InlineData(MessageBoxButton.OK, MessageBoxResult.None, "OK", 0)]
    [InlineData(MessageBoxButton.OKCancel, MessageBoxResult.None, "OK|Cancel", 0)]
    [InlineData(MessageBoxButton.OKCancel, MessageBoxResult.Cancel, "OK|Cancel", 1)]
    [InlineData(MessageBoxButton.YesNo, MessageBoxResult.None, "_Yes|_No", 0)]
    [InlineData(MessageBoxButton.YesNoCancel, MessageBoxResult.No, "_Yes|_No|Cancel", 1)]
    [InlineData(MessageBoxButton.YesNo, MessageBoxResult.OK, "_Yes|_No", 0)] // not among the buttons: the first
    public void Message_ButtonSets_AndDefault(MessageBoxButton set, MessageBoxResult def, string labels, int defaultIndex) => Run(() =>
    {
        var w = new MessageWindow("t", "c", set, MessageBoxImage.None, def);
        Assert.Equal(labels, string.Join("|", w.ButtonList.Select(b => b.Button.Content)));
        Assert.Equal(defaultIndex, w.ButtonList.ToList().FindIndex(b => b.Button.IsDefault));
        Assert.Single(w.ButtonList, b => b.Button.IsDefault);
        Assert.Equal(Visibility.Collapsed, w.IconBadge.Visibility);
    });

    [Fact]
    public void Message_Show_ReturnsTheButtonPressed_AndTheCloseAnswer() => Run(() =>
    {
        Later(() => Click(Open<MessageWindow>().ButtonList.Single(b => b.Result == MessageBoxResult.No).Button));
        Assert.Equal(MessageBoxResult.No, Message.Show(null, "t", "c", MessageBoxButton.YesNoCancel, MessageBoxImage.Question));

        Later(() => Click(Open<MessageWindow>().ButtonList[0].Button)); // the default
        Assert.Equal(MessageBoxResult.Yes, Message.Show(null, "t", "c", MessageBoxButton.YesNo));

        Later(() => Open<MessageWindow>().Close()); // the X
        Assert.Equal(MessageBoxResult.Cancel, Message.Show(null, "t", "c", MessageBoxButton.OKCancel, MessageBoxImage.Error));
        Later(() => Open<MessageWindow>().Close());
        Assert.Equal(MessageBoxResult.OK, Message.Show(null, "t", "c"));
        Later(() => Open<MessageWindow>().Close());
        Assert.Equal(MessageBoxResult.No, Message.Show(null, "t", "c", MessageBoxButton.YesNo));
    });

    [Fact]
    public void Message_Show_TakesAWpfOrAWinFormsOwner() => Run(() =>
    {
        var owner = new MessageWindow("owner", "owner", MessageBoxButton.OK, MessageBoxImage.None, MessageBoxResult.None) { Left = -20000, Top = -20000, ShowInTaskbar = false, ShowActivated = false, WindowStartupLocation = WindowStartupLocation.Manual };
        owner.Show();
        Later(() =>
        {
            Assert.Same(owner, Application.Current.Windows.OfType<MessageWindow>().Single(m => m != owner && m.IsVisible).Owner);
            Click(Application.Current.Windows.OfType<MessageWindow>().Single(m => m != owner && m.IsVisible).ButtonList[0].Button);
        });
        Assert.Equal(MessageBoxResult.OK, Message.Show(owner, "t", "c"));
        owner.Close();

        using var form = new System.Windows.Forms.Form
        {
            ShowInTaskbar = false, StartPosition = System.Windows.Forms.FormStartPosition.Manual,
            Location = new System.Drawing.Point(-20000, -20000),
        };
        form.Show();
        Later(() => Click(Open<MessageWindow>().ButtonList[0].Button));
        Assert.Equal(MessageBoxResult.OK, Message.Show(form, "t", "c"));
    });

    [Fact]
    public void Message_AffirmativeIsTheAccentOnTheRight_TheDefaultOnlyTakesEnterAndFocus() => Run(() =>
    {
        // A Yes/No box whose default is No: No is focused and takes Enter but stays plain; Yes, on the right, is the accent.
        var w = new MessageWindow("Remove it?", "c", MessageBoxButton.YesNo, MessageBoxImage.Warning, MessageBoxResult.No);
        WpfHost.ShowModeless(w, Backdrop.None);
        Sta.DoEvents();
        Assert.Equal(["_No", "_Yes"], w.ButtonsShown.Select(b => (string)b.Content)); // left to right
        var (no, yes) = (w.ButtonsShown[0], w.ButtonsShown[1]);
        Assert.Same(w.FindResource("DialogPrimaryButton"), yes.Style);
        Assert.Same(w.FindResource("DialogButton"), no.Style);
        Assert.True(no.IsDefault);
        Assert.False(yes.IsDefault);
        Assert.True(no.IsKeyboardFocused || no.IsFocused);
        w.Close();

        // OK / Cancel and Yes / No / Cancel: the affirmative is rightmost and the only accent.
        foreach (var set in new[] { MessageBoxButton.OKCancel, MessageBoxButton.YesNoCancel, MessageBoxButton.OK })
        {
            var m = new MessageWindow("t", "c", set, MessageBoxImage.None, MessageBoxResult.None);
            var shown = m.ButtonsShown;
            Assert.Same(m.FindResource("DialogPrimaryButton"), shown[^1].Style);
            Assert.All(shown.Take(shown.Count - 1), b => Assert.Same(m.FindResource("DialogButton"), b.Style));
        }
    });

    [Fact]
    public void Message_Confirm_AnswersWithAVerb_DestructiveDefaultsToCancel() => Run(() =>
    {
        var w = new MessageWindow("Remove “work”?", "Its settings move to Removed profiles.", "clauderoo", "_Remove", "Cancel",
            destructive: true, MessageBoxImage.Warning);
        WpfHost.ShowModeless(w, Backdrop.None);
        Sta.DoEvents();
        Assert.Equal(["Cancel", "_Remove"], w.ButtonsShown.Select(b => (string)b.Content));
        var (cancel, remove) = (w.ButtonsShown[0], w.ButtonsShown[1]);
        Assert.True(cancel.IsDefault && cancel.IsCancel); // Enter never destroys anything
        Assert.True(cancel.IsKeyboardFocused || cancel.IsFocused);
        Assert.Same(w.FindResource("DialogPrimaryButton"), remove.Style);
        Assert.Equal(Visibility.Visible, w.Heading.Visibility);
        Assert.Equal("Remove “work”?", w.Heading.Text);
        w.Close();

        Later(() => Click(Open<MessageWindow>().ButtonList.Single(b => b.Result == MessageBoxResult.OK).Button));
        Assert.True(Message.Confirm(null, null, "Delete it?", "_Delete", destructive: true));
        Later(() => Open<MessageWindow>().Close()); // Esc or the X: Cancel
        Assert.False(Message.Confirm(null, null, "Delete it?", "_Delete", destructive: true));
        Later(() =>
        {
            var m = Open<MessageWindow>();
            Assert.True(m.ButtonsShown[^1].IsDefault); // not destructive: the verb takes Enter
            Assert.Equal(Visibility.Collapsed, m.Heading.Visibility);
            Press(m.ButtonsShown[0]);
        });
        Assert.False(Message.Confirm(null, null, "Send it?", "_Send"));
    });

    [Fact]
    public void Message_TheAppCaption_LeavesTheBarToTheIcon_ButNamesTheWindow() => Run(() =>
    {
        var w = new MessageWindow("t", "clauderoo", MessageBoxButton.OK, MessageBoxImage.Information, MessageBoxResult.None);
        Assert.Equal("clauderoo", w.Title); // Alt+Tab and the screen reader
        Assert.Equal("", w.Bar.Title);
        var named = new MessageWindow("t", "Delete permanently", MessageBoxButton.OK, MessageBoxImage.None, MessageBoxResult.None);
        WpfHost.ShowModeless(named, Backdrop.None);
        Sta.DoEvents();
        Assert.Equal("Delete permanently", named.Bar.Title);
        named.Close();
    });

    [Theory]
    [InlineData("New name for 'work':", "New name for “work”")]
    [InlineData("Name for the copy of 'a-b':", "Name for the copy of “a-b”")]
    [InlineData("Profile name:", "Profile name")]
    [InlineData("Name", "Name")]
    public void Input_PromptReadsAsALabel(string prompt, string label) => Assert.Equal(label, InputDialog.LabelText(prompt));

    // ---------- hotkey ----------

    [Fact]
    public void Hotkey_StartsWithTheCurrentOne_OkWaitsForAKey() => Run(() =>
    {
        Assert.False(HotkeyDialog.ActivateOpen());
        Later(() =>
        {
            var d = Open<HotkeyDialog>();
            Assert.True(HotkeyDialog.ActivateOpen()); // a second click while it is open
            Assert.Equal("Ctrl+Alt+K", d.BoxText);
            Assert.False(d.OkEnabled);
            Assert.True(d.Cancel.IsCancel);
            Assert.True(d.Ok.IsDefault);
            Assert.Equal("Press a new shortcut", Name(d.Box));
            Press(d.Cancel);
        });
        Assert.Null(HotkeyDialog.Ask("Ctrl+Alt+K"));
        Assert.False(HotkeyDialog.ActivateOpen());
        Later(() =>
        {
            var d = Open<HotkeyDialog>();
            Assert.Equal("Off", d.BoxText); // a placeholder in Mute, not "(off)" as text (C-18)
            Assert.Equal(Token("Mute"), Brush(d.Box.Foreground));
            Assert.Same(System.Windows.Input.Cursors.Arrow, d.Box.Cursor);
            Assert.False(d.Box.IsReadOnlyCaretVisible);
            d.Record(new Hotkey(Keys.K, true, true, false, false));
            Assert.NotEqual(Token("Mute"), Brush(d.Box.Foreground)); // a real shortcut: the text colour
            d.Close();
        });
        Assert.Null(HotkeyDialog.Ask(null));
    });

    [Fact]
    public void Hotkey_CapturesAccepted_ExplainsRefused_LeavesEscAndTabAlone() => Run(() =>
    {
        Later(() =>
        {
            var d = Open<HotkeyDialog>();
            Assert.False(d.HandleKey(Keys.Escape, Keys.None, false));
            Assert.False(d.HandleKey(Keys.Tab, Keys.Shift, false));
            Assert.True(d.HandleKey(Keys.ControlKey, Keys.Control, false)); // a lone modifier: swallowed, nothing recorded
            Assert.False(d.OkEnabled);
            Assert.True(d.HandleKey(Keys.A, Keys.Shift, false));
            Assert.Equal("Add Ctrl, Alt or Win: Shift alone would break typing.", d.HintText);
            Assert.False(d.OkEnabled);
            Assert.True(d.HandleKey(Keys.F4, Keys.Alt, false));
            Assert.Equal("Alt+F4 closes windows. Choose another shortcut.", d.HintText);
            Assert.True(d.HandleKey(Keys.F12, Keys.Control | Keys.Shift, false));
            Assert.Equal("", d.HintText);
            Assert.Equal("Ctrl+Shift+F12", d.BoxText);
            Assert.True(d.OkEnabled);
            Click(d.Ok);
        });
        Assert.Equal("Ctrl+Shift+F12", HotkeyDialog.Ask(null));
    });

    [Fact]
    public void Hotkey_TurnOff_AnswersEmpty_Default_AnswersTheDefault() => Run(() =>
    {
        Later(() => Click(Open<HotkeyDialog>().Off));
        Assert.Equal("", HotkeyDialog.Ask("Ctrl+Alt+K"));
        Later(() => Click(Open<HotkeyDialog>().Default));
        Assert.Equal(Hotkey.Default, HotkeyDialog.Ask(""));
    });

    // ---------- input ----------

    private static readonly Func<string, string?> Rule = InputDialog.ProfileNameRule(["work"]);

    [Fact]
    public void Input_ChecksAsYouType_OkOnlyWhenAcceptable() => Run(() =>
    {
        Later(() =>
        {
            var d = Open<InputDialog>();
            Assert.Equal("New profile", d.Title);
            Assert.Equal("Profile name", Name(d.Box)); // the label's text: no colon (C-19)
            Assert.Equal("Profile name", d.PromptText);
            Assert.True(d.Ok.IsDefault);
            Assert.False(d.OkEnabled); // empty input is never acceptable
            Assert.Equal(InputDialog.ProfileNameHint, d.MessageText);

            d.InputText = "work";
            Assert.False(d.OkEnabled);
            Assert.Equal("There is already a profile named 'work'.", d.MessageText);
            d.InputText = "-x";
            Assert.Equal("Names can't start with -.", d.MessageText);
            d.InputText = "has space";
            Assert.Equal("Use only lowercase letters, digits and - (no spaces).", d.MessageText);
            Assert.False(d.OkEnabled);

            d.InputText = "  client-a  ";
            Assert.True(d.OkEnabled);
            Assert.Equal(InputDialog.ProfileNameHint, d.MessageText); // no error: the hint is back
            Click(d.Ok);
        });
        Assert.Equal("client-a", InputDialog.Ask("New profile", "Profile name:", null, null, Rule, InputDialog.ProfileNameHint, lowercase: true));
    });

    [Fact]
    public void Input_Lowercases_Prefills_AndOkNeverClosesWithABadValue() => Run(() =>
    {
        Later(() =>
        {
            var d = Open<InputDialog>();
            Assert.Equal("old", d.InputText);
            Assert.Equal("old", d.Box.SelectedText); // selected, so typing replaces it
            Assert.False(d.OkEnabled); // unchanged: nothing to say, nothing to save
            Assert.Equal(InputDialog.ProfileNameHint, d.MessageText); // no message of its own: the hint stays
            // Typed text is lowercased by the box itself (WPF applies CharacterCasing to typing, not to assignments).
            Assert.Equal(System.Windows.Controls.CharacterCasing.Lower, d.Box.CharacterCasing);
            d.InputText = "work";
            Click(d.Ok); // the button is disabled, but a click that gets through must not close it
            Assert.True(d.IsVisible);
            d.InputText = "fine";
            Click(d.Ok);
        });
        Assert.Equal("fine", InputDialog.Ask("Rename profile", "New name for 'old':", null, "old",
            InputDialog.ProfileNameRule(["work", "old"], "old"), InputDialog.ProfileNameHint, lowercase: true));
    });

    [Fact]
    public void Input_LowercasesThePrefill_WhenAsked() => Run(() =>
    {
        Later(() =>
        {
            var d = Open<InputDialog>();
            Assert.Equal("old-name", d.InputText);
            Press(d.Descendants<WpfButton>().Single(b => b.IsCancel));
        });
        Assert.Null(InputDialog.Ask("Rename", "Name:", null, "Old-Name", null, null, lowercase: true));
        Later(() =>
        {
            Assert.Equal("Old-Name", Open<InputDialog>().InputText);
            Press(Open<InputDialog>().Descendants<WpfButton>().Single(b => b.IsCancel));
        });
        Assert.Null(InputDialog.Ask("Rename", "Name:", null, "Old-Name"));
    });

    [Fact]
    public void Input_CancelAnswersNull_EscIsCancel_AndWithoutARuleAnythingGoes() => Run(() =>
    {
        Later(() =>
        {
            var d = Open<InputDialog>();
            Assert.Contains(d.Descendants<WpfButton>(), b => b.IsCancel && b.Content.ToString() == "Cancel");
            d.InputText = "x";
            Press(d.Descendants<WpfButton>().Single(b => b.IsCancel));
        });
        Assert.Null(InputDialog.Ask("t", "p"));
        Later(() => { Open<InputDialog>().InputText = "Any Thing"; Click(Open<InputDialog>().Ok); });
        Assert.Equal("Any Thing", InputDialog.Ask("t", "p"));
    });

    // ---------- use from Claude ----------

    [Fact]
    public void UseFromClaude_ShowsTheSameCommandAsTheCli() => Run(() =>
    {
        using var home = new TempHome();
        var pm = new ProfileManager(home.Paths, new FakeEnv(), () => DateTime.Now);
        var o = new StringWriter();
        Commands.Run(["mcp", "install"], o, new StringWriter(), pm, _ => 0, _ => 0, clipboard: _ => true);
        Assert.Contains(McpRegistration.Command(), o.ToString());

        var dlg = new UseFromClaudeDialog(McpRegistration.Command(), _ => true);
        Assert.Equal(McpRegistration.Command(), dlg.CommandText);
        Assert.Contains(McpRegistration.Explanation, dlg.ExplanationText);
        Assert.True(dlg.Command.IsReadOnly);
        Assert.Equal("Command to run", Name(dlg.Command));
    });

    [Fact]
    public void UseFromClaude_EnterInTheCommandBox_Copies() => Run(() =>
    {
        // A box that took Return would swallow Enter, and the default Copy button would never get it.
        string? copied = null;
        var dlg = new UseFromClaudeDialog("cmd text", s => { copied = s; return true; });
        MainShellTests.Show(dlg);
        try
        {
            MainShellTests.FocusIn(dlg, dlg.Command);
            MainShellTests.Press(System.Windows.Input.Key.Enter);
            Assert.Equal("cmd text", copied);
            Assert.Contains("Copied", dlg.StatusText);
        }
        finally { dlg.Close(); }
    });

    [Fact]
    public void UseFromClaude_Copy_UsesClipboard_FailureIsShown() => Run(() =>
    {
        string? copied = null;
        var dlg = new UseFromClaudeDialog("cmd text", s => { copied = s; return true; });
        Assert.Equal("", dlg.StatusText);
        dlg.Copy();
        Assert.Equal("cmd text", copied);
        Assert.Contains("Copied", dlg.StatusText);
        Assert.Equal(Token("Ok"), Brush(dlg.Status.Foreground));

        var failing = new UseFromClaudeDialog("cmd text", _ => false);
        failing.Copy();
        Assert.Contains("couldn't", failing.StatusText, StringComparison.OrdinalIgnoreCase);
        Assert.Equal(Token("Warn"), Brush(failing.Status.Foreground));

        var throwing = new UseFromClaudeDialog("cmd text", _ => throw new InvalidOperationException());
        throwing.Copy();
        Assert.Contains("couldn't", throwing.StatusText, StringComparison.OrdinalIgnoreCase);
    });

    [Fact]
    public void UseFromClaude_CopyIsTheDefault_CloseIsEscape_CopyHasTheFocus() => Run(() =>
    {
        var dlg = new UseFromClaudeDialog("cmd text", _ => true);
        dlg.Left = -20000;
        dlg.Top = -20000;
        dlg.WindowStartupLocation = WindowStartupLocation.Manual;
        dlg.ShowActivated = false;
        WpfHost.ShowModeless(dlg, Backdrop.None);
        Sta.DoEvents();
        // The focus starts on Copy, nothing pre-selected (C-20); the command is code, in the code font.
        Assert.Equal("", dlg.Command.SelectedText);
        Assert.True(dlg.CopyButton.IsKeyboardFocused || dlg.CopyButton.IsFocused);
        Assert.Contains("Cascadia Mono", dlg.Command.FontFamily.Source);
        Assert.True(dlg.Command.IsReadOnly);
        Assert.Contains(dlg.Descendants<WpfButton>(), b => b.IsDefault && b.Content.ToString() == "_Copy");
        Assert.Contains(dlg.Descendants<WpfButton>(), b => b.IsCancel && b.Content.ToString() == "Close");
        dlg.Close();
    });
}

file static class Ext
{
    public static IEnumerable<T> Descendants<T>(this DependencyObject o) where T : DependencyObject
    {
        foreach (var c in LogicalTreeHelper.GetChildren(o).OfType<DependencyObject>())
        {
            if (c is T t) yield return t;
            foreach (var d in c.Descendants<T>()) yield return d;
        }
    }
}
