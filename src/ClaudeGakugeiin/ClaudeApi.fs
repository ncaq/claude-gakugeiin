/// 公式SDKを通したClaude APIとのやり取り。
module ClaudeGakugeiin.ClaudeApi

open System
open System.Net.Http
open System.Net.Http.Headers
open System.Threading
open System.Threading.Tasks
open Anthropic
open Anthropic.Exceptions
open Anthropic.Models.Beta.Messages
open Anthropic.Models.Models
open FSharp.Control

/// リクエストへサロゲートを付ける。
/// 公式SDKが付けた資格情報が残っていても、サロゲートの他には何も送らない。
let private attach (credential: Surrogate.Credential) (request: HttpRequestMessage) : unit =
    request.Headers.Authorization <- null

    match credential.Placement with
    | Surrogate.BearerHeader ->
        request.Headers.Authorization <-
            AuthenticationHeaderValue("Bearer", credential.Surrogate.Reveal())
    | Surrogate.CustomHeader name ->
        request.Headers.Remove name |> ignore<bool>

        request.Headers.TryAddWithoutValidation(name, credential.Surrogate.Reveal())
        |> ignore<bool>

/// リクエストを送る直前に、送り先を確かめてからサロゲートを受け取って付けるハンドラ。
/// サロゲートがいつまで使えるのかは分かっていないので、やり直しを含むリクエストのたびに受け取り直す。
type CredentialHandler(settings: Settings.Settings, authd: HttpClient, secret: Secret.Registry) =
    inherit DelegatingHandler()

    /// `task`式の中からは`base`を呼べないので、メンバーを経由して次のハンドラへ渡す。
    member private _.Forward
        (request: HttpRequestMessage, cancellation: CancellationToken)
        : Task<HttpResponseMessage> =
        base.SendAsync(request, cancellation)

    override this.SendAsync
        (request: HttpRequestMessage, cancellation: CancellationToken)
        : Task<HttpResponseMessage> =
        task {
            // サロゲートを受け取る前に確かめて、許可していない送り先へは何も渡さない。
            let host = request.RequestUri.Host

            if not (Set.contains host settings.AllowedHost) then
                AskFailure.fail (AskFailure.DisallowedHost host)

            let! credential = Authd.fetch authd settings.AuthdTimeout cancellation
            secret.Remember credential.Surrogate
            attach credential request
            return! this.Forward(request, cancellation)
        }

/// Claude APIへ繋ぐHTTPクライアントを作る。
/// 送り先を確かめた後で応答が別の場所を指しても付いて行かないように、リダイレクトには従わない。
/// 打ち切りは公式SDKが決めるので、クライアントの側では時間を限らない。
let transport () : HttpClient =
    new HttpClient(
        new SocketsHttpHandler(AllowAutoRedirect = false),
        Timeout = Timeout.InfiniteTimeSpan
    )

/// 公式SDKのクライアントを作る。
/// 資格情報はハンドラが付けるので、公式SDKには環境変数の資格情報を読ませない。
/// 応答が始まるまでの時間も、ストリームが黙っている時間も、`timeout`で打ち切る。
let connect
    (settings: Settings.Settings)
    (http: HttpClient)
    (credential: CredentialHandler)
    (timeout: TimeSpan)
    : AnthropicClient =
    new AnthropicClient(
        BaseUrl = settings.ApiBaseUrl.AbsoluteUri,
        HttpClient = http,
        Handlers = [ (credential :> DelegatingHandler) ],
        ApiKey = null,
        Timeout = Nullable timeout,
        StreamIdleTimeout = Nullable timeout
    )

/// 公式SDKが伝える失敗を、`ask`の失敗の理由として読む。
/// ハンドラが送出した`ask`の失敗のような、公式SDKのものではない失敗には一致しない。
[<return: Struct>]
let private (|SdkFailure|_|) (timeout: TimeSpan) (failure: exn) : AskFailure.Reason voption =
    match failure with
    | :? AnthropicApiException as error ->
        ValueSome(AskFailure.ApiRejected(Some error.StatusCode, error.Message))
    | :? AnthropicIOException as error -> ValueSome(AskFailure.ConnectionFailed error.Message)
    // ステータスを持たない失敗。ストリームの途中でAPIがエラーを伝えた時などに届く。
    | :? AnthropicException as error -> ValueSome(AskFailure.ApiRejected(None, error.Message))
    | :? OperationCanceledException as error when (error.InnerException :? TimeoutException) ->
        ValueSome(AskFailure.RequestTimedOut timeout)
    | _ -> ValueNone

/// 公式SDKが伝える失敗を、`ask`の失敗へ写す。それ以外の失敗は、そのまま通す。
let private guard (timeout: TimeSpan) (action: unit -> Task<'Value>) : Task<'Value> =
    task {
        try
            return! action ()
        with SdkFailure timeout reason ->
            return AskFailure.fail reason
    }

/// Models APIの一覧を、最後のページまで辿って集める。
let listModel (client: AnthropicClient) (timeout: TimeSpan) : Task<ModelInfo list> =
    guard timeout (fun () ->
        task {
            let! page = client.Models.List()
            return! page.Paginate() |> TaskSeq.toListAsync
        })

/// Messages APIへリクエストを送って、ストリーミングで届く応答を1つのメッセージにまとめる。
let send
    (client: AnthropicClient)
    (timeout: TimeSpan)
    (parameters: MessageCreateParams)
    : Task<BetaMessage> =
    guard timeout (fun () -> client.Beta.Messages.CreateStreaming(parameters).Aggregate())
