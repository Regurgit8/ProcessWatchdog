@echo off
setlocal EnableExtensions

rem One-click Native AOT build for ProcessWatchdog
set "DOTNET=%ProgramFiles%\dotnet\dotnet.exe"
if not exist "%DOTNET%" (
    echo ERROR: .NET SDK not found at "%DOTNET%"
    echo Install it with: winget install Microsoft.DotNet.SDK.9
    pause
    exit /b 1
)

echo.
echo ========================================
echo  ProcessWatchdog - Native AOT Build
echo ========================================
echo.

cd /d "%~dp0"

echo Restoring packages...
"%DOTNET%" restore
if errorlevel 1 goto :failed

echo Publishing native executable (Release, win-x64)...
"%DOTNET%" publish -c Release -r win-x64 -o publish --no-restore
if errorlevel 1 (
    echo.
    echo If you see "Platform linker not found", run install-prerequisites.bat first.
    goto :failed
)

echo.
echo ========================================
echo  BUILD SUCCEEDED
echo ========================================
echo.
echo Output: %~dp0publish\ProcessWatchdog.exe
for %%A in ("publish\ProcessWatchdog.exe") do echo Size:   %%~zA bytes
echo.
echo Copy ProcessWatchdog.exe anywhere on Windows 11 - no runtime needed.
echo Settings are saved as watchdog.cfg next to the exe.
echo.
pause
exit /b 0

:failed
echo.
echo BUILD FAILED. See errors above.
pause
exit /b 1
