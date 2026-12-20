module ClaudeGakugeiin.ServerTool

open System

/// Anthropicの側で動くサーバーツール。
[<Struct>]
type Tool =
    | WebSearch
    | WebFetch
    | CodeExecution

/// 指定を省いた時に有効にするツール。
let all: Tool list = [ WebSearch; WebFetch; CodeExecution ]

/// コマンドライン引数とAPIに現れる、ツールの名前。
let name (tool: Tool) : string =
    raise (NotImplementedException $"name %A{tool}")

/// `--tools`のカンマ区切りの指定を読む。
/// 未知の名前があれば、最初に見つかったものを`Error`で返す。
let tryParseList (specifier: string) : Result<Tool list, string> =
    raise (NotImplementedException $"tryParseList %s{specifier}")
