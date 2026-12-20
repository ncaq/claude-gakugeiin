module ClaudeGakugeiin.ModelSelection

open System
open Anthropic.Core
open Anthropic.Models.Messages
open Anthropic.Models.Models

/// APIへ送るモデルのID。公式SDKがリクエストと応答に使う型。
/// 公式SDKがまだ知らないIDも、そのまま持てる。
type ModelId = ApiEnum<string, Model>

/// `--model`の指定を読んだ結果。
type Selection =
    /// `claude-`で始まるIDを明示した指定。そのIDをそのまま送る。
    | Pinned of model: ModelId
    /// 呼び出しのたびに、ファミリーの中で最も新しいactiveなモデルへ解決する指定。
    | NewestInFamily of line: ModelLine

/// 受け付けるファミリー。公式SDKが知っているものを、公式SDKの並びのまま全て受け付ける。
/// mythosは検証を受けた組織だけが使えるが、使えない組織ではAPIが断るので、ここでは弾かない。
let families: ModelLine list = SdkEnum.values<ModelLine>

/// `--model`にファミリーとして書ける名前。
let familyChoice: string list = List.map SdkEnum.name families

/// 指定を省いた時のファミリー。
let defaultFamily: ModelLine = ModelLine.Opus

/// 固定するIDの接頭辞。
let private pinnedPrefix: string = "claude-"

/// 最も新しいモデルを指す語。単体では既定のファミリーを、`<ファミリー>-latest`ではそのファミリーを指す。
let private latest: string = "latest"

/// モデルのIDを、APIへ送る型へ包む。
let modelId (id: string) : ModelId = ModelId.op_Implicit id

/// `--model`の指定を読む。読めない指定は`None`。
let tryParse (specifier: string) : Selection option =
    if specifier.StartsWith(pinnedPrefix, StringComparison.Ordinal) then
        Some(Pinned(modelId specifier))
    elif specifier = latest then
        Some(NewestInFamily defaultFamily)
    else
        families
        |> List.tryFind (fun (line: ModelLine) ->
            let name = SdkEnum.name line
            specifier = name || specifier = $"%s{name}-%s{latest}")
        |> Option.map NewestInFamily

/// モデルが、そのファミリーに属していて、今も使えるかどうか。
/// どのファミリーにも属さないモデルは、`Line`が`null`になる。
let private isActiveIn (line: ModelLine) (model: ModelInfo) : bool =
    Option.ofObj model.Line
    |> Option.exists (fun (own: ApiEnum<string, ModelLine>) -> own.Value() = line)
    && model.Lifecycle.Value() = ModelInfoLifecycle.Active

/// ファミリーの中でactiveなもののうち、最も新しいモデル。
/// Models APIは、リリースの日時が分からないモデルの`created_at`をエポックにすることがある。
/// 日時が並んだ時に一覧の順で結果が変わらないように、IDの大きい方へ決める。
let newestActive (line: ModelLine) (models: ModelInfo list) : ModelInfo option =
    match List.filter (isActiveIn line) models with
    | [] -> None
    | active -> Some(List.maxBy (fun (model: ModelInfo) -> model.CreatedAt, model.ID) active)
