using System.Text;
using Clauderoo.Tray;

namespace Clauderoo.Core.Tests;

/// <summary>Offering to install Claude Code when it's missing: the tray's check, desktop shortcuts and the installer window.</summary>
public class ClaudeInstallTests
{
    [Fact]
    public void Check_ClaudeInstalled_PassesWithoutAsking()
    {
        var asked = 0;
        Assert.True(new ClaudeCheck(() => @"C:\bin\claude.exe", () => { asked++; return true; }, () => { }).Ready());
        Assert.Equal(0, asked);
    }

    [Fact]
    public void Check_Missing_Declined_InstallsNothing()
    {
        var installed = 0;
        Assert.False(new ClaudeCheck(() => null, () => false, () => installed++).Ready());
        Assert.Equal(0, installed);
    }

    [Fact]
    public void Check_Missing_Accepted_OpensTheInstaller_AndStillDoesNotStart()
    {
        var installed = 0;
        Assert.False(new ClaudeCheck(() => null, () => true, () => installed++).Ready());
        Assert.Equal(1, installed);
    }

    [Fact]
    public void Shortcut_ClaudeMissing_RunsNothing_AndShowsNoError()
    {
        var ran = 0;
        var errors = new List<string>();
        var args = new[] { "--launch", "terminal", "work", @"C:\code" };
        var code = ShortcutLaunch.Run(args, _ => { ran++; return (0, ""); }, errors.Add, claudeReady: () => false);
        Assert.Equal(1, code);
        Assert.Equal(0, ran);
        Assert.Empty(errors); // the install offer was the message
    }

    [Fact]
    public void Shortcut_ClaudeInstalled_RunsTheCli()
    {
        var ran = 0;
        var code = ShortcutLaunch.Run(["--launch", "terminal", "work", @"C:\code"], _ => { ran++; return (0, ""); }, _ => { },
            claudeReady: () => true);
        Assert.Equal(0, code);
        Assert.Equal(1, ran);
    }

    [Fact]
    public void InstallerWindow_RunsAnthropicsInstaller_InAPowerShellOfItsOwn()
    {
        var psi = ClaudeInstaller.WindowStartInfo();
        Assert.Equal("powershell.exe", psi.FileName);
        Assert.False(psi.CreateNoWindow);
        var i = psi.ArgumentList.IndexOf("-EncodedCommand");
        var script = Encoding.Unicode.GetString(Convert.FromBase64String(psi.ArgumentList[i + 1]));
        Assert.Equal(ClaudeInstaller.WindowScript(), script);
        // Anthropic's script ends with `exit`: it must not run in the window's own PowerShell, or the window closes.
        Assert.Contains("powershell.exe -NoProfile -ExecutionPolicy Bypass -Command 'irm https://claude.ai/install.ps1 | iex'", script);
        Assert.Contains("Read-Host", script);
    }

    [Fact]
    public async Task InstallerWindow_ScriptIsValidPowerShell()
    {
        // Parsed only, never run: running it would install Claude Code.
        var b64 = Convert.ToBase64String(Encoding.Unicode.GetBytes(ClaudeInstaller.WindowScript()));
        var check = $"$null = [ScriptBlock]::Create([Text.Encoding]::Unicode.GetString([Convert]::FromBase64String('{b64}'))); 'parsed'";
        var psi = new System.Diagnostics.ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var arg in new[] { "-NoProfile", "-NonInteractive", "-Command", check }) psi.ArgumentList.Add(arg);
        using var p = System.Diagnostics.Process.Start(psi)!;
        var err = p.StandardError.ReadToEndAsync();
        var output = (await p.StandardOutput.ReadToEndAsync()).Trim();
        await p.WaitForExitAsync();
        Assert.True(output == "parsed", await err);
    }

    [Fact]
    public void MissingText_SaysWhatToRun()
    {
        Assert.Contains("Claude Code isn't installed", ClaudeInstaller.MissingText);
        Assert.Contains("irm https://claude.ai/install.ps1 | iex", ClaudeInstaller.MissingText);
    }
}
