@echo off
setlocal
set "EXE=%~dp0src\DeskRegions\bin\x64\Debug\net8.0-windows\win-x64\DeskRegions.exe"
if not exist "%EXE%" (
  echo DeskRegions has not been built yet.
  echo Missing: %EXE%
  pause
  exit /b 1
)
start "" "%EXE%" --safe-mode
