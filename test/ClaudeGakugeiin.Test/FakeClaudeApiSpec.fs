/// 偽のClaude APIそのものが、意図した通りに振る舞うことを確かめる。
module ClaudeGakugeiin.Test.FakeClaudeApiSpec

open System
open System.Net
open System.Net.Http
open System.Text
open System.Threading.Tasks
open Xunit
open ClaudeGakugeiin.Test.FakeClaudeApi

/// Models APIの一覧の応答のうち、ページ送りに使う欄。
type ModelPage =
    { Data: Model list
      LastId: string option
      HasMore: bool }

let private get (client: HttpClient) (path: string) : Task<ModelPage> =
    task {
        let! body = client.GetStringAsync path
        return JsonContract.read<ModelPage> body
    }

let private post (client: HttpClient) : Task<HttpStatusCode * string> =
    task {
        use content =
            new StringContent("""{"model":"claude-opus-5-5"}""", Encoding.UTF8, "application/json")

        use! response = client.PostAsync("/v1/messages", content)
        let! body = response.Content.ReadAsStringAsync()
        return response.StatusCode, body
    }

let private opus: Model =
    model "claude-opus-5-5" "opus" "active" "2026-09-21T00:00:00Z"

let private haiku: Model =
    model "claude-haiku-5-5" "haiku" "active" "2026-08-01T00:00:00Z"

[<Fact>]
let ``serves the model list page by page`` () =
    task {
        use api = new Server()
        api.StubModel [ [ opus ]; [ haiku ] ]
        use client = new HttpClient(BaseAddress = api.Url)

        let! first = get client "/v1/models"
        let! second = get client "/v1/models?after_id=claude-opus-5-5"

        Assert.Equal<Model list>([ opus ], first.Data)
        Assert.True first.HasMore
        Assert.Equal(Some "claude-opus-5-5", first.LastId)
        Assert.Equal<Model list>([ haiku ], second.Data)
        Assert.False second.HasMore
    }

[<Fact>]
let ``returns the message replies in order and repeats the last one`` () =
    task {
        use api = new Server()
        api.StubMessage [ Stream "first"; ErrorStatus(400, "second") ]
        use client = new HttpClient(BaseAddress = api.Url)

        let! first = post client
        let! second = post client
        let! third = post client

        Assert.Equal((HttpStatusCode.OK, "first"), first)
        Assert.Equal((HttpStatusCode.BadRequest, "second"), second)
        Assert.Equal((HttpStatusCode.BadRequest, "second"), third)
    }

[<Fact>]
let ``registering again replaces the earlier registration`` () =
    task {
        use api = new Server()
        api.StubMessage [ Stream "earlier" ]
        api.StubMessage [ Stream "later" ]
        api.StubModel [ [ opus ] ]
        api.StubModel [ [ haiku ] ]
        use client = new HttpClient(BaseAddress = api.Url)

        let! message = post client
        let! page = get client "/v1/models"

        Assert.Equal((HttpStatusCode.OK, "later"), message)
        Assert.Equal<Model list>([ haiku ], page.Data)
    }

[<Fact>]
let ``records the requests in the order they arrive`` () =
    task {
        use api = new Server()
        api.StubModel [ [ opus ] ]
        api.StubMessage [ Stream "reply" ]
        use client = new HttpClient(BaseAddress = api.Url)
        client.DefaultRequestHeaders.Add("Authorization", "Bearer hsurr:one")

        let! _ = get client "/v1/models"
        let! _ = post client

        Assert.Equal<string list>(
            [ "/v1/models"; "/v1/messages" ],
            api.Request |> List.map (fun (request: Request) -> request.Path)
        )

        let message = Assert.Single<Request> api.MessageRequest
        Assert.Equal("POST", message.Method)
        Assert.Equal("Bearer hsurr:one", message.Header["authorization"])
        Assert.Equal("""{"model":"claude-opus-5-5"}""", message.Body)
    }

[<Fact>]
let ``delays a slow reply`` () =
    task {
        use api = new Server()
        api.StubMessage [ Slow(TimeSpan.FromSeconds 5.0, "late") ]

        use client =
            new HttpClient(BaseAddress = api.Url, Timeout = TimeSpan.FromMilliseconds 300.0)

        let! _ = Assert.ThrowsAsync<TaskCanceledException>(fun () -> post client)
        ()
    }

[<Fact>]
let ``answers an unregistered path with 404`` () =
    task {
        use api = new Server()
        use client = new HttpClient(BaseAddress = api.Url)
        use! response = client.GetAsync "/elsewhere"
        Assert.Equal(HttpStatusCode.NotFound, response.StatusCode)
    }
