@echo off
setlocal
set "hostBuildOption="
if /I "%~1"=="-CsOnly" set "hostBuildOption=-CsOnly"
if not exist "%~dp0MotorHost.exe" goto build
if defined hostBuildOption goto run
if not exist "%~dp0tools\DSLogicBridge.exe" goto build
goto run
:build
if not exist "%~dp0tools\BuildAll.ps1" (
  echo Portable package is incomplete. Extract the full ZIP again.
  pause
  exit /b 1
)
powershell.exe -NoProfile -ExecutionPolicy Bypass -File "%~dp0tools\BuildAll.ps1" %hostBuildOption%
if errorlevel 1 (
  pause
  exit /b 1
)
:run
start "" "%~dp0MotorHost.exe"
