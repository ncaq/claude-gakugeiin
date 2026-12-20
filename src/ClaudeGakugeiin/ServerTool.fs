module ClaudeGakugeiin.ServerTool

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
    match tool with
    | WebSearch -> "web_search"
    | WebFetch -> "web_fetch"
    | CodeExecution -> "code_execution"

/// 全てのツールを無効にする指定。
let private none: string = "none"

/// `--tools`のカンマ区切りの指定を読む。
/// 未知の名前があれば、最初に見つかったものを`Error`で返す。
let tryParseList (specifier: string) : Result<Tool list, string> =
    if specifier.Trim() = none then
        Ok []
    else
        (CommaList.split specifier, Ok [])
        ||> List.foldBack (fun (item: string) (parsed: Result<Tool list, string>) ->
            match List.tryFind (fun (tool: Tool) -> name tool = item) all, parsed with
            // 前にある未知の名前を優先するので、後ろの結果が`Error`でも上書きする。
            | None, _ -> Error item
            | Some _, Error unknown -> Error unknown
            | Some tool, Ok tools -> Ok(tool :: tools))
        // 同じツールを2回送ると、APIが名前の重複として断る。
        |> Result.map List.distinct
