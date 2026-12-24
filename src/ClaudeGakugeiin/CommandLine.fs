module ClaudeGakugeiin.CommandLine

open System
open Anthropic.Models.Beta.Messages
open Argu
open Singulink.IO

/// 応答のトークン数の上限の既定。
/// 上限は課金の額ではないので、思考のトークンを含めても途中で切れにくい大きさにする。
/// この大きさの応答は時間が掛かるので、ストリーミングで受け取る。
let private defaultMaxTokens: int64 = 64000L

/// APIが何も返さない間、待つ時間の既定。
let private defaultTimeout: TimeSpan = TimeSpan.FromMinutes 10.0

/// Web検索とWeb取得のそれぞれを使える回数の上限の既定。
let private defaultToolMaxUses: int64 = 200L

/// effortを送らずに、モデルの既定に任せる指定。
let private effortNone: string = "none"

/// 選べるeffortの名前。
/// 公式SDKの列挙型から引くので、公式SDKが増やせばここでも選べるようになる。
let private effortLevel: string list = List.map SdkEnum.name SdkEnum.values<Effort>

/// `--effort`に渡せる指定。
let private effortChoice: string list = effortLevel @ [ effortNone ]

module Ask =
    [<Struct>]
    type Args =
        | [<Unique>] Prompt of text: string
        | [<Unique>] Prompt_File of path: string
        | [<Unique>] Session of id: string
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
                | Session _ ->
                    "続ける会話の識別子。以前の結果のsession_idを渡すと、その会話の続きとしてプロンプトを送る。"
                    + "会話の履歴だけを引き継ぎ、モデルやシステムプロンプトなどの指定は引き継がない。"
                | System _ -> "システムプロンプト。"
                | Model _ ->
                    $"%s{CommaList.join ModelSelection.familyChoice}のいずれかのファミリー。"
                    + "呼び出しのたびに、その中で最も新しいモデルへ解決する。"
                    + "latestは既定のファミリーを指す。"
                    + "claude-で始まるIDを渡すと、そのIDに固定する。"
                    + $"既定は%s{SdkEnum.name ModelSelection.defaultFamily}。"
                | Effort _ ->
                    $"%s{CommaList.join effortLevel}のいずれか。"
                    + $"%s{effortNone}はモデルの既定に任せる。既定は%s{effortNone}。"
                | Max_Tokens _ -> $"応答のトークン数の上限。既定は%d{defaultMaxTokens}。"
                | Timeout _ ->
                    "APIが何も返さない間、待つ秒数。応答が始まるまでも、"
                    + "ストリームの途中で次の内容が届くまでも、この秒数で打ち切る。"
                    + $"既定は%g{defaultTimeout.TotalSeconds}。"
                | Tools _ ->
                    $"有効にするサーバーツール。%s{CommaList.join ServerTool.choice}をカンマで区切る。"
                    + "noneは全て無効にする。既定は全て有効。"
                | Tool_Max_Uses _ ->
                    $"web_searchとweb_fetchのそれぞれを使える回数の上限。既定は%d{defaultToolMaxUses}。"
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
                | Ask _ -> "プロンプトを1つ送り、回答をJSONで表示する。--sessionで以前の会話を続けられる。"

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
        /// 続ける会話。`None`は新しい会話を始める。
        Session: Session.Id option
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

/// 読めない指定を、選べる値を添えた使い方の誤りにする。
let private orInvalid (choices: string list) (parsed: Result<'Value, string>) : 'Value =
    match parsed with
    | Ok value -> value
    | Error specifier ->
        // 引数の名前を渡すと、説明の末尾にこの関数の引数の名前が付いてしまう。
        raise (ArgumentException $"%s{specifier}は選べません。%s{CommaList.join choices}のいずれかを渡してください。")

/// `--effort`の指定を読む。
/// effortを送らない指定は`Ok None`になる。読めない指定は、その指定を`Error`で返す。
let private tryParseEffort (specifier: string) : Result<Effort option, string> =
    if specifier = effortNone then
        Ok None
    else
        match SdkEnum.tryParse<Effort> specifier with
        | Some level -> Ok(Some level)
        | None -> Error specifier

/// 1以上の数だけを受け付ける。
/// 0以下の数はAPIが断るので、外へ問い合わせる前に使い方の誤りにする。
let inline private positive (number: ^Number) : ^Number =
    if number <= LanguagePrimitives.GenericZero then
        raise (ArgumentException "1以上の数を渡してください。")

    number

/// 待つ秒数を読む。0以下の秒数では1度も待てないので、使い方の誤りにする。
let private parseTimeout (seconds: int) : TimeSpan =
    TimeSpan.FromSeconds(float (positive seconds))

/// 続ける会話の識別子を読む。
/// 識別子はファイル名に使うので、形の違うものは外へ触れる前に使い方の誤りにする。
let private parseSession (text: string) : Session.Id =
    match Session.tryParse text with
    | Some session -> session
    | None -> raise (ArgumentException $"%s{text}は会話の識別子ではありません。以前の結果のsession_idを渡してください。")

/// プロンプトの渡し方を読む。`--prompt`と`--prompt-file`のどちらか一方だけを受け付ける。
let private promptSource (args: ParseResults<Ask.Args>) : PromptSource =
    match
        args.TryGetResult Ask.Prompt, args.TryPostProcessResult(Ask.Prompt_File, Paths.resolveFile)
    with
    | Some text, None -> Inline text
    | None, Some path -> PromptFile path
    | Some _, Some _ -> args.Raise "--promptと--prompt-fileは、どちらか一方だけを渡してください。"
    | None, None -> args.Raise "--promptか--prompt-fileでプロンプトを渡してください。"

/// GitHubのMCPサーバで使えるツールの範囲を読む。`None`は接続しない。
/// ツールの名前のリストは、接続する時の範囲を絞るものなので、接続しない指定とは組み合わせられない。
let private githubScope (args: ParseResults<Ask.Args>) : GithubMcp.Scope option =
    let scope =
        args.TryPostProcessResult(
            Ask.Github_Mcp,
            GithubMcp.tryParseScope >> orInvalid GithubMcp.scopeChoice
        )
        // 指定を省いた時は、読み取り専用で接続する。
        |> Option.defaultValue (Some GithubMcp.ReadOnly)

    match scope, args.TryGetResult Ask.Github_Mcp_Tools with
    | None, Some _ -> args.Raise "--github-mcp noneと--github-mcp-toolsは、一緒に渡せません。"
    | None, None -> None
    | Some _, Some tool -> Some(GithubMcp.restrict tool)
    | Some scope, None -> Some scope

/// `ask`のコマンドライン引数を読む。
/// 形の誤りは、Arguが使い方の誤りとして送出する。
let askOption (args: ParseResults<Ask.Args>) : AskOption =
    { Prompt = promptSource args
      Session = args.TryPostProcessResult(Ask.Session, parseSession)
      System = args.TryGetResult Ask.System
      Model = args.GetResult(Ask.Model, defaultValue = SdkEnum.name ModelSelection.defaultFamily)
      Effort =
        args.TryPostProcessResult(Ask.Effort, tryParseEffort >> orInvalid effortChoice)
        |> Option.flatten
      MaxTokens =
        args.TryPostProcessResult(Ask.Max_Tokens, positive)
        |> Option.defaultValue defaultMaxTokens
      Timeout =
        args.TryPostProcessResult(Ask.Timeout, parseTimeout)
        |> Option.defaultValue defaultTimeout
      Tools = args.GetResult(Ask.Tools, defaultValue = CommaList.join ServerTool.choice)
      ToolMaxUses =
        args.TryPostProcessResult(Ask.Tool_Max_Uses, positive)
        |> Option.defaultValue defaultToolMaxUses
      GithubScope = githubScope args }
