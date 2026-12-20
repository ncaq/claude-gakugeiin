/// 一時ディレクトリへ置く偽のGitHub CLI。
module ClaudeGakugeiin.Test.FakeGithubCli

open System.IO
open Singulink.IO
open ClaudeGakugeiin.Test.TestPath

/// 偽のGitHub CLIの振る舞い。
type Behavior =
    /// トークンを標準出力へ出して、成功する。
    | PrintToken of token: string
    /// 標準出力と標準エラー出力の両方へ`message`を出して、`exitCode`で失敗する。
    | Fail of exitCode: int * message: string
    /// 何も出さずに、成功する。
    | PrintNothing
    /// コマンドが存在しない。
    | NotInstalled

/// 偽のGitHub CLIが、受け取った引数を書き残すファイル。
let private argumentFile (cli: IAbsoluteFilePath) : IAbsoluteFilePath =
    cli.ParentDirectory + parseRelativeFile "gh.argument"

/// 引数を書き残してから`body`を実行する、シェルスクリプト。
let private script (cli: IAbsoluteFilePath) (body: string) : string =
    sprintf "#!/bin/sh\nprintf '%%s\\n' \"$*\" >'%s'\n%s\n" (argumentFile cli).PathExport body

/// 偽のGitHub CLIを一時ディレクトリへ置いて、そのパスを返す。
let install (directory: TemporaryDirectory) (behavior: Behavior) : IAbsoluteFilePath =
    let cli = directory.File "gh"

    let write (body: string) : unit =
        File.WriteAllText(cli.PathExport, script cli body)

        File.SetUnixFileMode(
            cli.PathExport,
            UnixFileMode.UserRead ||| UnixFileMode.UserWrite ||| UnixFileMode.UserExecute
        )

    match behavior with
    | PrintToken token -> write (sprintf "printf '%%s\\n' '%s'" token)
    | Fail(exitCode, message) ->
        write (
            sprintf
                "printf '%%s\\n' '%s'\nprintf '%%s\\n' '%s' >&2\nexit %d"
                message
                message
                exitCode
        )
    | PrintNothing -> write "exit 0"
    | NotInstalled -> ()

    cli

/// 偽のGitHub CLIが受け取った引数。1度も呼ばれていなければ`None`。
let receivedArgument (cli: IAbsoluteFilePath) : string option =
    let file = argumentFile cli

    if file.Exists then
        Some((File.ReadAllText file.PathExport).Trim())
    else
        None
