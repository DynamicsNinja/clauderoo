using Clauderoo.Tray;

namespace Clauderoo.Core.Tests;

[Collection(WpfCollection.Name)]
public class UpdateFormTests
{
    [Fact]
    public void StatusText_IsVisible_NotSqueezedToNothing() => Sta.RunWpf(() =>
    {
        // Never the network: the window is told not to look for the latest version, and shown at its first step instead.
        var form = new UpdateForm("nobody-xyz/none-xyz", () => { }) { AutoStart = false };
        form.Left = -20000;
        form.Top = -20000;
        form.WindowStartupLocation = System.Windows.WindowStartupLocation.Manual;
        form.ShowActivated = false;
        WpfHost.ShowModeless(form);
        form.Step("Looking for the latest version…", $"You have {AppVersion.Current}.");
        Sta.DoEvents();
        var labels = new[] { form.Status, form.Detail };
        Assert.All(labels, l =>
        {
            Assert.True(l.Text.Length > 0);
            Assert.True(l.ActualWidth > 100, $"'{l.Text}' is {l.ActualWidth}px wide");
            Assert.True(l.ActualHeight > 0);
        });
        form.Close();
        Assert.True(form.IsClosed);
    });

    [Fact]
    public void Buttons_CancelIsEscape_UpdateNowStartsHidden() => Sta.RunWpf(() =>
    {
        var form = new UpdateForm("nobody-xyz/none-xyz", () => { }) { AutoStart = false };
        Assert.True(form.CloseButton.IsCancel);
        Assert.Equal("Cancel", form.CloseButton.Content);
        Assert.Equal(System.Windows.Visibility.Collapsed, form.Go.Visibility);
        Assert.Contains("_Update now", form.Go.Content.ToString());
        Assert.Equal("Update progress", System.Windows.Automation.AutomationProperties.GetName(form.Bar));
        Assert.Equal("clauderoo — Update", form.Title);
    });
}
