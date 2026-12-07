@echo off
setlocal
set "TIMELY_OUTPUT=%~f1"
if not defined TIMELY_OUTPUT set "TIMELY_OUTPUT=%~dp0..\artifacts\timely"
pushd "%~dp0"

set "TIMELY_FRAMEWORK=%SystemRoot%\Microsoft.NET\Framework64\v4.0.30319"
set "TIMELY_WINMD=%SystemRoot%\System32\WinMetadata"
if not exist "%TIMELY_FRAMEWORK%\csc.exe" goto missing_tools
if not exist "%TIMELY_WINMD%\Windows.UI.winmd" goto missing_tools
if not exist "%TIMELY_OUTPUT%" mkdir "%TIMELY_OUTPUT%"
if errorlevel 1 goto failed

set "TIMELY_COMMON=/nologo /utf8output /codepage:65001 /platform:x64 /langversion:5 /warnaserror+ /optimize+"
set "TIMELY_RESOURCES=/resource:default-schedule.json,Timely.schedule.json /resource:src\DeveloperPanel.xaml,Timely.DeveloperPanel.xaml /resource:src\GlassControls.xaml,Timely.GlassControls.xaml"
call :compile Timely.MainProgram Timely.exe
if errorlevel 1 goto failed
call :compile Timely.Program TimelyWidget.exe
if errorlevel 1 goto failed
if /i "%~2"=="test" (
  call :compile Timely.ProfileTests Timely.ProfileTests.exe exe tests\ProfileTests.cs
  if errorlevel 1 goto failed
  "%TIMELY_OUTPUT%\Timely.ProfileTests.exe"
  if errorlevel 1 goto failed
)
popd
exit /b 0

:compile
set "TIMELY_TARGET=%3"
if not defined TIMELY_TARGET set "TIMELY_TARGET=winexe"
"%TIMELY_FRAMEWORK%\csc.exe" %TIMELY_COMMON% ^
  /lib:"%TIMELY_FRAMEWORK%\WPF" ^
  /r:WindowsBase.dll,PresentationCore.dll,PresentationFramework.dll,System.Xaml.dll,System.Runtime.Serialization.dll,System.Xml.dll,System.Xml.Linq.dll,System.Drawing.dll,System.Windows.Forms.dll,UIAutomationTypes.dll,System.Runtime.dll,System.Runtime.WindowsRuntime.dll ^
  /r:"%TIMELY_WINMD%\Windows.UI.winmd","%TIMELY_WINMD%\Windows.Data.winmd","%TIMELY_WINMD%\Windows.Foundation.winmd" ^
  %TIMELY_RESOURCES% /target:%TIMELY_TARGET% /main:%1 /out:"%TIMELY_OUTPUT%\%2" /win32manifest:src\widget.manifest src\*.cs %4
exit /b %errorlevel%

:missing_tools
echo Timely requires the Windows x64 .NET Framework compiler and Windows metadata.
:failed
popd
exit /b 1
