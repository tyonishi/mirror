# Building Mirror

Mirror supports a source build on Windows x64. The .NET SDK is pinned in global.json; the app targets .NET 10 and references Windows App SDK 2.4.0. Use PowerShell 7 and Python 3.10+ (python on PATH) to generate the app icon from scripts/mirror_icon.py.

1. Run `scripts/Restore-Dependencies.ps1`. It downloads the exact Zig and FFmpeg release archives, verifies SHA256 against scripts/dependencies.json, and extracts to ignored artifacts/.
2. Run `Build-Mirror.ps1 -RebuildNative -RunTests -OnlineRestore`. It builds the native RTSP, compatibility, and audio bridge libraries, restores official NuGet dependencies, builds and runs regressions, and creates artifacts/normal/Mirror.Desktop.exe.
3. Run `Start-Mirror.cmd`.

A fresh clone does not contain DLLs, downloaded archives, test recordings, or developer logs. Building requires no administrator installation or firewall change. Tests use a temporary per-user registry key. Only the optional login startup setting changes the current user’s Run entry. The Windows App SDK is obtained from official NuGet, not redistributed in this repository.

For repeat builds with verified dependencies already present, use `Build-Mirror.ps1 -RunTests`; offline package restore uses local caches and cannot claim a live advisory scan. Open Mirror.sln in your IDE after native dependencies are built.

### Dependency integrity

PowerShell checks both pinned ZIPs and compares every extracted file against the verified archive before building. Keep the ZIPs for offline builds. To check without downloading or extracting, run `./scripts/Restore-Dependencies.ps1 -VerifyOnly`. A mismatch stops the build. Move the affected extracted folder out of `artifacts/` and repeat step 1. If the ZIP hash fails, also move the suspect ZIP aside. For a mismatched FFmpeg runtime copy, repeat step 2 with `-RebuildNative`.

CI uses a separate NuGet packages directory and locked restore. Local incremental builds still trust locally compiled Mirror DLLs and the NuGet global packages directory. To test the native dependency checks offline, run `./tests/Test-Dependencies.ps1`. Update each action's full commit SHA and release comment together after checking the official release tag.

### Regression tests

The full test suite includes synthetic encrypted packet and signed pairing tests, loopback control approval and rejection, multiple subnet boundaries, AAC synthetic silence and test-signal decode, exact PNG round-trip, and eight H.264 resolution tests. GitHub-hosted Windows Server CI runs a headless subset using `-HeadlessTests`, explicitly excluding only the desktop H.264 Media Foundation pixel suite, which must be run on a Windows client. CI does not create releases or publish executables.

Known limitations: the present FFmpeg build is an unmodified LGPL shared build downloaded from its exact upstream release. Before distributing compiled outputs, verify corresponding-source obligations and all dependency distribution terms. The Microsoft licensing issue affecting older WinUI packages was corrected in Windows App SDK 2.4.0. See THIRD_PARTY_NOTICES.md.