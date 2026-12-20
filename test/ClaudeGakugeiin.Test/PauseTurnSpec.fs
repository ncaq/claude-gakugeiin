/// サーバーツールが長いターンを中断した時の、続きの要求。
module ClaudeGakugeiin.Test.PauseTurnSpec

open System.Text.Json
open System.Threading.Tasks
open Xunit
open ClaudeGakugeiin.Test.AskHarness
open ClaudeGakugeiin.Test.FakeClaudeApi
open ClaudeGakugeiin.Test.JsonContract

/// Web検索の途中で中断した応答。
let private searching: MessageStream.Reply =
    { Model = "claude-opus-5-5"
      Block =
        [ MessageStream.thinking "EqQBCgIYAhIMc2lnbmF0dXJlLTE="
          MessageStream.serverToolUse "srvtoolu_01" "web_search" """{"query":"今日の東京の天気"}"""
          MessageStream.webSearchResult "srvtoolu_01"
          MessageStream.text "天気を調べています。" ]
      StopReason = "pause_turn"
      Usage =
        { InputTokens = 100
          OutputTokens = 20
          WebSearchRequests = 1
          WebFetchRequests = 0 } }

/// MCPのツールを使った所で、もう一度中断した応答。
let private lookingUp: MessageStream.Reply =
    { Model = "claude-opus-5-5"
      Block =
        [ MessageStream.thinking "EqQBCgIYAhIMc2lnbmF0dXJlLTI="
          MessageStream.mcpToolUse "mcptoolu_01" "github" "get_me" "{}"
          MessageStream.mcpToolResult "mcptoolu_01" """{"login":"octocat"}""" ]
      StopReason = "pause_turn"
      Usage = MessageStream.tokens 150 10 }

/// 最後まで答えた応答。
let private answered: MessageStream.Reply =
    { Model = "claude-opus-5-5"
      Block = [ MessageStream.text "東京は晴れです。" ]
      StopReason = "end_turn"
      Usage = MessageStream.tokens 200 30 }

let private stream (reply: MessageStream.Reply) : MessageReply = Stream(MessageStream.render reply)

/// メッセージが、応答のコンテンツブロックをそのまま持つassistantのターンであることを確かめる。
let private assertEcho (reply: MessageStream.Reply) (message: MessageParam) : unit =
    Assert.Equal("assistant", message.Role)
    let actual = contentBlocks message.Content
    Assert.Equal(List.length reply.Block, List.length actual)

    for block, element in List.zip reply.Block actual do
        assertSameJson (parse block.Complete) element

/// ボディのうち、`messages`を除いた部分。
let private exceptMessage (request: Request) : Map<string, JsonElement> =
    members request.Body |> Map.remove "messages"

[<Fact>]
let ``a paused turn is continued until the answer is finished`` () : Task =
    task {
        use world = new World()
        world.Api.StubMessage [ stream searching; stream answered ]
        let! outcome = askHello world []

        Assert.Equal("end_turn", (success outcome).StopReason)
        Assert.Equal(2, List.length world.Api.MessageRequest)
    }

[<Fact>]
let ``the paused content goes back unchanged as an assistant turn`` () : Task =
    task {
        use world = new World()
        world.Api.StubMessage [ stream searching; stream answered ]
        let! outcome = askHello world []

        success outcome |> ignore<AskOutput>
        let continuation = world.Api.MessageBody[1]
        // 続きを促すuserのターンを足すと、APIは中断した所から再開できない。
        Assert.Equal(2, List.length continuation.Messages)
        Assert.Equal("user", continuation.Messages[0].Role)
        Assert.Equal("hello", plainText continuation.Messages[0].Content)
        assertEcho searching continuation.Messages[1]
    }

[<Fact>]
let ``every paused response is kept in the later requests`` () : Task =
    task {
        use world = new World()
        world.Api.StubMessage [ stream searching; stream lookingUp; stream answered ]
        let! outcome = askHello world []

        Assert.Equal("end_turn", (success outcome).StopReason)
        Assert.Equal(3, List.length world.Api.MessageRequest)
        let last = world.Api.MessageBody[2]
        Assert.Equal(3, List.length last.Messages)
        Assert.Equal("user", last.Messages[0].Role)
        assertEcho searching last.Messages[1]
        assertEcho lookingUp last.Messages[2]
    }

[<Fact>]
let ``the continuation repeats every parameter of the first request`` () : Task =
    task {
        use world = new World()
        world.Api.StubMessage [ stream searching; stream answered ]

        let! outcome =
            askHello world [ "--system"; "簡潔に答えてください。"; "--effort"; "high"; "--max-tokens"; "5000" ]

        success outcome |> ignore<AskOutput>
        let first = exceptMessage world.Api.MessageRequest[0]
        let second = exceptMessage world.Api.MessageRequest[1]
        Assert.Equal<Set<string>>(Set.ofSeq (Map.keys first), Set.ofSeq (Map.keys second))

        for pair in first do
            assertSameJson pair.Value second[pair.Key]
    }

[<Fact>]
let ``the continuation is sent with the same beta header`` () : Task =
    task {
        use world = new World()
        world.Api.StubMessage [ stream searching; stream answered ]
        let! outcome = askHello world []

        success outcome |> ignore<AskOutput>

        Assert.Equal(
            world.Api.MessageRequest[0].Header["anthropic-beta"],
            world.Api.MessageRequest[1].Header["anthropic-beta"]
        )
    }

[<Fact>]
let ``a turn that keeps pausing is given up after five requests`` () : Task =
    task {
        use world = new World()
        world.Api.StubMessage [ stream searching ]
        let! outcome = askHello world []

        // 中断したままでも、そこまでの結果を呼び出し側へ返す。
        Assert.Equal("pause_turn", (success outcome).StopReason)
        Assert.Equal(5, List.length world.Api.MessageRequest)
    }

[<Fact>]
let ``four pauses still reach the answer on the fifth request`` () : Task =
    task {
        use world = new World()

        world.Api.StubMessage
            [ stream searching
              stream searching
              stream searching
              stream searching
              stream answered ]

        let! outcome = askHello world []

        Assert.Equal("end_turn", (success outcome).StopReason)
        Assert.Equal(5, List.length world.Api.MessageRequest)
    }

[<Fact>]
let ``a turn that is not paused is not continued`` () : Task =
    task {
        use world = new World()
        world.Api.StubMessage [ stream answered; stream searching ]
        let! outcome = askHello world []

        Assert.Equal("end_turn", (success outcome).StopReason)
        Assert.Single<Request> world.Api.MessageRequest |> ignore<Request>
    }
