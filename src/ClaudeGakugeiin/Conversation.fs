/// Messages APIへ送るリクエストの組み立てと、応答のまとめ。
module ClaudeGakugeiin.Conversation

open System
open System.Collections.Generic
open Anthropic.Core
open Anthropic.Models.Beta
open Anthropic.Models.Beta.Messages

/// GitHubのMCPサーバへの繋ぎ方。
type GithubAccess =
    {
        /// サーバで使えるツールの範囲。
        Scope: GithubMcp.Scope
        /// サーバへ渡すトークン。
        Token: Secret.Text
    }

/// 形を確かめ終えた、1回の`ask`の内容。
type Question =
    {
        /// 続ける会話の、これまでのメッセージ。新しい会話では空にする。
        History: BetaMessageParam list
        Prompt: string
        System: string option
        /// 解決を終えたモデルのID。
        Model: ModelSelection.ModelId
        Effort: Effort option
        MaxTokens: int64
        ServerTool: ServerTool.Tool list
        /// Web検索とWeb取得のそれぞれを使える回数の上限。
        ToolMaxUses: int64
        /// 接続しない時は`None`。
        Github: GithubAccess option
    }

/// Messages APIのMCPコネクタを有効にする、ベータの印。
let private mcpClientBeta: ApiEnum<string, AnthropicBeta> =
    SdkEnum.wrap AnthropicBeta.McpClient2025_11_20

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

/// GitHubのMCPサーバの定義。
let private githubServer (token: Secret.Text) : BetaRequestMcpServerUrlDefinition =
    BetaRequestMcpServerUrlDefinition(
        Name = GithubMcp.serverName,
        Url = GithubMcp.serverUrl,
        AuthorizationToken = token.Reveal()
    )

/// リクエストへ載せるツールの定義。
/// サーバーツールの後ろに、接続する時だけGitHubのMCPサーバのツールセットを続ける。
let private toolDefinition (question: Question) : BetaToolUnion list =
    (question.ServerTool |> List.map (serverTool question.ToolMaxUses))
    @ (question.Github
       |> Option.map (fun (github: GithubAccess) -> githubToolset github.Scope)
       |> Option.toList)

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
                OutputConfig = BetaOutputConfig(Effort = SdkEnum.wrap level)
            )
        | None -> parameters

    let withTool (parameters: MessageCreateParams) : MessageCreateParams =
        match toolDefinition question with
        | [] -> parameters
        | tool -> MessageCreateParams(parameters, Tools = tool)

    let withGithub (parameters: MessageCreateParams) : MessageCreateParams =
        match question.Github with
        | Some github ->
            MessageCreateParams(
                parameters,
                McpServers = [ githubServer github.Token ],
                Betas = [ mcpClientBeta ]
            )
        | None -> parameters

    MessageCreateParams(
        Model = question.Model,
        MaxTokens = question.MaxTokens,
        Messages =
            question.History
            @ [ BetaMessageParam(BetaUserMessageParam(Content = question.Prompt)) ],
        // トップレベルの指定で自動キャッシュを有効にする。
        // ブレークポイントはAPIが最後のキャッシュ可能なブロックへ付け、会話が伸びるにつれて前へ進める。
        // 続けた会話では、前のターンまでの履歴がキャッシュから読まれる。
        CacheControl = BetaCacheControlEphemeral()
    )
    |> withSystem
    |> withEffort
    |> withTool
    |> withGithub

/// サーバーツールが長いターンを中断した応答かどうか。
/// 応答が途中で終わって`stop_reason`を伝えられなかった時は、中断ではない。
let isPaused (message: BetaMessage) : bool =
    Option.ofObj message.StopReason
    |> Option.exists (fun (reason: ApiEnum<string, BetaStopReason>) ->
        reason.Value() = BetaStopReason.PauseTurn)

/// 応答のコンテンツブロックを、そのまま持つassistantのターン。
/// thinkingブロックの署名やツールのブロックを改変するとAPIが断るので、受け取ったJSONのまま送り返す。
/// コンテンツブロックが無い応答は、APIが空のターンを断るので、ターンにしない。
let private assistantTurn (message: BetaMessage) : BetaMessageParam option =
    let echoed =
        message.Content
        |> Seq.map (fun (block: BetaContentBlock) -> BetaContentBlockParam block.Json)
        |> List.ofSeq

    match echoed with
    | [] -> None
    | echoed ->
        Some(
            BetaMessageParam(
                BetaAssistantMessageParam(
                    Content =
                        BetaMessageContentParam(echoed :> IReadOnlyList<BetaContentBlockParam>)
                )
            )
        )

/// 中断したターンの続きを求めるリクエスト。
/// 返ってきたコンテンツブロックを、そのままassistantのターンとして足す。
/// 続きを促すuserのターンを足すと、APIは中断した所から再開できない。
let continuation (previous: MessageCreateParams) (paused: BetaMessage) : MessageCreateParams =
    MessageCreateParams(
        previous,
        Messages = List.ofSeq previous.Messages @ Option.toList (assistantTurn paused)
    )

/// 全てのラウンドを終えた後の会話。次のターンへ引き継ぐ履歴になる。
/// 最初のリクエストのメッセージに、各ラウンドの応答をassistantのターンとして足す。
/// 中断したターンの続きを求めた時と同じ形にして、続きの会話でも同じ履歴を送る。
let transcript (first: MessageCreateParams) (rounds: BetaMessage list) : BetaMessageParam list =
    List.ofSeq first.Messages @ List.choose assistantTurn rounds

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

/// 全てのラウンドの応答を、1つの結果にまとめる。`rounds`には1つ以上の応答を渡す。
/// 続きの要求はそれまでの会話を送り直すので、ラウンドごとに入力のトークンが課金される。
/// 呼び出し側が費用を知れるように、使用量は最後のラウンドの値ではなく合計にする。
let summarize
    (saving: Session.Saving)
    (effort: Effort option)
    (rounds: BetaMessage list)
    : Report.AskOutput =
    let last = List.last rounds

    let block =
        rounds
        |> List.collect (fun (message: BetaMessage) -> List.ofSeq message.Content)

    let usage = rounds |> List.map (fun (message: BetaMessage) -> message.Usage)

    let serverToolUse =
        usage
        |> List.choose (fun (usage: BetaUsage) -> Option.ofObj usage.ServerToolUse)

    { SessionId =
        match saving with
        | Session.Saved session -> Some(Session.format session)
        | Session.NotSaved _ -> None
      Warning =
        match saving with
        | Session.Saved _ -> None
        | Session.NotSaved reason -> Some reason
      Model = last.Model.Raw()
      Effort = Option.map SdkEnum.name effort
      // 公式SDKがまだ知らない理由も、APIが伝えた名前のまま出す。
      StopReason =
        Option.ofObj last.StopReason
        |> Option.map (fun (reason: ApiEnum<string, BetaStopReason>) -> reason.Raw())
      Usage =
        { InputTokens = usage |> List.sumBy (fun (usage: BetaUsage) -> usage.InputTokens)
          CacheCreationInputTokens =
            usage
            |> List.sumBy (fun (usage: BetaUsage) ->
                usage.CacheCreationInputTokens |> Option.ofNullable |> Option.defaultValue 0L)
          CacheReadInputTokens =
            usage
            |> List.sumBy (fun (usage: BetaUsage) ->
                usage.CacheReadInputTokens |> Option.ofNullable |> Option.defaultValue 0L)
          OutputTokens = usage |> List.sumBy (fun (usage: BetaUsage) -> usage.OutputTokens) }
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
