module ClaudeGakugeiin.AskFailure

open System
open System.Net
open Anthropic.Models.Models
open Singulink.IO

/// `ask`が失敗した理由。
type Reason =
    /// プロンプトが空白だけだった。
    | EmptyPrompt
    /// プロンプトのファイルを読めなかった。
    | PromptFileUnreadable of path: IAbsoluteFilePath * detail: string
    /// `--model`の指定を読めなかった。
    | UnknownModel of specifier: string
    /// ファミリーにactiveなモデルが無かった。
    | NoActiveModel of line: ModelLine
    /// `--tools`に未知の名前があった。
    | UnknownTool of name: string
    /// 続ける会話が保存されていなかった。
    | SessionNotFound of session: Session.Id
    /// 続ける会話を読めなかった。
    | SessionUnreadable of session: Session.Id * detail: string
    /// 会話を保存できなかった。
    | SessionUnwritable of detail: string
    /// 環境変数の値を、設定として読めなかった。
    | InvalidSetting of variable: string * detail: string
    /// GitHubのトークンを取り出せなかった。
    | GithubTokenUnavailable of detail: string
    /// authdからサロゲートを受け取れなかった。
    | CredentialUnavailable of detail: string
    /// 送り先が、サロゲートを送ってよいホストではなかった。
    | DisallowedHost of host: string
    /// APIがリクエストを断った。応答のステータスが無い失敗では`status`が`None`になる。
    | ApiRejected of status: HttpStatusCode option * detail: string
    /// 応答が始まるまでか、ストリームの途中で、APIが`limit`の間は何も返さなかった。
    | RequestTimedOut of limit: TimeSpan
    /// APIへ繋がらなかった。
    | ConnectionFailed of detail: string
    /// 想定していない失敗。
    | Unexpected of detail: string

/// `ask`の失敗。殻のどこからでも送出して、入口で受けて報告する。
exception AskFailed of reason: Reason

/// `ask`の失敗を送出する。
let fail (reason: Reason) : 'Value = raise (AskFailed reason)

/// 入口で受けた例外を、報告する失敗の理由にする。
/// 想定していない例外も、型の名前と説明を添えて、同じ形で報告できるようにする。
let ofException (failure: exn) : Reason =
    match failure with
    | AskFailed reason -> reason
    | unexpected -> Unexpected $"%s{unexpected.GetType().FullName}: %s{unexpected.Message}"

/// 失敗の種類を表す、決まった名前。呼び出し側が失敗を見分けるのに使う。
let kind (reason: Reason) : string =
    match reason with
    | EmptyPrompt -> "empty_prompt"
    | PromptFileUnreadable _ -> "prompt_file_error"
    | UnknownModel _ -> "unknown_model"
    | NoActiveModel _ -> "no_active_model"
    | UnknownTool _ -> "unknown_tool"
    | SessionNotFound _ -> "session_not_found"
    | SessionUnreadable _ -> "session_unreadable"
    | SessionUnwritable _ -> "session_unwritable"
    | InvalidSetting _ -> "setting_error"
    | GithubTokenUnavailable _ -> "github_token_unavailable"
    | CredentialUnavailable _ -> "credential_error"
    | DisallowedHost _ -> "disallowed_host"
    | ApiRejected _ -> "api_error"
    | RequestTimedOut _ -> "timeout"
    | ConnectionFailed _ -> "connection_error"
    | Unexpected _ -> "internal_error"

/// 人が読むための、失敗の説明。
let describe (reason: Reason) : string =
    match reason with
    | EmptyPrompt -> "プロンプトが空です。"
    | PromptFileUnreadable(path, detail) -> $"プロンプトのファイルを読めません: %s{path.PathDisplay}: %s{detail}"
    | UnknownModel specifier ->
        let families = CommaList.join ModelSelection.familyChoice
        $"モデルの指定を読めません: %s{specifier}。%s{families}のいずれか、latest、claude-で始まるIDを指定してください。"
    | NoActiveModel line -> $"%s{SdkEnum.name line}のファミリーに、activeなモデルがありません。"
    | UnknownTool name ->
        let tools = CommaList.join ServerTool.choice
        $"未知のサーバーツールです: %s{name}。%s{tools}から選んでください。"
    | SessionNotFound session -> $"会話が保存されていません: %s{Session.format session}"
    | SessionUnreadable(session, detail) -> $"会話を読めません: %s{Session.format session}: %s{detail}"
    | SessionUnwritable detail -> $"会話を保存できません: %s{detail}"
    | InvalidSetting(variable, detail) -> $"環境変数%s{variable}の値を読めません: %s{detail}"
    | GithubTokenUnavailable detail -> $"GitHubのトークンを取り出せません: %s{detail}"
    | CredentialUnavailable detail -> $"authdからサロゲートを受け取れません: %s{detail}"
    | DisallowedHost host -> $"サロゲートを送ってよいホストではありません: %s{host}"
    | ApiRejected(_, detail) -> detail
    | RequestTimedOut limit -> $"APIが%g{limit.TotalSeconds}秒の間、何も返しませんでした。"
    | ConnectionFailed detail -> $"APIへ繋がりません: %s{detail}"
    | Unexpected detail -> $"想定していない失敗です: %s{detail}"

/// APIが返したHTTPステータス。APIが断った失敗でなければ`None`。
let status (reason: Reason) : HttpStatusCode option =
    match reason with
    | ApiRejected(status, _) -> status
    | EmptyPrompt
    | PromptFileUnreadable _
    | UnknownModel _
    | NoActiveModel _
    | UnknownTool _
    | SessionNotFound _
    | SessionUnreadable _
    | SessionUnwritable _
    | InvalidSetting _
    | GithubTokenUnavailable _
    | CredentialUnavailable _
    | DisallowedHost _
    | RequestTimedOut _
    | ConnectionFailed _
    | Unexpected _ -> None
