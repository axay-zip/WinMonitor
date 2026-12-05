# MonitorHub

MonitorHub is a native Windows desktop application for bringing local computer, network, and (in later phases) smart-home monitoring into one approachable workspace. It uses C#, .NET 10, WinUI 3, SQLite, a replaceable provider architecture, and a separate Windows monitoring service.

> **Status:** Phase 1 foundation plus selected Phase 2, 3, 6 and 7 foundations are implemented. Builds and tests are verified on Windows x64. This is an early functional build, not a complete monitoring platform. The scope below says exactly what works and what remains.

## Screenshots and preview

The concept image illustrates the approved Metro-influenced visual direction; its numbers are illustrative. It is not a running-app screenshot. Capture and replace with a verified app screenshot before release.

![MonitorHub overview concept](docs/screenshots/monitorhub-overview-concept.png)

## Implemented features

- Native WinUI 3 shell with Mica, Fluent controls, adaptive navigation, light and dark theme.
- Overview tiles, persisted dashboard widget visibility, empty/loading states, and local computer page.
- Windows CPU utilization, RAM, fixed-drive capacity, and only hardware sensors returned by LibreHardwareMonitor. Missing/unsupported readings remain explicitly unavailable; no fake sensor values.
- GPU/board sensor data when the hardware/provider exposes it. Coverage varies by model, driver, permissions, and provider support; AMD/NVIDIA coverage is not universal.
- Manual SNMP target test for SNMPv2c and SNMPv3, encrypted per-user profile storage (DPAPI), and saved profiles.
- Separate Windows service, local named-pipe UI communication, configurable history retention, SQLite metric history, basic metric alert rules, deduplication/cooldown/hysteresis, recovery and acknowledgement.
- History, Alerts, and dashboard customization pages.
- WiX-based x64 bootstrapper and MSI project; setup installs a self-contained app and LocalService monitoring engine, creates Start Menu shortcuts, and preserves user data on uninstall. Firewall rules are not created.

## Scope and limitations

This build does **not** yet implement SNMP interface polling/OID walks/device discovery, SNMP monitoring profiles, or network discovery. SNMP currently performs a system-object connectivity test and saves credentials securely. The alert UI supports its current rules store; rule coverage and notification channels are basic. Home Assistant, MQTT, internet checks, remote MonitorHub Agents, Linux/Raspberry Pi Node Exporter integration, full chart selection/widget arrangement, configuration export/restore, and CPU per-core/process/service/S.M.A.R.T. metrics are not implemented. Do not infer completion from navigation entries. No clean-machine installer execution, SmartScreen reputation, code signing, or hardware/SNMP interoperability test is claimed.

## Supported platforms

- Desktop and monitoring service: Windows x64, minimum target Windows 10 version 1809 (build 17763); Windows 11 recommended.
- Build: Windows x64, .NET SDK 10.0.404 from `global.json`, Windows SDK reference packages, network access for restore.
- Linux/Raspberry Pi are not yet monitored in this build.

## Requirements

- Development: Windows x64, .NET SDK 10.0.404, Windows SDK targeting pack 10.0.26100, and NuGet access.
- Running the app directly: Windows x64. The app is self-contained for .NET and Windows App SDK when published by the installer.
- Installing the service-based setup requires administrator approval for machine-wide service registration. Ordinary use of the UI/local metrics does not require admin elevation; some hardware sensors may be unavailable without elevated/provider-specific permissions.

## Installation

Build the setup bundle (Windows only):

```powershell
dotnet restore MonitorHub.sln --locked-mode
dotnet build Installer/MonitorHub.Setup/MonitorHub.Setup.wixproj -c Release
```

The output is `Installer/MonitorHub.Setup/bin/Release/MonitorHub-Setup.exe`. Run it and accept the Windows Installer elevation prompt to register the automatic LocalService engine. The bundled MSI is under `Installer/MonitorHub.Installer/bin/Release/`. The setup is currently unsigned. Installer validation is suppressed for WiX ICE checks because current self-contained runtime satellite resources trigger ICE language-ID/length errors; validate on clean Windows before publishing.

To remove the application, use Windows Settings > Apps > Installed apps. The installer does not remove MonitorHub databases and configuration under the user profile and ProgramData, so they are preserved.

## Run from source

```powershell
dotnet restore MonitorHub.sln --locked-mode
dotnet run --project src/MonitorHub.App/MonitorHub.App.csproj -p:Platform=x64
```

When running from source without the service installed, the app samples local metrics while it remains open. The separate engine runs continuously after installation.

## Build and tests

```powershell
dotnet restore MonitorHub.sln --locked-mode
dotnet build MonitorHub.sln -c Release -p:Platform=x64 --no-restore
dotnet test MonitorHub.sln -c Release -p:Platform=x64 --no-build --no-restore
dotnet build Installer/MonitorHub.Setup/MonitorHub.Setup.wixproj -c Release
```

Tests use placeholder data and temporary SQLite databases; they do not require physical SNMP devices. WiX packaging is separate from the solution build to avoid nested publish races. CI builds the solution and tests; setup signing and clean-OS installer validation require release infrastructure.

## Configuration

No environment variables are currently read; see [`.env.example`](.env.example). The application stores per-user settings, SNMP profiles and history in `%LOCALAPPDATA%\MonitorHub\monitorhub.db`. The service stores system metric history and alert state in `%ProgramData%\MonitorHub\monitoring.db`. Retention defaults to 30 days and is configurable in Settings (1–365 days). Secrets for saved SNMP targets are protected with DPAPI for the current Windows user; they are not included in logs or service IPC.

### Short usage example

Open **My Computer** to see collected CPU, memory, storage and available sensor data. Open **Devices > Add SNMP device**, enter a target and credentials, and select **Test and save**. SNMP test credentials are cleared from the form after the response. Change history retention or theme under **Settings**.

## Architecture

```mermaid
flowchart LR
  UI[WinUI 3 desktop app] -->|ACL-protected local named pipe| Engine[Windows monitoring service]
  UI --> UserDB[(Per-user SQLite: settings, SNMP profiles, UI history)]
  Engine --> SystemDB[(ProgramData SQLite: metrics, rules, alert events)]
  Engine --> Provider[Metric provider interfaces]
  Provider --> Win[Windows APIs and LibreHardwareMonitor]
  UI --> SNMP[SNMP v2c/v3 connectivity probe]
```

`MonitorHub.Core` holds metric, alert, and persistence contracts. `MonitorHub.WindowsProviders` implements local Windows collection and SNMP probe. `MonitorHub.Engine` owns long-running collection, retention, alert evaluation and protected local IPC. `MonitorHub.App` is the native UI. Integration providers are isolated so subsequent devices can be added without coupling to pages.

## Troubleshooting

- **Restore fails:** check NuGet connectivity and rerun `dotnet restore MonitorHub.sln --locked-mode`.
- **WinUI/XAML generated-code errors:** run `dotnet clean MonitorHub.sln -p:Platform=x64`, restore, and rebuild.
- **Service is unavailable:** check Windows Services for MonitorHub Engine and review Windows Application logs. The UI falls back to local collection where possible.
- **SNMP test fails:** confirm target address, port, version/security mode, firewall, and read access. The current probe only reads the standard system object identifier; it does not walk interfaces/OIDs.
- **Sensor shows unavailable:** the provider or hardware did not report a valid sensor. Availability varies; a zero is shown only when the collector reports a real zero.
- **Installer does not start:** verify Windows x64 / build 17763+, and use the unsigned build only for local evaluation. SmartScreen may warn.
- **Settings/history reset:** deleting `%LOCALAPPDATA%\MonitorHub\monitorhub.db` deletes saved UI data and protected SNMP profiles. The engine database lives under ProgramData and is separate.

## Contributing

Keep monitoring sources behind provider interfaces, collect integrations only after user selection/consent, never log secrets, pin dependency versions, and update `THIRD-PARTY-NOTICES.md`, `licenses/` and the SBOM when adding dependencies. Use mock devices and placeholder credentials in tests. Build and run tests using the commands above. See [`.github/CONTRIBUTING.md`](.github/CONTRIBUTING.md) if present; otherwise open a focused pull request with reproduction steps.

## License

Original MonitorHub code is MIT-licensed; see [`LICENSE`](LICENSE). Third-party components retain their own terms in [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md) and [`licenses/`](licenses/).

## Acknowledgements

See the full dependency inventory and project links in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Major projects: [Windows App SDK / WinUI 3](https://github.com/microsoft/WindowsAppSDK), [.NET](https://github.com/dotnet), [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor), [SharpSnmpLib](https://github.com/lextudio/sharpsnmplib), [SQLitePCL.raw](https://github.com/ericsink/SQLitePCL.raw), [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet), [WiX Toolset](https://github.com/wixtoolset/wix), and [xUnit](https://github.com/xunit/xunit).

## Manual publishing checklist

- Verify exact package notices and redistribution rights against the final installer payload; resolve every **VERIFY** entry in THIRD-PARTY-NOTICES.
- Review WiX Toolset OSMF terms for the project’s build and distribution circumstances.
- Test Windows Defender and SmartScreen on clean Windows systems; sign the installer and binaries.
- Validate MSI/EXE installation, service permissions/recovery, upgrade, uninstall and data preservation on clean OS images. WiX ICE validation is currently suppressed.
- Test SNMPv3 interoperability with supported equipment and verify credential handling end to end.
- Test AMD/NVIDIA sensors across representative hardware and drivers; document unsupported values.
- Review IPC ACLs, service security, filesystem ACLs, and firewall behavior (no firewall rule is currently added).
- Perform independent security and licensing reviews; test release build and installer.
