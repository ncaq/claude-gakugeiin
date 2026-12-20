module ClaudeGakugeiin.GithubMcp

/// GitHubのリモートMCPサーバのうち、使えるツールの範囲。
type Scope =
    /// 組み込みの読み取り専用の許可リストだけを使える。
    | ReadOnly
    /// 名前を挙げたツールだけを使える。
    | Only of tool: string list
    /// 書き込み系を含む全てのツールを使える。
    | Full

/// GitHubのリモートMCPサーバのURL。
let serverUrl: string = "https://api.githubcopilot.com/mcp/"

/// リクエストの中で、MCPサーバとツールセットを結び付ける名前。
let serverName: string = "github"

/// 読み取り専用の許可リスト。
let readOnlyTool: string list =
    [ "get_me"
      "search_repositories"
      "get_file_contents"
      "list_branches"
      "list_commits"
      "get_commit"
      "search_code"
      "list_tags"
      "get_tag"
      "list_releases"
      "get_latest_release"
      "get_release_by_tag"
      "list_issues"
      "issue_read"
      "search_issues"
      "list_pull_requests"
      "pull_request_read"
      "search_pull_requests"
      "search_users"
      "list_workflows"
      "list_workflow_runs"
      "get_workflow_run"
      "get_job_logs" ]

/// `--github-mcp`に渡せる指定と、その指定が表す範囲。`None`は接続しない。
let private scopeBySpecifier: (string * Scope option) list =
    [ "none", None; "readonly", Some ReadOnly; "full", Some Full ]

/// `--github-mcp`に渡せる指定。
let scopeChoice: string list = List.map fst scopeBySpecifier

/// `--github-mcp`の指定を読む。
/// 接続しない指定は`Ok None`になる。読めない指定は、その指定を`Error`で返す。
let tryParseScope (specifier: string) : Result<Scope option, string> =
    match List.tryFind (fun (name: string, _) -> name = specifier) scopeBySpecifier with
    | Some(_, scope) -> Ok scope
    | None -> Error specifier

/// `--github-mcp-tools`のカンマ区切りの指定を、範囲として読む。
/// 名前の無いリストを無制限として扱うと、書き込み系のツールまで黙って有効になるので、
/// 読み取り専用にする。
let restrict (specifier: string) : Scope =
    match CommaList.split specifier with
    | [] -> ReadOnly
    | tool -> Only(List.distinct tool)

/// 範囲が有効にするツールの名前。`None`は、サーバの全てのツールを有効にする。
let enabledTool (scope: Scope) : string list option =
    match scope with
    | ReadOnly -> Some readOnlyTool
    | Only tool -> Some tool
    | Full -> None
