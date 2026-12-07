<p align="center"><img src="docs/images/island-logo.png" width="96" height="96" alt="Island logo"></p>

# Island

Island is a desktop overlay for Windows 11. It puts media controls, clocks and other activities in a compact capsule and expands into a menu when you need it.

[Download for Windows 11 x64](https://github.com/smokelnkkkk/Island/releases/latest) · [Русская версия](docs/README.ru.md) · [Report a bug](https://github.com/smokelnkkkk/Island/issues)

| Main menu in Clear Glass | Timely in Tinted Glass |
| --- | --- |
| ![Island main menu with seven centered tiles](docs/images/main-menu.png) | ![Timely schedule showing one synthetic lesson](docs/images/timely.png) |

The screenshots show the Windows application. The schedule uses test data.

## Features

- Black, Clear Glass and Tinted Glass materials with configurable placement, size, motion and activity priorities.
- Media information and transport controls via Windows media sessions. Available actions depend on the player.
- Timer, stopwatch, idle clock, system volume, battery and USB events.
- Weather forecasts from Open-Meteo for a city you choose.
- CPU, RAM and GPU monitoring with history and optional warnings. Counter availability depends on the hardware and drivers.
- Bluetooth headphone connection and battery information where Windows exposes it.
- Optional Timely schedule and MouseBattery integrations. The menu adapts to the components present.

## Install, update or remove

1. On Windows 11 x64, download **Island-Setup-1.0.0-x64.exe** from [Releases](https://github.com/smokelnkkkk/Island/releases).
2. Compare the download's SHA-256 with the release notes. In PowerShell, run `Get-FileHash .\Island-Setup-1.0.0-x64.exe -Algorithm SHA256`.
3. Run the English or Russian installer and pick any optional components. The package installs for the current user without administrator privileges. Island and MouseBattery are self-contained. Timely uses the .NET Framework included with Windows 11.
4. Select any shortcuts or Windows sign-in startup you want. Island also exposes its startup switch in the app's settings.
5. To update or change components, rerun setup using the current install folder. Installed files and user data are stored separately.

**The installer is unsigned.** Windows can display a publisher or SmartScreen warning. Verify the source of the download and its checksum.

| Optional component | What it does |
| --- | --- |
| Timely | Windows schedule editor and desktop widget. Island displays the selected day and can pin the first lesson. New profiles have no lessons. Existing compatible profiles are reused. |
| MouseBattery | Tray app and Island notifications for the Attack Shark R1 2.4 GHz receiver. Readings depend on receiver reports and use 10% increments. Bluetooth battery reporting, wired operation and other mice are outside this component's supported scope. |

To uninstall, open **Settings → Apps → Installed apps**, find **Island**, and select **Uninstall**. You can keep Island settings and the weather cache. Timely and MouseBattery data is retained.

## Build from source

Use Windows 11 x64 and the [.NET 10 SDK](https://dotnet.microsoft.com/download/dotnet/10.0). The release build uses SDK **10.0.404**. Run from the repository root.

~~~powershell
dotnet run --project .\Tests\Island.Tests.csproj -c Release
dotnet build .\Island.csproj -c Release
dotnet build .\MouseBattery\MouseBattery.csproj -c Release
.\Timely\build.cmd .\artifacts\timely test
~~~

For the installer, use [Inno Setup 6.7.4](https://jrsoftware.org/inno-setup/downloads) and PowerShell 7. Pass the full compiler path if `ISCC.exe` is outside `PATH`. The result is written to `artifacts/installer`.

~~~powershell
.\installer\build.ps1 -InnoCompiler (Get-Command ISCC.exe).Source
~~~

The installer test uses temporary directories and refuses to run on an account with a registered Island installation.

~~~powershell
.\Tests\Installer.Tests.ps1 -Installer .\artifacts\installer\Island-Setup-1.0.0-x64.exe
~~~

## Architecture

| Path | Responsibility |
| --- | --- |
| `Core/` | Activity ordering and lifetime, settings, clock and data models. |
| `Platform/` | Windows providers, Open-Meteo, tray, startup registration and installed-component discovery. |
| `UI/` and `App*.cs` | WPF capsule, settings, menu layout and application coordination. |
| `Timely/` and `MouseBattery/` | Independent Windows components with separate data and entry points. |
| `installer/` and `Tests/` | Windows packaging and automated checks. |

## Limits and privacy

The app interface is primarily in Russian. Media commands, hardware counters and Bluetooth battery data depend on the information Windows and the source expose. The package includes Windows versions for x64.

Weather queries send the selected city search phrase or coordinates to Open-Meteo. Settings, the weather cache and component profiles are stored in the current user's local application data.

Use Issues to propose features or report bugs. Include the app version, Windows build and steps to reproduce. Follow the security policy for private vulnerability reports. [Issues](https://github.com/smokelnkkkk/Island/issues) · [Contributing](CONTRIBUTING.md) · [Security](SECURITY.md)

## License

Copyright © 2026 smokelnk. Island, MouseBattery and the bundled Windows source for Timely use MIT for project-owned code and assets. [MIT License](LICENSE) · [Third-party notices](THIRD-PARTY-NOTICES.md)
