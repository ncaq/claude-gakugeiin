/// GitHubのリモートMCPサーバへの接続と、使えるツールの範囲。
module ClaudeGakugeiin.Test.GithubMcpSpec

open System
open System.Threading.Tasks
open Xunit
open ClaudeGakugeiin.Test.AskHarness
open ClaudeGakugeiin.Test.JsonContract

/// 読み取り専用の許可リスト。初期実装の`githubReadonlyTool`と同じ。
let private readonlyTool: Set<string> =
    Set.ofList
        [ "get_me"
          "search_repositories"
          "get_file_contents"
          "list_branches"
          "list_commits"
          "get_commit"
          "search_code"
          "list_tags"
          "get_tag"
          "list_releases"
          "get_latest_release"
          "get_release_by_tag"
          "list_issues"
          "issue_read"
          "search_issues"
          "list_pull_requests"
          "pull_request_read"
          "search_pull_requests"
          "search_users"
          "list_workflows"
          "list_workflow_runs"
          "get_workflow_run"
          "get_job_logs" ]

/// 送るMCPサーバのうち、ただ1つのもの。
let private onlyServer (body: MessageBody) : McpServer =
    Assert.Single<McpServer>(body.McpServers |> Option.defaultValue [])

/// 送るツールのうち、ただ1つのMCPのツールセット。
let private onlyToolset (body: MessageBody) : ToolDefinition =
    Assert.Single<ToolDefinition>(mcpToolset body)

/// ツールセットが、名前を挙げたツールだけを有効にしていることを確かめる。
let private assertOnly (expected: Set<string>) (toolset: ToolDefinition) : unit =
    Assert.Equal(
        Some false,
        toolset.DefaultConfig
        |> Option.bind (fun (config: ToolConfig) -> config.Enabled)
    )

    Assert.Equal<Set<string>>(expected, enabledTool toolset)

[<Fact>]
let ``the GitHub MCP server is connected by default`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world []

        success outcome |> ignore<AskOutput>
        let server = onlyServer (onlyMessageBody world)
        Assert.Equal("url", server.Type)
        Assert.Equal("https://api.githubcopilot.com/mcp/", server.Url)
        Assert.Equal(Some githubToken, server.AuthorizationToken)
    }

[<Fact>]
let ``the toolset refers to the server by its name`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world []

        success outcome |> ignore<AskOutput>
        let body = onlyMessageBody world
        Assert.Equal(Some (onlyServer body).Name, (onlyToolset body).McpServerName)
    }

[<Fact>]
let ``the MCP connector is requested through its beta header`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world []

        success outcome |> ignore<AskOutput>
        let request = Assert.Single<FakeClaudeApi.Request> world.Api.MessageRequest

        Assert.Contains(
            "mcp-client-2025-11-20",
            request.Header["anthropic-beta"],
            StringComparison.Ordinal
        )
    }

[<Fact>]
let ``the token is taken from gh auth token`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world []

        success outcome |> ignore<AskOutput>
        Assert.Equal(Some "auth token", FakeGithubCli.receivedArgument world.GithubCli)
    }

[<Fact>]
let ``only the read-only tools are enabled by default`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world []

        success outcome |> ignore<AskOutput>
        Assert.Equal(23, Set.count readonlyTool)
        assertOnly readonlyTool (onlyToolset (onlyMessageBody world))
    }

[<Fact>]
let ``github-mcp readonly enables only the read-only tools`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world [ "--github-mcp"; "readonly" ]

        success outcome |> ignore<AskOutput>
        assertOnly readonlyTool (onlyToolset (onlyMessageBody world))
    }

[<Fact>]
let ``github-mcp-tools enables only the named tools`` () : Task =
    task {
        use world = new World()

        let! outcome = askHello world [ "--github-mcp-tools"; "issue_write, create_pull_request" ]

        success outcome |> ignore<AskOutput>

        assertOnly
            (Set.ofList [ "issue_write"; "create_pull_request" ])
            (onlyToolset (onlyMessageBody world))
    }

// 名前の無いリストを無制限として扱うと、書き込み系のツールまで黙って有効になる。
[<Theory>]
[<InlineData("")>]
[<InlineData(",")>]
[<InlineData(" , ")>]
let ``a tool list without a name falls back to the read-only tools`` (specifier: string) : Task =
    task {
        use world = new World()
        let! outcome = askHello world [ "--github-mcp-tools"; specifier ]

        success outcome |> ignore<AskOutput>
        assertOnly readonlyTool (onlyToolset (onlyMessageBody world))
    }

[<Fact>]
let ``github-mcp full enables every tool including the writing ones`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world [ "--github-mcp"; "full" ]

        success outcome |> ignore<AskOutput>
        let toolset = onlyToolset (onlyMessageBody world)

        // 既定の設定で無効にしていなければ、サーバの全てのツールが有効になる。
        Assert.NotEqual(
            Some false,
            toolset.DefaultConfig
            |> Option.bind (fun (config: ToolConfig) -> config.Enabled)
        )

        let disabled =
            toolset.Configs
            |> Option.defaultValue Map.empty
            |> Map.filter (fun _ (config: ToolConfig) -> config.Enabled = Some false)

        Assert.Empty disabled
    }

[<Fact>]
let ``github-mcp none connects no MCP server and does not ask for a token`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world [ "--github-mcp"; "none" ]

        success outcome |> ignore<AskOutput>
        let body = onlyMessageBody world
        Assert.Empty(body.McpServers |> Option.defaultValue [])
        Assert.Empty(mcpToolset body)
        Assert.Equal(None, FakeGithubCli.receivedArgument world.GithubCli)
    }

[<Fact>]
let ``github-mcp none works without the GitHub CLI`` () : Task =
    task {
        use world = new World(githubCli = FakeGithubCli.NotInstalled)
        let! outcome = askHello world [ "--github-mcp"; "none" ]

        success outcome |> ignore<AskOutput>
    }

[<Fact>]
let ``a failing gh is reported and no message is sent`` () : Task =
    task {
        use world =
            new World(
                githubCli = FakeGithubCli.Fail(1, "You are not logged into any GitHub hosts.")
            )

        let! outcome = askHello world []

        Assert.Equal("github_token_unavailable", (failure outcome).Type)
        Assert.Empty world.Api.MessageRequest
    }

[<Fact>]
let ``a gh that prints no token is reported and no message is sent`` () : Task =
    task {
        use world = new World(githubCli = FakeGithubCli.PrintNothing)
        let! outcome = askHello world []

        Assert.Equal("github_token_unavailable", (failure outcome).Type)
        Assert.Empty world.Api.MessageRequest
    }

[<Fact>]
let ``a missing gh is reported and no message is sent`` () : Task =
    task {
        use world = new World(githubCli = FakeGithubCli.NotInstalled)
        let! outcome = askHello world []

        Assert.Equal("github_token_unavailable", (failure outcome).Type)
        Assert.Empty world.Api.MessageRequest
    }
