@echo off
setlocal
cd /d "%~dp0"
set "DOTNET=dotnet.exe"
if exist "..\.island-sdk\dotnet.exe" set "DOTNET=%CD%\..\.island-sdk\dotnet.exe"
if "%DOTNET%"=="dotnet.exe" if exist "%ProgramFiles%\dotnet\dotnet.exe" set "DOTNET=%ProgramFiles%\dotnet\dotnet.exe"
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
set "DOTNET_NOLOGO=1"
set "DOTNET_CLI_HOME=%CD%\..\obj\cli"
set "DOTNET_GENERATE_ASPNET_CERTIFICATE=false"
set "NUGET_PACKAGES=%CD%\..\obj\packages"
set "NUGET_HTTP_CACHE_PATH=%CD%\..\obj\nuget-http"
"%DOTNET%" publish MouseBattery.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o release --configfile ..\NuGet.Config
if errorlevel 1 exit /b 1
echo Published MouseBattery\release\MouseBattery.exe
