module ClaudeGakugeiin.CommandLine

open System
open Argu
open Singulink.IO

module Ask =
    [<Struct>]
    type Args =
        | [<Unique>] Prompt of text: string
        | [<Unique>] Prompt_File of path: string
        | [<Unique>] System of text: string
        | [<Unique>] Model of specifier: string
        | [<Unique>] Effort of level: string
        | [<Unique>] Max_Tokens of count: int64
        | [<Unique>] Timeout of seconds: int
        | [<Unique>] Tools of list: string
        | [<Unique>] Tool_Max_Uses of count: int64
        | [<Unique>] Github_Mcp of scope: string
        | [<Unique>] Github_Mcp_Tools of list: string

        interface IArgParserTemplate with
            member this.Usage =
                match this with
                | Prompt _ -> "プロンプト。--prompt-fileとどちらか一方を渡す。"
                | Prompt_File _ -> "プロンプトを読む、UTF-8のファイルのパス。"
                | System _ -> "システムプロンプト。"
                | Model _ ->
                    let families =
                        ModelSelection.families |> List.map SdkEnum.name |> String.concat ", "

                    $"%s{families}のいずれかのファミリー。"
                    + "呼び出しのたびに、その中で最も新しいモデルへ解決する。"
                    + "latestは既定のファミリーを指す。"
                    + "claude-で始まるIDを渡すと、そのIDに固定する。"
                    + $"既定は%s{SdkEnum.name ModelSelection.defaultFamily}。"
                | Effort _ ->
                    // 選べるeffortは公式SDKの列挙型から引くので、公式SDKが増やせば説明も増える。
                    let levels =
                        Enum.GetValues<Anthropic.Models.Beta.Messages.Effort>()
                        |> List.ofArray
                        |> List.map SdkEnum.name
                        |> String.concat ", "

                    $"%s{levels}のいずれか。noneはモデルの既定に任せる。既定はnone。"
                | Max_Tokens _ -> "応答のトークン数の上限。既定は64000。"
                | Timeout _ -> "応答が始まるのを待つ秒数。既定は600。"
                | Tools _ ->
                    "有効にするサーバーツール。web_search, web_fetch, code_executionをカンマで区切る。"
                    + "noneは全て無効にする。既定は全て有効。"
                | Tool_Max_Uses _ -> "web_searchとweb_fetchのそれぞれを使える回数の上限。既定は200。"
                | Github_Mcp _ ->
                    "GitHubのMCPサーバで使えるツールの範囲。readonlyは読み取り専用、"
                    + "fullは書き込み系を含む全て、noneは接続しない。既定はreadonly。"
                | Github_Mcp_Tools _ -> "GitHubのMCPサーバで使えるツールを、カンマで区切った名前だけに絞る。"

module RootCommand =
    [<CliPrefix(CliPrefix.None); HelpFlags("--help", "-h", "help")>]
    type Args =
        | Ask of ParseResults<Ask.Args>

        interface IArgParserTemplate with
            member this.Usage =
                match this with
                | Ask _ -> "プロンプトを1つ送り、回答をJSONで表示する。"

// 引数の判別共用体のケースと名前が重なる型を持つので、引数の宣言より後で開く。
open Anthropic.Models.Beta.Messages

/// プロンプトの渡し方。
type PromptSource =
    /// コマンドライン引数にそのまま書いたプロンプト。
    | Inline of text: string
    /// プロンプトを書いたファイル。
    | PromptFile of path: IAbsoluteFilePath

/// `ask`のコマンドライン引数を読んだ結果。
/// モデルとサーバーツールの指定は、読めなかった時の報告のしかたが他と違うので、文字列のまま持つ。
type AskOption =
    {
        Prompt: PromptSource
        System: string option
        Model: string
        /// `None`は、effortを送らずにモデルの既定に任せる。
        Effort: Effort option
        MaxTokens: int64
        Timeout: TimeSpan
        Tools: string
        ToolMaxUses: int64
        /// `None`は、GitHubのMCPサーバへ接続しない。
        GithubScope: GithubMcp.Scope option
    }

/// 応答のトークン数の上限の既定。
/// 上限は課金の額ではないので、思考のトークンを含めても途中で切れにくい大きさにする。
/// この大きさの応答は時間が掛かるので、ストリーミングで受け取る。
let private defaultMaxTokens: int64 = 64000L

/// 応答が始まるのを待つ時間の既定。
let private defaultTimeout: TimeSpan = TimeSpan.FromMinutes 10.0

/// Web検索とWeb取得のそれぞれを使える回数の上限の既定。
let private defaultToolMaxUses: int64 = 200L

/// 読めない指定を、選べる値を添えた使い方の誤りにする。
let private orInvalid (choices: string list) (parsed: Result<'Value, string>) : 'Value =
    match parsed with
    | Ok value -> value
    | Error specifier ->
        let listed = String.concat ", " choices
        // 引数の名前を渡すと、説明の末尾にこの関数の引数の名前が付いてしまう。
        raise (ArgumentException $"%s{specifier}は選べません。%s{listed}のいずれかを渡してください。")

/// effortを送らずに、モデルの既定に任せる指定。
let private effortNone: string = "none"

/// `--effort`の指定を読む。
/// 選べるeffortは公式SDKの列挙型から引くので、公式SDKが増やせばここでも選べるようになる。
let private parseEffort (specifier: string) : Effort option =
    if specifier = effortNone then
        None
    else
        let choice =
            (Enum.GetValues<Effort>() |> List.ofArray |> List.map SdkEnum.name)
            @ [ effortNone ]

        match SdkEnum.tryParse<Effort> specifier with
        | Some level -> Ok(Some level)
        | None -> Error specifier
        |> orInvalid choice

/// 待つ秒数を読む。0以下の秒数では1度も待てないので、使い方の誤りにする。
let private parseTimeout (seconds: int) : TimeSpan =
    if seconds <= 0 then
        raise (ArgumentException "1以上の秒数を渡してください。")

    TimeSpan.FromSeconds(float seconds)

/// プロンプトの渡し方を読む。`--prompt`と`--prompt-file`のどちらか一方だけを受け付ける。
let private promptSource (args: ParseResults<Ask.Args>) : PromptSource =
    match
        args.TryGetResult Ask.Prompt, args.TryPostProcessResult(Ask.Prompt_File, Paths.resolveFile)
    with
    | Some text, None -> Inline text
    | None, Some path -> PromptFile path
    | Some _, Some _ -> args.Raise "--promptと--prompt-fileは、どちらか一方だけを渡してください。"
    | None, None -> args.Raise "--promptか--prompt-fileでプロンプトを渡してください。"

/// GitHubのMCPサーバで使えるツールの範囲を読む。
/// ツールの名前のリストは、接続する時の範囲を絞るものなので、接続しない指定とは組み合わせられない。
let private githubScope (args: ParseResults<Ask.Args>) : GithubMcp.Scope option =
    let scope =
        args.TryPostProcessResult(
            Ask.Github_Mcp,
            GithubMcp.tryParseScope >> orInvalid GithubMcp.scopeChoice
        )

    match scope, args.TryGetResult Ask.Github_Mcp_Tools with
    | Some None, Some _ -> args.Raise "--github-mcp noneと--github-mcp-toolsは、一緒に渡せません。"
    | Some None, None -> None
    | (Some(Some _) | None), Some tool -> Some(GithubMcp.restrict tool)
    | Some(Some scope), None -> Some scope
    | None, None -> Some GithubMcp.ReadOnly

/// `ask`のコマンドライン引数を読む。
/// 形の誤りは、Arguが使い方の誤りとして送出する。
let askOption (args: ParseResults<Ask.Args>) : AskOption =
    { Prompt = promptSource args
      System = args.TryGetResult Ask.System
      Model = args.GetResult(Ask.Model, defaultValue = SdkEnum.name ModelSelection.defaultFamily)
      Effort = args.TryPostProcessResult(Ask.Effort, parseEffort) |> Option.flatten
      MaxTokens = args.GetResult(Ask.Max_Tokens, defaultValue = defaultMaxTokens)
      Timeout =
        args.TryPostProcessResult(Ask.Timeout, parseTimeout)
        |> Option.defaultValue defaultTimeout
      Tools =
        args.GetResult(
            Ask.Tools,
            defaultValue = (ServerTool.all |> List.map ServerTool.name |> String.concat ",")
        )
      ToolMaxUses = args.GetResult(Ask.Tool_Max_Uses, defaultValue = defaultToolMaxUses)
      GithubScope = githubScope args }
