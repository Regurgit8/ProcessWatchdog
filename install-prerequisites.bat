@echo off
setlocal EnableExtensions

echo Installing build prerequisites for Native AOT...
echo.
echo 1/2 .NET 9 SDK
winget install Microsoft.DotNet.SDK.9 --accept-package-agreements --accept-source-agreements
echo.
echo 2/2 Visual Studio 2022 Build Tools (C++ toolchain)
winget install Microsoft.VisualStudio.2022.BuildTools --accept-package-agreements --accept-source-agreements --override "--wait --passive --add Microsoft.VisualStudio.Workload.VCTools --includeRecommended"
echo.
echo Done. Open a new terminal, then run compile.bat
pause
