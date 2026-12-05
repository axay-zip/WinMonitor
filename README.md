# MonitorHub

MonitorHub is a native Windows desktop application for bringing computer, network, and smart-home monitoring into one calm, approachable workspace. It is being built incrementally with C#, .NET 10, WinUI 3, and SQLite.

> **Current status: Phase 1 foundation.** The native shell, responsive overview, navigation, persistent light/dark theme preference, and SQLite preference store are implemented. Device collection, charts, integrations, alerts, history, background service, and installer are not implemented yet. The UI intentionally shows empty or unavailable states instead of invented sensor readings.

## Screenshots and preview

The concept image shows the approved Metro-influenced visual direction; its numbers are illustrative and are not real measurements. A running application screenshot will replace the placeholder after the dashboard is visually verified on a clean Windows install.

![MonitorHub overview concept](docs/screenshots/monitorhub-overview-concept.png)

## Features in Phase 1

- Native WinUI 3 desktop application with Windows title bar and Mica backdrop.
- Sidebar navigation for Overview, My Computer, Devices, Network, Smart Home, Dashboards, Alerts, History, Integrations, and Settings.
- Metro-inspired status tiles within a restrained Fluent layout.
- Adaptive overview grid that reflows between four, two, and one column; WinUI NavigationView can collapse to its compact pane.
- Dark theme toggle in Settings. The choice is saved in the per-user SQLite database and applied immediately.
- Explicit empty states. No hardware or connectivity value is presented until a real provider supplies it.
- Small core library with a replaceable theme-preference store interface.

## Planned capabilities

Remote Windows/Linux/Raspberry Pi monitoring; local CPU/GPU/memory/storage sensors; SNMP v2c/v3; Home Assistant; MQTT; network and website checks; metric retention; alert rules; service/agent; installer and backup/restore are planned phases. They must not be treated as present in this build.

## Supported platforms

- **Development:** Windows x64 with .NET SDK 10.0.404 or a later 10.0 patch, Windows SDK 10.0.26100, and the stable Windows App SDK 2.7.0 package.
- **Application target:** Windows 10 build 17763 or later (Windows 11 recommended). The application currently builds for x64; ARM64 and x86 are declared in the project template but have not been validated.
- No Linux/macOS desktop UI target. Linux and Raspberry Pi support will be through remote agents or Node Exporter integration in later phases.

## Requirements

- Windows 10 1809 (build 17763) or later for the eventual application target.
- .NET SDK 10.0.404 (pinned in `global.json`), NuGet access for restore, and Windows SDK reference packages.
- Windows App SDK 2.7.0 NuGet dependency. The current development build is unpackaged and uses self-contained Windows App SDK deployment; a user-facing installer is not yet configured.
- Visual Studio 2022/2026 with Windows App SDK tools is optional for editing; the command line build is documented below.

## Install / run

There is no installer in Phase 1. From a Windows PowerShell terminal at the repository root:

```powershell
dotnet restore MonitorHub.sln --locked-mode
dotnet run --project src/MonitorHub.App/MonitorHub.App.csproj -p:Platform=x64
```

The Phase 1 development build is unpackaged and self-contained for the Windows App SDK. A user-facing setup executable, shortcuts, clean uninstall, and configuration backup are planned for the deployment phase.

The application stores its local preferences under `%LOCALAPPDATA%\MonitorHub\monitorhub.db`. No credentials or network configuration are used in Phase 1.

## Build and test

```powershell
dotnet restore MonitorHub.sln
dotnet build MonitorHub.sln -c Debug -p:Platform=x64
dotnet test tests/MonitorHub.Core.Tests/MonitorHub.Core.Tests.csproj -c Debug
```

The test suite uses temporary SQLite files and placeholder state; it requires no network equipment. UI automation and installer tests remain future work. Direct and transitive package versions are locked in each project's `packages.lock.json`.

## Configuration

Phase 1 has no environment variables. `.env.example` records that explicitly. Theme preference is stored locally in SQLite; [`config/example-settings.json`](src/MonitorHub.App/config/example-settings.json) shows the non-secret schema shape only. Future integrations will put secrets in Windows Credential Manager or DPAPI-protected storage rather than plaintext settings files. Example integration configuration can be added as each provider is implemented.

### Short usage example

Run MonitorHub, open **Settings**, and switch **Dark theme** on or off. The selected appearance is applied immediately and retained the next time the application starts.

## Architecture

```mermaid
flowchart LR
  UI[WinUI 3 desktop shell / MVVM] --> Core[MonitorHub.Core interfaces]
  Core --> DB[(SQLite per-user database)]
  UI -. later phases .-> Engine[Separate monitoring engine]
  Engine -. provider interfaces .-> Integrations[Hardware / SNMP / Agent / HA / MQTT]
```

The desktop UI is structured separately from the core preferences/persistence code. The eventual monitoring engine remains a separate process/service and will communicate with the desktop through protected local IPC. Providers will implement narrow interfaces so hardware and integration support can grow without coupling it to the UI. Phase 1 only establishes this boundary for preferences; it does not ship a monitoring engine or IPC endpoint.

## Troubleshooting

- **NuGet restore fails:** check NuGet network access, then run `dotnet restore MonitorHub.sln` again.
- **WinUI XAML generated-code errors:** run `dotnet clean MonitorHub.sln -p:Platform=x64`, then restore and build. Do not commit `bin/` or `obj/` output.
- **App cannot start:** confirm the Windows App SDK runtime is present, or launch using Visual Studio packaged-app debugging. Runtime provisioning is not yet part of an installer.
- **Theme preference is reset:** close the app before deleting `%LOCALAPPDATA%\MonitorHub\monitorhub.db`; deleting it removes all saved local preferences.
- **A metric reads “Not collected”:** this is expected in Phase 1. No sensor collector is connected yet.

## Contributing

Contributions are welcome. Keep provider integrations behind interfaces, avoid collecting data without user consent, do not commit credentials or personal paths, pin NuGet dependencies, include license/notice updates for new dependencies, and add tests with placeholder data. Build and test with the commands above before opening a pull request.

## License

Original MonitorHub code is provided under the MIT License. Third-party components retain their own licenses; see [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md) and [`licenses/`](licenses/).

## Acknowledgements

- [Windows App SDK / WinUI 3](https://github.com/microsoft/WindowsAppSDK) — native UI framework.
- [Microsoft.Data.Sqlite](https://github.com/dotnet/efcore) — SQLite data access.
- [SQLitePCL.raw](https://github.com/ericsink/SQLitePCL.raw) — SQLite provider/native engine package.
- [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) — MVVM observable base for Settings.
- [xUnit](https://github.com/xunit/xunit) — automated tests.
- [Microsoft WinApp CLI templates](https://github.com/microsoft/WindowsAppSDK/tree/main/dev/Templates/Dotnet) — initial project scaffolding.

## Manual publishing checklist

- Verify every third-party license and notice against the exact shipped package versions, especially the Windows App SDK and its bundled notices.
- Confirm redistribution rights for the Windows App SDK runtime, .NET runtime, SQLite native binary, and all installer payloads.
- Test Windows Defender and SmartScreen behavior on clean Windows installations.
- Sign the installer and application binaries with a production certificate.
- Test SNMPv3 interoperability and secure credential handling when those phases are implemented.
- Test AMD/NVIDIA sensor compatibility across supported hardware; report missing sensors as unsupported/unavailable.
- Review Windows service permissions, IPC security, and any firewall configuration before enabling a service.
- Review Smart Home credential handling and consent flows before shipping those connectors.
- Complete an independent security review and test a release build and installer/uninstaller on clean Windows systems.
