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

/// HTTPのヘッダの名前として使える文字。
let private isHeaderNameCharacter (character: char) : bool =
    Char.IsAsciiLetterOrDigit character || character = '-' || character = '_'

/// 置き場所を読む。ヘッダとして付けられないものは`None`。
let private tryPlacement (placement: JsonElement option) : Placement option =
    match placement with
    | Some element when element.ValueKind = JsonValueKind.String ->
        if element.GetString() = bearerHeader then
            Some BearerHeader
        else
            None
    | Some element when element.ValueKind = JsonValueKind.Object ->
        let detail =
            try
                Some(element.Deserialize<PlacementDetail> JsonCodec.compactOptions)
            // 読み取りの失敗の説明は入力の一部を写すので、秘密を漏らさないように捨てる。
            with :? JsonException ->
                None

        detail
        |> Option.bind (fun (detail: PlacementDetail) -> detail.CustomHeader)
        |> Option.filter (fun (name: string) ->
            not (String.IsNullOrEmpty name) && Seq.forall isHeaderNameCharacter name)
        |> Option.map CustomHeader
    | Some _
    | None -> None

/// サロゲートの形の値だけを受け付ける。
/// 改行を含む値をヘッダへ入れると別のヘッダを差し込まれるので、制御文字を含む値も断る。
let private trySurrogate (value: string option) : string option =
    value
    |> Option.map (fun (value: string) -> value.Trim())
    |> Option.filter (fun (value: string) ->
        value.StartsWith(surrogatePrefix, StringComparison.Ordinal)
        && not (Seq.exists Char.IsControl value))

/// authdの応答のボディから、リクエストへ付ける資格情報を読む。
let tryRead (body: string) : Result<Credential, Refusal> =
    let reply =
        try
            Ok(JsonSerializer.Deserialize<Reply>(body, JsonCodec.compactOptions))
        // 読み取りの失敗の説明は入力の一部を写すので、秘密を漏らさないように捨てる。
        with :? JsonException ->
            Error Unreadable

    reply
    |> Result.bind (fun (reply: Reply) ->
        match
            List.tryFind (fun (entry: Entry) -> entry.Name = Some entryName) reply.Credentials
        with
        | None -> Error MissingEntry
        | Some entry ->
            match trySurrogate entry.Surrogate, tryPlacement entry.Placement with
            | None, _ -> Error NotSurrogate
            | Some _, None -> Error UnsupportedPlacement
            | Some surrogate, Some placement ->
                Ok
                    { Surrogate = Secret.Text surrogate
                      Placement = placement })
