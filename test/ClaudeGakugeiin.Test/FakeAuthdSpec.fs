/// 偽のauthdそのものが、意図した通りに振る舞うことを確かめる。
module ClaudeGakugeiin.Test.FakeAuthdSpec

open System
open System.IO
open System.Net
open System.Net.Http
open System.Net.Http.Json
open System.Net.Sockets
open System.Text
open System.Threading
open System.Threading.Tasks
open Singulink.IO
open Xunit
open ClaudeGakugeiin.Test.TestPath

/// Unixドメインソケットへ繋ぐHTTPクライアント。
let private connect (socket: IAbsoluteFilePath) : HttpClient =
    let open' (cancellation: CancellationToken) : Task<Stream> =
        task {
            let connection =
                new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified)

            do! connection.ConnectAsync(UnixDomainSocketEndPoint socket.PathExport, cancellation)
            return new NetworkStream(connection, ownsSocket = true) :> Stream
        }

    let handler = new SocketsHttpHandler()

    handler.ConnectCallback <-
        Func<SocketsHttpConnectionContext, CancellationToken, ValueTask<Stream>>
            (fun _ cancellation -> ValueTask<Stream>(open' cancellation))

    new HttpClient(handler, BaseAddress = Uri "http://authd.local")

let private surrogateEndpoint: string = "/v1/credentials/surrogate"

[<Fact>]
let ``returns the registered reply and records the request`` () =
    task {
        use directory = new TemporaryDirectory()

        use authd =
            new FakeAuthd.Server(directory.File "authd.sock", [ FakeAuthd.bearer "hsurr:one" ])

        use client = connect authd.Socket

        use content =
            new StringContent("""{"name":"custom.anthropic"}""", Encoding.UTF8, "application/json")

        use! response = client.PostAsync(surrogateEndpoint, content)
        let! body = response.Content.ReadAsStringAsync()

        Assert.Equal(HttpStatusCode.OK, response.StatusCode)

        let entry =
            """{"name":"access_token","surrogate":"hsurr:one","placement":"bearer_header"}"""

        Assert.Equal(sprintf """{"credentials":[%s]}""" entry, body)

        let request = Assert.Single<FakeAuthd.Request> authd.Request
        Assert.Equal("POST /v1/credentials/surrogate HTTP/1.1", request.RequestLine)
        Assert.Equal("""{"name":"custom.anthropic"}""", request.Body)
        Assert.StartsWith("application/json", request.Header["content-type"])
    }

[<Fact>]
let ``decodes a chunked request body`` () =
    task {
        use directory = new TemporaryDirectory()

        use authd =
            new FakeAuthd.Server(directory.File "authd.sock", [ FakeAuthd.bearer "hsurr:one" ])

        use client = connect authd.Socket
        // JsonContentは長さを前もって計算しないので、チャンク形式で送られる。
        use content = JsonContent.Create {| name = "custom.anthropic" |}
        use! _ = client.PostAsync(surrogateEndpoint, content)

        let request = Assert.Single<FakeAuthd.Request> authd.Request
        Assert.Equal("chunked", request.Header["transfer-encoding"])
        Assert.Equal("""{"name":"custom.anthropic"}""", request.Body)
    }

[<Fact>]
let ``returns the replies in order and repeats the last one`` () =
    task {
        use directory = new TemporaryDirectory()

        use authd =
            new FakeAuthd.Server(
                directory.File "authd.sock",
                [ FakeAuthd.httpResponse "200 OK" "first"
                  FakeAuthd.httpResponse "503 Service Unavailable" "second" ]
            )

        use client = connect authd.Socket

        let post () : Task<HttpStatusCode * string> =
            task {
                use content = new StringContent("{}", Encoding.UTF8, "application/json")
                use! response = client.PostAsync(surrogateEndpoint, content)
                let! body = response.Content.ReadAsStringAsync()
                return response.StatusCode, body
            }

        let! first = post ()
        let! second = post ()
        let! third = post ()

        Assert.Equal((HttpStatusCode.OK, "first"), first)
        Assert.Equal((HttpStatusCode.ServiceUnavailable, "second"), second)
        Assert.Equal((HttpStatusCode.ServiceUnavailable, "second"), third)
    }

[<Fact(Timeout = 10000)>]
let ``keeps the connection open without replying when told to stay silent`` () =
    task {
        use directory = new TemporaryDirectory()
        use authd = new FakeAuthd.Server(directory.File "authd.sock", [ FakeAuthd.Silence ])
        use client = connect authd.Socket
        client.Timeout <- TimeSpan.FromMilliseconds 300.0
        use content = new StringContent("{}", Encoding.UTF8, "application/json")

        let! _ =
            Assert.ThrowsAsync<TaskCanceledException>(fun () ->
                client.PostAsync(surrogateEndpoint, content))

        Assert.Single<FakeAuthd.Request> authd.Request |> ignore<FakeAuthd.Request>
    }
