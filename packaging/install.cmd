@echo off
setlocal
rem Installs clauderoo from this folder, and the .NET 10 Desktop Runtime first if it's missing. See install.ps1.
rem Bypass applies to this one script only: a downloaded .ps1 can't run under Windows' default policy.
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0install.ps1" %*
set "code=%errorlevel%"
rem Double-clicked, the window would close before the result could be read.
echo.
<nul set /p "=Press any key to close this window . . ."
pause >nul
echo.
exit /b %code%
