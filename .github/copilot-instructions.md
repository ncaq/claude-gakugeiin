# 出力設定

## 言語

AIは人間に話すときは日本語を使ってください。

しかし既存のコードのコメントなどが日本語ではない場合は、
コメント等は既存の言語に合わせてください。

## 記号

ASCIIに対応する全角形(Fullwidth Forms)は使用禁止。

具体的には以下のような文字:

- 全角括弧 `（）` → 半角 `()`
- 全角コロン `：` → 半角 `:`
- 全角カンマ `，` → 半角 `,`
- 全角数字 `０-９` → 半角 `0-9`

# F#

## NuGet依存の更新

NuGetの依存関係を追加や更新した時は、
Nixのビルドが読む`deps.json`と`fsharp-analyzers.json`を以下のコマンドで再生成してください。

```console
nix run '.#update-deps'
```

## リント

F#アナライザーによるリントは以下のコマンドで実行できます。

```console
dotnet build
dotnet msbuild ClaudeGakugeiin.slnx /t:AnalyzeFSharpProject
```

統合チェックにも含まれています。

# Commands

## フォーマット

nix fmtでフォーマットとリントを実行できます。

```console
nix fmt
```

[nix-tasuke](https://github.com/ncaq/konoka/tree/master/plugins/nix-tasuke)プラグインにより、
Claudeの応答完了時にStopフックで`nix fmt`が自動実行されます。
ファイルの差分が出ることがあります。

## Checks

nix-fast-buildコマンドで統合チェックを実行できます。

```console
nix-fast-build
```

# リポジトリ構成

様々なコーディングエージェント向けの`AGENTS.md`と、
Claude Code向けの`CLAUDE.md`は、
以下のように`.github/copilot-instructions.md`のシンボリックリンクになっています。

```console
AGENTS.md -> .github/copilot-instructions.md
CLAUDE.md -> .github/copilot-instructions.md
```

これにより各種LLM向けのドキュメントを一元管理しています。
