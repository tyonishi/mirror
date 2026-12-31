# Mirror

A Windows desktop receiver for non-protected iPhone screen mirroring, built with WinUI 3 and .NET. This repository contains source only; no installers or executable releases are provided.

[日本語 README](README.ja.md) · [Building](docs/BUILDING.md) · [Architecture](docs/ARCHITECTURE.md) · [License](LICENSE)

[Contributing](CONTRIBUTING.md) · [Security](SECURITY.md)

## Features

- Local-network receiver with manual start and optional same-LAN approval of trusted senders
- Direct H.264 decoding using Windows Media Foundation, landscape/portrait and fullscreen
- AAC-ELD/LC audio playback with app-local mute
- Manual PNG screenshots of the mirrored video, without app chrome
- Light, dark and system theme; configurable receiver name

## Build and run

On Windows x64 with PowerShell 7, Python 3.10+ and the .NET SDK version specified by `global.json`:

```powershell
.\scripts\Restore-Dependencies.ps1
.\Build-Mirror.ps1 -RebuildNative -RunTests -OnlineRestore
.\Start-Mirror.cmd
```

Choose **Start receiver** (受信開始), confirm the trusted LAN (private IPv4 address, any Windows network category) if prompted, select Mirror from your phone's Screen Mirroring menu, then approve the connection in Mirror. Optional startup listening defaults to off and requires a unique match for the last LAN. Use --no-auto-start to skip it for one launch. Wi-Fi and wired adapters appear first. Optional device labels are local to this PC. Opt in during approval to remember a verified signing identity on that LAN. Revoke individual or all registrations under Settings → 信頼済み端末の管理. The 起動・タスクトレイ dialog offers optional login startup and tray behavior. Disable login startup before moving the executable. Launching again restores the existing window. The app does not alter firewall settings or network profiles. Disconnect ends the current session; stop the receiver to stop discovery and listening.

This is an early development version, not an Apple product. The UI currently uses Japanese labels. Video/audio and manual PNG capture have been tested on one physical iPhone; multiple physical devices, strict A/V sync, audio mode switches, multi-hour stability and the latest SDK build need further acceptance testing. Protected content playback, remote device control, audio recording and Internet exposure are outside scope.

## Project structure

```text
Mirror.sln
src/
  Mirror.Desktop/          WinUI UI, receiver, video/audio and capture
  Mirror.Native/           RTSP validation and AAC decoder bridge
  Mirror.SessionCompat/    compatibility layer and preserved upstream sources
tests/
  Mirror.Tests/            regression tests against production source
  Test-NativeProtocol.ps1
scripts/                    pinned dependency acquisition
docs/                       build and architecture guides
licenses/                   third-party license texts
```

## License

Mirror source is provided under [GNU GPL version 3](LICENSE), without warranty. Third-party components retain their own licenses; see [THIRD_PARTY_NOTICES.md](THIRD_PARTY_NOTICES.md). Binary distribution is not part of this repository; it requires independent review of redistribution, corresponding-source and codec/patent obligations. Apple and Microsoft are not affiliated with this project.

For confidential reports, follow the [security policy](SECURITY.md). Keep vulnerability details out of issues.
