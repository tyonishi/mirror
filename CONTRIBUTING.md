# Mirror への貢献 / Contributing

日本語と英語で受け付けています。 / Japanese and English are welcome.

## 投稿先を選ぶ / Where to start

- **脆弱性の疑い**は [Security → Advisories](https://github.com/tyonishi/mirror/security/advisories) の **Report a vulnerability** から非公開で報告してください。ボタンがない場合は [SECURITY.md](SECURITY.md) の手順に従ってください。修正案も公開 PR に載せないでください。
- **通常の不具合・改善提案**は [既存の Issue](https://github.com/tyonishi/mirror/issues) を検索し、重複がなければ [フォーム](https://github.com/tyonishi/mirror/issues/new/choose) を選びます。再現手順や期待する動作を、個人情報のない例で説明してください。
- Issue、PR、コミットは公開されます。メール、IP アドレス、端末名、ローカルパス、鍵、ログ、通信記録、実機の画像・映像・音声は載せないでください。

Report suspected vulnerabilities privately via [SECURITY.md](SECURITY.md). For ordinary bugs and suggestions, use the [issue forms](https://github.com/tyonishi/mirror/issues/new/choose). Keep personal data, addresses, credentials, logs, captures and device media out of public submissions and commits.

## 変更と検証 / Development and testing

1. 公開版の最新の `main` から作業ブランチを作成します。書き込み権限がない場合はフォークを使います。変更は目的ごとに分けてください。
2. 既存の構成と `.editorconfig` に従い、C# は Allman スタイルで記述します。上流ファイルの一括整形を避け、変更が必要な場合は出典とライセンスを確認してください。Mirror 独自部分への貢献には [GPLv3](LICENSE) が適用されます。[第三者の表示](THIRD_PARTY_NOTICES.md) を維持し、実行ファイルや依存アーカイブは含めません。
3. 信頼できるプライベート LAN、明示的な受信開始と送信者の承認、終了時の受信停止を維持します。保護コンテンツの回避は対象外です。
4. 動作変更には合成データを使った回帰テストを追加し、異常入力も確認します。[ビルド手順](docs/BUILDING.md) に従い、Windows x64 クライアントの PowerShell 7 で実行します。

```powershell
.\scripts\Restore-Dependencies.ps1
.\Build-Mirror.ps1 -RebuildNative -RunTests -OnlineRestore
```

Windows CI はヘッドレスで動作し、Media Foundation の画素比較を省略します。PR には自動テスト、Windows クライアントでの描画試験、iPhone 実機確認を分けて記載します。文書のみの変更などで省いた試験は理由を添えてください。

Branch from public `main` and keep each PR focused. Follow the existing layout and C# Allman style. Preserve third-party notices and licensing. Contributions to Mirror's own code are under GPLv3. Keep explicit receiver start, sender approval and shutdown on trusted private networks. Content protection bypass is out of scope.

Use synthetic regression cases and run the Windows commands above for code changes. Separate headless CI, desktop rendering and physical device results. Explain skipped checks. Review staged changes and commit identities before pushing. Open a PR against `main` and wait for the required `build` check before squash merging.

## 個人情報の混入防止

脆弱性については [SECURITY.md](SECURITY.md) の非公開の手順を利用してください。通常の Issue や PR にも、実機画像、画面録画、ログ、鍵、端末名、ユーザーフォルダー名、連絡先を書かないでください。試験には合成データを使います。

### コミット前

Git と Python 3.9 以降の標準ライブラリを使います。リポジトリ直下でステージした後に実行します。

```powershell
python -I scripts/check_privacy.py --identity
python -I tests/test_privacy.py
```

- 検査対象は Git インデックス全体です。ステージ後に作業ファイルだけを修正しても検査対象は変わりません。修正内容を確認して再ステージしてください。
- 検出時は種類と Git オブジェクト ID の先頭を表示します。対象パスは手元で `git ls-files --stage` と照合できます。パスや検出値を共有しないでください。
- `review-email` は GitHub の匿名化用アドレス以外が設定された場合の要確認表示です。[GitHub のメール設定](https://github.com/settings/emails) で自分に割り当てられた noreply アドレスを確認し、必要ならリポジトリ単位で設定してください。氏名・署名・コミット本文も目視確認します。
- 任意で `git config --local core.hooksPath .githooks` を設定すると、コミット前に同じ検査が実行されます。既存フックがある場合は上書きせず、既存の手順に検査を組み込んでください。Windows では Git Bash からも Python が起動できることを確認します。
- CI はチェックアウトされたファイルを検査します。CI 実行時点では既に GitHub に送信済みなので、送信前の確認が必要です。

### プッシュと PR

1. 送信前に差分と各コミットの作成者・コミッター・メッセージを確認します。完全なクローンでは `python -I scripts/check_privacy.py --history` で HEAD からたどれる履歴も検査できます。途中で削除したファイルも履歴に残ります。問題があれば送信を止め、共有履歴を無断で書き換えないでください。
2. 公開してよい内容だけをプッシュし、`main` 宛ての PR に変更理由と検証結果を記入します。自動検査ではすべての個人名や機密情報を検出できません。別ブランチ、タグ、Issue、PR、CI ログ、成果物、添付ファイルも個別に確認してください。
3. 外部フォークからの CI は実行承認を待つ場合があります。管理者は必須チェック `build` の成功とレビューの会話が解決済みであることを確認し、Squash merge します。
