# Contributing

Use the existing solution and run the full local regression suite before proposing a change. Keep source, tests, and documentation in their existing projects. Follow the C# Allman formatting configuration; do not reformat or change vendored upstream files without accurate attribution and license review.

Use synthetic media and devices for automated testing. Do not include personal screenshots, video/audio recordings, addresses, identifiers, keys, credentials, or private logs in an issue or pull request. Explicitly distinguish real-device verification from synthetic tests.

Contributions to Mirror's own source are made under GPLv3. Retain original third-party licenses and notices.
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

### 公開判断の前に

1. 完全なクローンで公開候補のブランチを選び、`python -I scripts/check_privacy.py --history` を実行します。HEAD からたどれる全コミットのファイル、メッセージ、作成者・コミッターのメールを確認します。過去のコミットから一度削除したファイルも対象です。
2. 別ブランチ、タグ、Issue、PR、Actions ログ、成果物、添付ファイルは別途確認します。自動検査で任意の個人名やすべての機密情報は判別できません。検出事項の扱いが決まるまで公開を保留してください。過去の履歴を無断で書き換えないでください。
3. 管理者との非公開連絡経路を確認します。将来、別途公開が承認された場合は [GitHub の設定手順](https://docs.github.com/en/code-security/how-tos/report-and-fix-vulnerabilities/configure-vulnerability-reporting/configure-for-a-repository) に従い Private vulnerability reporting を有効にし、Security → Advisories に報告ボタンが表示されることと通知の受信先を確認してください。テスト目的で実際の報告を送信する必要はありません。
