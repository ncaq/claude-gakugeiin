/// サロゲートとGitHubのトークンを、標準出力にも標準エラー出力にも出さないこと。
module ClaudeGakugeiin.Test.SecretSpec

open System
open System.Threading.Tasks
open Xunit
open ClaudeGakugeiin.Test.AskHarness
open ClaudeGakugeiin.Test.FakeClaudeApi

/// 標準出力にも標準エラー出力にも、`secret`が現れないことを確かめる。
let private assertHidden (secret: string) (outcome: Outcome) : unit =
    Assert.DoesNotContain(secret, outcome.Output, StringComparison.Ordinal)
    Assert.DoesNotContain(secret, outcome.Error, StringComparison.Ordinal)

[<Fact>]
let ``a successful run prints neither the surrogate nor the token`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world []

        Assert.Equal(0, outcome.ExitCode)
        assertHidden surrogate outcome
        assertHidden githubToken outcome
    }

// APIは、送ったリクエストの一部をエラーの説明へ写して返すことがある。
[<Fact>]
let ``an API error that echoes the secrets is reported without them`` () : Task =
    task {
        use world = new World()

        let echo =
            $"authorization_token %s{githubToken} was rejected for Bearer %s{surrogate}"

        world.Api.StubMessage [ ErrorStatus(400, errorBody "invalid_request_error" echo) ]

        let! outcome = askHello world []

        Assert.Equal(1, outcome.ExitCode)
        assertHidden surrogate outcome
        assertHidden githubToken outcome
    }

[<Fact>]
let ``a model list error that echoes the surrogate is reported without it`` () : Task =
    task {
        use world = new World()

        world.Api.StubModelError(
            401,
            errorBody "authentication_error" $"invalid bearer token: %s{surrogate}"
        )

        let! outcome = askHello world []

        Assert.Equal(1, outcome.ExitCode)
        assertHidden surrogate outcome
    }

[<Fact(Timeout = 60000)>]
let ``a timeout does not print the secrets`` () : Task =
    task {
        use world = new World()

        world.Api.StubMessage [ Slow(TimeSpan.FromSeconds 4.0, MessageStream.render greeting) ]

        let! outcome = askHello world [ "--timeout"; "1" ]

        Assert.Equal(1, outcome.ExitCode)
        assertHidden surrogate outcome
        assertHidden githubToken outcome
    }

// ghは失敗した時に、資格情報を含む文章を出すことがある。
[<Fact>]
let ``the output of a failing gh is not relayed`` () : Task =
    task {
        let leaked = "gho_leaked-by-a-failing-gh"
        use world = new World(githubCli = FakeGithubCli.Fail(1, leaked))
        let! outcome = askHello world []

        Assert.Equal(1, outcome.ExitCode)
        assertHidden leaked outcome
    }

[<Fact>]
let ``the body of a failing authd reply is not relayed`` () : Task =
    task {
        let leaked = "hsurr:leaked-by-a-failing-authd"

        use world =
            new World(
                authdReply =
                    [ FakeAuthd.httpResponse
                          "500 Internal Server Error"
                          $"""{{"error":"%s{leaked}"}}""" ]
            )

        let! outcome = askHello world []

        Assert.Equal(1, outcome.ExitCode)
        assertHidden leaked outcome
    }

[<Fact>]
let ``an authd reply that cannot be read is not relayed`` () : Task =
    task {
        let leaked = "hsurr:leaked-by-a-broken-authd"

        use world =
            new World(
                authdReply =
                    [ FakeAuthd.httpResponse
                          "200 OK"
                          $"""{{"credentials":[{{"surrogate":"%s{leaked}" """ ]
            )

        let! outcome = askHello world []

        Assert.Equal(1, outcome.ExitCode)
        assertHidden leaked outcome
    }

// サロゲートではない値は本物の資格情報かもしれないので、断る理由にも書かない。
[<Fact>]
let ``a value that is refused as a surrogate is not printed`` () : Task =
    task {
        let leaked = "sk-ant-api03-a-real-key-by-mistake"
        use world = new World(authdReply = [ FakeAuthd.bearer leaked ])
        let! outcome = askHello world []

        Assert.Equal(1, outcome.ExitCode)
        assertHidden leaked outcome
        Assert.Empty world.Api.Request
    }

[<Fact>]
let ``a surrogate with an unusable placement is not printed`` () : Task =
    task {
        use world =
            new World(
                authdReply =
                    [ FakeAuthd.credentials
                          [ FakeAuthd.credential
                                "access_token"
                                surrogate
                                """{"query_param":"key"}""" ] ]
            )

        let! outcome = askHello world []

        Assert.Equal(1, outcome.ExitCode)
        assertHidden surrogate outcome
    }

[<Fact>]
let ``the token is sent to the Messages API and nowhere else`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world []

        Assert.Equal(0, outcome.ExitCode)

        for request in world.Api.ModelRequest do
            Assert.DoesNotContain(githubToken, request.Body, StringComparison.Ordinal)

            for header in request.Header do
                Assert.DoesNotContain(githubToken, header.Value, StringComparison.Ordinal)

        for request in world.Authd.Request do
            Assert.DoesNotContain(githubToken, request.Body, StringComparison.Ordinal)
    }
