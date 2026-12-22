/// 偽のClaude APIの応答を、公式SDKが意図した通りに読めることを確かめる。
/// ここが通らない応答を使ったテストは、どんな実装でも通せない。
module ClaudeGakugeiin.Test.MessageStreamSpec

open System
open System.Collections.Generic
open System.Threading.Tasks
open Anthropic
open Anthropic.Models.Beta.Messages
open Anthropic.Models.Models
open Xunit
open ClaudeGakugeiin.Test.FakeClaudeApi
open ClaudeGakugeiin.Test.JsonContract

/// やり直しをしない、偽のClaude APIへ繋ぐ公式SDKのクライアント。
let private connect (api: Server) : AnthropicClient =
    new AnthropicClient(BaseUrl = api.Url.AbsoluteUri, AuthToken = "hsurr:fixture", MaxRetries = 0)

/// 1つのuserのターンだけを持つリクエスト。
let private hello: MessageCreateParams =
    MessageCreateParams(
        Model = "claude-opus-5-5",
        MaxTokens = 64000L,
        Messages = [ BetaMessageParam(BetaUserMessageParam(Content = "hello")) ]
    )

/// 非同期の列を最後まで読んで、リストにする。
let private collect (source: IAsyncEnumerable<'Item>) : Task<'Item list> =
    task {
        let items = ResizeArray<'Item>()
        let enumerator = source.GetAsyncEnumerator()
        let mutable moving = true

        while moving do
            let! moved = enumerator.MoveNextAsync()

            if moved then
                items.Add enumerator.Current
            else
                moving <- false

        do! enumerator.DisposeAsync()
        return List.ofSeq items
    }

/// 全ての種類のコンテンツブロックを持つ応答。
let private everyBlock: MessageStream.Reply =
    { Model = "claude-opus-5-5"
      Block =
        [ MessageStream.thinking "EqQBCgIYAhIMc2lnbmF0dXJlLTE="
          MessageStream.text "日本語の文章と\"引用符\"と\n改行。"
          MessageStream.serverToolUse
              "srvtoolu_01"
              "web_search"
              """{"query":"今日の東京の天気","limit":3}"""
          MessageStream.webSearchResult "srvtoolu_01"
          MessageStream.mcpToolUse "mcptoolu_01" "github" "get_me" "{}"
          MessageStream.mcpToolResult "mcptoolu_01" """{"login":"octocat"}""" ]
      StopReason = "pause_turn"
      Usage =
        { InputTokens = 123
          CacheCreationInputTokens = 1000
          CacheReadInputTokens = 2000
          OutputTokens = 45
          WebSearchRequests = 2
          WebFetchRequests = 1 } }

[<Fact>]
let ``the official SDK reads a rendered reply as the blocks it was built from`` () : Task =
    task {
        use api = new Server()
        api.StubMessage [ stream everyBlock ]
        use client = connect api

        let! message = client.Beta.Messages.CreateStreaming(hello).Aggregate()

        Assert.Equal("pause_turn", message.StopReason.Raw())
        Assert.Equal("claude-opus-5-5", message.Model.Raw())
        Assert.Equal(List.length everyBlock.Block, message.Content.Count)

        for expected, actual in Seq.zip everyBlock.Block message.Content do
            assertSameJson (parse expected.Complete) actual.Json
    }

[<Fact>]
let ``the official SDK reads the usage of a rendered reply`` () : Task =
    task {
        use api = new Server()
        api.StubMessage [ stream everyBlock ]
        use client = connect api

        let! message = client.Beta.Messages.CreateStreaming(hello).Aggregate()

        Assert.Equal(123L, message.Usage.InputTokens)
        Assert.Equal(Nullable 1000L, message.Usage.CacheCreationInputTokens)
        Assert.Equal(Nullable 2000L, message.Usage.CacheReadInputTokens)
        Assert.Equal(45L, message.Usage.OutputTokens)
        Assert.Equal(2L, message.Usage.ServerToolUse.WebSearchRequests)
        Assert.Equal(1L, message.Usage.ServerToolUse.WebFetchRequests)
    }

[<Fact>]
let ``the official SDK fails on a stream that an error event interrupts`` () : Task =
    task {
        use api = new Server()
        api.StubMessage [ Stream(MessageStream.renderInterrupted everyBlock) ]
        use client = connect api

        let! _ =
            Assert.ThrowsAnyAsync<Exception>(fun () ->
                client.Beta.Messages.CreateStreaming(hello).Aggregate() :> Task)

        ()
    }

[<Fact>]
let ``the official SDK walks every page of the fake model list`` () : Task =
    task {
        use api = new Server()

        api.StubModel
            [ [ model "claude-fable-5-2" "fable" "active" "2026-11-01T00:00:00Z"
                model "claude-opus-5" "opus" "deprecated" "2026-06-01T00:00:00Z" ]
              [ { Id = "claude-experimental"
                  Line = None
                  Lifecycle = "active"
                  CreatedAt = "2026-12-01T00:00:00Z" } ]
              [ model "claude-opus-5-5" "opus" "active" "2026-09-21T00:00:00Z" ] ]

        use client = connect api

        let! page = client.Models.List()
        let! listed = collect (page.Paginate())

        Assert.Equal<string list>(
            [ "claude-fable-5-2"
              "claude-opus-5"
              "claude-experimental"
              "claude-opus-5-5" ],
            listed |> List.map (fun (model: ModelInfo) -> model.ID)
        )

        Assert.Equal(3, List.length api.ModelRequest)
    }

[<Fact>]
let ``the official SDK reports an error body with its status`` () : Task =
    task {
        use api = new Server()
        api.StubMessage [ ErrorStatus(400, errorBody "invalid_request_error" "prompt is too long") ]
        use client = connect api

        let! error =
            Assert.ThrowsAsync<Exceptions.AnthropicBadRequestException>(fun () ->
                client.Beta.Messages.CreateStreaming(hello).Aggregate() :> Task)

        Assert.Contains("prompt is too long", error.Message, StringComparison.Ordinal)
    }
