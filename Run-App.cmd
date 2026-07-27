@echo off
setlocal

powershell.exe -NoLogo -NoProfile -ExecutionPolicy Bypass -File "%~dp0Run-App.ps1" %*
set "LAUNCH_EXIT_CODE=%ERRORLEVEL%"

if not "%LAUNCH_EXIT_CODE%"=="0" (
    echo.
    echo The launcher stopped with exit code %LAUNCH_EXIT_CODE%.
    echo Review the error above, then press any key to close this window.
    pause >nul
)

exit /b %LAUNCH_EXIT_CODE%

