using System.Windows.Automation;
using Clauderoo.Tray;

namespace Clauderoo.Core.Tests;

// The Sharing page's "Choose what's shared…" picker (ExclusionPicker) and the words for a shared item's state
// (SharingText). Kept from SharingDialogTests when the Sharing window was deleted (T17); the window's own tests are
// SharingPageTests' now.
[Collection(WpfCollection.Name)]
public class ExclusionPickerTests
{
    [Fact]
    public void Picker_UntickedAreExcluded_MissingOnesListed() => Sta.RunWpf(() =>
    {
        var p = ExclusionPicker.CreateForTest("skills", ["a", "b"], ["b", "gone"]);
        var list = p.EntriesForTest;
        Assert.Equal(3, list.Count);
        Assert.True(list[0].IsChecked);
        Assert.False(list[1].IsChecked);
        Assert.Equal("gone  (not in home)", list[2].Text);
        Assert.Equal(["b", "gone"], p.Excluded);

        list[1].IsChecked = true;
        list[2].IsChecked = true;
        list[0].IsChecked = false;
        Assert.Equal(["a"], p.Excluded);
    });

    [Fact]
    public void Picker_Titled_Named_AndSaysWhenHomeHasNothing() => Sta.RunWpf(() =>
    {
        var p = ExclusionPicker.CreateForTest("skills", [], []);
        Assert.Equal("Choose what's shared: skills", p.Title);
        Assert.True(p.EmptyVisibleForTest);
        Assert.Equal("skills", AutomationProperties.GetName((System.Windows.DependencyObject)p.FindName("Entries")));
        Assert.Empty(p.Excluded);

        Assert.False(ExclusionPicker.CreateForTest("skills", ["a"], []).EmptyVisibleForTest);
    });

    [Fact]
    public void Picker_ShownInTheWindow_ListsEachEntryAsACheckBox() => Sta.RunWpf(() =>
    {
        var p = ExclusionPicker.CreateForTest("plugins", ["x@m", "my_plugin@m"], ["x@m"]);
        p.Left = -20000;
        p.Top = -20000;
        p.ShowActivated = false;
        p.ShowInTaskbar = false;
        p.WindowStartupLocation = System.Windows.WindowStartupLocation.Manual;
        WpfHost.ShowModeless(p, Backdrop.None);
        Sta.DoEvents();
        try
        {
            var boxes = Descendants<System.Windows.Controls.CheckBox>(p).ToList();
            Assert.Equal(2, boxes.Count);
            Assert.False(boxes[0].IsChecked);
            Assert.True(boxes[1].IsChecked);
            // An underscore in a name stays an underscore (it isn't an access key).
            var texts = Descendants<System.Windows.Controls.TextBlock>(boxes[1]).Select(t => t.Text).ToList();
            Assert.Contains("my_plugin@m", texts);
        }
        finally { p.Close(); }
    });

    [Fact]
    public void Picker_EveryCheckBoxIsATabStop_AndSpaceTicksIt() => Sta.RunWpf(() =>
    {
        var p = ExclusionPicker.CreateForTest("skills", ["a", "b", "c"], ["b"]);
        WpfWindowTestUtil.ShowOffScreen(p);
        try
        {
            var boxes = Descendants<System.Windows.Controls.CheckBox>(p).ToList();
            Assert.Equal(3, boxes.Count);
            Assert.All(boxes, b => Assert.True(b.Focusable && b.IsTabStop));
            boxes[0].Focus();
            boxes[0].MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.Next));
            Assert.Same(boxes[1], System.Windows.Input.FocusManager.GetFocusedElement(p));
            boxes[1].MoveFocus(new System.Windows.Input.TraversalRequest(System.Windows.Input.FocusNavigationDirection.Next));
            Assert.Same(boxes[2], System.Windows.Input.FocusManager.GetFocusedElement(p));

            Assert.False(boxes[1].IsChecked); // "b" is left out
            boxes[1].Focus();
            WpfWindowTestUtil.PressKey(boxes[1], System.Windows.Input.Key.Space);
            Assert.True(boxes[1].IsChecked);
            Assert.Empty(p.Excluded);

            WpfWindowTestUtil.PressKey(boxes[0], System.Windows.Input.Key.Space);
            Assert.Equal(["a"], p.Excluded);
        }
        finally { p.Close(); }
    });

    [Fact]
    public void Picker_OkAndCancelAreDefaultAndCancel() => Sta.RunWpf(() =>
    {
        var p = ExclusionPicker.CreateForTest("skills", ["a"], []);
        WpfWindowTestUtil.ShowOffScreen(p);
        try
        {
            var buttons = Descendants<System.Windows.Controls.Button>(p).Where(b => b.Content is string).ToList();
            Assert.True(buttons.Single(b => (string)b.Content == "OK").IsDefault);
            Assert.True(buttons.Single(b => (string)b.Content == "Cancel").IsCancel);
        }
        finally { p.Close(); }
    });

    [Fact]
    public void Text_PluginsSayTurnedOff()
    {
        var s = new SharedItemStatus("plugins", SharedKind.Folder, ShareState.Excluding, ["x@m", "y@m"], true, true);
        Assert.Equal("Shared, 2 plugins turned off", SharingText.State(s));
        Assert.Equal("x@m, y@m", SharingText.Detail(s));
    }

    private static IEnumerable<T> Descendants<T>(System.Windows.DependencyObject root) where T : System.Windows.DependencyObject
    {
        for (var i = 0; i < System.Windows.Media.VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = System.Windows.Media.VisualTreeHelper.GetChild(root, i);
            if (child is T t) yield return t;
            foreach (var d in Descendants<T>(child)) yield return d;
        }
    }

    [Fact]
    public void Empty_IsSaidInsideTheCard_AndNoHelpLeavesNoGap() => Sta.RunWpf(() =>
    {
        var p = ExclusionPicker.CreateForTest("skills", [], []);
        // C-28: the empty text sits where the list would be, inside the card, in Mute; an empty help line is collapsed.
        Assert.NotNull(FindAncestor<System.Windows.Controls.Border>(p.EmptyForTest, b => b.Style == p.FindResource("Card")));
        Assert.Equal(((System.Windows.Media.SolidColorBrush)p.FindResource("Mute")).Color,
            ((System.Windows.Media.SolidColorBrush)p.EmptyForTest.Foreground).Color);
        Assert.False(p.HelpVisibleForTest);
    });

    private static T? FindAncestor<T>(System.Windows.DependencyObject d, Func<T, bool> match) where T : System.Windows.DependencyObject
    {
        for (var p = System.Windows.LogicalTreeHelper.GetParent(d); p != null; p = System.Windows.LogicalTreeHelper.GetParent(p))
            if (p is T t && match(t)) return t;
        return null;
    }
}
