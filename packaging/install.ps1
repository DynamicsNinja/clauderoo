<#
.SYNOPSIS
    Installs clauderoo from the unzipped release folder, first installing the .NET 10 Desktop Runtime if it's missing.
.DESCRIPTION
    clauderoo's programs need the .NET 10 Desktop Runtime and can't start without it, so this script checks for it
    first. If it's missing, it installs it with winget, or else downloads Microsoft's installer and runs it after
    checking that Microsoft signed it. If Claude Code isn't installed, it offers to install it with Anthropic's
    installer. Then it runs `clauderoo.exe install`.
    Double-click install.cmd next to this file to run it.
.PARAMETER NoTray
    Don't start the tray app after installing (passes --no-tray to clauderoo.exe install).
.PARAMETER NoClaude
    Don't offer to install Claude Code.
#>
[CmdletBinding()]
param([switch]$NoTray, [switch]$NoClaude)

$ErrorActionPreference = 'Stop'
$RuntimeName = 'Microsoft.WindowsDesktop.App'
$RuntimeMajor = 10
$WingetId = 'Microsoft.DotNet.DesktopRuntime.10'
$DownloadUrl = 'https://aka.ms/dotnet/10.0/windowsdesktop-runtime-win-x64.exe'
$ManualUrl = 'https://dotnet.microsoft.com/download/dotnet/10.0'
$ClaudeScriptUrl = 'https://claude.ai/install.ps1'
$ClaudeDocsUrl = 'https://code.claude.com/docs/en/setup'

# The folders an x64 app looks in for .NET, in the order Windows' app host uses them.
function Get-DotnetRoots {
    $roots = @()
    foreach ($name in 'DOTNET_ROOT_X64', 'DOTNET_ROOT') {
        $value = [Environment]::GetEnvironmentVariable($name)
        if ($value) { $roots += $value }
    }
    foreach ($key in 'HKLM:\SOFTWARE\WOW6432Node\dotnet\Setup\InstalledVersions\x64',
                     'HKLM:\SOFTWARE\dotnet\Setup\InstalledVersions\x64') {
        $item = Get-ItemProperty -Path $key -Name InstallLocation -ErrorAction SilentlyContinue
        if ($item -and $item.InstallLocation) { $roots += $item.InstallLocation }
    }
    $programFiles = if ($env:ProgramW6432) { $env:ProgramW6432 } else { $env:ProgramFiles }
    $roots += Join-Path $programFiles 'dotnet'
    $roots | ForEach-Object { $_.TrimEnd('\') } | Select-Object -Unique
}

# True when one of the roots has a 10.x Windows Desktop Runtime.
function Test-DesktopRuntime([string[]]$Roots = (Get-DotnetRoots)) {
    foreach ($root in $Roots) {
        $dir = Join-Path $root "shared\$RuntimeName"
        if (-not (Test-Path -LiteralPath $dir)) { continue }
        foreach ($version in Get-ChildItem -LiteralPath $dir -Directory) {
            if ($version.Name -match '^(\d+)\.' -and [int]$Matches[1] -eq $RuntimeMajor) { return $true }
        }
    }
    $false
}

function Install-DesktopRuntime {
    if (Get-Command winget -ErrorAction SilentlyContinue) {
        Write-Host "Installing the .NET $RuntimeMajor Desktop Runtime with winget..."
        winget install --id $WingetId --exact --silent --accept-package-agreements --accept-source-agreements
        if (Test-DesktopRuntime) { return }
        Write-Host "winget didn't install it, so it will be downloaded from Microsoft instead."
    }

    $exe = Join-Path ([IO.Path]::GetTempPath()) "clauderoo-windowsdesktop-runtime-$RuntimeMajor-win-x64.exe"
    Write-Host "Downloading the .NET $RuntimeMajor Desktop Runtime from Microsoft (about 60 MB)..."
    $ProgressPreference = 'SilentlyContinue' # the progress bar makes Invoke-WebRequest very slow in Windows PowerShell
    try {
        Invoke-WebRequest -Uri $DownloadUrl -OutFile $exe -UseBasicParsing
        $sig = Get-AuthenticodeSignature -FilePath $exe
        if ($sig.Status -ne 'Valid' -or $sig.SignerCertificate.Subject -notmatch 'O=Microsoft Corporation') {
            throw "The downloaded runtime installer isn't signed by Microsoft, so it wasn't run."
        }
        Write-Host 'Windows will ask for permission to install it.'
        $p = Start-Process -FilePath $exe -ArgumentList '/install', '/passive', '/norestart' -Wait -PassThru
        # 3010: installed, restart needed later. 1638: a newer version is already installed.
        if ($p.ExitCode -notin 0, 3010, 1638) { throw "The runtime installer stopped with exit code $($p.ExitCode)." }
    }
    catch { throw "$($_.Exception.Message) Install the .NET $RuntimeMajor Desktop Runtime from $ManualUrl, then run install.cmd again." }
    finally { Remove-Item -LiteralPath $exe -ErrorAction SilentlyContinue }

    if (-not (Test-DesktopRuntime)) {
        throw "The .NET $RuntimeMajor Desktop Runtime still isn't installed. Install it from $ManualUrl, then run install.cmd again."
    }
}

# The PATH this window has, then the machine and user PATH Windows has now (an install since it opened is in those).
function Get-CurrentPath {
    @($env:Path, [Environment]::GetEnvironmentVariable('Path', 'Machine'), [Environment]::GetEnvironmentVariable('Path', 'User')) -join ';'
}

# True when claude.exe or claude.cmd (npm's) is in one of the PATH folders.
function Test-ClaudeCode([string]$Path = (Get-CurrentPath)) {
    foreach ($dir in $Path -split ';') {
        $dir = [Environment]::ExpandEnvironmentVariables($dir.Trim().Trim('"'))
        if (-not $dir) { continue }
        foreach ($name in 'claude.exe', 'claude.cmd') {
            try { if (Test-Path -LiteralPath (Join-Path $dir $name) -PathType Leaf) { return $true } }
            catch { } # a malformed PATH entry
        }
    }
    $false
}

# Asks first; runs Anthropic's installer in a PowerShell of its own, because it ends with `exit`.
# A failure here doesn't stop clauderoo's own install.
function Install-ClaudeCode {
    $answer = Read-Host "Claude Code isn't installed. Install it now with Anthropic's installer ($ClaudeScriptUrl)? [Y/n]"
    if ($answer -match '^\s*n') {
        Write-Host "Skipped. Install Claude Code before you start a profile: $ClaudeDocsUrl"
        return
    }
    powershell.exe -NoProfile -ExecutionPolicy Bypass -Command "irm $ClaudeScriptUrl | iex"
    if ($LASTEXITCODE -ne 0) {
        Write-Host "Claude Code's installer didn't finish. clauderoo will still be installed; install Claude Code later: $ClaudeDocsUrl" -ForegroundColor Yellow
    }
}

# What to do after a successful install, so the window doesn't end on a bare PATH message. A first install sets
# clauderoo up and opens its window (clauderoo.exe install does both), so the next step is a profile.
function Get-NextStep([switch]$NoTray, [bool]$HadSettings) {
    if ($HadSettings) { return "Your profiles and settings are kept. Open a new terminal to use 'cr'." }
    if ($NoTray) {
        return "Next: open a new terminal and run 'cr manage' to add a profile, or 'cr import <file>' for one a colleague exported."
    }
    "Next: in the clauderoo window that opened, add a profile, or import one a colleague exported " +
        "(Settings, Import profiles). Later, find clauderoo in the notification area, next to the clock."
}

# Dot-sourcing (as the tests do) only defines the functions.
if ($MyInvocation.InvocationName -eq '.') { return }

try {
    Write-Host 'Installing clauderoo...'
    Write-Host ''
    $cli = Join-Path $PSScriptRoot 'clauderoo.exe'
    if (-not (Test-Path -LiteralPath $cli)) {
        throw "clauderoo.exe isn't next to install.ps1. Unzip the whole release, then run install.cmd from that folder."
    }
    if (Test-DesktopRuntime) { Write-Host ".NET $RuntimeMajor Desktop Runtime found." }
    else { Install-DesktopRuntime }

    if (-not $NoClaude) {
        if (Test-ClaudeCode) { Write-Host 'Claude Code found.' }
        else { Install-ClaudeCode }
    }

    $hadSettings = Test-Path -LiteralPath (Join-Path $env:USERPROFILE '.clauderoo\config.json')
    $installArgs = @('install')
    if ($NoTray) { $installArgs += '--no-tray' }
    & $cli @installArgs
    $code = $LASTEXITCODE
    Write-Host ''
    if ($code -ne 0) {
        Write-Host "clauderoo wasn't installed: see the message above." -ForegroundColor Red
        exit $code
    }
    Write-Host 'Done: clauderoo is installed.' -ForegroundColor Green
    Write-Host (Get-NextStep -NoTray:$NoTray -HadSettings $hadSettings)
    exit 0
}
catch {
    Write-Host $_.Exception.Message -ForegroundColor Red
    exit 1
}
