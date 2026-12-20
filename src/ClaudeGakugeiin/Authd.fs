/// Museのランタイムのauthdから、サロゲートを受け取る。
module ClaudeGakugeiin.Authd

open System
open System.IO
open System.Net
open System.Net.Http
open System.Net.Sockets
open System.Runtime.ExceptionServices
open System.Text
open System.Text.Json
open System.Threading
open System.Threading.Tasks
open Singulink.IO

/// サロゲートを求める先。
/// Unixドメインソケットへ繋ぐので、ホストの名前は接続先を決めない。
let private endpoint: Uri = Uri "http://authd.local/v1/credentials/surrogate"

/// authdのUnixドメインソケットへ繋ぐHTTPクライアントを作る。
/// 打ち切りは呼び出しごとに決めるので、クライアントの側では時間を限らない。
let connect (socket: IAbsoluteFilePath) : HttpClient =
    let openSocket (cancellation: CancellationToken) : Task<Stream> =
        task {
            let connection =
                new Socket(AddressFamily.Unix, SocketType.Stream, ProtocolType.Unspecified)

            try
                do!
                    connection.ConnectAsync(
                        UnixDomainSocketEndPoint socket.PathExport,
                        cancellation
                    )
            with error ->
                connection.Dispose()
                // `task`式の`with`の中では`reraise ()`を書けないので、元の失敗の場所を保って投げ直す。
                ExceptionDispatchInfo.Capture(error).Throw()

            return new NetworkStream(connection, ownsSocket = true) :> Stream
        }

    let handler = new SocketsHttpHandler()

    handler.ConnectCallback <-
        Func<SocketsHttpConnectionContext, CancellationToken, ValueTask<Stream>>
            (fun _ cancellation -> ValueTask<Stream>(openSocket cancellation))

    new HttpClient(handler, Timeout = Timeout.InfiniteTimeSpan)

/// 資格情報として使えなかった理由の説明。
let private describeRefusal (refusal: Surrogate.Refusal) : string =
    match refusal with
    | Surrogate.Unreadable -> "応答を資格情報として読めません。"
    | Surrogate.MissingEntry -> "応答にaccess_tokenの資格情報がありません。"
    | Surrogate.NotSurrogate -> "応答の値がサロゲートの形ではありません。"
    | Surrogate.UnsupportedPlacement -> "サロゲートの置き場所が、ヘッダとして付けられるものではありません。"

/// サロゲートを受け取れなかったことを、理由を添えて送出する。
/// 応答の中身や、中身を写しうる例外の説明は秘密かもしれないので、理由には入れない。
let private refuse (detail: string) : 'Value =
    raise (AskFailure.AskFailed(AskFailure.CredentialUnavailable detail))

/// authdへサロゲートを求めて、リクエストへ付ける資格情報を受け取る。
/// やり取りの全体を`timeout`で打ち切る。
let fetch
    (client: HttpClient)
    (timeout: TimeSpan)
    (cancellation: CancellationToken)
    : Task<Surrogate.Credential> =
    task {
        use limit = CancellationTokenSource.CreateLinkedTokenSource cancellation
        limit.CancelAfter timeout

        // authdがチャンク形式のボディを読めるのかは分かっていない。
        // 文字列から作ったボディは、長さを前もって伝える形で送られる。
        let body: Surrogate.Request = { Name = Surrogate.credentialName }

        use content =
            new StringContent(
                JsonSerializer.Serialize(body, JsonCodec.compactOptions),
                Encoding.UTF8,
                "application/json"
            )

        try
            use! response = client.PostAsync(endpoint, content, limit.Token)
            let! reply = response.Content.ReadAsStringAsync limit.Token

            if response.StatusCode <> HttpStatusCode.OK then
                return refuse $"authdがHTTP %d{int response.StatusCode}を返しました。"
            else
                match Surrogate.tryRead reply with
                | Ok credential -> return credential
                | Error refusal -> return refuse (describeRefusal refusal)
        with
        | :? OperationCanceledException when not cancellation.IsCancellationRequested ->
            return refuse $"authdが%g{timeout.TotalSeconds}秒以内に応えませんでした。"
        // 例外の説明は応答の一部を写すことがあるので、失敗の分類だけを伝える。
        | :? HttpRequestException as error ->
            return refuse $"authdとのやり取りに失敗しました: %A{error.HttpRequestError}"
        | :? IOException as error ->
            return refuse $"authdの応答を最後まで読めませんでした: %s{error.GetType().Name}"
    }
