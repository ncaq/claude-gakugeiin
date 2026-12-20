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

/// 既定の設定。環境変数を読むのはここだけにする。
/// `lookup`は環境変数の名前から値を引く。
let fromEnvironment (lookup: string -> string option) : Settings =
    let authdSocket = lookup "JARVIS_AUTHD_SOCK"
    raise (NotImplementedException $"fromEnvironment %A{authdSocket}")
