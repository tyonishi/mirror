# セキュリティ報告 / Security policy

## 報告する方へ

**Issue、PR、コメント、CI ログには脆弱性の詳細や添付資料を載せないでください。** 非公開リポジトリの Issue も、アクセス権を持つほかの人から閲覧できます。

1. [Security → Advisories](https://github.com/tyonishi/mirror/security/advisories) に **Report a vulnerability** が表示される場合は、そのボタンから非公開で報告してください。
2. 非公開開発中など、ボタンがない場合は、既に確認済みの管理者との個別連絡経路を利用してください。経路がない場合は [連絡方法の相談](https://github.com/tyonishi/mirror/issues/new?template=security-contact.md) の定型文だけを送信し、管理者の案内を待ってください。相談自体は Issue の閲覧者に見えます。
3. 非公開の経路が確立したら、対象コミット、OS とアプリのバージョン、想定される影響、合成データを使った最小限の再現手順を共有してください。返信期限は保証していません。

端末名・識別子、アドレス、実際のパス、鍵、認証情報、未加工ログ、通信記録、実機の映像や音声を送らないでください。誤って認証情報を共有した場合は速やかに失効・再発行し、管理者に非公開で知らせてください。

## Reporting a vulnerability

Use **Report a vulnerability** under [Security → Advisories](https://github.com/tyonishi/mirror/security/advisories) when available. Otherwise use an established private channel with the maintainer. If none exists, send only the [contact request](https://github.com/tyonishi/mirror/issues/new?template=security-contact.md) and wait for instructions. Issues are visible to other readers. Never post vulnerability details, personal data, private contact information, credentials, logs or media in issues or pull requests.

Privately share the affected revision, versions, impact and minimal steps using synthetic data. No response time is guaranteed.

## 利用上の注意 / Safe use

Mirror is an early development source project. Run it only on a trusted local network and approve only expected devices. Keep the receiver stopped when unused. The application is not intended for Internet exposure or protected-content bypass.
