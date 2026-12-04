using System.Diagnostics;
using System.Text;

namespace Clauderoo.Core;

/// <summary>
/// Installing Claude Code with Anthropic's own installer, for someone who doesn't have it yet. It always runs in a
/// visible PowerShell window the user asked for, and in a PowerShell of its own: Anthropic's script ends with
/// <c>exit</c>, which would also end whatever script ran it.
/// </summary>
public static class ClaudeInstaller
{
    public const string ScriptUrl = "https://claude.ai/install.ps1";
    public const string DocsUrl = "https://code.claude.com/docs/en/setup";

    /// <summary>What Anthropic's docs tell Windows users to run in PowerShell.</summary>
    public const string Command = "irm " + ScriptUrl + " | iex";

    /// <summary>The script of the installer window: runs <see cref="Command"/> in a child PowerShell, then says what's next.</summary>
    public static string WindowScript() => $$"""
        $Host.UI.RawUI.WindowTitle = 'Installing Claude Code'
        Write-Host "Installing Claude Code with Anthropic's installer ({{ScriptUrl}})..."
        Write-Host ''
        powershell.exe -NoProfile -ExecutionPolicy Bypass -Command '{{Command}}'
        Write-Host ''
        if ($LASTEXITCODE -eq 0) {
            Write-Host 'Claude Code is installed. Start your profile from clauderoo again.' -ForegroundColor Green
        } else {
            Write-Host "The installer didn't finish (exit code $LASTEXITCODE). Other ways to install Claude Code: {{DocsUrl}}" -ForegroundColor Red
        }
        Write-Host ''
        Read-Host 'Press Enter to close this window' | Out-Null
        """;

    /// <summary>A new console window running <see cref="WindowScript"/> (encoded, so no quoting can break it).</summary>
    public static ProcessStartInfo WindowStartInfo()
    {
        var psi = new ProcessStartInfo("powershell.exe") { UseShellExecute = false, CreateNoWindow = false };
        foreach (var a in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-EncodedCommand",
                     Convert.ToBase64String(Encoding.Unicode.GetBytes(WindowScript())) })
            psi.ArgumentList.Add(a);
        return psi;
    }

    /// <summary>Why a start failed when claude is missing: what to run, for the CLI and the shortcut's message box.</summary>
    public const string MissingText =
        "Claude Code isn't installed ('claude' was not found on PATH). Install it by running this in PowerShell, then try again:\n  " + Command;
}
