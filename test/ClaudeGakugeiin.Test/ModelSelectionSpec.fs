module ClaudeGakugeiin.Test.ModelSelectionSpec

open System
open Xunit
open ClaudeGakugeiin.ModelSelection

/// 読んだ結果を、表に書ける名前へ落とす。
let private describe (selection: Selection option) : string =
    match selection with
    | Some(Pinned id) -> $"pinned:%s{id}"
    | Some(NewestInFamily family) -> $"family:%s{familyName family}"
    | None -> "unknown"

let private candidate
    (id: string)
    (line: string)
    (lifecycle: string)
    (createdAt: string)
    : Candidate =
    { Id = id
      Line = Some line
      Lifecycle = lifecycle
      CreatedAt = DateTimeOffset.Parse(createdAt, Globalization.CultureInfo.InvariantCulture) }

let private newestId (family: Family) (candidates: Candidate list) : string option =
    newestActive family candidates
    |> Option.map (fun (candidate: Candidate) -> candidate.Id)

[<Fact>]
let ``families are listed from the most capable`` () =
    Assert.Equal<Family list>([ Fable; Opus; Sonnet; Haiku ], families)

[<Fact>]
let ``the default family is opus`` () = Assert.Equal(Opus, defaultFamily)

[<Theory>]
[<InlineData("fable", "family:fable")>]
[<InlineData("opus", "family:opus")>]
[<InlineData("sonnet", "family:sonnet")>]
[<InlineData("haiku", "family:haiku")>]
[<InlineData("fable-latest", "family:fable")>]
[<InlineData("opus-latest", "family:opus")>]
[<InlineData("sonnet-latest", "family:sonnet")>]
[<InlineData("haiku-latest", "family:haiku")>]
[<InlineData("latest", "family:opus")>]
[<InlineData("claude-opus-5-5", "pinned:claude-opus-5-5")>]
[<InlineData("claude-haiku-4-5-20251001", "pinned:claude-haiku-4-5-20251001")>]
[<InlineData("claude-fable-latest", "pinned:claude-fable-latest")>]
[<InlineData("gpt-5", "unknown")>]
[<InlineData("mythos", "unknown")>]
[<InlineData("opus-5-5", "unknown")>]
[<InlineData("latest-opus", "unknown")>]
let ``a model specifier is read as a family, a pinned id, or unknown``
    (specifier: string, expected: string)
    =
    Assert.Equal(expected, describe (tryParse specifier))

[<Fact>]
let ``every family is selected by its own name`` () =
    for family in families do
        Assert.Equal(Some(NewestInFamily family), tryParse (familyName family))

[<Fact>]
let ``the newest active model of the family is chosen`` () =
    let candidates =
        [ candidate "claude-opus-5" "opus" "active" "2026-06-01T00:00:00Z"
          candidate "claude-opus-5-5" "opus" "active" "2026-09-21T00:00:00Z"
          candidate "claude-opus-4-8" "opus" "active" "2026-03-01T00:00:00Z" ]

    Assert.Equal(Some "claude-opus-5-5", newestId Opus candidates)

[<Fact>]
let ``the order of the list does not change the choice`` () =
    let candidates =
        [ candidate "claude-opus-5" "opus" "active" "2026-06-01T00:00:00Z"
          candidate "claude-opus-5-5" "opus" "active" "2026-09-21T00:00:00Z"
          candidate "claude-opus-4-8" "opus" "active" "2026-03-01T00:00:00Z" ]

    Assert.Equal(newestId Opus candidates, newestId Opus (List.rev candidates))

[<Theory>]
[<InlineData("deprecated")>]
[<InlineData("retired")>]
let ``a model that is not active is passed over even when it is newer`` (lifecycle: string) =
    let candidates =
        [ candidate "claude-opus-5-5" "opus" "active" "2026-09-21T00:00:00Z"
          candidate "claude-opus-6" "opus" lifecycle "2026-12-01T00:00:00Z" ]

    Assert.Equal(Some "claude-opus-5-5", newestId Opus candidates)

[<Fact>]
let ``a model of another family is passed over even when it is newer`` () =
    let candidates =
        [ candidate "claude-opus-5-5" "opus" "active" "2026-09-21T00:00:00Z"
          candidate "claude-fable-5-2" "fable" "active" "2026-11-01T00:00:00Z"
          candidate "claude-mythos-5-2" "mythos" "active" "2026-11-01T00:00:00Z" ]

    Assert.Equal(Some "claude-opus-5-5", newestId Opus candidates)

[<Fact>]
let ``a model that belongs to no family is passed over`` () =
    let candidates =
        [ candidate "claude-opus-5-5" "opus" "active" "2026-09-21T00:00:00Z"
          { Id = "claude-opus-experimental"
            Line = None
            Lifecycle = "active"
            CreatedAt =
              DateTimeOffset.Parse(
                  "2026-12-01T00:00:00Z",
                  Globalization.CultureInfo.InvariantCulture
              ) } ]

    Assert.Equal(Some "claude-opus-5-5", newestId Opus candidates)

[<Fact>]
let ``nothing is chosen when the family has no active model`` () =
    let candidates =
        [ candidate "claude-opus-5-5" "opus" "active" "2026-09-21T00:00:00Z"
          candidate "claude-haiku-4-5" "haiku" "deprecated" "2025-10-01T00:00:00Z" ]

    Assert.Equal(None, newestId Haiku candidates)

[<Fact>]
let ``nothing is chosen from an empty list`` () = Assert.Equal(None, newestId Opus [])

// Models APIは、リリースの日時が分からないモデルの`created_at`をエポックにすることがある。
// 日時が並んだ時に一覧の順で結果が変わらないように、IDの大きい方へ決める。
[<Fact>]
let ``the greater id is chosen among models released at the same time`` () =
    let candidates =
        [ candidate "claude-opus-5-5" "opus" "active" "1970-01-01T00:00:00Z"
          candidate "claude-opus-5" "opus" "active" "1970-01-01T00:00:00Z" ]

    Assert.Equal(Some "claude-opus-5-5", newestId Opus candidates)
    Assert.Equal(Some "claude-opus-5-5", newestId Opus (List.rev candidates))
