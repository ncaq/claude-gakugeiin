/// `ask`の実行。読んで、確かめて、送って、まとめる。
module ClaudeGakugeiin.Ask

open System
open System.IO
open System.Text
open System.Threading.Tasks
open Anthropic
open Anthropic.Models.Beta.Messages
open FSharp.Control

/// 1回の`ask`で送るMessages APIのリクエストの数の上限。
/// 中断が続くターンを、いつまでも続けないために置く。
let private maxRound: int = 5

/// 壊れたバイト列を置き換え文字にせずに、失敗として伝えるUTF-8。
/// 置き換えて送ると、質問が黙って変わってしまう。
let private strictUtf8: Encoding = UTF8Encoding(false, true)

/// プロンプトを読む。
let private readPrompt (source: CommandLine.PromptSource) : Task<string> =
    task {
        match source with
        | CommandLine.Inline text -> return text
        | CommandLine.PromptFile path ->
            try
                return! File.ReadAllTextAsync(path.PathExport, strictUtf8)
            with
            | :? DecoderFallbackException ->
                return AskFailure.fail (AskFailure.PromptFileUnreadable(path, "UTF-8として読めません。"))
            | (:? IOException | :? UnauthorizedAccessException) as error ->
                return AskFailure.fail (AskFailure.PromptFileUnreadable(path, error.Message))
    }

/// 外へ問い合わせる前に確かめられることを、全て確かめる。
/// 途中まで問い合わせてから止まることが無いように、入力の誤りは先に報告する。
let private validate
    (option: CommandLine.AskOption)
    (prompt: string)
    : ServerTool.Tool list * ModelSelection.Selection =
    if String.IsNullOrWhiteSpace prompt then
        AskFailure.fail AskFailure.EmptyPrompt

    let tool =
        match ServerTool.tryParseList option.Tools with
        | Ok tool -> tool
        | Error name -> AskFailure.fail (AskFailure.UnknownTool name)

    let selection =
        match ModelSelection.tryParse option.Model with
        | Some selection -> selection
        | None -> AskFailure.fail (AskFailure.UnknownModel option.Model)

    tool, selection

/// GitHubのMCPサーバへ接続する時に、サーバへ渡すトークンを取り出す。
/// 取り出したトークンは`secret`へ覚えさせる。
let private githubAccess
    (settings: Settings.Settings)
    (secret: Secret.Registry)
    (scope: GithubMcp.Scope option)
    : Task<Conversation.GithubAccess option> =
    task {
        match scope with
        | None -> return None
        | Some scope ->
            let! token = GithubCli.fetchToken settings.GithubCli
            secret.Remember token
            return Some({ Scope = scope; Token = token }: Conversation.GithubAccess)
    }

/// モデルの指定を、APIへ送るIDへ解決する。
let private resolveModel
    (client: AnthropicClient)
    (timeout: TimeSpan)
    (selection: ModelSelection.Selection)
    : Task<ModelSelection.ModelId> =
    task {
        match selection with
        | ModelSelection.Pinned model -> return model
        | ModelSelection.NewestInFamily line ->
            let! models = ClaudeApi.listModel client timeout

            match ModelSelection.newestActive line models with
            | Some newest -> return ModelSelection.modelId newest.ID
            | None -> return AskFailure.fail (AskFailure.NoActiveModel line)
    }

/// リクエストを送って、サーバーツールがターンを中断している間は続きを求める。
/// 全てのラウンドの応答を、届いた順に返す。
let private converse
    (client: AnthropicClient)
    (timeout: TimeSpan)
    (first: MessageCreateParams)
    : Task<BetaMessage list> =
    // 状態は、次に送るリクエストと、あと何回送れるか。送り終えたら`None`にする。
    Some(first, maxRound)
    |> TaskSeq.unfoldAsync (fun (state: (MessageCreateParams * int) option) ->
        task {
            match state with
            | None -> return None
            | Some(parameters, remaining) ->
                let! message = ClaudeApi.send client timeout parameters

                let next =
                    if Conversation.isPaused message && 1 < remaining then
                        Some(Conversation.continuation parameters message, remaining - 1)
                    else
                        None

                return Some(message, next)
        })
    |> TaskSeq.toListAsync

/// `ask`を実行して、結果をまとめる。
/// 失敗は`AskFailure.AskFailed`として送出する。受け取った秘密は`secret`へ覚えさせる。
let run
    (settings: Settings.Settings)
    (secret: Secret.Registry)
    (option: CommandLine.AskOption)
    : Task<Report.AskOutput> =
    task {
        let! prompt = readPrompt option.Prompt
        let tool, selection = validate option prompt

        // 手元で済むことを、APIへ問い合わせる前に済ませる。
        let! history =
            match option.Session with
            | Some session -> SessionStore.load settings.SessionDirectory session
            | None -> Task.FromResult []

        SessionStore.prepare settings.SessionDirectory
        let! github = githubAccess settings secret option.GithubScope

        use authd = Authd.connect settings.AuthdSocket
        use http = ClaudeApi.transport ()
        use credential = new ClaudeApi.CredentialHandler(settings, authd, secret)
        use client = ClaudeApi.connect settings http credential option.Timeout

        let! model = resolveModel client option.Timeout selection

        let question: Conversation.Question =
            { History = history
              Prompt = prompt
              System = option.System
              Model = model
              Effort = option.Effort
              MaxTokens = option.MaxTokens
              ServerTool = tool
              ToolMaxUses = option.ToolMaxUses
              Github = github }

        let first = Conversation.firstRequest question
        let! round = converse client option.Timeout first

        // 中断したまま打ち切った会話を続けると、中断したassistantのターンの直後にuserのターンを足すことになる。
        // 結果の無いツールの呼び出しが残った履歴はAPIが断るおそれがあるので、続けられる会話として保存しない。
        let! saving =
            if Conversation.isPaused (List.last round) then
                Task.FromResult(
                    Session.NotSaved
                        $"%d{maxRound}回のリクエストの後もターンが中断したままなので、この会話は続けられません。"
                )
            else
                SessionStore.save settings.SessionDirectory (Conversation.transcript first round)

        return Conversation.summarize saving option.Effort round
    }
