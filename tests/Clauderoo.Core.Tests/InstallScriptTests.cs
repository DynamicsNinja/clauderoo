using System.Diagnostics;

namespace Clauderoo.Core.Tests;

/// <summary>
/// packaging/install.ps1, the release zip's installer. Only its checks run here, against fake folders:
/// the script is dot-sourced, which defines its functions without installing anything.
/// </summary>
public class InstallScriptTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "clauderoo-installps1-" + Guid.NewGuid().ToString("N"));

    public InstallScriptTests() => Directory.CreateDirectory(_dir);

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch (IOException) { }
    }

    private static string Script()
    {
        for (var d = new DirectoryInfo(AppContext.BaseDirectory); d != null; d = d.Parent)
            if (File.Exists(Path.Combine(d.FullName, "clauderoo.slnx"))) return Path.Combine(d.FullName, "packaging", "install.ps1");
        throw new InvalidOperationException("clauderoo.slnx not found above the test folder.");
    }

    private string Root(string name, params string[] runtimes)
    {
        var root = Path.Combine(_dir, name);
        foreach (var r in runtimes) Directory.CreateDirectory(Path.Combine(root, "shared", r));
        Directory.CreateDirectory(root);
        return root;
    }

    private static string Run(string command)
    {
        var psi = new ProcessStartInfo("powershell.exe")
        {
            UseShellExecute = false, CreateNoWindow = true,
            RedirectStandardOutput = true, RedirectStandardError = true,
        };
        foreach (var a in new[] { "-NoProfile", "-NonInteractive", "-ExecutionPolicy", "Bypass", "-Command",
                     $". '{Script().Replace("'", "''")}'; {command}" })
            psi.ArgumentList.Add(a);
        using var p = Process.Start(psi)!;
        var err = p.StandardError.ReadToEndAsync();
        var output = p.StandardOutput.ReadToEnd().Trim();
        p.WaitForExit();
        Assert.True(p.ExitCode == 0, err.Result);
        return output;
    }

    private static string Quote(string s) => "'" + s.Replace("'", "''") + "'";

    [Theory]
    [InlineData(new[] { @"Microsoft.WindowsDesktop.App\10.0.15" }, true)]
    [InlineData(new[] { @"Microsoft.WindowsDesktop.App\10.2.0", @"Microsoft.WindowsDesktop.App\8.0.11" }, true)]
    [InlineData(new[] { @"Microsoft.WindowsDesktop.App\9.0.4" }, false)]
    [InlineData(new[] { @"Microsoft.WindowsDesktop.App\100.0.0" }, false)]
    [InlineData(new[] { @"Microsoft.NETCore.App\10.0.15" }, false)] // the base runtime alone can't run WPF
    [InlineData(new string[0], false)]
    public void TestDesktopRuntime_LooksForA10xDesktopRuntime(string[] runtimes, bool expected)
    {
        var root = Root("dotnet", runtimes);
        Assert.Equal(expected.ToString(), Run($"Test-DesktopRuntime -Roots {Quote(root)}"));
    }

    [Fact]
    public void TestDesktopRuntime_FindsItInAnyRoot()
    {
        var empty = Root("empty");
        var full = Root("full", @"Microsoft.WindowsDesktop.App\10.0.15");
        Assert.Equal("True", Run($"Test-DesktopRuntime -Roots {Quote(Path.Combine(_dir, "missing"))},{Quote(empty)},{Quote(full)}"));
    }

    [Theory]
    [InlineData("claude.exe", true)]
    [InlineData("claude.cmd", true)] // npm's
    [InlineData("claude.txt", false)]
    [InlineData(null, false)]
    public void TestClaudeCode_LooksInEveryPathFolder(string? file, bool expected)
    {
        var empty = Root("empty");
        var bin = Root("bin");
        if (file != null) File.WriteAllText(Path.Combine(bin, file), "");
        var path = $"{empty};;\"{bin}\";{Path.Combine(_dir, "missing")}";
        Assert.Equal(expected.ToString(), Run($"Test-ClaudeCode -Path {Quote(path)}"));
    }

    [Fact]
    public void TestClaudeCode_AFolderNamedClaudeExeIsNotIt()
    {
        var bin = Root("bin");
        Directory.CreateDirectory(Path.Combine(bin, "claude.exe"));
        Assert.Equal("False", Run($"Test-ClaudeCode -Path {Quote(bin)}"));
    }

    [Theory]
    [InlineData("-HadSettings $true", "Your profiles and settings are kept")]
    [InlineData("-HadSettings $false", "in the clauderoo window that opened, add a profile")]
    [InlineData("-HadSettings $false -NoTray", "run 'cr manage'")]
    public void GetNextStep_SaysWhatToDoAfterInstalling(string args, string expected) =>
        Assert.Contains(expected, Run($"Get-NextStep {args}"));

    [Fact]
    public void GetNextStep_NoTray_DoesNotPointAtTheWindow() =>
        Assert.DoesNotContain("window that opened", Run("Get-NextStep -HadSettings $false -NoTray"));

    [Fact]
    public void DotSourcing_DefinesTheFunctionsWithoutInstalling() =>
        Assert.Equal("ok", Run("'ok'"));
}
