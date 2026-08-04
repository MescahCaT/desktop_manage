@echo off
setlocal
title DeskRegions - Restore Windows Desktop
set "SCRIPT=%~dp0Restore-Windows-Desktop.ps1"

if not exist "%SCRIPT%" (
    echo ERROR: Restore script not found: %SCRIPT%
    echo.
    pause
    exit /b 1
)

powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%SCRIPT%"
set "EXITCODE=%ERRORLEVEL%"
echo.
if "%EXITCODE%"=="0" (
    echo Windows desktop recovery finished.
    echo This is a recovery script; it intentionally does not start DeskRegions.
    echo To start the application, run:
    echo   %~dp0Start-DeskRegions.cmd
) else (
    echo Restore failed. Exit code: %EXITCODE%
)
pause
exit /b %EXITCODE%
