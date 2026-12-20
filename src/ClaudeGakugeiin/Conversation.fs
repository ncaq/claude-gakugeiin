/// Messages APIへ送るリクエストの組み立てと、応答のまとめ。
module ClaudeGakugeiin.Conversation

open System
open System.Collections.Generic
open Anthropic.Core
open Anthropic.Models.Beta
open Anthropic.Models.Beta.Messages

/// 形を確かめ終えた、1回の`ask`の内容。
type Question =
    {
        Prompt: string
        System: string option
        /// 解決を終えたモデルのID。
        Model: ModelSelection.ModelId
        Effort: Effort option
        MaxTokens: int64
        ServerTool: ServerTool.Tool list
        /// Web検索とWeb取得のそれぞれを使える回数の上限。
        ToolMaxUses: int64
        /// GitHubのMCPサーバで使えるツールの範囲と、サーバへ渡すトークン。接続しない時は`None`。
        Github: (GithubMcp.Scope * Secret.Text) option
    }

/// Messages APIのMCPコネクタを有効にする、ベータの印。
let private mcpClientBeta: AnthropicBeta = AnthropicBeta.McpClient2025_11_20

/// サーバーツールの定義。版は、書いた時点で最新のものを使う。
/// code_executionの定義には上限の欄が無く、付けるとAPIが400を返す。
let private serverTool (maxUses: int64) (tool: ServerTool.Tool) : BetaToolUnion =
    match tool with
    | ServerTool.WebSearch -> BetaToolUnion(BetaWebSearchTool20260318(MaxUses = Nullable maxUses))
    | ServerTool.WebFetch -> BetaToolUnion(BetaWebFetchTool20260318(MaxUses = Nullable maxUses))
    | ServerTool.CodeExecution -> BetaToolUnion(BetaCodeExecutionTool20260521())

/// GitHubのMCPサーバのツールセット。
/// 範囲を絞る時は、既定を無効にして、名前を挙げたツールだけを有効にする。
let private githubToolset (scope: GithubMcp.Scope) : BetaToolUnion =
    match GithubMcp.enabledTool scope with
    | None -> BetaToolUnion(BetaMcpToolset GithubMcp.serverName)
    | Some tool ->
        BetaToolUnion(
            BetaMcpToolset(
                GithubMcp.serverName,
                DefaultConfig = BetaMcpToolDefaultConfig(Enabled = Nullable false),
                Configs =
                    (tool
                     |> List.map (fun (name: string) ->
                         name, BetaMcpToolConfig(Enabled = Nullable true))
                     |> readOnlyDict)
            )
        )

/// GitHubのMCPサーバへの繋ぎ方。
let private githubServer (token: Secret.Text) : BetaRequestMcpServerUrlDefinition =
    BetaRequestMcpServerUrlDefinition(
        Name = GithubMcp.serverName,
        Url = GithubMcp.serverUrl,
        AuthorizationToken = token.Reveal()
    )

/// 最初に送るリクエスト。
/// 値を持たない欄へ`null`を入れて送らないように、値がある欄だけを足していく。
let firstRequest (question: Question) : MessageCreateParams =
    let withSystem (parameters: MessageCreateParams) : MessageCreateParams =
        match question.System with
        | Some system -> MessageCreateParams(parameters, System = system)
        | None -> parameters

    let withEffort (parameters: MessageCreateParams) : MessageCreateParams =
        match question.Effort with
        | Some level ->
            MessageCreateParams(
                parameters,
                OutputConfig = BetaOutputConfig(Effort = ApiEnum<string, Effort>.op_Implicit level)
            )
        | None -> parameters

    let withTool (parameters: MessageCreateParams) : MessageCreateParams =
        let tool =
            (question.ServerTool |> List.map (serverTool question.ToolMaxUses))
            @ (question.Github
               |> Option.map (fun (scope: GithubMcp.Scope, _) -> githubToolset scope)
               |> Option.toList)

        match tool with
        | [] -> parameters
        | tool -> MessageCreateParams(parameters, Tools = tool)

    let withGithub (parameters: MessageCreateParams) : MessageCreateParams =
        match question.Github with
        | Some(_, token) ->
            let beta: ApiEnum<string, AnthropicBeta> =
                ApiEnum<string, AnthropicBeta>.op_Implicit mcpClientBeta

            MessageCreateParams(parameters, McpServers = [ githubServer token ], Betas = [ beta ])
        | None -> parameters

    MessageCreateParams(
        Model = question.Model,
        MaxTokens = question.MaxTokens,
        Messages = [ BetaMessageParam(BetaUserMessageParam(Content = question.Prompt)) ]
    )
    |> withSystem
    |> withEffort
    |> withTool
    |> withGithub

/// 応答の`stop_reason`。応答が途中で終わって伝えられなかった時は`None`。
let private stopReason (message: BetaMessage) : ApiEnum<string, BetaStopReason> option =
    // 公式SDKの型は`null`を許す注釈を持たないので、`obj`を経由して確かめる。
    message.StopReason
    |> box
    |> Option.ofObj
    |> Option.map (fun _ -> message.StopReason)

/// サーバーツールが長いターンを中断した応答かどうか。
let isPaused (message: BetaMessage) : bool =
    stopReason message
    |> Option.exists (fun (reason: ApiEnum<string, BetaStopReason>) ->
        reason.Value() = BetaStopReason.PauseTurn)

/// 中断したターンの続きを求めるリクエスト。
/// 返ってきたコンテンツブロックを、そのままassistantのターンとして足す。
/// 続きを促すuserのターンを足すと、APIは中断した所から再開できない。
let continuation (previous: MessageCreateParams) (paused: BetaMessage) : MessageCreateParams =
    let echoed =
        paused.Content
        |> Seq.map (fun (block: BetaContentBlock) -> BetaContentBlockParam block.Json)
        |> List.ofSeq

    let turn =
        BetaMessageParam(
            BetaAssistantMessageParam(
                Content = BetaMessageContentParam(echoed :> IReadOnlyList<BetaContentBlockParam>)
            )
        )

    MessageCreateParams(previous, Messages = List.ofSeq previous.Messages @ [ turn ])

/// ツールの呼び出しのブロックを数える時の名前。
/// サーバーツールはツールの名前、MCPのツールは`mcp:<サーバ名>:<ツール名>`にする。
let private toolLabel (block: BetaContentBlock) : string option =
    match block.Value with
    | :? BetaServerToolUseBlock as used -> Some(used.Name.Raw())
    | :? BetaMcpToolUseBlock as used -> Some $"mcp:%s{used.ServerName}:%s{used.Name}"
    | _ -> None

/// textブロックの文章。
let private blockText (block: BetaContentBlock) : string option =
    match block.Value with
    | :? BetaTextBlock as text -> Some text.Text
    | _ -> None

/// 全てのラウンドの応答を、1つの結果にまとめる。
/// 続きの要求はそれまでの会話を送り直すので、ラウンドごとに入力のトークンが課金される。
/// 呼び出し側が費用を知れるように、使用量は最後のラウンドの値ではなく合計にする。
let summarize (effort: Effort option) (rounds: BetaMessage list) : Report.AskOutput =
    let last = List.last rounds

    let block =
        rounds
        |> List.collect (fun (message: BetaMessage) -> List.ofSeq message.Content)

    let serverToolUse =
        rounds
        |> List.choose (fun (message: BetaMessage) -> Option.ofObj message.Usage.ServerToolUse)

    { Model = last.Model.Raw()
      Effort = Option.map SdkEnum.name effort
      // 公式SDKがまだ知らない理由も、APIが伝えた名前のまま出す。
      StopReason =
        stopReason last
        |> Option.map (fun (reason: ApiEnum<string, BetaStopReason>) -> reason.Raw())
      Usage =
        { InputTokens =
            rounds |> List.sumBy (fun (message: BetaMessage) -> message.Usage.InputTokens)
          OutputTokens =
            rounds |> List.sumBy (fun (message: BetaMessage) -> message.Usage.OutputTokens) }
      // 引用があると、APIは1つの文の途中でもtextブロックを分けるので、区切りを挟まずに繋げる。
      Text = block |> List.choose blockText |> String.concat ""
      ServerToolUse =
        { WebSearchRequests =
            serverToolUse
            |> List.sumBy (fun (usage: BetaServerToolUsage) -> usage.WebSearchRequests)
          WebFetchRequests =
            serverToolUse
            |> List.sumBy (fun (usage: BetaServerToolUsage) -> usage.WebFetchRequests) }
      ToolBlocks = block |> List.choose toolLabel |> List.countBy id |> Map.ofList }
