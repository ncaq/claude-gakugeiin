module ClaudeGakugeiin.ModelSelection

open System

/// モデルのファミリー。かしこい順に並べる。
[<Struct>]
type Family =
    | Fable
    | Opus
    | Sonnet
    | Haiku

/// `--model`の指定を読んだ結果。
type Selection =
    /// `claude-`で始まるIDを明示した指定。そのIDをそのまま送る。
    | Pinned of id: string
    /// 呼び出しのたびに、ファミリーの中で最も新しいactiveなモデルへ解決する指定。
    | NewestInFamily of family: Family

/// Models APIの一覧の1件のうち、解決に使う欄。
type Candidate =
    {
        Id: string
        /// どのファミリーにも属さないモデルでは`None`。
        Line: string option
        Lifecycle: string
        CreatedAt: DateTimeOffset
    }

/// 受け付けるファミリー。かしこい順。
let families: Family list = [ Fable; Opus; Sonnet; Haiku ]

/// 指定を省いた時のファミリー。
let defaultFamily: Family = Opus

/// コマンドライン引数やModels APIの`line`に現れる、ファミリーの名前。
let familyName (family: Family) : string =
    raise (NotImplementedException $"familyName %A{family}")

/// `--model`の指定を読む。読めない指定は`None`。
let tryParse (specifier: string) : Selection option =
    raise (NotImplementedException $"tryParse %s{specifier}")

/// ファミリーの中でactiveなもののうち、最も新しいモデル。
let newestActive (family: Family) (candidates: Candidate list) : Candidate option =
    raise (NotImplementedException $"newestActive %A{family} %A{candidates}")
