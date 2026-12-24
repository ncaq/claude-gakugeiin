/// `ask`が外とやり取りするJSONのうち、テストが検査する欄。
/// 実装の型を使い回さずにここで定義し直すことで、キーの名前の変化もテストで捕まえる。
module ClaudeGakugeiin.Test.JsonContract

open System.Text.Json
open System.Text.Json.Serialization

/// JSONを読む時の設定。
/// 欄が無いことも`null`も`None`として読む。
let readOptions: JsonSerializerOptions =
    let options =
        JsonSerializerOptions(PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower)

    JsonFSharpOptions
        .Default()
        .WithSkippableOptionFields(SkippableOptionFields.Always, deserializeNullAsNone = true)
        .AddToJsonSerializerOptions
        options

    options

/// JSONをレコードとして読む。
let read<'Record> (json: string) : 'Record =
    JsonSerializer.Deserialize<'Record>(json, readOptions)

/// 文字列をJSONの文字列リテラルにする。
let quote (text: string) : string = JsonSerializer.Serialize text

/// `usage`のうち、全てのラウンドを合計して出す欄。
type UsageOutput =
    { InputTokens: int
      CacheCreationInputTokens: int
      CacheReadInputTokens: int
      OutputTokens: int }

/// `ask`が成功した時に標準出力へ出すJSON。
type AskOutput =
    {
        /// このターンまでの会話を保存した識別子。保存しなかった時は`None`。
        SessionId: string option
        /// 会話を保存しなかった理由。保存した時は`None`。
        Warning: string option
        /// 応答が伝えてきた、実際に使われたモデルのID。
        Model: string
        /// 指定したeffort。指定を省いた時は`None`。
        Effort: string option
        StopReason: string
        Usage: UsageOutput
        /// 全てのラウンドのtextブロックを、順に繋げたもの。
        Text: string
        /// `usage.server_tool_use`の、全てのラウンドの合計。
        ServerToolUse: Map<string, int> option
        /// ツールの呼び出しのブロックの数。
        ToolBlocks: Map<string, int> option
    }

/// 失敗の内訳。
type ErrorDetail =
    {
        /// 失敗の種類を表す、決まった名前。
        Type: string
        Message: string
        /// APIが返したHTTPステータス。APIの失敗でなければ`None`。
        Status: int option
    }

/// 失敗した時に標準エラー出力へ出すJSON。
type ErrorOutput = { Error: ErrorDetail }

/// MCPのツールセットの中の、1つのツールの設定。
type ToolConfig = { Enabled: bool option }

/// Messages APIへ送る`tools`の1件。
/// サーバーツールとMCPのツールセットの両方を、同じレコードで読む。
type ToolDefinition =
    { Type: string
      Name: string option
      MaxUses: int option
      McpServerName: string option
      DefaultConfig: ToolConfig option
      Configs: Map<string, ToolConfig> option }

/// Messages APIへ送る`mcp_servers`の1件。
type McpServer =
    { Type: string
      Url: string
      Name: string
      AuthorizationToken: string option }

/// Messages APIへ送る`output_config`。
type OutputConfig = { Effort: string option }

/// Messages APIへ送るトップレベルの`cache_control`。
type CacheControl = { Type: string; Ttl: string option }

/// Messages APIへ送る`messages`の1件。
type MessageParam =
    {
        Role: string
        /// 文字列か、コンテンツブロックの並び。
        Content: JsonElement
    }

/// Messages APIへ送るボディ。
type MessageBody =
    {
        Model: string
        MaxTokens: int
        Stream: bool option
        /// 文字列か、textブロックの並び。
        System: JsonElement option
        Messages: MessageParam list
        Tools: ToolDefinition list option
        McpServers: McpServer list option
        OutputConfig: OutputConfig option
        CacheControl: CacheControl option
    }

/// textブロック。
type TextBlock = { Type: string; Text: string }

/// メッセージやシステムプロンプトの中身を文章として読む。
/// APIは文字列でもtextブロックの並びでも受け付けるので、どちらで送られても読めるようにする。
let plainText (content: JsonElement) : string =
    match content.ValueKind with
    | JsonValueKind.String -> content.GetString()
    | JsonValueKind.Array ->
        content.Deserialize<TextBlock list> readOptions
        |> List.map (fun (block: TextBlock) -> block.Text)
        |> String.concat ""
    | kind -> failwith $"文章として読めない形です: %A{kind}"

/// コンテンツブロックの並びを、1件ずつのJSONにする。
let contentBlocks (content: JsonElement) : JsonElement list =
    content.Deserialize<JsonElement list> readOptions

/// JSONの文字列を、中身を比べられる値として読む。
let parse (json: string) : JsonElement = read<JsonElement> json

/// JSONのオブジェクトを、キーごとの値として読む。
let members (json: string) : Map<string, JsonElement> = read<Map<string, JsonElement>> json

/// 2つのJSONが、キーの順や空白の違いを除いて同じ中身であることを確かめる。
let assertSameJson (expected: JsonElement) (actual: JsonElement) : unit =
    Xunit.Assert.True(
        JsonElement.DeepEquals(expected, actual),
        $"期待したJSON: %s{expected.GetRawText()}\n実際のJSON: %s{actual.GetRawText()}"
    )

/// 送るツールのうち、名前が一致するサーバーツール。
let serverTool (name: string) (body: MessageBody) : ToolDefinition option =
    body.Tools
    |> Option.defaultValue []
    |> List.tryFind (fun (tool: ToolDefinition) -> tool.Name = Some name)

/// 送るツールのうち、MCPのツールセット。
let mcpToolset (body: MessageBody) : ToolDefinition list =
    body.Tools
    |> Option.defaultValue []
    |> List.filter (fun (tool: ToolDefinition) -> tool.Type = "mcp_toolset")

/// MCPのツールセットの中で、明示的に有効にされたツールの名前。
let enabledTool (toolset: ToolDefinition) : Set<string> =
    toolset.Configs
    |> Option.defaultValue Map.empty
    |> Map.filter (fun _ (config: ToolConfig) -> config.Enabled = Some true)
    |> Map.keys
    |> Set.ofSeq

/// 件数の表から、0件の項目を除く。
/// 0件の項目を出すか省くかは実装に任せるので、比べる前に揃える。
let nonZero (count: Map<string, int> option) : Map<string, int> =
    count |> Option.defaultValue Map.empty |> Map.filter (fun _ value -> value <> 0)
