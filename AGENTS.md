# AGENTS.md

Guidance for coding agents (Codex, Claude Code and others) working in this repository. `CLAUDE.md` imports this file, so keep this file as the single source of truth.

MonitorHub is a native Windows (x64 only) monitoring app: a WinUI 3 desktop UI, a separate Windows service engine, and a WPF installer. C# / .NET 10 (SDK pinned to 10.0.404 in `global.json`). README.md states precisely what is and is not implemented. Keep it accurate when adding features, and do not describe navigation placeholders as finished functionality.

## Commands

All builds need `-p:Platform=x64` (the WinUI app only declares x64). Restore uses lock files (`RestorePackagesWithLockFile` in `Directory.Build.props`), so CI runs `--locked-mode`. After changing a package reference, run a plain `dotnet restore` to update that project's `packages.lock.json`, and commit the lock file.

```powershell
dotnet restore MonitorHub.sln --locked-mode
dotnet build MonitorHub.sln -c Release -p:Platform=x64 --no-restore
dotnet test MonitorHub.sln -c Release -p:Platform=x64 --no-build --no-restore

# Single test / class
dotnet test tests/MonitorHub.Core.Tests -p:Platform=x64 --filter "FullyQualifiedName~NodeExporterTests"

# Run the UI from source (falls back to in-process collection when the service isn't installed)
dotnet run --project src/MonitorHub.App/MonitorHub.App.csproj -p:Platform=x64

# Build the standalone installer -> artifacts/setup/MonitorHub-Setup.exe (about 300 MB)
dotnet publish src/MonitorHub.Setup/MonitorHub.Setup.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -o artifacts/setup
```

If you get WinUI/XAML generated-code errors, run `dotnet clean MonitorHub.sln -p:Platform=x64`, then restore and rebuild.

CI (`.github/workflows/build.yml`) runs restore, build and test on windows-latest. `installer.yml` publishes the unsigned Setup.exe on `v*` tags and fails if the payload was not embedded.

## Architecture

Project dependencies: `App` → `WindowsProviders` → `Core`; `Engine` → `WindowsProviders` → `Core`; `Setup` has no project references.

- **MonitorHub.Core** (`net10.0`, platform-neutral, the only project with tests). Holds the `Metric` record, the `IMetricProvider` interface, `AlertRule`/`AlertEvaluator` (dedup, cooldown, hysteresis, recovery), the SNMP probe, and the SQLite stores in `Persistence/`. It also contains network integrations that are not Windows-specific (`Integrations/NodeExporterProvider`, `HomeAssistantProvider`), which implement `IMetricProvider`.
- **MonitorHub.WindowsProviders**: `LocalWindowsMetricProvider` (Windows APIs + LibreHardwareMonitor), `NetworkCheckProvider` (ping/TCP/DNS/HTTP checks), and `DpapiSecretProtector` (per-user encryption of SNMP secrets).
- **MonitorHub.Engine**: a generic-host Windows service named `MonitorHub.Engine`, running as `NT AUTHORITY\LocalService`. The Setup project registers the service under this same name. `MonitoringWorker` collects metrics, enforces retention and evaluates alerts. `IpcServer` serves a named pipe `MonitorHub.Engine.v1` with an ACL that allows only interactive local sessions. Requests are single bounded JSON lines with commands such as `status`, `latest`, `metrics`, `history`, `events` and `acknowledge`. The engine database is `%ProgramData%\MonitorHub\monitoring.db`. The exe also runs as a plain console process, which is the easiest way to test it.
- **MonitorHub.App** (WinUI 3, unpackaged, namespace `MonitorHub_App`): each page is a `*Page.xaml` with code-behind, and a few pages also use `ViewModels/` (CommunityToolkit.Mvvm). `EngineIpcClient` hardcodes the same pipe name as `IpcServer`. If you change one, change the other. `LocalMonitoringSession` starts when the app launches. Every 5 s it asks the engine for the latest metrics. If the service is unavailable, it collects locally and runs alert evaluation itself. Either way it writes the metrics into the per-user database `%LOCALAPPDATA%\MonitorHub\monitorhub.db`, which also stores settings, the dashboard layout and DPAPI-protected SNMP profiles. The diagnostic log is `%LOCALAPPDATA%\MonitorHub\logs\monitorhub.log`. It records exception types only, never messages or secrets.
- **MonitorHub.Setup** (WPF, `MonitorHub-Setup.exe`, requires admin): the `BuildMonitorHubPayload` target in its csproj runs only under `dotnet publish` (`_IsPublishing`). It publishes App and Engine self-contained, zips them together with `Resources/Uninstall-MonitorHub.*`, and embeds the zip as resource `MonitorHub.Setup.Payload.zip`. `MainWindow.xaml.cs` checks the Windows build, optionally creates a restore point, extracts the payload, installs to a user-choosable folder (default `C:\Program Files\MonitorHub`, always a `MonitorHub` subfolder, ACL restricted to Administrators/SYSTEM), registers the service with `sc.exe`, creates a Start Menu shortcut and registers an uninstall entry. Uninstall is `Uninstall-MonitorHub.cmd/.ps1` in the install folder. The old WiX/MSI projects are deleted. Do not reintroduce MSI or WiX. The untracked `Installer/` folder is leftover WiX output and is git-ignored.

## Project rules (from README "Contributing")

- Put every monitoring source behind a provider interface. Do not couple integrations to pages.
- Collect from an integration only after the user selects it and consents. Network checks are user-triggered and one-shot. They do not scan.
- Never log secrets or exception messages. The Home Assistant token stays in memory only. SNMP secrets use DPAPI and never cross service IPC.
- Never fabricate sensor values. If a reading is unavailable, show it as unavailable.
- Pin dependency versions. When you add a dependency, update `THIRD-PARTY-NOTICES.md`, add its license under `licenses/`, and regenerate the SBOM with `pwsh tools/Generate-Sbom.ps1`, run from the repo root (Windows PowerShell 5.1 misreads the script's UTF-8 text and fails to parse it).
- Tests use placeholder credentials, mock endpoints and temporary SQLite databases. They need no physical devices.
- Line endings: CRLF for code, LF for json/md/yml (see `.editorconfig` and `.gitattributes`). Indent with 4 spaces, or 2 for XAML. When editing files with scripts, read and write them as UTF-8: several files contain `…` and `·`.

`src/MonitorHub.App/AGENTS.md` documents the optional WinApp CLI (`winapp run`, `winapp ui inspect/invoke/screenshot`), which you can use to drive the running app and check UI changes.

## Pitfalls already hit (do not repeat)

Each of these broke the installed product without failing the build:

- **Setup manifest.** `src/MonitorHub.Setup/app.manifest` must stay a standard manifest (`dpiAware` `true/pm` plus `dpiAwareness` `PerMonitorV2`). An invalid value made Setup crash with `0xc0000409` in USER32 before any managed code ran, so it showed nothing after UAC.
- **Payload embedding.** `BuildMonitorHubPayload` must run `BeforeTargets="BeforeBuild"`. WPF processes resources early, so an `EmbeddedResource` added later is silently dropped. Check: `obj/Release/net10.0-windows/win-x64/MonitorHub-Setup.dll` must be about 160 MB, not about 35 KB. Setup now disables Install if the payload is missing.
- **Setup lock file.** The Setup csproj pins `RuntimeIdentifier`, `SelfContained` and `PublishSingleFile` so that the solution build and the installer publish restore the same packages. Without that, `--locked-mode` restore fails with NU1004.
- **WinUI resources.** `EnableMsixTooling` must stay `true` in `MonitorHub.App.csproj`. Otherwise publish omits `MonitorHub.App.pri` (compiled XAML) and the installed app dies with `XamlParseException`. The app is still unpackaged (`WindowsPackageType=None`).
- **Named pipe.** `NamedPipeServerStreamAcl.Create(..., additionalAccessRights: 0)`. Passing `PipeAccessRights.ReadWrite` there makes creation throw `IOException` on every attempt.
- **Engine IPC client.** `NamedPipeClientStream.ConnectAsync` throws `TimeoutException` when the service is absent. `EngineIpcClient` must treat it as "engine unavailable", or local collection never runs.
- **ACLs.** Use SIDs (`*S-1-5-19` LocalService, `*S-1-5-32-544` Administrators, `*S-1-5-18` SYSTEM, `*S-1-5-32-545` Users) with `icacls`, never account names. Account names are localized.
- **Stale binaries.** `dotnet build` of a single project with `-p:Platform=x64` and no `-r` writes to `bin\x64\Release\<tfm>\`, not `...\<tfm>\win-x64\`. Make sure you run the exe you just built.
- **Testing Setup without UAC.** `$env:__COMPAT_LAYER='RunAsInvoker'` launches the requireAdministrator exe unelevated to check that the window opens. Installing still needs real elevation.

## Current status and handoff (2026-12-06)

- **Verified:** solution build with 0 warnings, 21/21 tests, locked restore. Setup built with `dotnet publish` opens, passes its payload check, and installed successfully on the dev machine (Windows 11 build 26300). The service is running as LocalService from `C:\Program Files\MonitorHub\Engine`, the app connects over the pipe, and both databases are being written.
- **Git:** the WiX-to-WPF installer switch, the new pages/integrations and the fixes above are committed on branch `wpf-installer-and-integrations` (on top of `54b8f3b` "Second commit"). They are not merged into `main` yet. Start new work from that branch, or merge it first.

Open items, roughly by priority:

1. `My Computer refresh failed: COMException` was logged once after install (`MyComputerPage.xaml.cs` `RefreshAsync`; the catch logs only the type). Reproduce and find which call throws.
2. Upgrade path: Setup does not close a running `MonitorHub.App.exe` before copying, so locked files can fail an upgrade. Detect the running app and ask the user to close it.
3. Uninstall, upgrade and clean-machine testing, including the keep/remove-history choice in `Uninstall-MonitorHub.ps1`.
4. Sensor coverage under LocalService is lower than with an admin or user account (LibreHardwareMonitor). Document it per sensor or decide on the service account deliberately.
5. Version `0.2.2` is hardcoded in both `MonitorHub.Setup.csproj` and `RegisterUninstaller` in `MainWindow.xaml.cs`. Use one source.
6. Code signing, SmartScreen, and the README "Manual publishing checklist".
