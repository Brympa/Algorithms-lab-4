@echo off
setlocal DisableDelayedExpansion

set "proj=%~dp0src\AlgorithmsLab.Desktop\AlgorithmsLab.Desktop.csproj"
set "app=%~dp0src\AlgorithmsLab.Desktop\bin\Release\net10.0-windows\AlgorithmsLab.Desktop.exe"
set "extra="

if /i "%~1"=="--no-build" (
    if exist "%app%" goto launch
)
if /i "%~1"=="--build" set "extra=--no-incremental"
if /i "%~1"=="--rebuild" set "extra=--no-incremental"

:build
where dotnet.exe >nul 2>&1
if errorlevel 1 (
    echo The .NET 10 SDK is required to build this project.
    pause
    exit /b 1
)
echo Building Algorithms Lab...
dotnet build "%proj%" -c Release --nologo -v:minimal -m:1 -p:UseSharedCompilation=false %extra%
if errorlevel 1 goto failed

:launch
if not exist "%app%" goto failed
start "" "%app%"
if errorlevel 1 goto failed
exit /b 0

:failed
echo Failed to build or launch Algorithms Lab.
pause
exit /b 1
