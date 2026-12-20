module ClaudeGakugeiin.Program

open System
open System.IO
open System.Threading.Tasks
open Argu
open ClaudeGakugeiin.CommandLine

/// `ask`を実行して、結果か失敗の内訳を書き出し、終了コードを返す。
/// 想定していない失敗も、秘密を消した説明にして同じ形で報告する。
/// 例外をそのまま落とすと、スタックトレースやメッセージに秘密が写ることがある。
let private ask
    (settings: Settings.Settings)
    (output: TextWriter)
    (error: TextWriter)
    (option: AskOption)
    : Task<int> =
    task {
        let secret = Secret.Registry()

        try
            let! answer = Ask.run settings secret option
            do! Report.writeResult output secret answer
            return 0
        with
        | AskFailure.AskFailed reason ->
            do! Report.writeFailure error secret reason
            return 1
        | unexpected ->
            let detail = $"%s{unexpected.GetType().FullName}: %s{unexpected.Message}"
            do! Report.writeFailure error secret (AskFailure.Unexpected detail)
            return 1
    }

/// コマンドライン引数を読んで実行し、終了コードを返す。
/// 結果は`output`へ、失敗の内訳は`error`へ書く。
let run
    (settings: Settings.Settings)
    (output: TextWriter)
    (error: TextWriter)
    (argv: string array)
    : Task<int> =
    task {
        let parser =
            ArgumentParser.Create<RootCommand.Args>(programName = "claude-gakugeiin")

        let command =
            try
                match (parser.ParseCommandLine argv).GetSubCommand() with
                | RootCommand.Ask sub -> Ok(askOption sub)
            with :? ArguParseException as usage ->
                Error usage

        match command with
        | Ok option -> return! ask settings output error option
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
    let settings =
        Settings.fromEnvironment (Environment.GetEnvironmentVariable >> Option.ofObj)

    (run settings Console.Out Console.Error argv).GetAwaiter().GetResult()
