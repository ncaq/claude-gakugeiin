module ClaudeGakugeiin.Secret

open System
open System.Collections.Concurrent

/// 秘密を消した跡に置く文字列。
let private mask: string = "<秘密>"

/// 出力してはいけない文字列。
/// `%A`や`ToString`で中身が出ないように包んで、取り出す所を`Reveal`の呼び出しに限る。
[<Sealed>]
type Text(value: string) =
    /// 包んだ中身を取り出す。送り先へ渡す所でだけ使う。
    member _.Reveal() : string = value

    override _.ToString() : string = mask

/// 出力から消す秘密を覚えておく入れ物。
/// APIは送ったリクエストの一部をエラーの説明へ写して返すことがあるので、
/// 受け取った秘密を覚えておいて、何かを出力する前に消す。
[<Sealed>]
type Registry() =
    // HTTPのハンドラは複数のスレッドから呼ばれうるので、並行に足せる入れ物にする。
    let known = ConcurrentBag<string>()

    /// 秘密を覚える。
    member _.Remember(secret: Text) : unit =
        let value = secret.Reveal()

        // 空の文字列を覚えると、置き換えが全ての文字の間に跡を挟んでしまう。
        if not (String.IsNullOrEmpty value) then
            known.Add value

    /// 覚えている秘密を、文章から消す。
    member _.Redact(text: string) : string =
        (text, known)
        ||> Seq.fold (fun (redacted: string) (secret: string) ->
            redacted.Replace(secret, mask, StringComparison.Ordinal))
