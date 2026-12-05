$ErrorActionPreference = 'Stop'
$root = (Get-Location).Path
$locks = Get-ChildItem -Path $root -Filter packages.lock.json -Recurse |
    Where-Object { $_.FullName -notmatch '[\\/]bin[\\/]|[\\/]obj[\\/]|payload' }
$packages = @{}
foreach ($lock in $locks) {
    $data = Get-Content -LiteralPath $lock.FullName -Raw | ConvertFrom-Json
    foreach ($framework in $data.dependencies.PSObject.Properties) {
        foreach ($entry in $framework.Value.PSObject.Properties) {
            $version = [string]$entry.Value.resolved
            if (!$version) { continue }
            $id = $entry.Name
            $key = "$id@$version"
            if (!$packages.ContainsKey($key)) {
                $folder = Join-Path (Join-Path (Join-Path $env:USERPROFILE '.nuget/packages') $id.ToLowerInvariant()) $version
                $nuspec = Get-ChildItem -LiteralPath $folder -Filter '*.nuspec' -ErrorAction SilentlyContinue | Select-Object -First 1
                $purpose = 'VERIFY package purpose from official metadata'
                $url = 'VERIFY'
                $license = 'NOASSERTION'
                $licenseNote = 'VERIFY exact license and redistribution terms'
                if ($nuspec) {
                    [xml]$xml = Get-Content -LiteralPath $nuspec.FullName -Raw
                    $meta = $xml.package.metadata
                    if ($meta.description) { $purpose = ([string]$meta.description -replace '\s+', ' ').Trim() }
                    if ($meta.projectUrl) { $url = [string]$meta.projectUrl }
                    if ($meta.license -and $meta.license.type -eq 'expression') {
                        $license = [string]$meta.license.InnerText
                        $licenseNote = 'Package declares this SPDX expression; verify shipped files/notices.'
                    } elseif ($meta.license -and $meta.license.type -eq 'file') {
                        $licenseNote = "Package contains license file $($meta.license.InnerText); verify obligations and retain exact text."
                    } elseif ($meta.licenseUrl) {
                        $licenseNote = 'License URL only; verify exact terms.'
                    }
                }
                $scope = if ($lock.FullName -match '[\\/]tests[\\/]') { 'test-only dependency' }
                    elseif ($lock.FullName -match '[\\/]Installer[\\/]') { 'installer build dependency' }
                    else { 'application/build dependency; runtime inclusion depends on publish output' }
                $packages[$key] = [pscustomobject]@{
                    id=$id; version=$version; purpose=$purpose; url=$url
                    license=$license; licenseNote=$licenseNote; scope=$scope
                }
            }
        }
    }
}
$sorted = @($packages.Values | Sort-Object id, version)
$spdx = [ordered]@{
    spdxVersion='SPDX-2.3'; dataLicense='CC0-1.0'; SPDXID='SPDXRef-DOCUMENT'
    name='MonitorHub locked NuGet dependency graph'
    documentNamespace='urn:monitorhub:spdx:nuget:2026-12-05'
    creationInfo=[ordered]@{ created='2026-12-05T00:00:00Z'; creators=@('Tool: PowerShell lockfile inventory') }
    packages=@(); relationships=@()
}
foreach ($p in $sorted) {
    $sid = 'SPDXRef-Package-' + (($p.id + '-' + $p.version) -replace '[^A-Za-z0-9.-]', '-')
    $spdx.packages += [ordered]@{
        name=$p.id; SPDXID=$sid; versionInfo=$p.version; downloadLocation='NOASSERTION'
        filesAnalyzed=$false; licenseConcluded='NOASSERTION'; licenseDeclared=$p.license
        copyrightText='NOASSERTION'; primaryPackagePurpose='LIBRARY'
        description="$($p.purpose) [$($p.scope)]"
        externalRefs=@([ordered]@{ referenceCategory='PACKAGE-MANAGER'; referenceType='purl'; referenceLocator="pkg:nuget/$($p.id)@$($p.version)" })
        comment="Official project URL: $($p.url). $($p.licenseNote)"
    }
    $spdx.relationships += [ordered]@{ spdxElementId='SPDXRef-DOCUMENT'; relationshipType='DESCRIBES'; relatedSpdxElement=$sid }
}
$spdx | ConvertTo-Json -Depth 20 | Set-Content -LiteralPath 'sbom/NuGet.spdx.json' -Encoding utf8
$lines = [System.Collections.Generic.List[string]]::new()
$lines.Add('# Third-party notices and dependency inventory')
$lines.Add('')
$lines.Add('This table is generated from all repository `packages.lock.json` files outside build/publish output. It includes application, provider, engine, test and WiX project packages. Exact versions are locked. The SPDX inventory at [`sbom/NuGet.spdx.json`](sbom/NuGet.spdx.json) records the same package graph. **VERIFY** means metadata alone does not settle license or redistribution rights; check final payload files before release.')
$lines.Add('')
$lines.Add('## Locked NuGet packages')
$lines.Add('')
$lines.Add('| Package and exact version | Purpose / use | License metadata | Official project URL | Bundling and attribution |')
$lines.Add('|---|---|---|---|---|')
foreach ($p in $sorted) {
    $purpose = ($p.purpose -replace '[|\r\n]', ' ')
    $url = if ($p.url -eq 'VERIFY') { 'VERIFY' } else { "[$($p.url)]($($p.url))" }
    $licenseInfo = if ($p.license -eq 'NOASSERTION') { "VERIFY — $($p.licenseNote)" } else { "$($p.license); $($p.licenseNote)" }
    $lines.Add("| ``$($p.id)`` $($p.version) | $purpose | $licenseInfo | $url | $($p.scope); preserve package notices and required license text if redistributed. |")
}
$lines.Add('')
$lines.Add('## Additional frameworks, tools and assets')
$lines.Add('')
$lines.Add('| Item / version | Purpose | License / terms | Official URL | Where used and attribution |')
$lines.Add('|---|---|---|---|---|')
$lines.Add('| .NET SDK 10.0.404 (`global.json`) and .NET 10 runtime | Build and runtime | Microsoft .NET terms; verify redistribution against payload | [dotnet](https://github.com/dotnet) | SDK build-only; self-contained runtime is bundled by Setup. Preserve notices. |')
$lines.Add('| Windows App SDK / WinUI 3 2.7.0 | Native desktop UI and Windows runtime | Microsoft Software License Terms; not an OSI open-source license | [WindowsAppSDK](https://github.com/microsoft/WindowsAppSDK) | NuGet dependency and app-local runtime; vendor license/notices in `licenses/`. Verify files and rights. |')
$lines.Add('| Windows SDK 10.0.26100 targeting references; `Microsoft.Windows.SDK.BuildTools` 10.0.28000.3231 | Windows API/build tools | Microsoft Windows SDK terms; exact package metadata **VERIFY** | [Windows SDK](https://developer.microsoft.com/windows/downloads/windows-sdk/) | Build-only, not intended in installer. |')
$lines.Add('| WiX Toolset SDK/extensions 6.0.2 | Builds Setup EXE and MSI | SDK package includes OSMF EULA; source is MS-RL. Review EULA and [current terms](https://docs.firegiant.com/wix/osmf/). | [WiX Toolset](https://github.com/wixtoolset/wix) | Build-only, not product payload. Exact EULA copied to `licenses/WiX-6.0.2-OSMF-EULA.txt`; verify obligations for project circumstances. |')
$lines.Add('| WinUI C# template 0.0.8-alpha and generated `Assets/AppIcon.ico` | Initial scaffold and app icon | **VERIFY** generated icon origin/license | [Windows App SDK templates](https://github.com/microsoft/WindowsAppSDK/tree/main/dev/Templates/Dotnet) | Icon in source and app output; replace or verify before release. |')
$lines.Add('| Segoe UI / Segoe Fluent Icons (version varies with Windows) | System typography and symbols | Microsoft system/font terms | [Windows 11 fonts](https://learn.microsoft.com/typography/fonts/windows_11_font_list) | System-provided; no font binaries copied into repository/installer. |')
$lines.Add('| `monitorhub-overview-concept.png` (2026-12-05; image model version VERIFY) | UI concept | Publication/redistribution terms VERIFY | OpenAI ImageGen; no external source image | Documentation only; not a product screenshot or runtime asset. |')
$lines.Add('')
$lines.Add('## License texts and copyleft/restrictive review')
$lines.Add('')
$lines.Add('- Original MonitorHub code is MIT (`LICENSE`). Common MIT, Apache-2.0 and MPL-2.0 texts are in `licenses/`; HidSharp 2.6.4 Apache license is preserved separately.')
$lines.Add('- `LibreHardwareMonitorLib` 0.9.6 is MPL-2.0. Its locked dependencies include `DiskInfoToolkit` 1.1.2, `BlackSharp.Core` 1.0.7 and `RAMSPDToolkit-NDD` 1.4.2, also MPL-2.0. These are unmodified package dependencies. Preserve notices; MPL requires source availability for MPL-covered files that are modified and distributed.')
$lines.Add('- `Mono.Posix.NETStandard` 1.0.0 has no SPDX license expression in the restored package metadata (**VERIFY**). It is transitive through LibreHardwareMonitor and could enter the publish payload. Resolve its terms or remove only after verifying provider behavior and payload contents.')
$lines.Add('- WiX 6.0.2 is build tooling, not product runtime. The SDK includes the OSMF agreement while source is MS-RL. Its agreement describes conditions for revenue-generating binary users; check exact agreement and current project terms before publishing.')
$lines.Add('- No GPL, LGPL, AGPL, non-commercial or other copyleft package was deliberately selected. This is not a legal conclusion: resolve all **VERIFY** entries and inspect the precise Windows App SDK, .NET and SQLite payload files. The Windows App SDK notice includes extensive third-party terms including MPL references.')
$lines.Add('- No external code snippets are included. Future copied snippets require documented origin, exact license, attribution, notice entry, and source comment.')
$lines.Add('')
$lines.Add('## Other project content')
$lines.Add('')
$lines.Add('No third-party font or icon pack is bundled. The generated concept image and template icon are identified above. This lockfile inventory is not a file-level installer SBOM; validate final payload contents before redistribution.')
$lines | Set-Content -LiteralPath 'THIRD-PARTY-NOTICES.md' -Encoding utf8
