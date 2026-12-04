using System.Runtime.InteropServices;

namespace Clauderoo.Core.Tests;

public class DesktopShortcutTests
{
    [Fact] public void Arguments_Terminal() =>
        Assert.Equal(["--launch", "terminal", "work", @"C:\src\app"], DesktopShortcut.Arguments(ShortcutKind.Terminal, "work", @"C:\src\app"));
    [Fact] public void Arguments_VsCode() =>
        Assert.Equal("code", DesktopShortcut.Arguments(ShortcutKind.VsCode, "work", @"C:\x")[1]);
    [Fact] public void Arguments_VsCodeStartClaude() =>
        Assert.Equal(["--launch", "code", "w", @"C:", "--claude"], DesktopShortcut.Arguments(ShortcutKind.VsCode, "w", @"C:", true));
    [Fact] public void Arguments_TerminalIgnoresStartClaude() =>
        Assert.Equal(4, DesktopShortcut.Arguments(ShortcutKind.Terminal, "w", @"C:", true).Count);
    [Fact] public void Arguments_TerminalPrevious() =>
        Assert.Equal(["--launch", "terminal", "w", @"C:", "--previous", "last"], DesktopShortcut.Arguments(ShortcutKind.Terminal, "w", @"C:", previous: "last"));
    [Fact] public void Arguments_VsCodeClaudePrevious() =>
        Assert.Equal(["--launch", "code", "w", @"C:", "--claude", "--previous", "ask"], DesktopShortcut.Arguments(ShortcutKind.VsCode, "w", @"C:", true, "ask"));
    [Fact] public void Arguments_VsCodeNoClaude_NoPrevious() =>
        Assert.Equal(["--launch", "code", "w", @"C:"], DesktopShortcut.Arguments(ShortcutKind.VsCode, "w", @"C:", false, "ask"));
    [Theory, InlineData("maybe"), InlineData(""), InlineData("resume")]
    public void Arguments_UnknownPrevious_Throws(string previous) =>
        Assert.Throws<ArgumentException>(() => DesktopShortcut.Arguments(ShortcutKind.Terminal, "w", @"C:", previous: previous));
    [Fact] public void Arguments_PreviousAnyCase_WrittenLowerCase() =>
        Assert.Equal("last", DesktopShortcut.Arguments(ShortcutKind.Terminal, "w", @"C:", previous: "LAST")[^1]);
    [Fact] public void Write_UnknownPrevious_ThrowsBeforeWriting()
    {
        var lnk = Path.Combine(Path.GetTempPath(), $"cr-test-{Guid.NewGuid():N}", "x.lnk");
        Assert.Throws<ArgumentException>(() =>
            DesktopShortcut.Write(lnk, ShortcutKind.Terminal, "w", @"C:\", @"C:\x\clauderoow.exe", previous: "maybe"));
        Assert.False(Directory.Exists(Path.GetDirectoryName(lnk)));
    }
    [Theory, InlineData("terminal", ShortcutKind.Terminal), InlineData("CODE", ShortcutKind.VsCode)]
    public void TryParseKind_Known(string s, ShortcutKind k) { Assert.True(DesktopShortcut.TryParseKind(s, out var got)); Assert.Equal(k, got); }
    [Fact] public void TryParseKind_Unknown() => Assert.False(DesktopShortcut.TryParseKind("cursor", out _));
    [Fact] public void DefaultName_SaysWhatItOpens_AndTheFolderName()
    {
        Assert.Equal("Terminal · work · app", DesktopShortcut.DefaultName(ShortcutKind.Terminal, "work", @"C:\src\app\"));
        Assert.Equal("VS Code · work · app", DesktopShortcut.DefaultName(ShortcutKind.VsCode, "work", @"C:\src\app"));
    }
    [Fact] public void DefaultName_DriveRoot() =>
        Assert.Equal("Terminal · work · C", DesktopShortcut.DefaultName(ShortcutKind.Terminal, "work", @"C:\"));
    [Theory, InlineData("a<b>c", "a_b_c"), InlineData("  x.  ", "x"), InlineData("...", "Claude"), InlineData("<>", "__")]
    public void SafeFileName_Cleans(string input, string expected) => Assert.Equal(expected, DesktopShortcut.SafeFileName(input));
    [Theory, InlineData("con", "con_"), InlineData("CON", "CON_"), InlineData("con.txt", "con_.txt"), InlineData("Aux", "Aux_"),
     InlineData("nul .x", "nul_ .x"), InlineData("COM1", "COM1_"), InlineData("lpt9.a.b", "lpt9_.a.b"),
     InlineData("COM0", "COM0"), InlineData("console", "console"), InlineData("com10", "com10")]
    public void SafeFileName_GuardsReservedDeviceNames(string input, string expected) =>
        Assert.Equal(expected, DesktopShortcut.SafeFileName(input));

    [Fact] public void TrayExe_RunningTray_Wins()
    {
        var local = Path.Combine(Path.GetTempPath(), "clauderoo-tx-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(Path.Combine(local, "clauderoo"));
            File.WriteAllText(Path.Combine(local, "clauderoo", "clauderoow.exe"), "");
            var dev = @"C:\dev\bin\Clauderoow.exe";
            Assert.Equal(dev, DesktopShortcut.TrayExe(dev, local, @"C:\dev\bin"));
        }
        finally { try { Directory.Delete(local, true); } catch { } }
    }

    [Fact] public void TrayExe_NotATray_UsesInstalledThenBaseDir()
    {
        var local = Path.Combine(Path.GetTempPath(), "clauderoo-tx-" + Guid.NewGuid().ToString("N"));
        try
        {
            var cli = @"C:\dev\bin\clauderoo.exe";
            Assert.Equal(Path.Combine(@"C:\dev\bin", "clauderoow.exe"), DesktopShortcut.TrayExe(cli, local, @"C:\dev\bin"));
            Directory.CreateDirectory(Path.Combine(local, "clauderoo"));
            var installed = Path.Combine(local, "clauderoo", "clauderoow.exe");
            File.WriteAllText(installed, "");
            Assert.Equal(installed, DesktopShortcut.TrayExe(cli, local, @"C:\dev\bin"));
            Assert.Equal(installed, DesktopShortcut.TrayExe(null, local, @"C:\dev\bin"));
        }
        finally { try { Directory.Delete(local, true); } catch { } }
    }

    [Fact] public void Write_BadPathChars_ThrowsClauderooException() =>
        Assert.Throws<ClauderooException>(() => DesktopShortcut.Write("bad|name?.lnk", ShortcutKind.Terminal, "p", @"C:\a", @"C:\x.exe"));

    [Fact] public void PathFor_AddsLnk() =>
        Assert.Equal(@"D:\Desk\Claude · w · a.lnk", DesktopShortcut.PathFor(@"D:\Desk", "Claude · w · a"));

    [DllImport("shell32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern IntPtr CommandLineToArgvW(string lpCmdLine, out int numArgs);
    [DllImport("kernel32.dll")] private static extern IntPtr LocalFree(IntPtr h);

    /// <summary>Splits like Windows does for the launched exe: a dummy argv[0] is prefixed and dropped.</summary>
    private static string[] SplitArgs(string commandLine)
    {
        var argv = CommandLineToArgvW("x.exe " + commandLine, out var n);
        Assert.NotEqual(IntPtr.Zero, argv);
        try
        {
            return Enumerable.Range(1, n - 1).Select(i => Marshal.PtrToStringUni(Marshal.ReadIntPtr(argv, i * IntPtr.Size))!).ToArray();
        }
        finally { LocalFree(argv); }
    }

    // Round trip through a real .lnk (temp dir): spaces, &, ·, and a drive root.
    [Theory]
    [InlineData(ShortcutKind.Terminal, @"C:\My Projects\a&b · c"), InlineData(ShortcutKind.Terminal, @"C:\"),
     InlineData(ShortcutKind.Terminal, @"C:\My Dir\"), InlineData(ShortcutKind.VsCode, @"C:\My Projects\a&b · c")]
    public void Write_Read_RoundTrip(ShortcutKind kind, string dir)
    {
        var tmp = Path.Combine(Path.GetTempPath(), "clauderoo-lnk-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tmp);
            var exe = Path.Combine(tmp, "clauderoow.exe");
            File.WriteAllText(exe, "");
            var lnk = Path.Combine(tmp, "sub", "t.lnk"); // directory is created if missing
            DesktopShortcut.Write(lnk, kind, "my profile", dir, exe);

            var info = DesktopShortcut.Read(lnk);
            Assert.Equal(exe, info.Target);
            Assert.Equal(exe, info.IconPath);
            Assert.Equal(0, info.IconIndex);
            Assert.Equal(dir, info.WorkingDir);
            Assert.Equal(["--launch", DesktopShortcut.KindArgument(kind), "my profile", dir], SplitArgs(info.Arguments));
            // Not the tray's identity: the taskbar must not count a launch as clauderoo and switch to its window. Its own
            // per-shortcut identity, so several shortcuts can be pinned side by side.
            Assert.Equal(DesktopShortcut.AppIdFor(kind, "my profile", dir), info.AppUserModelId);
            Assert.StartsWith(DesktopShortcut.LaunchAppId + ".", info.AppUserModelId);
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }

    [Fact]
    public void Write_WithIconPath_UsesIt()
    {
        var tmp = Path.Combine(Path.GetTempPath(), "clauderoo-lnk-" + Guid.NewGuid().ToString("N"));
        try
        {
            Directory.CreateDirectory(tmp);
            var exe = Path.Combine(tmp, "clauderoow.exe");
            File.WriteAllText(exe, "");
            var ico = Path.Combine(tmp, "code-ocean.ico");
            File.WriteAllText(ico, "");
            var lnk = Path.Combine(tmp, "i.lnk");
            DesktopShortcut.Write(lnk, ShortcutKind.Terminal, "p", tmp, exe, iconPath: ico);
            var info = DesktopShortcut.Read(lnk);
            Assert.Equal(ico, info.IconPath);
            Assert.Equal(0, info.IconIndex);

            var lnk2 = Path.Combine(tmp, "j.lnk");
            DesktopShortcut.Write(lnk2, ShortcutKind.Terminal, "p", tmp, exe);
            Assert.Equal(exe, DesktopShortcut.Read(lnk2).IconPath);
        }
        finally { try { Directory.Delete(tmp, true); } catch { } }
    }
}
