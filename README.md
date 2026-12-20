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

Renovateのブランチでは`update-deps`ワークフローが再生成をコミットします。
コミットにはGitHub Appを使うので、
リポジトリ変数`UPDATE_DEPS_APP_CLIENT_ID`とシークレット`UPDATE_DEPS_APP_PRIVATE_KEY`を設定してください。

## License

[Apache License 2.0](LICENSE)
