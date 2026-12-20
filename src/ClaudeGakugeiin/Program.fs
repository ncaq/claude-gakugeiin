module ClaudeGakugeiin.Program

open System
open System.IO
open System.Threading.Tasks

/// コマンドライン引数を読んで実行し、終了コードを返す。
/// 結果は`output`へ、失敗の内訳は`error`へ書く。
let run
    (settings: Settings.Settings)
    (output: TextWriter)
    (error: TextWriter)
    (argv: string array)
    : Task<int> =
    raise (NotImplementedException $"run %A{(settings, output, error, argv)}")

[<EntryPoint>]
let main (_argv: string array) : int =
    printfn "%s" (Lib.greet "World")
    0
