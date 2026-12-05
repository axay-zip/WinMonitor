# Software bill of materials

`NuGet.spdx.json` records the exact direct and transitive NuGet package versions found in every checked-in `packages.lock.json` for the app, provider, service, tests, and setup projects. `NOASSERTION` and **VERIFY** entries are intentionally unresolved from package metadata; see [`../THIRD-PARTY-NOTICES.md`](../THIRD-PARTY-NOTICES.md) and `../licenses/` before redistribution.

Regenerate on Windows after restore with:

```powershell
./tools/Generate-Sbom.ps1
```

This package graph is not a file-level inventory of the self-contained app/service publish folders or final installer. Validate the binary payload separately before a public release.
