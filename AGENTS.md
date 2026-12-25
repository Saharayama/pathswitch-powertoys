# 開発ルール

- `docs/DEVELOPMENT.md`の仕様・テスト・保守手順に従う。
- プラグインID、設定キー、変換キー、既存機能の互換性を維持する。
- 変換処理はプラットフォーム非依存のコアに置き、プラグインに外部通信や外部コマンド実行、クリップボード常駐監視を追加しない。
- バージョンは`src/PathSwitch.Run/plugin.json`、PowerToys依存関係は`powertoys.lock.json`、SDKは`global.json`で管理する。
- 不具合修正時は回帰テストを追加し、既存テストを弱めない。
- 変更後は`python -m unittest discover -s tests/tooling -v`、`dotnet run --project tests/PathSwitch.Tests -c Release`、必要なビルドを実施する。実行できなかった検証は報告する。
- Windowsネイティブクリップボードテストは上書きしてよいと確認した場合のみ実施する。
- READMEと開発ガイドは日本語で更新し、日本語と英数字の間に半角スペースを入れない（コード・パス等を除く）。変更履歴はリリースノートで管理する。
- 許可なくリモートへのpush、マージ、タグ作成、リリース公開を行わない。
