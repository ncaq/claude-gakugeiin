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

/// `--tools`に書けるツールの名前。
let choice: string list = List.map name all

/// 全てのツールを無効にする指定。
let private none: string = "none"

/// ツールの名前を読む。未知の名前は`None`。
let private tryParse (specifier: string) : Tool option =
    List.tryFind (fun (tool: Tool) -> name tool = specifier) all

/// `--tools`のカンマ区切りの指定を読む。
/// 未知の名前があれば、最初に見つかったものを`Error`で返す。
let tryParseList (specifier: string) : Result<Tool list, string> =
    if specifier.Trim() = none then
        Ok []
    else
        let items = CommaList.split specifier

        match List.tryFind (tryParse >> Option.isNone) items with
        | Some unknown -> Error unknown
        // 同じツールを2回送ると、APIが名前の重複として断る。
        | None -> Ok(items |> List.choose tryParse |> List.distinct)
