module ClaudeGakugeiin.Test.ModelSelectionSpec

open System
open System.Text.Json
open Anthropic.Models.Models
open Xunit
open ClaudeGakugeiin
open ClaudeGakugeiin.ModelSelection

/// 読んだ結果を、表に書ける名前へ落とす。
let private describe (selection: Selection option) : string =
    match selection with
    | Some(Pinned model) -> $"pinned:%s{model.Raw()}"
    | Some(NewestInFamily line) -> $"family:%s{SdkEnum.name line}"
    | None -> "unknown"

/// Models APIの一覧に載る形から、公式SDKが返すモデルの情報を作る。
let private info (model: FakeClaudeApi.Model) : ModelInfo =
    JsonSerializer.Deserialize<ModelInfo>(FakeClaudeApi.modelJson model)

/// ファミリーに属するモデルの情報。
let private candidate
    (id: string)
    (line: string)
    (lifecycle: string)
    (createdAt: string)
    : ModelInfo =
    info (FakeClaudeApi.model id line lifecycle createdAt)

let private newestId (line: ModelLine) (models: ModelInfo list) : string option =
    newestActive line models |> Option.map (fun (model: ModelInfo) -> model.ID)

[<Fact>]
let ``every family the SDK knows is accepted in the order of the SDK`` () =
    Assert.Equal<ModelLine list>(List.ofArray (Enum.GetValues<ModelLine>()), families)

[<Fact>]
let ``the default family is opus`` () =
    Assert.Equal(ModelLine.Opus, defaultFamily)

[<Theory>]
[<InlineData("mythos", "family:mythos")>]
[<InlineData("fable", "family:fable")>]
[<InlineData("opus", "family:opus")>]
[<InlineData("sonnet", "family:sonnet")>]
[<InlineData("haiku", "family:haiku")>]
[<InlineData("mythos-latest", "family:mythos")>]
[<InlineData("fable-latest", "family:fable")>]
[<InlineData("opus-latest", "family:opus")>]
[<InlineData("sonnet-latest", "family:sonnet")>]
[<InlineData("haiku-latest", "family:haiku")>]
[<InlineData("latest", "family:opus")>]
[<InlineData("claude-opus-5-5", "pinned:claude-opus-5-5")>]
[<InlineData("claude-haiku-4-5-20251001", "pinned:claude-haiku-4-5-20251001")>]
[<InlineData("claude-fable-latest", "pinned:claude-fable-latest")>]
// 公式SDKの列挙型にまだ無いIDも、そのまま固定できる。
[<InlineData("claude-opus-9-9", "pinned:claude-opus-9-9")>]
[<InlineData("gpt-5", "unknown")>]
[<InlineData("saga", "unknown")>]
[<InlineData("saga-latest", "unknown")>]
[<InlineData("opus-5-5", "unknown")>]
[<InlineData("latest-opus", "unknown")>]
let ``a model specifier is read as a family, a pinned id, or unknown``
    (specifier: string, expected: string)
    =
    Assert.Equal(expected, describe (tryParse specifier))

[<Fact>]
let ``every family is selected by its own name`` () =
    for line in families do
        Assert.Equal(Some(NewestInFamily line), tryParse (SdkEnum.name line))

[<Fact>]
let ``the newest active model of the family is chosen`` () =
    let models =
        [ candidate "claude-opus-5" "opus" "active" "2026-06-01T00:00:00Z"
          candidate "claude-opus-5-5" "opus" "active" "2026-09-21T00:00:00Z"
          candidate "claude-opus-4-8" "opus" "active" "2026-03-01T00:00:00Z" ]

    Assert.Equal(Some "claude-opus-5-5", newestId ModelLine.Opus models)

[<Fact>]
let ``the order of the list does not change the choice`` () =
    let models =
        [ candidate "claude-opus-5" "opus" "active" "2026-06-01T00:00:00Z"
          candidate "claude-opus-5-5" "opus" "active" "2026-09-21T00:00:00Z"
          candidate "claude-opus-4-8" "opus" "active" "2026-03-01T00:00:00Z" ]

    Assert.Equal(newestId ModelLine.Opus models, newestId ModelLine.Opus (List.rev models))

[<Theory>]
[<InlineData("deprecated")>]
[<InlineData("retired")>]
// 公式SDKがまだ知らない状態も、activeではないものとして扱う。
[<InlineData("preview")>]
let ``a model that is not active is passed over even when it is newer`` (lifecycle: string) =
    let models =
        [ candidate "claude-opus-5-5" "opus" "active" "2026-09-21T00:00:00Z"
          candidate "claude-opus-6" "opus" lifecycle "2026-12-01T00:00:00Z" ]

    Assert.Equal(Some "claude-opus-5-5", newestId ModelLine.Opus models)

[<Fact>]
let ``a model of another family is passed over even when it is newer`` () =
    let models =
        [ candidate "claude-opus-5-5" "opus" "active" "2026-09-21T00:00:00Z"
          candidate "claude-fable-5-2" "fable" "active" "2026-11-01T00:00:00Z"
          candidate "claude-mythos-5-2" "mythos" "active" "2026-11-01T00:00:00Z"
          // 公式SDKがまだ知らないファミリー。
          candidate "claude-saga-1" "saga" "active" "2026-12-01T00:00:00Z" ]

    Assert.Equal(Some "claude-opus-5-5", newestId ModelLine.Opus models)

[<Fact>]
let ``a model that belongs to no family is passed over`` () =
    let models =
        [ candidate "claude-opus-5-5" "opus" "active" "2026-09-21T00:00:00Z"
          info
              { Id = "claude-opus-experimental"
                Line = None
                Lifecycle = "active"
                CreatedAt = "2026-12-01T00:00:00Z" } ]

    Assert.Equal(Some "claude-opus-5-5", newestId ModelLine.Opus models)

[<Fact>]
let ``nothing is chosen when the family has no active model`` () =
    let models =
        [ candidate "claude-opus-5-5" "opus" "active" "2026-09-21T00:00:00Z"
          candidate "claude-haiku-4-5" "haiku" "deprecated" "2025-10-01T00:00:00Z" ]

    Assert.Equal(None, newestId ModelLine.Haiku models)

[<Fact>]
let ``nothing is chosen from an empty list`` () =
    Assert.Equal(None, newestId ModelLine.Opus [])

// Models APIは、リリースの日時が分からないモデルの`created_at`をエポックにすることがある。
// 日時が並んだ時に一覧の順で結果が変わらないように、IDの大きい方へ決める。
[<Fact>]
let ``the greater id is chosen among models released at the same time`` () =
    let models =
        [ candidate "claude-opus-5-5" "opus" "active" "1970-01-01T00:00:00Z"
          candidate "claude-opus-5" "opus" "active" "1970-01-01T00:00:00Z" ]

    Assert.Equal(Some "claude-opus-5-5", newestId ModelLine.Opus models)
    Assert.Equal(Some "claude-opus-5-5", newestId ModelLine.Opus (List.rev models))
