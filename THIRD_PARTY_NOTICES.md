# Third-party notices / サードパーティーライセンス

Mirror's own source is licensed under GNU GPL version 3 (GPL-3.0-only). See LICENSE. The following third-party components retain their original terms and notices.

- PlayFair compatibility source: GPL-3.0, from UxPlay (https://github.com/FDH2/UxPlay), via AirBridge v0.5.0 (https://github.com/30jannik06/AirBridge/tree/dcef66978212661756d5ae1a697ed279944b6470). The audited files, upstream license, original notices, exact revision and Git blob manifest are retained in src/Mirror.SessionCompat/. The bounded C wrapper is Mirror code.
- FairPlay reply tables: LGPL-2.1-or-later; extracted by AirBridge from UxPlay's fairplay_playfair.c. Original attribution: Juho Vaha-Herttua, 2018 (shairplay). See src/Mirror.SessionCompat/vendor/fp_tables.c, original upstream notice, and licenses/LGPL-2.1.txt.
- FFmpeg: LGPL v3 shared build (https://ffmpeg.org/legal.html). Unmodified dynamically loaded libraries avcodec, avutil, swresample. Build producer: FFmpeg-Builds (https://github.com/FFmpeg-Builds/FFmpeg-Builds); exact pinned archive and SHA256 in scripts/dependencies.json. Source revision c9f829d653: https://github.com/FFmpeg/FFmpeg/tree/c9f829d653. Full archive license at licenses/FFmpeg-build-LICENSE.txt. No FDK-AAC or full UxPlay/AirBridge receiver is bundled.
- Bouncy Castle Cryptography 2.7.0: Bouncy Castle license, https://www.nuget.org/packages/BouncyCastle.Cryptography/2.7.0; licenses/BouncyCastle-LICENSE.md.
- Windows App SDK 2.4.0 / WinUI 2.3.6: Microsoft Software License Terms; https://www.nuget.org/packages/Microsoft.WindowsAppSDK/2.4.0 and https://www.nuget.org/packages/Microsoft.WindowsAppSDK.WinUI/2.3.6. The NuGet packages and their own terms are obtained from Microsoft, not redistributed here. Microsoft identified a license error in earlier packages and corrected it in 2.4.0: https://github.com/microsoft/WindowsAppSDK/issues/6654.
- Microsoft.Windows.CsWin32 0.3.298: MIT source generator; https://github.com/microsoft/CsWin32.
- Zig 0.17.1: build tool, MIT license and other bundled components under their respective terms; https://ziglang.org/.

The preserved AirBridge notice describes its own Rust and FDK-AAC dependencies; those are not dependencies of Mirror.

This repository is intended for source publication only; executable and DLL redistribution requires separate verification of all applicable terms, corresponding-source obligations, and codec/patent considerations. The program is provided without warranty. Apple, AirPlay, iPhone, iPad, Apple TV and iOS are trademarks of Apple Inc. Mirror is independent and is not affiliated with or endorsed by Apple or Microsoft.

日本語: MirrorはGPLv3でソースのみ公開する開発版です。各第三者コンポーネントは元のライセンスを維持します。実行ファイル・DLLの再配布は別途確認が必要です。保護されたコンテンツの解除・録音・無断受信を目的とするものではありません。