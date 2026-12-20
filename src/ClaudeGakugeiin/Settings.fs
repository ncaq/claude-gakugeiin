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
      GithubCli = "gh" }
