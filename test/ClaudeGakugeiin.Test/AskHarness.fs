/// 偽の外部を揃えて`ask`を実行する。
module ClaudeGakugeiin.Test.AskHarness

open System
open System.IO
open System.Threading.Tasks
open Singulink.IO
open Xunit
open ClaudeGakugeiin
open ClaudeGakugeiin.Test.JsonContract
open ClaudeGakugeiin.Test.TestPath

/// 偽のauthdが既定で返すサロゲート。
let surrogate: string = "hsurr:test-surrogate"

/// 偽のGitHub CLIが既定で出すトークン。
let githubToken: string = "gho_test-github-token"

/// 偽のClaude APIが既定で返すモデルの一覧。
let catalog: FakeClaudeApi.Model list =
    [ FakeClaudeApi.model "claude-mythos-5-2" "mythos" "active" "2026-11-01T00:00:00Z"
      FakeClaudeApi.model "claude-fable-5-2" "fable" "active" "2026-11-01T00:00:00Z"
      FakeClaudeApi.model "claude-sonnet-5-5" "sonnet" "active" "2026-10-01T00:00:00Z"
      FakeClaudeApi.model "claude-opus-5-5" "opus" "active" "2026-09-21T00:00:00Z"
      FakeClaudeApi.model "claude-haiku-5-5" "haiku" "active" "2026-08-01T00:00:00Z"
      FakeClaudeApi.model "claude-opus-5" "opus" "active" "2026-06-01T00:00:00Z" ]

/// 偽のClaude APIが既定で返す、1ラウンドで終わる応答。
let greeting: MessageStream.Reply =
    { Model = "claude-opus-5-5"
      Block = [ MessageStream.text "こんにちは" ]
      StopReason = "end_turn"
      Usage = MessageStream.tokens 12 34 }

/// Web検索の途中で中断した応答。
let paused: MessageStream.Reply =
    { greeting with
        Block =
            [ MessageStream.serverToolUse "srvtoolu_01" "web_search" """{"query":"weather"}"""
              MessageStream.webSearchResult "srvtoolu_01" ]
        StopReason = "pause_turn" }

/// 1回の`ask`を取り巻く偽の外部。
/// 偽のClaude APIには、既定のモデルの一覧と既定の応答を登録しておく。
/// `use`で受けると、スコープを抜ける時に偽の外部を片付ける。
type World
    (?authdReply: FakeAuthd.Reply list, ?githubCli: FakeGithubCli.Behavior, ?authdTimeout: TimeSpan)
    =
    let directory = new TemporaryDirectory()
    let api = new FakeClaudeApi.Server()

    let authd =
        new FakeAuthd.Server(
            directory.File "authd.sock",
            defaultArg authdReply [ FakeAuthd.bearer surrogate ]
        )

    let cli =
        FakeGithubCli.install
            directory
            (defaultArg githubCli (FakeGithubCli.PrintToken githubToken))

    do
        api.StubModel [ catalog ]
        api.StubMessage [ FakeClaudeApi.stream greeting ]

    /// 偽の外部の中にファイルを置くための一時ディレクトリ。
    member _.Directory: TemporaryDirectory = directory

    /// 偽のClaude API。
    member _.Api: FakeClaudeApi.Server = api

    /// 偽のauthd。
    member _.Authd: FakeAuthd.Server = authd

    /// 偽のGitHub CLI。
    member _.GithubCli: IAbsoluteFilePath = cli

    /// 偽の外部へ繋ぐ設定。
    member _.Settings: Settings.Settings =
        { ApiBaseUrl = api.Url
          AllowedHost = Set.singleton api.Url.Host
          AuthdSocket = authd.Socket
          AuthdTimeout = defaultArg authdTimeout (TimeSpan.FromSeconds 5.0)
          GithubCli = cli.PathExport
          SessionDirectory = directory.Path + DirectoryPath.ParseRelative "session" }

    interface IDisposable with
        member _.Dispose() =
            (authd :> IDisposable).Dispose()
            (api :> IDisposable).Dispose()
            (directory :> IDisposable).Dispose()

/// 実行の結果。
type Outcome =
    {
        ExitCode: int
        /// 標準出力へ書かれた内容。
        Output: string
        /// 標準エラー出力へ書かれた内容。
        Error: string
    }

/// 設定の読み方とコマンドライン引数を渡して実行する。
let runLoading (loadSettings: unit -> Settings.Settings) (argv: string list) : Task<Outcome> =
    task {
        use output = new StringWriter()
        use error = new StringWriter()
        let! exitCode = Program.run loadSettings output error (Array.ofList argv)

        return
            { ExitCode = exitCode
              Output = output.ToString()
              Error = error.ToString() }
    }

/// 設定とコマンドライン引数を渡して実行する。
let runWith (settings: Settings.Settings) (argv: string list) : Task<Outcome> =
    runLoading (fun () -> settings) argv

/// 偽の外部へ繋いで実行する。
let run (world: World) (argv: string list) : Task<Outcome> = runWith world.Settings argv

/// 偽の外部へ繋いで、`ask`に`option`を付けて実行する。
let ask (world: World) (option: string list) : Task<Outcome> = run world ("ask" :: option)

/// 偽の外部へ繋いで、プロンプトを`hello`にした`ask`に`option`を付けて実行する。
let askHello (world: World) (option: string list) : Task<Outcome> =
    ask world ([ "--prompt"; "hello" ] @ option)

/// 何が出力されたのかを、検査が落ちた時の説明に添える。
let private describe (outcome: Outcome) : string =
    $"終了コード: %d{outcome.ExitCode}\n標準出力: %s{outcome.Output}\n標準エラー出力: %s{outcome.Error}"

/// 成功した実行の、標準出力のJSONを読む。
let success (outcome: Outcome) : AskOutput =
    Assert.True((outcome.ExitCode = 0), describe outcome)
    read<AskOutput> outcome.Output

/// 失敗した実行の、標準エラー出力のJSONが伝える失敗の内訳を読む。
/// 失敗した時は、標準出力へは何も出さない。
let failure (outcome: Outcome) : ErrorDetail =
    Assert.True((outcome.ExitCode = 1), describe outcome)
    Assert.True(String.IsNullOrEmpty outcome.Output, describe outcome)
    (read<ErrorOutput> outcome.Error).Error

/// 偽のClaude APIが受け取った、ただ1つのMessages APIのリクエストのボディ。
let onlyMessageBody (world: World) : MessageBody =
    Assert.Single<MessageBody> world.Api.MessageBody

/// 外部と一切やり取りしなかったことを確かめる。
let assertUntouched (world: World) : unit =
    Assert.Empty world.Api.Request
    Assert.Empty world.Authd.Request
    Assert.Equal(None, FakeGithubCli.receivedArgument world.GithubCli)
