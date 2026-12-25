# PathSwitch for PowerToys Run

Windows、Git Bash、WSLなどのパス形式をPowerToys Runから変換し、クリップボードにコピーできる非公式プラグインです。

- 対象: PowerToys v0.103.3551 / Windows x64
- ライセンス: [MIT](LICENSE)

## インストール

1. [Releases](https://github.com/Saharayama/pathswitch-powertoys/releases)からx64用ZIPを入手する。
2. PowerToysを完全に終了する。
3. ZIP内の`PathSwitch`フォルダーを以下に展開する（フォルダーがなければ作成）。

   `%LOCALAPPDATA%\Microsoft\PowerToys\PowerToys Run\Plugins`

4. PowerToysを起動し、PowerToys Runの設定でPathSwitchを有効にする。

更新時はPowerToysを終了し、同フォルダーを置き換える。アンインストール時はフォルダーを削除する。

## 使い方

パスをコピーしてPowerToys Run（通常Alt+Space）を起動し、`\`を入力する。候補を選択してEnterを押すと、変換結果がクリップボードにコピーされる。

変換形式を英字で絞り込むことや、検索欄にパスを直接入力することもできる。

| 入力例 | 動作 |
|---|---|
| `\` | クリップボードから変換 |
| `\s` | スラッシュ変換に絞り込む |
| `\w /mnt/c/Users/Alice` | 直接入力をWindows形式に変換 |
| `\w %appdata%\code` | 環境変数を展開してWindows形式に変換 |
| `\s \\server\share` | UNCパスの区切り文字を変換 |
| `\q "C:\Users\Alice"` | 外側の引用符を除去 |

英字は大文字・小文字を区別しない。`S:/project`など英字の直後がコロンの場合はドライブ指定として扱う。先頭がバックスラッシュのパスを直接入力するときは、アクティブ化コマンドの後に空白を入れる。

## 変換形式

USERPROFILEとGit Bash homeがともに`C:\Users\Alice`の場合の出力例。

| キー | 形式 | 出力例 |
|---|---|---|
| W | Windows | `C:\Users\Alice\a.txt` |
| G | Git Bash | `/c/Users/Alice/a.txt` |
| L | WSL | `/mnt/c/Users/Alice/a.txt` |
| P | %userprofile% | `%userprofile%\a.txt` |
| S | Slash | `C:/Users/Alice/a.txt` |
| B | Backslash | `C:\Users\Alice\a.txt` |
| T | Tilde | `~/a.txt` |
| H | $HOME | `$HOME/a.txt` |
| E | Backslash escape | `C:\\Users\\Alice\\a.txt` |
| U | Backslash unescape | `C:\Users\Alice\a.txt` |
| Q | Unquote | `C:\Users\Alice\a.txt` |

S/B/E/U/Qは文字列変換であり、環境変数やドライブマウントを解決しない。例えば`/mnt/c/a`をBで変換すると`\mnt\c\a`、Wでは`C:\a`になる。

入力と同じ結果は表示しない。複数行の入力では改行を保ち、変換できない行をそのまま残す。URL、デバイスパス、曖昧なパス一覧などは変換対象外とする。

## 設定

PowerToys Runの設定画面で直接アクティブ化コマンド（初期値`\`）、11種類の候補の表示・非表示、Git Bash home directoryを変更できる。全候補は初期状態でオン、Git Bash homeは空欄ならUSERPROFILEを使用する。

## 注意事項

- Enterで確定するまではクリップボードを書き換えない。クリップボード由来の候補表示後に内容が変化した場合はコピーを拒否する。
- ホーム配下のパスのみホーム表記に短縮する。通常のUNCの先頭はエスケープ解除しない。
- プラグイン自体は外部通信、コマンド実行、クリップボードの常駐監視、パス履歴の保存を行わない。PowerToysやWindowsの検索・クリップボード履歴は各設定に従う。

## 開発

ビルド、テスト、PowerToysのバージョン更新への対応は[開発・保守ガイド](docs/DEVELOPMENT.md)を参照。
