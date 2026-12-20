/// `--model`の指定が、Models APIを引いてどのモデルへ解決されるか。
module ClaudeGakugeiin.Test.ModelResolutionSpec

open System.Threading.Tasks
open Xunit
open ClaudeGakugeiin.Test.AskHarness
open ClaudeGakugeiin.Test.FakeClaudeApi
open ClaudeGakugeiin.Test.JsonContract

[<Fact>]
let ``the newest active opus is used when no model is given`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world []

        success outcome |> ignore<AskOutput>
        Assert.Equal("claude-opus-5-5", (onlyMessageBody world).Model)
    }

[<Theory>]
[<InlineData("mythos", "claude-mythos-5-2")>]
[<InlineData("fable", "claude-fable-5-2")>]
[<InlineData("opus", "claude-opus-5-5")>]
[<InlineData("sonnet", "claude-sonnet-5-5")>]
[<InlineData("haiku", "claude-haiku-5-5")>]
[<InlineData("latest", "claude-opus-5-5")>]
[<InlineData("sonnet-latest", "claude-sonnet-5-5")>]
let ``a family is resolved to its newest active model``
    (specifier: string, expected: string)
    : Task =
    task {
        use world = new World()
        let! outcome = askHello world [ "--model"; specifier ]

        success outcome |> ignore<AskOutput>
        Assert.Equal(expected, (onlyMessageBody world).Model)
    }

[<Fact>]
let ``a family is resolved on every call`` () : Task =
    task {
        use world = new World()
        let! first = askHello world []

        world.Api.StubModel
            [ model "claude-opus-6" "opus" "active" "2026-12-15T00:00:00Z" :: catalog ]

        let! second = askHello world []

        success first |> ignore<AskOutput>
        success second |> ignore<AskOutput>

        Assert.Equal<string list>(
            [ "claude-opus-5-5"; "claude-opus-6" ],
            world.Api.MessageBody |> List.map (fun (body: MessageBody) -> body.Model)
        )
    }

[<Fact>]
let ``a pinned id is sent as it is without consulting the model list`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world [ "--model"; "claude-opus-4-8" ]

        success outcome |> ignore<AskOutput>
        Assert.Equal("claude-opus-4-8", (onlyMessageBody world).Model)
        Assert.Empty world.Api.ModelRequest
    }

[<Fact>]
let ``models that are not active are passed over even when they are newer`` () : Task =
    task {
        use world = new World()

        world.Api.StubModel
            [ [ model "claude-opus-7" "opus" "deprecated" "2026-12-20T00:00:00Z"
                model "claude-opus-6" "opus" "retired" "2026-12-10T00:00:00Z" ]
              @ catalog ]

        let! outcome = askHello world [ "--model"; "opus" ]

        success outcome |> ignore<AskOutput>
        Assert.Equal("claude-opus-5-5", (onlyMessageBody world).Model)
    }

[<Fact>]
let ``models outside the family are passed over even when they are newer`` () : Task =
    task {
        use world = new World()

        world.Api.StubModel
            [ [ model "claude-mythos-5-2" "mythos" "active" "2026-12-20T00:00:00Z"
                { Id = "claude-opus-experimental"
                  Line = None
                  Lifecycle = "active"
                  CreatedAt = "2026-12-10T00:00:00Z" } ]
              @ catalog ]

        let! outcome = askHello world [ "--model"; "opus" ]

        success outcome |> ignore<AskOutput>
        Assert.Equal("claude-opus-5-5", (onlyMessageBody world).Model)
    }

// 初期実装は先頭のページしか見ていなかった。
[<Fact>]
let ``every page of the model list is searched`` () : Task =
    task {
        use world = new World()

        world.Api.StubModel
            [ [ model "claude-fable-5-2" "fable" "active" "2026-11-01T00:00:00Z"
                model "claude-opus-5" "opus" "active" "2026-06-01T00:00:00Z" ]
              [ model "claude-sonnet-5-5" "sonnet" "active" "2026-10-01T00:00:00Z" ]
              [ model "claude-opus-5-5" "opus" "active" "2026-09-21T00:00:00Z"
                model "claude-haiku-5-5" "haiku" "active" "2026-08-01T00:00:00Z" ] ]

        let! outcome = askHello world [ "--model"; "opus" ]

        success outcome |> ignore<AskOutput>
        Assert.Equal("claude-opus-5-5", (onlyMessageBody world).Model)
        Assert.Equal(3, List.length world.Api.ModelRequest)
    }

[<Theory>]
[<InlineData("gpt-5")>]
[<InlineData("saga")>]
[<InlineData("opus-5-5")>]
let ``an unknown model is refused before anything is sent`` (specifier: string) : Task =
    task {
        use world = new World()
        let! outcome = askHello world [ "--model"; specifier ]

        Assert.Equal("unknown_model", (failure outcome).Type)
        Assert.Empty world.Api.Request
        Assert.Empty world.Authd.Request
    }

[<Fact>]
let ``a family without an active model is reported and no message is sent`` () : Task =
    task {
        use world = new World()

        world.Api.StubModel
            [ [ model "claude-opus-5-5" "opus" "active" "2026-09-21T00:00:00Z"
                model "claude-haiku-4-5" "haiku" "deprecated" "2025-10-01T00:00:00Z" ] ]

        let! outcome = askHello world [ "--model"; "haiku" ]

        Assert.Equal("no_active_model", (failure outcome).Type)
        Assert.Empty world.Api.MessageRequest
    }

[<Fact>]
let ``a failure of the model list is reported and no message is sent`` () : Task =
    task {
        use world = new World()
        world.Api.StubModelError(403, errorBody "permission_error" "This key cannot list models.")
        let! outcome = askHello world []

        let error = failure outcome
        Assert.Equal("api_error", error.Type)
        Assert.Equal(Some 403, error.Status)
        Assert.Empty world.Api.MessageRequest
    }

[<Fact>]
let ``the model list is requested with the surrogate`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world []

        success outcome |> ignore<AskOutput>

        for request in world.Api.ModelRequest do
            Assert.Equal($"Bearer %s{surrogate}", request.Header["authorization"])
    }
