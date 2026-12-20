module ClaudeGakugeiin.Program

open System
open System.IO
open System.Threading.Tasks
open Argu
open ClaudeGakugeiin.CommandLine

/// コマンドライン引数を読む。
/// 使い方の誤りもヘルプの要求も、Arguが送出した例外のまま`Error`で返す。
let private parse (argv: string array) : Result<AskOption, ArguParseException> =
    let parser =
        ArgumentParser.Create<RootCommand.Args>(programName = "claude-gakugeiin")

    try
        match (parser.ParseCommandLine argv).GetSubCommand() with
        | RootCommand.Ask sub -> Ok(askOption sub)
    with :? ArguParseException as usage ->
        Error usage

/// `ask`を実行して、結果か失敗の内訳を書き出し、終了コードを返す。
/// 想定していない失敗も、秘密を消した説明にして同じ形で報告する。
/// 例外をそのまま落とすと、スタックトレースやメッセージに秘密が写ることがある。
/// 設定を読めない失敗も同じ形で報告するために、設定はここで読む。
let private ask
    (loadSettings: unit -> Settings.Settings)
    (output: TextWriter)
    (error: TextWriter)
    (option: AskOption)
    : Task<int> =
    task {
        let secret = Secret.Registry()

        try
            let! answer = Ask.run (loadSettings ()) secret option
            do! Report.writeResult output secret answer
            return 0
        with failure ->
            do! Report.writeFailure error secret (AskFailure.ofException failure)
            return 1
    }

/// コマンドライン引数を読んで実行し、終了コードを返す。
/// 結果は`output`へ、失敗の内訳は`error`へ書く。
/// `loadSettings`は、`ask`を実行する時にだけ呼ぶ。
/// ヘルプの要求と使い方の誤りは、設定を読めない環境でも報告できる。
let run
    (loadSettings: unit -> Settings.Settings)
    (output: TextWriter)
    (error: TextWriter)
    (argv: string array)
    : Task<int> =
    task {
        match parse argv with
        | Ok option -> return! ask loadSettings output error option
        // ヘルプの要求は求めた通りの結果なので、標準出力へ出して正常終了にする。
        | Error usage when usage.ErrorCode = ErrorCode.HelpText ->
            do! output.WriteLineAsync usage.Message
            return 0
        | Error usage ->
            do! error.WriteLineAsync usage.Message
            return 1
    }

[<EntryPoint>]
let main (argv: string array) : int =
    let loadSettings () : Settings.Settings =
        Settings.fromEnvironment (Environment.GetEnvironmentVariable >> Option.ofObj)

    (run loadSettings Console.Out Console.Error argv).GetAwaiter().GetResult()
