@echo off
setlocal
where pwsh.exe >nul 2>nul
if not errorlevel 1 (
  pwsh.exe -NoProfile -STA -File "%~dp0launcher.ps1" %*
  exit /b %errorlevel%
)
powershell.exe -NoProfile -STA -ExecutionPolicy Bypass -File "%~dp0launcher.ps1" %*
exit /b %errorlevel%
