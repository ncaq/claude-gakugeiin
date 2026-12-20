/// 応答の始まりだけを送って、そのまま黙る偽のClaude API。
/// WireMockはボディを送り終えるまで待たせることしかできないので、TCPで直接待ち受ける。
module ClaudeGakugeiin.Test.StalledClaudeApi

open System
open System.Net
open System.Net.Sockets
open System.Text
open System.Threading
open System.Threading.Tasks

/// ストリーミングの応答の始まり。ボディは、`event`を1つのチャンクとして送ったきり終わらせない。
let private opening (event: string) : byte array =
    [ "HTTP/1.1 200 OK"
      "Content-Type: text/event-stream"
      "Transfer-Encoding: chunked"
      ""
      sprintf "%x" (Encoding.UTF8.GetByteCount event)
      event
      "" ]
    |> String.concat "\r\n"
    |> Encoding.UTF8.GetBytes

/// 偽のClaude API。
/// どのリクエストにも、`event`を送った後は何も送らず、接続を開いたままにする。
/// `use`で受けると、スコープを抜ける時に待ち受けを止める。
type Server(event: string) =
    let listener = new TcpListener(IPAddress.Loopback, 0)
    let stopping = new CancellationTokenSource()

    let serve (connection: TcpClient) : Task =
        task {
            use connection = connection
            use stream = connection.GetStream()

            try
                match! RawHttp.receive stream with
                | None -> ()
                | Some _ ->
                    do! stream.WriteAsync((opening event).AsMemory(), stopping.Token)
                    do! stream.FlushAsync stopping.Token
                    do! Task.Delay(Timeout.Infinite, stopping.Token)
            with :? OperationCanceledException ->
                ()
        }

    do listener.Start()

    let accepting: Task =
        task {
            try
                while true do
                    let! connection = listener.AcceptTcpClientAsync stopping.Token
                    // 接続ごとの処理は待たずに、次の接続を受け付ける。
                    serve connection |> ignore<Task>
            with :? OperationCanceledException ->
                ()
        }

    /// 偽のClaude APIのベースURL。
    member _.Url: Uri =
        let endpoint = listener.LocalEndpoint :?> IPEndPoint
        Uri $"http://%O{endpoint.Address}:%d{endpoint.Port}/"

    interface IDisposable with
        member _.Dispose() =
            stopping.Cancel()
            accepting.Wait()
            listener.Stop()
            stopping.Dispose()
