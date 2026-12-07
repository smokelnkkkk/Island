@echo off
setlocal
cd /d "%~dp0"
set "DOTNET=dotnet.exe"
if exist ".island-sdk\dotnet.exe" set "DOTNET=%CD%\.island-sdk\dotnet.exe"
if exist "%ProgramFiles%\dotnet\dotnet.exe" if not exist ".island-sdk\dotnet.exe" set "DOTNET=%ProgramFiles%\dotnet\dotnet.exe"
set "DOTNET_CLI_TELEMETRY_OPTOUT=1"
set "DOTNET_NOLOGO=1"
set "DOTNET_CLI_HOME=%CD%\obj\cli"
set "DOTNET_GENERATE_ASPNET_CERTIFICATE=false"
set "NUGET_PACKAGES=%CD%\obj\packages"
set "NUGET_HTTP_CACHE_PATH=%CD%\obj\nuget-http"
"%DOTNET%" --version
if errorlevel 1 (
  echo Install the .NET 10 SDK or extract it to .island-sdk.
  exit /b 1
)
"%DOTNET%" restore Tests\Island.Tests.csproj --configfile NuGet.Config
if errorlevel 1 exit /b 1
"%DOTNET%" run --project Tests\Island.Tests.csproj -c Release --no-restore
if errorlevel 1 exit /b 1
set "ISLAND_RID=%~1"
if not defined ISLAND_RID set "ISLAND_RID=win-x64"
if /i not "%ISLAND_RID%"=="win-x64" if /i not "%ISLAND_RID%"=="win-arm64" (
  echo Supported runtimes: win-x64, win-arm64.
  exit /b 1
)
"%DOTNET%" restore Island.csproj -r %ISLAND_RID% -p:SelfContained=true -p:PublishSingleFile=true --configfile NuGet.Config
if errorlevel 1 exit /b 1
set "ISLAND_OUTPUT=%~2"
if not defined ISLAND_OUTPUT set "ISLAND_OUTPUT=artifacts\island"
"%DOTNET%" publish Island.csproj -c Release -r %ISLAND_RID% --self-contained true --no-restore -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o "%ISLAND_OUTPUT%"
if errorlevel 1 exit /b 1
echo Published "%ISLAND_OUTPUT%\Island.exe"
