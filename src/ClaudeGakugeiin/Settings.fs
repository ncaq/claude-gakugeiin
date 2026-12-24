module ClaudeGakugeiin.Settings

open System
open Singulink.IO

/// 外の世界との繋ぎ方。
type Settings =
    {
        /// Claude APIのベースURL。
        ApiBaseUrl: Uri
        /// サロゲートを付けたリクエストを送ってよいホスト。
        AllowedHost: Set<string>
        /// authdのUnixドメインソケット。
        AuthdSocket: IAbsoluteFilePath
        /// authdとのやり取りを打ち切るまでの時間。
        AuthdTimeout: TimeSpan
        /// GitHubのトークンを取り出すGitHub CLIのコマンド。
        GithubCli: string
        /// 会話を保存するディレクトリ。
        SessionDirectory: IAbsoluteDirectoryPath
    }

/// Claude APIの本番のホスト。
let private productionHost: string = "api.anthropic.com"

/// Museのランタイムが用意する、authdのソケットの既定のパス。
let private defaultAuthdSocket: string = "/run/hatch/auth/authd.sock"

/// authdのソケットのパスを上書きする環境変数。
let private authdSocketVariable: string = "JARVIS_AUTHD_SOCK"

/// authdのソケットのパスを読む。
/// 読めない値を例外のまま落とすと、失敗がJSONで報告されないので、設定の失敗として送出する。
let private resolveSocket (path: string) : IAbsoluteFilePath =
    try
        Paths.resolveFile path
    with :? ArgumentException as error ->
        AskFailure.fail (
            AskFailure.InvalidSetting(
                authdSocketVariable,
                $"ソケットのファイルのパスではありません: %s{error.Message}"
            )
        )

/// 状態のディレクトリの下で、会話を保存するディレクトリ。
let private sessionSubdirectory: IRelativeDirectoryPath =
    DirectoryPath.ParseRelative "claude-gakugeiin/session"

/// 空でない絶対パスとして読めるディレクトリのパス。
let private tryAbsoluteDirectory (path: string) : IAbsoluteDirectoryPath option =
    if String.IsNullOrWhiteSpace path then
        None
    else
        try
            Some(DirectoryPath.ParseAbsolute path)
        with :? ArgumentException ->
            None

/// 会話を保存するディレクトリを決める。
/// XDG Base Directoryの決まりに従い、`XDG_STATE_HOME`が絶対パスでなければ`HOME`の下の既定の場所を使う。
let private resolveSessionDirectory (lookup: string -> string option) : IAbsoluteDirectoryPath =
    let stateHome =
        match lookup "XDG_STATE_HOME" |> Option.bind tryAbsoluteDirectory with
        | Some stateHome -> stateHome
        | None ->
            match lookup "HOME" |> Option.bind tryAbsoluteDirectory with
            | Some home -> home + DirectoryPath.ParseRelative ".local/state"
            | None ->
                AskFailure.fail (
                    AskFailure.InvalidSetting(
                        "HOME",
                        "会話を保存する場所を決めるために、XDG_STATE_HOMEかHOMEへ絶対パスを設定してください。"
                    )
                )

    stateHome + sessionSubdirectory

/// 既定の設定。環境変数を読むのはここだけにする。
/// `lookup`は環境変数の名前から値を引く。
/// 環境変数の値を読めない時は、`AskFailure.AskFailed`を送出する。
/// 公式SDKは`ANTHROPIC_BASE_URL`で送り先を変えられるが、
/// 環境変数だけでサロゲートを別のホストへ送らせることができないように、送り先は固定する。
let fromEnvironment (lookup: string -> string option) : Settings =
    let authdSocket =
        lookup authdSocketVariable
        |> Option.filter (fun (path: string) -> not (String.IsNullOrWhiteSpace path))
        |> Option.defaultValue defaultAuthdSocket

    { ApiBaseUrl = Uri $"https://%s{productionHost}/"
      AllowedHost = Set.singleton productionHost
      AuthdSocket = resolveSocket authdSocket
      AuthdTimeout = TimeSpan.FromSeconds 5.0
      GithubCli = "gh"
      SessionDirectory = resolveSessionDirectory lookup }
