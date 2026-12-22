/// Messages APIがストリーミングで返す応答を組み立てる。
module ClaudeGakugeiin.Test.MessageStream

open ClaudeGakugeiin.Test.JsonContract

/// 応答の1つのコンテンツブロック。
type Block =
    {
        /// ストリーミングしない応答に現れる、完成したブロックのJSON。
        Complete: string
        /// `content_block_start`に載る、中身が空のブロックのJSON。
        Start: string
        /// `content_block_delta`に載る差分のJSON。
        Delta: string list
    }

/// 文字列をおよそ半分に分ける。差分が複数のイベントへ分かれて届く状況を作る。
let private halve (text: string) : string list =
    let middle = text.Length / 2
    [ text.Substring(0, middle); text.Substring middle ]

/// ツールの入力のJSONを運ぶ差分。
let private inputDelta (input: string) : string list =
    halve input
    |> List.map (fun (piece: string) ->
        sprintf """{"type":"input_json_delta","partial_json":%s}""" (quote piece))

/// 差分が1つのイベントで届くtextブロック。
let text (content: string) : Block =
    { Complete = sprintf """{"type":"text","text":%s}""" (quote content)
      Start = """{"type":"text","text":""}"""
      Delta = [ sprintf """{"type":"text_delta","text":%s}""" (quote content) ] }

/// 中身を表示しない設定のthinkingブロック。文章は空で、署名だけを持つ。
let thinking (signature: string) : Block =
    { Complete = sprintf """{"type":"thinking","thinking":"","signature":%s}""" (quote signature)
      Start = """{"type":"thinking","thinking":"","signature":""}"""
      Delta = [ sprintf """{"type":"signature_delta","signature":%s}""" (quote signature) ] }

/// サーバーツールの呼び出しのブロック。`input`は入力のJSON。
let serverToolUse (id: string) (name: string) (input: string) : Block =
    { Complete =
        sprintf
            """{"type":"server_tool_use","id":%s,"name":%s,"input":%s}"""
            (quote id)
            (quote name)
            input
      Start =
        sprintf
            """{"type":"server_tool_use","id":%s,"name":%s,"input":{}}"""
            (quote id)
            (quote name)
      Delta = inputDelta input }

/// Web検索の結果のブロック。
let webSearchResult (toolUseId: string) : Block =
    let found =
        """{"type":"web_search_result","title":"Example","url":"https://example.com/","""
        + """"encrypted_content":"ZW5jcnlwdGVk","page_age":null}"""

    let complete =
        sprintf
            """{"type":"web_search_tool_result","tool_use_id":%s,"content":[%s]}"""
            (quote toolUseId)
            found

    { Complete = complete
      Start = complete
      Delta = [] }

/// MCPのツールの呼び出しのブロック。`input`は入力のJSON。
let mcpToolUse (id: string) (serverName: string) (name: string) (input: string) : Block =
    { Complete =
        sprintf
            """{"type":"mcp_tool_use","id":%s,"name":%s,"server_name":%s,"input":%s}"""
            (quote id)
            (quote name)
            (quote serverName)
            input
      Start =
        sprintf
            """{"type":"mcp_tool_use","id":%s,"name":%s,"server_name":%s,"input":{}}"""
            (quote id)
            (quote name)
            (quote serverName)
      Delta = inputDelta input }

/// MCPのツールの結果のブロック。
let mcpToolResult (toolUseId: string) (content: string) : Block =
    let result = sprintf """{"type":"text","text":%s}""" (quote content)

    let complete =
        sprintf
            """{"type":"mcp_tool_result","tool_use_id":%s,"is_error":false,"content":[%s]}"""
            (quote toolUseId)
            result

    { Complete = complete
      Start = complete
      Delta = [] }

/// 1回の応答の使用量。
type Usage =
    { InputTokens: int
      CacheCreationInputTokens: int
      CacheReadInputTokens: int
      OutputTokens: int
      WebSearchRequests: int
      WebFetchRequests: int }

/// サーバーツールを使わず、キャッシュにも触れなかった応答の使用量。
let tokens (input: int) (output: int) : Usage =
    { InputTokens = input
      CacheCreationInputTokens = 0
      CacheReadInputTokens = 0
      OutputTokens = output
      WebSearchRequests = 0
      WebFetchRequests = 0 }

/// 1回の応答。
type Reply =
    {
        /// 応答が伝える、実際に使われたモデルのID。
        Model: string
        Block: Block list
        StopReason: string
        Usage: Usage
    }

let private event (name: string) (data: string) : string =
    sprintf "event: %s\ndata: %s\n\n" name data

let private messageStart (reply: Reply) : string =
    let usage =
        sprintf """{"input_tokens":%d,"output_tokens":0}""" reply.Usage.InputTokens

    let message =
        [ """{"id":"msg_test","type":"message","role":"assistant","""
          sprintf """"model":%s,"content":[],""" (quote reply.Model)
          sprintf """"stop_reason":null,"stop_sequence":null,"usage":%s}""" usage ]
        |> String.concat ""

    sprintf """{"type":"message_start","message":%s}""" message
    |> event "message_start"

let private blockEvent (index: int) (block: Block) : string list =
    let start =
        sprintf """{"type":"content_block_start","index":%d,"content_block":%s}""" index block.Start
        |> event "content_block_start"

    let delta =
        block.Delta
        |> List.map (fun (delta: string) ->
            sprintf """{"type":"content_block_delta","index":%d,"delta":%s}""" index delta
            |> event "content_block_delta")

    let stop =
        sprintf """{"type":"content_block_stop","index":%d}""" index
        |> event "content_block_stop"

    [ start ] @ delta @ [ stop ]

let private messageDelta (reply: Reply) : string =
    let serverToolUse =
        sprintf
            """{"web_search_requests":%d,"web_fetch_requests":%d}"""
            reply.Usage.WebSearchRequests
            reply.Usage.WebFetchRequests

    let usage =
        [ sprintf
              """{"input_tokens":%d,"cache_creation_input_tokens":%d,"""
              reply.Usage.InputTokens
              reply.Usage.CacheCreationInputTokens
          sprintf
              """"cache_read_input_tokens":%d,"output_tokens":%d,"server_tool_use":%s}"""
              reply.Usage.CacheReadInputTokens
              reply.Usage.OutputTokens
              serverToolUse ]
        |> String.concat ""

    sprintf
        """{"type":"message_delta","delta":{"stop_reason":%s,"stop_sequence":null},"usage":%s}"""
        (quote reply.StopReason)
        usage
    |> event "message_delta"

/// 応答の始まりから、全てのコンテンツブロックを送り終えるまでのイベント。
let private opening (reply: Reply) : string list =
    messageStart reply :: (reply.Block |> List.mapi blockEvent |> List.concat)

/// 最後まで届いた応答の、イベントの並び。
let render (reply: Reply) : string =
    opening reply
    @ [ messageDelta reply; event "message_stop" """{"type":"message_stop"}""" ]
    |> String.concat ""

/// コンテンツブロックを送った後に、何も送らなくなる応答の、それまでのイベントの並び。
let renderStalled (reply: Reply) : string = opening reply |> String.concat ""

/// コンテンツブロックを送った後に、APIが過負荷のエラーを伝えて終わる応答の、イベントの並び。
let renderInterrupted (reply: Reply) : string =
    opening reply
    @ [ event
            "error"
            """{"type":"error","error":{"type":"overloaded_error","message":"Overloaded"}}""" ]
    |> String.concat ""
