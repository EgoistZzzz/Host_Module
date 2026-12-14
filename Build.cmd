@echo off
setlocal
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\BuildAll.ps1" -Test -Package %*
set "hostBuildExit=%ERRORLEVEL%"
if not "%hostBuildExit%"=="0" (
  echo Build failed. See the message above and dist\build-logs.
  pause
)
exit /b %hostBuildExit%
