/// Unixドメインソケットで待ち受ける偽のauthd。
module ClaudeGakugeiin.Test.FakeAuthd

open System
open System.Collections.Concurrent
open System.Globalization
open System.IO
open System.Net.Sockets
open System.Text
open System.Threading
open System.Threading.Tasks
open Singulink.IO
open ClaudeGakugeiin.Test.JsonContract

/// authdが受け取った1つのリクエスト。
type Request =
    {
        /// `POST /v1/credentials/surrogate HTTP/1.1`のような、最初の行。
        RequestLine: string
        /// ヘッダ。名前は小文字に揃える。
        Header: Map<string, string>
        /// 転送の符号化を解いた後のボディ。
        Body: string
    }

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

let private headerEnd: byte array = "\r\n\r\n"B

/// `haystack`の`from`以降で、`needle`が最初に現れる位置。
let private indexOf (haystack: byte array) (needle: byte array) (from: int) : int option =
    let last = haystack.Length - needle.Length

    seq { from..last }
    |> Seq.tryFind (fun (start: int) ->
        needle
        |> Array.indexed
        |> Array.forall (fun (offset: int, value: byte) -> haystack[start + offset] = value))

/// チャンク形式のボディを解く。最後のチャンクまで届いていなければ`None`。
let private tryDecodeChunked (body: byte array) : byte array option =
    let rec decode (position: int) (decoded: byte list list) : byte array option =
        match indexOf body "\r\n"B position with
        | None -> None
        | Some lineEnd ->
            let sizeLine = Encoding.ASCII.GetString(body, position, lineEnd - position)
            // チャンクの大きさの後ろに`;`で続く拡張は読み飛ばす。
            let sizeText = (sizeLine.Split ';' |> Array.head).Trim()

            let size =
                Int32.Parse(sizeText, NumberStyles.HexNumber, CultureInfo.InvariantCulture)

            let dataStart = lineEnd + 2

            if size = 0 then
                Some(decoded |> List.rev |> List.concat |> Array.ofList)
            elif body.Length < dataStart + size + 2 then
                None
            else
                let chunk = List.ofArray body[dataStart .. dataStart + size - 1]
                decode (dataStart + size + 2) (chunk :: decoded)

    decode 0 []

/// 受け取ったバイト列をリクエストとして読む。まだ全体が届いていなければ`None`。
let private tryParse (received: byte array) : Request option =
    match indexOf received headerEnd 0 with
    | None -> None
    | Some headEnd ->
        let headLine =
            Encoding.Latin1.GetString(received, 0, headEnd).Split("\r\n") |> List.ofArray

        let header =
            headLine
            |> List.skip 1
            |> List.map (fun (line: string) ->
                let separator = line.IndexOf(':', StringComparison.Ordinal)

                line.Substring(0, separator).Trim().ToLowerInvariant(),
                line.Substring(separator + 1).Trim())
            |> Map.ofList

        let rest = received[headEnd + headerEnd.Length ..]

        let chunked =
            Map.tryFind "transfer-encoding" header
            |> Option.exists (fun (encoding: string) ->
                encoding.Contains("chunked", StringComparison.OrdinalIgnoreCase))

        let body =
            match chunked, Map.tryFind "content-length" header with
            | true, _ -> tryDecodeChunked rest
            | _, Some length ->
                let length = Int32.Parse(length, CultureInfo.InvariantCulture)

                if rest.Length < length then
                    None
                else
                    Some rest[.. length - 1]
            | _, None -> Some [||]

        body
        |> Option.map (fun (body: byte array) ->
            { RequestLine = List.head headLine
              Header = header
              Body = Encoding.UTF8.GetString body })

/// 接続からリクエストを1つ読む。相手が途中で閉じたら`None`。
let private receive (stream: Stream) : Task<Request option> =
    let buffer = Array.zeroCreate<byte> 4096

    // 状態は、それまでに届いたバイト列。全体が届くか、相手が閉じるまで読み足す。
    // リクエストは小さく、数回の読み取りで届くので、再帰は深くならない。
    let rec readMore (received: byte array) : Task<Request option> =
        task {
            let! count = stream.ReadAsync(buffer.AsMemory())

            if count = 0 then
                return None
            else
                let received = Array.append received buffer[.. count - 1]

                match tryParse received with
                | Some request -> return Some request
                | None -> return! readMore received
        }

    readMore [||]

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
                match! receive stream with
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
