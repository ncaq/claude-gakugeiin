/// Claude APIとのやり取りが失敗した時の報告。
module ClaudeGakugeiin.Test.ApiErrorSpec

open System
open System.Net
open System.Net.Sockets
open System.Threading.Tasks
open Xunit
open ClaudeGakugeiin.Test.AskHarness
open ClaudeGakugeiin.Test.FakeClaudeApi
open ClaudeGakugeiin.Test.JsonContract

/// 誰も待ち受けていないポート。
let private closedPort () : int =
    let listener = new TcpListener(IPAddress.Loopback, 0)
    listener.Start()
    let port = (listener.LocalEndpoint :?> IPEndPoint).Port
    listener.Stop()
    port

// やり直しても結果が変わらないステータスだけを並べる。
// 429や5xxは公式SDKが間隔を空けてやり直すので、ここでは扱わない。
[<Theory>]
[<InlineData(400, "invalid_request_error", "prompt is too long: 1200000 tokens > 1000000 maximum")>]
[<InlineData(401, "authentication_error", "invalid bearer token")>]
[<InlineData(403, "permission_error", "This credential cannot use the model.")>]
[<InlineData(404, "not_found_error", "model: claude-opus-0")>]
[<InlineData(413, "request_too_large", "Request exceeds the maximum allowed number of bytes.")>]
let ``an error status of the Messages API is reported with its status and message``
    (status: int, errorType: string, message: string)
    : Task =
    task {
        use world = new World()
        world.Api.StubMessage [ ErrorStatus(status, errorBody errorType message) ]
        let! outcome = askHello world []

        let error = failure outcome
        Assert.Equal("api_error", error.Type)
        Assert.Equal(Some status, error.Status)
        Assert.Contains(message, error.Message, StringComparison.Ordinal)
    }

[<Fact>]
let ``an error status that does not carry the error shape is still reported`` () : Task =
    task {
        use world = new World()
        world.Api.StubMessage [ ErrorStatus(400, "<html>Bad Request</html>") ]
        let! outcome = askHello world []

        let error = failure outcome
        Assert.Equal("api_error", error.Type)
        Assert.Equal(Some 400, error.Status)
    }

[<Fact>]
let ``an error in the middle of a continuation is reported`` () : Task =
    task {
        use world = new World()

        world.Api.StubMessage
            [ stream paused
              ErrorStatus(400, errorBody "invalid_request_error" "unexpected tool_use_id") ]

        let! outcome = askHello world []

        let error = failure outcome
        Assert.Equal("api_error", error.Type)
        Assert.Equal(Some 400, error.Status)
    }

[<Fact>]
let ``an error event in the middle of the stream is reported`` () : Task =
    task {
        use world = new World()
        world.Api.StubMessage [ Stream(MessageStream.renderInterrupted greeting) ]
        let! outcome = askHello world []

        Assert.NotEqual<string>("", (failure outcome).Type)
    }

// 許可したホストの検査を通った後で、応答が別の場所を指しても付いて行かない。
[<Fact>]
let ``a redirect is not followed`` () : Task =
    task {
        use world = new World()
        world.Api.StubMessage [ Redirect(Uri(world.Api.Url, "/elsewhere").AbsoluteUri) ]
        let! outcome = askHello world []

        Assert.NotEqual<string>("", (failure outcome).Type)

        Assert.DoesNotContain(
            "/elsewhere",
            world.Api.Request |> List.map (fun (request: Request) -> request.Path)
        )
    }

[<Fact(Timeout = 60000)>]
let ``a response slower than the timeout is given up on`` () : Task =
    task {
        use world = new World()

        world.Api.StubMessage [ Slow(TimeSpan.FromSeconds 4.0, MessageStream.render greeting) ]

        let! outcome = askHello world [ "--timeout"; "1" ]

        Assert.Equal("timeout", (failure outcome).Type)
    }

// 応答が始まるまでの時間だけでなく、ストリームの途中で何も届かない時間も、同じ秒数で打ち切る。
[<Fact(Timeout = 60000)>]
let ``a stream that falls silent in the middle is given up on`` () : Task =
    task {
        use world = new World()
        use stalled = new StalledClaudeApi.Server(MessageStream.renderStalled greeting)

        let settings =
            { world.Settings with
                ApiBaseUrl = stalled.Url
                AllowedHost = Set.singleton stalled.Url.Host }

        // モデルを固定して、Models APIへは問い合わせずに、Messages APIだけを呼ばせる。
        let! outcome =
            runWith
                settings
                [ "ask"; "--prompt"; "hello"; "--model"; "claude-opus-5-5"; "--timeout"; "1" ]

        let error = failure outcome
        Assert.Equal("timeout", error.Type)
        Assert.Contains("1秒", error.Message, StringComparison.Ordinal)
    }

[<Fact(Timeout = 60000)>]
let ``a response within the timeout is accepted`` () : Task =
    task {
        use world = new World()

        world.Api.StubMessage [ Slow(TimeSpan.FromSeconds 1.0, MessageStream.render greeting) ]

        let! outcome = askHello world [ "--timeout"; "30" ]

        Assert.Equal("こんにちは", (success outcome).Text)
    }

[<Fact(Timeout = 60000)>]
let ``an API that cannot be reached is reported`` () : Task =
    task {
        use world = new World()

        let settings =
            { world.Settings with
                ApiBaseUrl = Uri $"http://localhost:%d{closedPort ()}" }

        let! outcome = runWith settings [ "ask"; "--prompt"; "hello" ]

        Assert.Equal("connection_error", (failure outcome).Type)
    }

[<Fact>]
let ``a failure writes nothing but the JSON to standard error`` () : Task =
    task {
        use world = new World()
        world.Api.StubMessage [ ErrorStatus(400, errorBody "invalid_request_error" "bad request") ]
        let! outcome = askHello world []

        Assert.Equal(1, outcome.ExitCode)
        // 前後に余分な文字があると、JSONとして読めずに例外になる。
        parse outcome.Error |> ignore<Text.Json.JsonElement>
    }

[<Fact>]
let ``a failure writes nothing to standard output`` () : Task =
    task {
        use world = new World()
        world.Api.StubMessage [ ErrorStatus(400, errorBody "invalid_request_error" "bad request") ]
        let! outcome = askHello world []

        Assert.Equal(1, outcome.ExitCode)
        Assert.Equal("", outcome.Output)
    }
