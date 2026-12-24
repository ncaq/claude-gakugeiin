/// 続けられる会話を見分ける識別子。
module ClaudeGakugeiin.Session

open System

/// 保存した会話の識別子。
/// 会話を保存するたびに新しく作り、保存した会話は書き換えない。
/// 同じ識別子から何度でも続けられるので、失敗したターンのやり直しや、会話の枝分かれもできる。
[<Struct>]
type Id =
    private
    | Id of Guid

    /// 利用者へ見せる、ハイフンで区切った形。
    override this.ToString() : string =
        let (Id value) = this
        value.ToString "D"

/// 新しい識別子を作る。時刻の順に並ぶ版を使い、保存した会話をファイル名の順で辿れるようにする。
let create () : Id = Id(Guid.CreateVersion7())

/// 利用者が渡した識別子を読む。
/// ファイル名に使うので、ハイフンで区切った形の他は受け付けない。
let tryParse (text: string) : Id option =
    match Guid.TryParseExact(text, "D") with
    | true, value -> Some(Id value)
    | false, _ -> None

/// 識別子を表示する形にする。
let format (id: Id) : string = string id

/// 1回の`ask`の会話を、続けられるように保存できたかどうか。
/// 回答は課金を済ませて受け取ったものなので、保存しなかった時も回答は呼び出し側へ返す。
type Saving =
    /// 会話を保存した。
    | Saved of session: Id
    /// 会話を保存しなかった。`reason`は呼び出し側へ伝える理由。
    | NotSaved of reason: string
