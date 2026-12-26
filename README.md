# claude-gakugeiin

Easy connector to Claude Console API.

## Usage

Claudeへプロンプトを1つ送って、回答をJSONで受け取ります。

```console
claude-gakugeiin ask --prompt '空はなぜ青いのですか?'
```

オプションは`claude-gakugeiin ask --help`で確認できます。

成功すると結果のJSONを標準出力へ出します。
実行に失敗すると`error`を持つJSONを標準エラー出力へ出して、
終了コード1で終わります。

未知のオプションや足りない値のような、
コマンドライン引数の使い方の誤りは、
JSONではなく使い方の説明を標準エラー出力へ出して、
同じく終了コード1で終わります。
`--model`と`--tools`の読めない指定は、
実行の失敗としてJSONで出します。

認証には、
Museのランタイムのauthdから受け取るサロゲートを使います。
Museのランタイムの外では動きません。

既定ではGitHubのMCPサーバへ読み取り専用で接続するので、
ログイン済みの[GitHub CLI](https://cli.github.com/)が要ります。
`gh auth token`でトークンを取り出せない環境では、
`--github-mcp none`を付けて接続を外してください。

### 会話を続ける

成功した結果のJSONには、
そのターンまでの会話を保存した`session_id`が入ります。
`--session`へ渡すと、
その会話の続きとしてプロンプトを送ります。
Claudeは前のターンの回答や、
ツールで調べた結果を踏まえて答えます。

```console
claude-gakugeiin ask --prompt '空はなぜ青いのですか?'
claude-gakugeiin ask --session '<前の結果のsession_id>' --prompt '夕焼けはなぜ赤いのですか?'
```

続けたターンの会話は新しい`session_id`で保存して、
元の会話は書き換えません。
同じ`session_id`から何度でも続けられるので、
ターンのやり直しや会話の枝分かれもできます。

引き継ぐのは会話の履歴だけです。
モデル、システムプロンプト、ツールなどの指定は引き継がないので、
続ける時にも改めて指定してください。
指定を変えても会話は続けられますが、
送る内容の前の方が変わるとプロンプトキャッシュが効かなくなります。

履歴は切り詰めずにそのまま送り直すので、
会話が長くなるとモデルのコンテキストの上限を超えてAPIに断られます。
その時は新しい会話を始めてください。

会話は`$XDG_STATE_HOME/claude-gakugeiin/session/`に、
`XDG_STATE_HOME`が無ければ`~/.local/state/claude-gakugeiin/session/`に、
持ち主だけが読めるJSONのファイルとして保存します。
会話にはツールで調べた非公開の内容が含まれることがあります。
要らなくなった会話はファイルを消してください。

回答を受け取った後で会話を保存できなかった時も、
回答は成功として出します。
その時は`session_id`を省き、
保存しなかった理由を`warning`に書きます。
サーバーツールがターンを中断したまま、
リクエストの数の上限で打ち切った時も同じく保存しません。
中断したターンの続きにプロンプトを足した履歴は、
APIが断るおそれがあるためです。

## Development

### Setup

```console
direnv allow
```

### Build

```console
dotnet build
```

### Test

```console
dotnet test
```

### Lint

```console
dotnet build
dotnet msbuild ClaudeGakugeiin.slnx /t:AnalyzeFSharpProject
```

### Format

```console
nix fmt
```

### Check

```console
nix-fast-build
```

### Update NuGet dependencies

NuGetの依存関係を変更した時は、
Nixのビルドが読むロックファイルを再生成します。

```console
nix run '.#update-deps'
```

RenovateのPRでは`Kyosei`ワークフローがレビューの前に`update-deps`ワークフローを呼び出し、
再生成をコミットします。
コミットにはGitHub Appを使うので、
リポジトリ変数`UPDATE_DEPS_APP_CLIENT_ID`とシークレット`UPDATE_DEPS_APP_PRIVATE_KEY`を設定してください。

## License

[Apache License 2.0](LICENSE)
