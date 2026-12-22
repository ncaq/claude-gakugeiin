/// `ask`が成功した時に標準出力へ出すJSON。
module ClaudeGakugeiin.Test.AskOutputSpec

open System.Threading.Tasks
open Xunit
open ClaudeGakugeiin.Test.AskHarness
open ClaudeGakugeiin.Test.FakeClaudeApi
open ClaudeGakugeiin.Test.JsonContract

/// Web検索とWeb取得とMCPのツールを使ってから中断した応答。
let private researching: MessageStream.Reply =
    { Model = "claude-opus-5-5"
      Block =
        [ MessageStream.thinking "EqQBCgIYAhIMc2lnbmF0dXJlLTE="
          MessageStream.text "まず検索します。"
          MessageStream.serverToolUse "srvtoolu_01" "web_search" """{"query":"F# 10"}"""
          MessageStream.webSearchResult "srvtoolu_01"
          MessageStream.serverToolUse
              "srvtoolu_02"
              "web_search"
              """{"query":"F# 10 release notes"}"""
          MessageStream.webSearchResult "srvtoolu_02"
          MessageStream.mcpToolUse
              "mcptoolu_01"
              "github"
              "search_repositories"
              """{"query":"fsharp"}"""
          MessageStream.mcpToolResult "mcptoolu_01" """{"total_count":1}"""
          MessageStream.text "次にページを読みます。" ]
      StopReason = "pause_turn"
      Usage =
        { InputTokens = 100
          CacheCreationInputTokens = 300
          CacheReadInputTokens = 0
          OutputTokens = 20
          WebSearchRequests = 2
          WebFetchRequests = 0 } }

/// Web取得とWeb検索とMCPのツールを使ってから答えた応答。
let private concluding: MessageStream.Reply =
    { Model = "claude-opus-5-5"
      Block =
        [ MessageStream.serverToolUse "srvtoolu_03" "web_fetch" """{"url":"https://example.com/"}"""
          MessageStream.serverToolUse "srvtoolu_04" "web_search" """{"query":"F# 10 changes"}"""
          MessageStream.webSearchResult "srvtoolu_04"
          MessageStream.mcpToolUse
              "mcptoolu_02"
              "github"
              "search_repositories"
              """{"query":"dotnet"}"""
          MessageStream.mcpToolResult "mcptoolu_02" """{"total_count":2}"""
          MessageStream.mcpToolUse "mcptoolu_03" "github" "get_me" "{}"
          MessageStream.mcpToolResult "mcptoolu_03" """{"login":"octocat"}"""
          MessageStream.text "F# 10の変更点は以下の通りです。" ]
      StopReason = "end_turn"
      Usage =
        { InputTokens = 400
          CacheCreationInputTokens = 50
          CacheReadInputTokens = 350
          OutputTokens = 60
          WebSearchRequests = 1
          WebFetchRequests = 1 } }

[<Fact>]
let ``the answer of a single round is reported`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world []

        let output = success outcome
        Assert.Equal("claude-opus-5-5", output.Model)
        Assert.Equal("end_turn", output.StopReason)
        Assert.Equal("こんにちは", output.Text)

        Assert.Equal(
            { InputTokens = 12
              CacheCreationInputTokens = 0
              CacheReadInputTokens = 0
              OutputTokens = 34 },
            output.Usage
        )
    }

[<Fact>]
let ``nothing but the JSON is written to standard output`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world []

        Assert.Equal(0, outcome.ExitCode)
        // 前後に余分な文字があると、JSONとして読めずに例外になる。
        parse outcome.Output |> ignore<System.Text.Json.JsonElement>
    }

// 固定したIDを指定しても、応答が伝えるIDが別の形のことがある。
[<Fact>]
let ``the model is the one the response names, not the one requested`` () : Task =
    task {
        use world = new World()

        world.Api.StubMessage
            [ stream
                  { greeting with
                      Model = "claude-opus-4-8-20260301" } ]

        let! outcome = askHello world [ "--model"; "claude-opus-4-8" ]

        Assert.Equal("claude-opus-4-8", (onlyMessageBody world).Model)
        Assert.Equal("claude-opus-4-8-20260301", (success outcome).Model)
    }

[<Fact>]
let ``no effort is reported when none is given`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world []

        Assert.Equal(None, (success outcome).Effort)
    }

[<Theory>]
[<InlineData("low")>]
[<InlineData("medium")>]
[<InlineData("high")>]
[<InlineData("xhigh")>]
[<InlineData("max")>]
let ``the given effort is reported`` (level: string) : Task =
    task {
        use world = new World()
        let! outcome = askHello world [ "--effort"; level ]

        Assert.Equal(Some level, (success outcome).Effort)
    }

[<Theory>]
[<InlineData("max_tokens")>]
[<InlineData("refusal")>]
let ``the stop reason is passed through`` (stopReason: string) : Task =
    task {
        use world = new World()

        world.Api.StubMessage
            [ stream
                  { greeting with
                      StopReason = stopReason } ]

        let! outcome = askHello world []

        Assert.Equal(stopReason, (success outcome).StopReason)
    }

// Web検索の引用があると、APIは1つの文の途中でもtextブロックを分ける。
// 区切りを挟まずに繋げないと、文の途中に余分な文字が入る。
[<Fact>]
let ``the text blocks of a round are joined in order without a separator`` () : Task =
    task {
        use world = new World()

        world.Api.StubMessage
            [ stream
                  { greeting with
                      Block =
                          [ MessageStream.text "F# 10は"
                            MessageStream.serverToolUse
                                "srvtoolu_01"
                                "web_search"
                                """{"query":"F# 10"}"""
                            MessageStream.webSearchResult "srvtoolu_01"
                            MessageStream.text "2025年11月に"
                            MessageStream.text "リリースされました。" ] } ]

        let! outcome = askHello world []

        Assert.Equal("F# 10は2025年11月にリリースされました。", (success outcome).Text)
    }

[<Fact>]
let ``the text of every round is joined in order`` () : Task =
    task {
        use world = new World()
        world.Api.StubMessage [ stream researching; stream concluding ]
        let! outcome = askHello world []

        Assert.Equal("まず検索します。次にページを読みます。F# 10の変更点は以下の通りです。", (success outcome).Text)
    }

[<Fact>]
let ``a response without a text block yields an empty text`` () : Task =
    task {
        use world = new World()

        world.Api.StubMessage
            [ stream
                  { greeting with
                      Block = [ MessageStream.thinking "EqQBCgIYAhIMc2lnbmF0dXJlLTE=" ] } ]

        let! outcome = askHello world []

        Assert.Equal("", (success outcome).Text)
    }

[<Fact>]
let ``no tool use is reported when no tool was used`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world []

        let output = success outcome
        Assert.Empty(nonZero output.ServerToolUse)
        Assert.Empty(nonZero output.ToolBlocks)
    }

[<Fact>]
let ``tool use blocks are counted per tool over every round`` () : Task =
    task {
        use world = new World()
        world.Api.StubMessage [ stream researching; stream concluding ]
        let! outcome = askHello world []

        Assert.Equal<Map<string, int>>(
            Map.ofList
                [ "web_search", 3
                  "web_fetch", 1
                  "mcp:github:search_repositories", 2
                  "mcp:github:get_me", 1 ],
            nonZero (success outcome).ToolBlocks
        )
    }

[<Fact>]
let ``the server tool usage is summed over every round`` () : Task =
    task {
        use world = new World()
        world.Api.StubMessage [ stream researching; stream concluding ]
        let! outcome = askHello world []

        Assert.Equal<Map<string, int>>(
            Map.ofList [ "web_search_requests", 3; "web_fetch_requests", 1 ],
            nonZero (success outcome).ServerToolUse
        )
    }

// 続きの要求はそれまでの会話を送り直すので、ラウンドごとに入力のトークンが課金される。
// 呼び出し側が費用を知るには、最後のラウンドの値ではなく合計が要る。
[<Fact>]
let ``the token usage is summed over every round`` () : Task =
    task {
        use world = new World()
        world.Api.StubMessage [ stream researching; stream concluding ]
        let! outcome = askHello world []

        Assert.Equal(
            { InputTokens = 500
              CacheCreationInputTokens = 350
              CacheReadInputTokens = 350
              OutputTokens = 80 },
            (success outcome).Usage
        )
    }

[<Fact>]
let ``the final stop reason and model are reported after a continuation`` () : Task =
    task {
        use world = new World()
        world.Api.StubMessage [ stream researching; stream concluding ]
        let! outcome = askHello world []

        let output = success outcome
        Assert.Equal("end_turn", output.StopReason)
        Assert.Equal("claude-opus-5-5", output.Model)
    }
