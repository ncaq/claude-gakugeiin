/// authdから受け取るサロゲートによる認証。
module ClaudeGakugeiin.Test.CredentialSpec

open System
open System.Globalization
open System.Threading.Tasks
open Xunit
open ClaudeGakugeiin.Test.AskHarness
open ClaudeGakugeiin.Test.FakeClaudeApi
open ClaudeGakugeiin.Test.JsonContract

/// authdへ送るボディのうち、検査する欄。
type SurrogateRequest = { Name: string }

/// Web検索の途中で中断した応答。
let private paused: MessageStream.Reply =
    { greeting with
        Block =
            [ MessageStream.serverToolUse "srvtoolu_01" "web_search" """{"query":"weather"}"""
              MessageStream.webSearchResult "srvtoolu_01" ]
        StopReason = "pause_turn" }

/// 資格情報の取得に失敗して、Claude APIへは何も送らなかったことを確かめる。
let private assertRefused (world: World) (outcome: Outcome) : unit =
    Assert.Equal("credential_error", (failure outcome).Type)
    Assert.Empty world.Api.Request

[<Fact>]
let ``the surrogate is asked for with the name of the Anthropic credential`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world [ "--model"; "claude-opus-5-5" ]

        success outcome |> ignore<AskOutput>
        let request = List.head world.Authd.Request
        Assert.Equal("POST /v1/credentials/surrogate HTTP/1.1", request.RequestLine)
        Assert.Equal({ Name = "custom.anthropic" }, read<SurrogateRequest> request.Body)
        Assert.StartsWith("application/json", request.Header["content-type"])
    }

// authdがチャンク形式のボディを読めるのかは分かっていない。
// 動くことが分かっている初期実装と同じく、長さを前もって伝える形で送る。
[<Fact>]
let ``the request to authd declares its length instead of being chunked`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world [ "--model"; "claude-opus-5-5" ]

        success outcome |> ignore<AskOutput>
        let request = List.head world.Authd.Request
        Assert.False(Map.containsKey "transfer-encoding" request.Header)

        Assert.Equal(
            Text.Encoding.UTF8.GetByteCount request.Body,
            Int32.Parse(request.Header["content-length"], CultureInfo.InvariantCulture)
        )
    }

[<Fact>]
let ``a bearer surrogate is sent in the Authorization header`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world []

        success outcome |> ignore<AskOutput>
        Assert.NotEmpty world.Api.Request

        for request in world.Api.Request do
            Assert.Equal($"Bearer %s{surrogate}", request.Header["authorization"])
    }

[<Fact>]
let ``a custom header surrogate is sent in the named header alone`` () : Task =
    task {
        use world =
            new World(
                authdReply =
                    [ FakeAuthd.credentials
                          [ FakeAuthd.credential
                                "access_token"
                                surrogate
                                """{"custom_header":"x-muse-credential"}""" ] ]
            )

        let! outcome = askHello world []

        success outcome |> ignore<AskOutput>
        Assert.NotEmpty world.Api.Request

        for request in world.Api.Request do
            Assert.Equal(surrogate, request.Header["x-muse-credential"])
            Assert.False(Map.containsKey "authorization" request.Header)
    }

[<Fact>]
let ``the entry named access_token is picked among the others`` () : Task =
    task {
        use world =
            new World(
                authdReply =
                    [ FakeAuthd.credentials
                          [ FakeAuthd.credential "refresh_token" "hsurr:refresh" "\"bearer_header\""
                            FakeAuthd.credential "access_token" surrogate "\"bearer_header\""
                            FakeAuthd.credential "id_token" "hsurr:identity" "\"bearer_header\"" ] ]
            )

        let! outcome = askHello world []

        success outcome |> ignore<AskOutput>

        for request in world.Api.Request do
            Assert.Equal($"Bearer %s{surrogate}", request.Header["authorization"])
    }

// サロゲートがいつまで使えるのかは分かっていないので、APIリクエストのたびに受け取り直す。
[<Fact>]
let ``a fresh surrogate is fetched for every message request`` () : Task =
    task {
        use world =
            new World(
                authdReply = [ FakeAuthd.bearer "hsurr:first"; FakeAuthd.bearer "hsurr:second" ]
            )

        world.Api.StubMessage
            [ Stream(MessageStream.render paused); Stream(MessageStream.render greeting) ]

        let! outcome = askHello world [ "--model"; "claude-opus-5-5" ]

        success outcome |> ignore<AskOutput>
        Assert.Equal(2, List.length world.Authd.Request)

        Assert.Equal<string list>(
            [ "Bearer hsurr:first"; "Bearer hsurr:second" ],
            world.Api.MessageRequest
            |> List.map (fun (request: Request) -> request.Header["authorization"])
        )
    }

[<Theory>]
[<InlineData("""{"url_path_segment":{}}""")>]
[<InlineData("""{"query_param":"key"}""")>]
[<InlineData("\"basic_auth\"")>]
[<InlineData("null")>]
let ``a placement that cannot be honored is refused`` (placement: string) : Task =
    task {
        use world =
            new World(
                authdReply =
                    [ FakeAuthd.credentials
                          [ FakeAuthd.credential "access_token" surrogate placement ] ]
            )

        let! outcome = askHello world []

        assertRefused world outcome
    }

[<Fact>]
let ``a reply without the access_token entry is refused`` () : Task =
    task {
        let other = FakeAuthd.credential "refresh_token" "hsurr:refresh" "\"bearer_header\""

        use world = new World(authdReply = [ FakeAuthd.credentials [ other ] ])
        let! outcome = askHello world []

        assertRefused world outcome
    }

[<Fact>]
let ``a reply without any credential is refused`` () : Task =
    task {
        use world = new World(authdReply = [ FakeAuthd.credentials [] ])
        let! outcome = askHello world []

        assertRefused world outcome
    }

// `hsurr:`で始まらない値は、ランタイムが差し替えるサロゲートではなく本物の資格情報かもしれない。
[<Theory>]
[<InlineData("sk-ant-api03-not-a-surrogate")>]
[<InlineData("")>]
[<InlineData("HSURR:uppercase")>]
[<InlineData("token hsurr:in-the-middle")>]
let ``a value that is not a surrogate is never sent`` (value: string) : Task =
    task {
        use world = new World(authdReply = [ FakeAuthd.bearer value ])
        let! outcome = askHello world []

        assertRefused world outcome
    }

// 改行を含む値をヘッダへ入れると、別のヘッダを差し込まれる。
[<Theory>]
[<InlineData("hsurr:abc\r\nX-Injected: 1")>]
[<InlineData("hsurr:abc\ndef")>]
[<InlineData("hsurr:abc\u0000def")>]
let ``a surrogate with a control character is never sent`` (value: string) : Task =
    task {
        use world = new World(authdReply = [ FakeAuthd.bearer value ])
        let! outcome = askHello world []

        assertRefused world outcome
    }

[<Theory>]
[<InlineData("503 Service Unavailable")>]
[<InlineData("404 Not Found")>]
[<InlineData("500 Internal Server Error")>]
let ``a failure status from authd is refused`` (status: string) : Task =
    task {
        use world =
            new World(authdReply = [ FakeAuthd.httpResponse status """{"error":"unavailable"}""" ])

        let! outcome = askHello world []

        assertRefused world outcome
    }

[<Theory>]
[<InlineData("not json")>]
[<InlineData("[]")>]
[<InlineData("""{"credentials":"none"}""")>]
[<InlineData("""{"credentials":[{"name":"access_token"}]}""")>]
let ``a reply that cannot be read is refused`` (body: string) : Task =
    task {
        use world = new World(authdReply = [ FakeAuthd.httpResponse "200 OK" body ])
        let! outcome = askHello world []

        assertRefused world outcome
    }

[<Fact>]
let ``a reply that is not HTTP is refused`` () : Task =
    task {
        use world =
            new World(authdReply = [ FakeAuthd.Raw "this is not an HTTP response\r\n\r\n" ])

        let! outcome = askHello world []

        assertRefused world outcome
    }

[<Fact(Timeout = 30000)>]
let ``an authd that does not answer is given up on after the timeout`` () : Task =
    task {
        use world =
            new World(
                authdReply = [ FakeAuthd.Silence ],
                authdTimeout = TimeSpan.FromMilliseconds 300.0
            )

        let! outcome = askHello world []

        assertRefused world outcome
    }

[<Fact>]
let ``a missing authd socket is refused`` () : Task =
    task {
        use world = new World()

        let settings =
            { world.Settings with
                AuthdSocket = world.Directory.File "nowhere.sock" }

        let! outcome = runWith settings [ "ask"; "--prompt"; "hello" ]

        assertRefused world outcome
    }

// 送り先が許可したホストでなければ、サロゲートを受け取る前に止める。
[<Fact>]
let ``a host that is not allowed is refused before authd is asked`` () : Task =
    task {
        use world = new World()

        let settings =
            { world.Settings with
                AllowedHost = Set.singleton "api.anthropic.com" }

        let! outcome = runWith settings [ "ask"; "--prompt"; "hello" ]

        Assert.Equal("disallowed_host", (failure outcome).Type)
        Assert.Empty world.Authd.Request
        Assert.Empty world.Api.Request
    }

[<Fact>]
let ``an empty list of allowed hosts refuses every host`` () : Task =
    task {
        use world = new World()

        let settings =
            { world.Settings with
                AllowedHost = Set.empty }

        let! outcome = runWith settings [ "ask"; "--prompt"; "hello" ]

        Assert.Equal("disallowed_host", (failure outcome).Type)
        Assert.Empty world.Authd.Request
        Assert.Empty world.Api.Request
    }
