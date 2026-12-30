# Mirror

iPhoneの非保護画面をWindows上でミラーリングする、WinUI 3 / .NETベースのアプリです。ソースのみ公開し、インストーラー・実行ファイルの配布は行いません。

[貢献ガイド](CONTRIBUTING.md) · [脆弱性の報告](SECURITY.md)

## 機能

- 信頼済みLANで受信し、端末の署名検証後にPCで接続を明示許可
- Windows標準H.264直接デコード、縦横切替、全画面
- AAC-ELD/LC音声再生・アプリ内ミュート
- 映像のみを任意の保存先へPNGで出力
- ライト／ダーク／システムテーマ、受信名変更

## ビルドと起動

Windows x64、PowerShell 7、global.jsonに記載した.NET SDKを用意します。

```powershell
.\scripts\Restore-Dependencies.ps1
.\Build-Mirror.ps1 -RebuildNative -RunTests -OnlineRestore
.\Start-Mirror.cmd
```

再ビルド時も Zig と FFmpeg の ZIP を残してください。`scripts/Restore-Dependencies.ps1 -VerifyOnly` で、ダウンロードせずに ZIP の SHA-256 と展開済みファイルを照合できます。不一致の場合は該当する展開先を退避し、ZIP 自体のハッシュも不一致ならその ZIP も退避してから復元をやり直します。コピー済みの FFmpeg DLL が不一致の場合は `-RebuildNative` を指定して再ビルドします。

1. 受信開始を押して、信頼できるLANを選択します。
2. iPhoneの画面ミラーリングからMirrorの受信名を選ぶと、PCへ確認が表示されます。
3. 「今回のみ許可」で受信します。

アプリはOSのファイアウォールやネットワークプロファイルを変更しません。切断は接続だけを終了し、受信停止で待受を終了します。

## 構成・検証

Mirror.slnには実行用C#プロジェクト1つと開発用回帰試験プロジェクト1つがあります。ネイティブDLLはscriptsから構築し、依存アーカイブと生成物はartifactsに格納します。[ビルド手順](docs/BUILDING.md)、[アーキテクチャ](docs/ARCHITECTURE.md)を参照してください。

開発版の映像・音声再生・PNG保存を1台の実機で確認済みです。複数の実機、厳密な映像音声同期、音声切替の安定性と長時間試験は未完です。保護コンテンツの再生、無断受信、録音、インターネット公開、端末操作は対象外です。

## ライセンス

[GPLv3](LICENSE)でソースのみ提供します。サードパーティーの出典は[通知](THIRD_PARTY_NOTICES.md)に記載し、各元ライセンスを維持します。設定の「バージョン情報／ライセンス」からも確認できます。バイナリ再配布は別途確認が必要です。Apple・Microsoftとは提携していません。

脆弱性の報告は [非公開の連絡手順](SECURITY.md) を確認してください。Issue に詳細を記載しないでください。
