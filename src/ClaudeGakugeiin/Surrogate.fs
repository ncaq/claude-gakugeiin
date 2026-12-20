/// authdが返す資格情報の読み取り。
module ClaudeGakugeiin.Surrogate

open System
open System.Text.Json

/// サロゲートをリクエストのどこへ置くか。
[<Struct>]
type Placement =
    /// `Authorization: Bearer`で送る。
    | BearerHeader
    /// 名前を指定されたヘッダで送る。
    | CustomHeader of name: string

/// リクエストへ付ける資格情報。
type Credential =
    { Surrogate: Secret.Text
      Placement: Placement }

/// 資格情報として使えなかった理由。
/// 応答の中身は秘密かもしれないので、理由には中身を持たせない。
[<Struct>]
type Refusal =
    /// 応答を、資格情報の並びを持つJSONとして読めなかった。
    | Unreadable
    /// 求めた名前の資格情報が、応答に無かった。
    | MissingEntry
    /// 値がサロゲートの形ではなかった。
    | NotSurrogate
    /// 置き場所が、ヘッダとして付けられるものではなかった。
    | UnsupportedPlacement

/// authdへ求める資格情報の名前。
let credentialName: string = "custom.anthropic"

/// 資格情報の並びの中から取り出す1件の名前。
let private entryName: string = "access_token"

/// サロゲートの接頭辞。
/// ランタイムは、承認した送信に載ったこの形の値を本物の資格情報へ差し替える。
let private surrogatePrefix: string = "hsurr:"

/// `Authorization: Bearer`で送ることを表す、置き場所の値。
let private bearerHeader: string = "bearer_header"

/// 資格情報として使えなかった理由の説明。
let describe (refusal: Refusal) : string =
    match refusal with
    | Unreadable -> "応答を資格情報として読めません。"
    | MissingEntry -> $"応答に%s{entryName}の資格情報がありません。"
    | NotSurrogate -> "応答の値がサロゲートの形ではありません。"
    | UnsupportedPlacement -> "サロゲートの置き場所が、ヘッダとして付けられるものではありません。"

/// authdへ送るボディ。
type Request = { Name: string }

/// 置き場所がオブジェクトの時に読む欄。
type PlacementDetail = { CustomHeader: string option }

/// authdの応答の中の、資格情報の1件。
type Entry =
    {
        Name: string option
        Surrogate: string option
        /// 文字列かオブジェクト。
        Placement: JsonElement option
    }

/// authdの応答。
type Reply = { Credentials: Entry list }

/// JSONを読む。読めなければ`None`。
/// 読み取りの失敗の説明は入力の一部を写すので、秘密を漏らさないように捨てる。
let private tryJson (read: JsonSerializerOptions -> 'Value) : 'Value option =
    try
        Some(read JsonCodec.compactOptions)
    with :? JsonException ->
        None

/// HTTPのヘッダの名前として使える文字。
let private isHeaderNameCharacter (character: char) : bool =
    Char.IsAsciiLetterOrDigit character || character = '-' || character = '_'

/// HTTPのヘッダの名前として使えるかどうか。
let private isHeaderName (name: string) : bool =
    not (String.IsNullOrEmpty name) && Seq.forall isHeaderNameCharacter name

/// 置き場所を読む。ヘッダとして付けられないものは`None`。
let private tryPlacement (placement: JsonElement) : Placement option =
    match placement.ValueKind with
    | JsonValueKind.String when placement.ValueEquals bearerHeader -> Some BearerHeader
    | JsonValueKind.Object ->
        tryJson (fun (options: JsonSerializerOptions) ->
            placement.Deserialize<PlacementDetail> options)
        |> Option.bind (fun (detail: PlacementDetail) -> detail.CustomHeader)
        |> Option.filter isHeaderName
        |> Option.map CustomHeader
    // 文字列でもオブジェクトでもない置き場所は、読み方を知らない。
    | _ -> None

/// サロゲートの形の値だけを受け付ける。
/// 改行を含む値をヘッダへ入れると別のヘッダを差し込まれるので、制御文字を含む値も断る。
let private trySurrogate (value: string) : string option =
    let trimmed = value.Trim()

    if
        trimmed.StartsWith(surrogatePrefix, StringComparison.Ordinal)
        && not (Seq.exists Char.IsControl trimmed)
    then
        Some trimmed
    else
        None

/// 資格情報の1件を、リクエストへ付ける資格情報として読む。
let private tryCredential (entry: Entry) : Result<Credential, Refusal> =
    match Option.bind trySurrogate entry.Surrogate, Option.bind tryPlacement entry.Placement with
    | None, _ -> Error NotSurrogate
    | Some _, None -> Error UnsupportedPlacement
    | Some surrogate, Some placement ->
        Ok
            { Surrogate = Secret.Text surrogate
              Placement = placement }

/// authdの応答のボディから、リクエストへ付ける資格情報を読む。
let tryRead (body: string) : Result<Credential, Refusal> =
    let reply =
        tryJson (fun (options: JsonSerializerOptions) ->
            JsonSerializer.Deserialize<Reply>(body, options))

    match reply with
    | None -> Error Unreadable
    | Some reply ->
        match
            List.tryFind (fun (entry: Entry) -> entry.Name = Some entryName) reply.Credentials
        with
        | None -> Error MissingEntry
        | Some entry -> tryCredential entry
