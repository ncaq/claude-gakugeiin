/// Unixドメインソケットで待ち受ける偽のauthd。
module ClaudeGakugeiin.Test.FakeAuthd

open System
open System.Collections.Concurrent
open System.IO
open System.Net.Sockets
open System.Text
open System.Threading
open System.Threading.Tasks
open Singulink.IO
open ClaudeGakugeiin.Test.JsonContract

/// authdが受け取った1つのリクエスト。
type Request = RawHttp.Request

/// 偽のauthdの返事。
[<Struct>]
type Reply =
    /// 生のHTTP応答をそのまま返して、接続を閉じる。
    | Raw of response: string
    /// 何も返さずに、接続を開いたままにする。
    | Silence

/// ボディを持つHTTP応答を組み立てる。`status`は`200 OK`のような、ステータスの行の後半。
let httpResponse (status: string) (body: string) : Reply =
    [ sprintf "HTTP/1.1 %s" status
      "Content-Type: application/json"
      sprintf "Content-Length: %d" (Encoding.UTF8.GetByteCount body)
      "Connection: close"
      ""
      body ]
    |> String.concat "\r\n"
    |> Raw

/// 資格情報の1件のJSON。`placement`は置き場所を表すJSON。
let credential (name: string) (surrogate: string) (placement: string) : string =
    sprintf """{"name":%s,"surrogate":%s,"placement":%s}""" (quote name) (quote surrogate) placement

/// 資格情報の並びを返す、成功の返事。
let credentials (entry: string list) : Reply =
    httpResponse "200 OK" (sprintf """{"credentials":[%s]}""" (String.concat "," entry))

/// `Authorization: Bearer`で送るサロゲートを1件だけ返す、成功の返事。
let bearer (surrogate: string) : Reply =
    credentials [ credential "access_token" surrogate "\"bearer_header\"" ]

/// 偽のauthd。
/// `reply`の先頭から順に、リクエストへ1つずつ返す。足りなくなったら最後の返事を繰り返す。
/// `use`で受けると、スコープを抜ける時に待ち受けを止める。
type Server(socket: IAbsoluteFilePath, reply: Reply list) =
    let listener =
        new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified)

    let stopping = new CancellationTokenSource()
    let request = ConcurrentQueue<Request>()
    let failure = ConcurrentQueue<exn>()

    let replyTo (index: int) : Reply =
        reply[min index (List.length reply - 1)]

    let serve (connection: Socket) : Task =
        task {
            use connection = connection
            use stream = new NetworkStream(connection)

            try
                match! RawHttp.receive stream with
                | None -> ()
                | Some received ->
                    // 何番目のリクエストなのかは、記録する前の件数で決める。
                    let index = request.Count
                    request.Enqueue received

                    match replyTo index with
                    | Raw response ->
                        do! stream.WriteAsync(Encoding.UTF8.GetBytes(response).AsMemory())
                    | Silence -> do! Task.Delay(Timeout.Infinite, stopping.Token)
            with
            | :? OperationCanceledException -> ()
            | :? IOException as error -> failure.Enqueue error
        }

    do
        listener.Bind(UnixDomainSocketEndPoint socket.PathExport)
        listener.Listen()

    let accepting: Task =
        task {
            try
                while true do
                    let! connection = listener.AcceptAsync stopping.Token
                    // 接続ごとの処理は待たずに、次の接続を受け付ける。
                    serve connection |> ignore<Task>
            with :? OperationCanceledException ->
                ()
        }

    /// 偽のauthdが待ち受けているソケット。
    member _.Socket: IAbsoluteFilePath = socket

    /// 受け取ったリクエスト。届いた順。
    member _.Request: Request list = List.ofSeq request

    /// 接続の途中で起きた入出力の失敗。
    member _.Failure: exn list = List.ofSeq failure

    interface IDisposable with
        member _.Dispose() =
            stopping.Cancel()
            accepting.Wait()
            listener.Dispose()
            stopping.Dispose()
