/// `--tools`と`--tool-max-uses`が、Messages APIへ送るサーバーツールへどう写るか。
module ClaudeGakugeiin.Test.ServerToolRequestSpec

open System.Threading.Tasks
open Xunit
open ClaudeGakugeiin.Test.AskHarness
open ClaudeGakugeiin.Test.JsonContract

/// 送るツールのうち、MCPのツールセットではないものの名前。送る順。
let private serverToolName (body: MessageBody) : string list =
    body.Tools
    |> Option.defaultValue []
    |> List.filter (fun (tool: ToolDefinition) -> tool.Type <> "mcp_toolset")
    |> List.choose (fun (tool: ToolDefinition) -> tool.Name)

/// 名前が一致するサーバーツール。無ければ検査を落とす。
let private requireTool (name: string) (body: MessageBody) : ToolDefinition =
    match serverTool name body with
    | Some tool -> tool
    | None -> failwith $"%s{name}が送られていません: %A{body.Tools}"

[<Fact>]
let ``every server tool is enabled by default`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world []

        success outcome |> ignore<AskOutput>

        Assert.Equal<string list>(
            [ "web_search"; "web_fetch"; "code_execution" ],
            serverToolName (onlyMessageBody world)
        )
    }

// 初期実装の時点で最新の版。新しい版が出たら、実装と一緒にここも上げる。
[<Theory>]
[<InlineData("web_search", "web_search_20260318")>]
[<InlineData("web_fetch", "web_fetch_20260318")>]
[<InlineData("code_execution", "code_execution_20260521")>]
let ``server tools are sent in their newest versions`` (name: string, expectedType: string) : Task =
    task {
        use world = new World()
        let! outcome = askHello world []

        success outcome |> ignore<AskOutput>
        Assert.Equal(expectedType, (requireTool name (onlyMessageBody world)).Type)
    }

[<Fact>]
let ``the web tools are capped at 200 uses by default`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world []

        success outcome |> ignore<AskOutput>
        let body = onlyMessageBody world
        Assert.Equal(Some 200, (requireTool "web_search" body).MaxUses)
        Assert.Equal(Some 200, (requireTool "web_fetch" body).MaxUses)
    }

[<Fact>]
let ``tool-max-uses sets the cap of the web tools`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world [ "--tool-max-uses"; "7" ]

        success outcome |> ignore<AskOutput>
        let body = onlyMessageBody world
        Assert.Equal(Some 7, (requireTool "web_search" body).MaxUses)
        Assert.Equal(Some 7, (requireTool "web_fetch" body).MaxUses)
    }

// code_executionの定義には上限の欄が無く、付けるとAPIが400を返す。
[<Theory>]
[<InlineData("200")>]
[<InlineData("7")>]
let ``code execution never carries a cap`` (maxUses: string) : Task =
    task {
        use world = new World()
        let! outcome = askHello world [ "--tool-max-uses"; maxUses ]

        success outcome |> ignore<AskOutput>
        Assert.Equal(None, (requireTool "code_execution" (onlyMessageBody world)).MaxUses)
    }

[<Theory>]
[<InlineData("web_search", "web_search")>]
[<InlineData("web_fetch,code_execution", "web_fetch,code_execution")>]
[<InlineData("code_execution,web_search", "code_execution,web_search")>]
[<InlineData(" web_search , web_fetch ", "web_search,web_fetch")>]
let ``tools selects the server tools to enable`` (specifier: string, expected: string) : Task =
    task {
        use world = new World()
        let! outcome = askHello world [ "--tools"; specifier ]

        success outcome |> ignore<AskOutput>
        Assert.Equal(expected, serverToolName (onlyMessageBody world) |> String.concat ",")
    }

[<Fact>]
let ``tools none disables every server tool`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world [ "--tools"; "none" ]

        success outcome |> ignore<AskOutput>
        Assert.Empty(serverToolName (onlyMessageBody world))
    }

[<Fact>]
let ``no tool at all is sent when server tools and GitHub MCP are both disabled`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world [ "--tools"; "none"; "--github-mcp"; "none" ]

        success outcome |> ignore<AskOutput>
        Assert.Empty((onlyMessageBody world).Tools |> Option.defaultValue [])
    }

[<Theory>]
[<InlineData("bing")>]
[<InlineData("web_search,bash")>]
let ``an unknown tool is refused before anything is sent`` (specifier: string) : Task =
    task {
        use world = new World()
        let! outcome = askHello world [ "--tools"; specifier ]

        Assert.Equal("unknown_tool", (failure outcome).Type)
        Assert.Empty world.Api.Request
        Assert.Empty world.Authd.Request
    }
