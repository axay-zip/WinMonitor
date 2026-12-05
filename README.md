# MonitorHub

MonitorHub is a native Windows desktop application for bringing local computer, network, and (in later phases) smart-home monitoring into one approachable workspace. It uses C#, .NET 10, WinUI 3, SQLite, a replaceable provider architecture, and a separate Windows monitoring service.

> **Status:** Phase 1 and selected Phase 2–4, 6–7 foundations are implemented. Builds and tests are verified on Windows x64. This remains an early functional build, not a complete monitoring platform. The scope below says exactly what works and what remains.

## Screenshots and preview

The concept image illustrates the approved Metro-influenced visual direction; its numbers are illustrative. It is not a running-app screenshot. Capture and replace with a verified app screenshot before release.

![MonitorHub overview concept](docs/screenshots/monitorhub-overview-concept.png)

## Implemented features

- Native WinUI 3 shell with Mica, Fluent controls, adaptive navigation, light and dark theme.
- Overview tiles, persisted dashboard widget visibility, empty/loading states, and local computer page.
- Local CPU, memory, storage, and exposed hardware sensor sampling starts automatically at launch; Overview no longer requires opening My Computer first.
- User-triggered ICMP ping (four samples and packet loss), TCP, DNS, and HTTP/HTTPS checks, including trusted TLS certificate expiry reporting. These checks are not persisted as recurring targets.
- A Node Exporter page lets users poll a manually entered Linux/Raspberry Pi exporter endpoint once; collected metrics are stored under that host and can be explored from History. The endpoint is not retained and polling is not scheduled yet.
- Home Assistant REST entity discovery and explicit one-shot polling of selected numeric/on-off entities. Remote endpoints require HTTPS; the access token remains in memory and is not persisted.
- Windows CPU utilization, RAM, fixed-drive capacity, and only hardware sensors returned by LibreHardwareMonitor. Missing/unsupported readings remain explicitly unavailable; no fake sensor values.
- GPU/board sensor data when the hardware/provider exposes it. Coverage varies by model, driver, permissions, and provider support; AMD/NVIDIA coverage is not universal.
- Manual SNMP target test for SNMPv2c and SNMPv3, encrypted per-user profile storage (DPAPI), and saved profiles.
- Separate Windows service (runs as LocalService), local named-pipe UI communication, configurable history retention, SQLite metric history, basic metric alert rules, deduplication/cooldown/hysteresis, recovery and acknowledgement.
- History, Alerts, and dashboard customization pages.
- Dedicated native C# / WPF setup app packages the self-contained desktop app and LocalService engine into one Setup.exe, checks Windows compatibility before making changes, and offers an optional system restore point. The supported install path uses no MSI or WiX bootstrapper.

## Scope and limitations

This build does **not** yet implement SNMP interface polling/OID walks/device discovery, SNMP monitoring profiles, or network discovery. SNMP currently performs a system-object connectivity test and saves credentials securely. The alert UI supports its current rules store; rule coverage and notification channels are basic. Home Assistant WebSocket/realtime operation, MQTT, recurring network targets/alerts, remote MonitorHub Agents, background Node Exporter scheduling, full chart selection/widget arrangement, configuration export/restore, and CPU per-core/process/service/S.M.A.R.T. metrics are not implemented. Do not infer completion from navigation entries. The installer checks 64-bit Windows plus Windows build 17763 or later. A fresh install has been verified once on a development machine (Windows 11 build 26300): the service registers as LocalService and runs, and the app connects to it. Clean-machine, upgrade and uninstall testing are still outstanding. No SmartScreen reputation, code signing, or hardware/SNMP interoperability test is claimed.

## Supported platforms

- Desktop and monitoring service: Windows x64, minimum target Windows 10 version 1809 (build 17763); Windows 11 recommended.
- Build: Windows x64, .NET SDK 10.0.404 from `global.json`, Windows SDK reference packages, network access for restore.
- Linux/Raspberry Pi are not yet monitored in this build.

## Requirements

- Development: Windows x64, .NET SDK 10.0.404, Windows SDK targeting pack 10.0.26100, and NuGet access.
- Running the app directly: Windows x64. The app is self-contained for .NET and Windows App SDK when published by the installer.
- Installing the service-based setup requires administrator approval for machine-wide service registration. Ordinary use of the UI/local metrics does not require admin elevation; some hardware sensors may be unavailable without elevated/provider-specific permissions.

## Installation

Build the standalone setup executable (Windows only):

```powershell
dotnet restore MonitorHub.sln --locked-mode
dotnet publish src/MonitorHub.Setup/MonitorHub.Setup.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o artifacts/setup
```

The output is `artifacts/setup/MonitorHub-Setup.exe` (about 300 MB, because it embeds the self-contained app and service). Only `dotnet publish` embeds that payload; a plain `dotnet build` of the Setup project produces a setup that reports missing application files. It requests administrator approval because it registers a machine-wide Windows service. Setup checks the 64-bit Windows build before installation. The default location is `C:\Program Files\MonitorHub`; **Change…** picks another folder on a fixed local drive (Setup always installs into a `MonitorHub` subfolder, refuses non-empty unrelated folders, and restricts write access to administrators and SYSTEM because the folder holds the service binary). An upgrade reinstalls in the existing location; uninstall first to move MonitorHub. A restore point is optional and unchecked by default. If Windows System Protection is disabled or declines to create one, setup continues and reports that result. The setup is currently unsigned and does not configure firewall rules.

To remove MonitorHub, use Windows Settings > Apps > Installed apps. Uninstall asks whether to preserve the engine database under ProgramData; per-user settings and SNMP profiles are preserved.

## Run from source

```powershell
dotnet restore MonitorHub.sln --locked-mode
dotnet run --project src/MonitorHub.App/MonitorHub.App.csproj -p:Platform=x64
```

When running from source without the service installed, the app begins sampling local metrics at startup and continues while it remains open. The Overview and My Computer pages read the same local history. The separate engine runs continuously after installation. To use Node Exporter, open **Integrations**, enter an authorized endpoint, and choose **Poll once**; open **History** and select its host to view stored metrics. If the UI still exits unexpectedly, check `%LOCALAPPDATA%\MonitorHub\logs\monitorhub.log`; only exception types and short event descriptions are recorded, not exception messages or credentials.

## Build and tests

```powershell
dotnet restore MonitorHub.sln --locked-mode
dotnet build MonitorHub.sln -c Release -p:Platform=x64 --no-restore
dotnet test MonitorHub.sln -c Release -p:Platform=x64 --no-build --no-restore
dotnet publish src/MonitorHub.Setup/MonitorHub.Setup.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o artifacts/setup
```

Tests use placeholder data and temporary SQLite databases; they do not require physical SNMP devices. Setup packaging publishes the app and service as a compressed embedded payload; the `installer.yml` workflow fails if Setup.exe is smaller than that payload (a sign it was not embedded). Setup signing and clean-OS installation validation require release infrastructure.

## Configuration

No environment variables are currently read; see [`.env.example`](.env.example). The application stores per-user settings, SNMP profiles and history in `%LOCALAPPDATA%\MonitorHub\monitorhub.db`. The service stores system metric history and alert state in `%ProgramData%\MonitorHub\monitoring.db`. Retention defaults to 30 days and is configurable in Settings (1–365 days). Secrets for saved SNMP targets are protected with DPAPI for the current Windows user; they are not included in logs or service IPC.

### Short usage example

Open MonitorHub to see CPU, memory, storage and available sensor data on Overview (the first CPU value follows a second sample). Open **Devices > Add SNMP device**, enter a target and credentials, and select **Test and save**. Open **Network** for an on-demand authorized check, **Integrations** for a one-shot Node Exporter poll, or **Smart Home** to discover and explicitly select Home Assistant entities. Change history retention or theme under **Settings**.

## Architecture

```mermaid
flowchart LR
  Setup[Native WPF installer] -->|Installs app and service| UI[WinUI 3 desktop app]
  UI -->|ACL-protected local named pipe| Engine[Windows monitoring service]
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
- **Installer reports an unsupported Windows version:** Setup requires 64-bit Windows 10 build 17763 or newer and reads Windows' `CurrentBuildNumber` value before making system changes. If Windows 11 is rejected, report the OS build from Settings > System > About.
- **Network checks:** enter one host or URL you are authorized to check. This page performs one on-demand test and does not scan or save targets for recurring polling.
- **Metrics are not visible:** leave MonitorHub open for two collection intervals (about 10 seconds) so CPU has a second sample; memory and storage should appear after the first sample. Check `%LOCALAPPDATA%\MonitorHub\logs\monitorhub.log` if the page reports a collection error.
- **The app exits after a UI action:** review `%LOCALAPPDATA%\MonitorHub\logs\monitorhub.log` and include it in a bug report after checking it contains no sensitive data. The app records exception type only.
- **Installer does not start:** verify Windows x64 / build 17763+, and use the unsigned build only for local evaluation. SmartScreen may warn. Unexpected setup errors are shown in a dialog rather than closing silently.
- **Setup reports missing application files:** the setup was built with `dotnet build` or the payload step failed. Rebuild it with the `dotnet publish` command under Installation.
- **Fewer sensors after installing:** the installed service runs as LocalService, so LibreHardwareMonitor may expose fewer hardware sensors than when the app collects locally with your account.
- **Settings/history reset:** deleting `%LOCALAPPDATA%\MonitorHub\monitorhub.db` deletes saved UI data and protected SNMP profiles. The engine database lives under ProgramData and is separate.

## Contributing

Keep monitoring sources behind provider interfaces, collect integrations only after user selection/consent, never log secrets, pin dependency versions, and update `THIRD-PARTY-NOTICES.md`, `licenses/` and the SBOM when adding dependencies. Use mock devices and placeholder credentials in tests. Build and run tests using the commands above. See [`.github/CONTRIBUTING.md`](.github/CONTRIBUTING.md) if present; otherwise open a focused pull request with reproduction steps.

## License

Original MonitorHub code is MIT-licensed; see [`LICENSE`](LICENSE). Third-party components retain their own terms in [`THIRD-PARTY-NOTICES.md`](THIRD-PARTY-NOTICES.md) and [`licenses/`](licenses/).

## Acknowledgements

See the full dependency inventory and project links in [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). Major projects: [Windows App SDK / WinUI 3](https://github.com/microsoft/WindowsAppSDK), [.NET](https://github.com/dotnet), [LibreHardwareMonitor](https://github.com/LibreHardwareMonitor/LibreHardwareMonitor), [SharpSnmpLib](https://github.com/lextudio/sharpsnmplib), [SQLitePCL.raw](https://github.com/ericsink/SQLitePCL.raw), [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet), and [xUnit](https://github.com/xunit/xunit).

## Manual publishing checklist

- Verify exact package notices and redistribution rights against the final installer payload; resolve every **VERIFY** entry in THIRD-PARTY-NOTICES.
- Verify the Setup.exe signature and inspect its self-contained payload.
- Test Windows Defender and SmartScreen on clean Windows systems; sign the installer and binaries.
- Validate standalone EXE installation, service permissions/recovery, upgrade, uninstall and data preservation on clean OS images.
- Test SNMPv3 interoperability with supported equipment and verify credential handling end to end.
- Test AMD/NVIDIA sensors across representative hardware and drivers; document unsupported values.
- Review IPC ACLs, service security, filesystem ACLs, and firewall behavior (no firewall rule is currently added).
- Perform independent security and licensing reviews; test release build and installer.


