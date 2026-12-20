/// WireMockで立てる偽のClaude API。
module ClaudeGakugeiin.Test.FakeClaudeApi

open System
open System.Collections.Generic
open WireMock.Logging
open WireMock.RequestBuilders
open WireMock.ResponseBuilders
open WireMock.Server
open WireMock.Types
open ClaudeGakugeiin.Test.JsonContract

/// Models APIの一覧に載せる1件。
type Model =
    {
        Id: string
        /// どのファミリーにも属さないモデルでは`None`。
        Line: string option
        Lifecycle: string
        /// RFC 3339の形の、リリースの日時。
        CreatedAt: string
    }

/// ファミリーに属するモデル。
let model (id: string) (line: string) (lifecycle: string) (createdAt: string) : Model =
    { Id = id
      Line = Some line
      Lifecycle = lifecycle
      CreatedAt = createdAt }

/// Messages APIの1回の返事。
type MessageReply =
    /// イベントの並びをストリーミングで返す。
    | Stream of event: string
    /// `delay`だけ待たせてから、イベントの並びをストリーミングで返す。
    | Slow of delay: TimeSpan * event: string
    /// エラーのステータスとボディを返す。
    | ErrorStatus of status: int * body: string
    /// `location`へのリダイレクトを返す。
    | Redirect of location: string

/// 最後まで届く応答を、ストリーミングで返す返事。
let stream (reply: MessageStream.Reply) : MessageReply = Stream(MessageStream.render reply)

/// APIのエラーのボディ。
let errorBody (errorType: string) (message: string) : string =
    sprintf
        """{"type":"error","error":{"type":%s,"message":%s},"request_id":"req_test"}"""
        (quote errorType)
        (quote message)

/// 偽のClaude APIが受け取った1つのリクエスト。
type Request =
    {
        Method: string
        Path: string
        /// ヘッダ。名前は小文字に揃える。
        Header: Map<string, string>
        Body: string
    }

let private modelPath: string = "/v1/models"
let private messagePath: string = "/v1/messages"

/// Models APIの一覧に載る、1件のJSON。
let modelJson (model: Model) : string =
    let line = model.Line |> Option.map quote |> Option.defaultValue "null"

    [ sprintf """{"type":"model","id":%s,"display_name":%s,""" (quote model.Id) (quote model.Id)
      sprintf """"created_at":%s,"deprecated_at":null,"retires_at":null,""" (quote model.CreatedAt)
      sprintf """"lifecycle":%s,"line":%s,""" (quote model.Lifecycle) line
      """"max_input_tokens":1000000,"max_tokens":128000,"capabilities":null}""" ]
    |> String.concat ""

let private pageJson (page: Model list) (hasMore: bool) : string =
    let id (pick: Model list -> Model option) : string =
        pick page
        |> Option.map (fun (model: Model) -> quote model.Id)
        |> Option.defaultValue "null"

    sprintf
        """{"data":[%s],"first_id":%s,"last_id":%s,"has_more":%s}"""
        (page |> List.map modelJson |> String.concat ",")
        (id List.tryHead)
        (id List.tryLast)
        (if hasMore then "true" else "false")

let private response (status: int) (contentType: string) (body: string) : IResponseBuilder =
    Response.Create().WithStatusCode(status).WithHeader("Content-Type", contentType).WithBody(body)

let private jsonResponse (status: int) (body: string) : IResponseBuilder =
    response status "application/json" body

let private streamResponse (event: string) : IResponseBuilder =
    response 200 "text/event-stream" event

let private messageResponse (reply: MessageReply) : IResponseBuilder =
    match reply with
    | Stream event -> streamResponse event
    | Slow(delay, event) -> (streamResponse event).WithDelay delay
    | ErrorStatus(status, body) -> jsonResponse status body
    | Redirect location -> Response.Create().WithStatusCode(302).WithHeader("Location", location)

let private toRequest (entry: ILogEntry) : Request =
    let message = entry.RequestMessage

    let header =
        match message.Headers with
        | null -> Map.empty
        | headers ->
            headers
            |> Seq.map (fun (pair: KeyValuePair<string, WireMockList<string>>) ->
                pair.Key.ToLowerInvariant(), String.concat "," pair.Value)
            |> Map.ofSeq

    { Method = message.Method
      Path = message.Path
      Header = header
      Body =
        match message.Body with
        | null -> ""
        | body -> body }

/// 偽のClaude API。
/// 何も登録していない経路へのリクエストには、WireMockが404を返す。
/// `use`で受けると、スコープを抜ける時にサーバを止める。
type Server() =
    let server = WireMockServer.Start()
    let modelMapping = ResizeArray<Guid>()
    let messageMapping = ResizeArray<Guid>()

    /// 前に登録した対応を消す。登録し直すと、前の登録を置き換えることになる。
    let clear (registered: ResizeArray<Guid>) : unit =
        for guid in registered do
            server.DeleteMapping guid |> ignore<bool>

        registered.Clear()

    /// これから登録する対応のIDを作って、後で消せるように覚えておく。
    let remember (registered: ResizeArray<Guid>) : Guid =
        let guid = Guid.NewGuid()
        registered.Add guid
        guid

    /// 偽のClaude APIのベースURL。
    member _.Url: Uri = Uri server.Url

    /// Models APIの一覧を、ページの並びとして登録する。
    /// 2ページ目からは、前のページの最後のIDを`after_id`に持つリクエストへ返す。
    /// `limit`と`lifecycle[]`の絞り込みは再現しないので、どのリクエストにも同じ内容を返す。
    member _.StubModel(page: Model list list) : unit =
        clear modelMapping
        let lastIndex = List.length page - 1

        page
        |> List.iteri (fun (index: int) (current: Model list) ->
            let request = Request.Create().WithPath(modelPath).UsingGet()

            let request =
                if index = 0 then
                    request
                else
                    request.WithParam("after_id", (List.last page[index - 1]).Id)

            server
                .Given(request)
                .WithGuid(remember modelMapping)
                // `after_id`を持つリクエストが、1ページ目の登録へ先に一致しないようにする。
                .AtPriority(if index = 0 then 2 else 1)
                .RespondWith(jsonResponse 200 (pageJson current (index < lastIndex))))

    /// Models APIの一覧が、エラーを返すように登録する。
    member _.StubModelError(status: int, body: string) : unit =
        clear modelMapping

        server
            .Given(Request.Create().WithPath(modelPath).UsingGet())
            .WithGuid(remember modelMapping)
            .RespondWith(jsonResponse status body)

    /// Messages APIの返事を登録する。
    /// `reply`の先頭から順に、リクエストへ1つずつ返す。足りなくなったら最後の返事を繰り返す。
    member _.StubMessage(reply: MessageReply list) : unit =
        clear messageMapping
        let scenario = "message"
        let lastIndex = List.length reply - 1

        reply
        |> List.iteri (fun (index: int) (current: MessageReply) ->
            let given =
                server
                    .Given(Request.Create().WithPath(messagePath).UsingPost())
                    .WithGuid(remember messageMapping)
                    .InScenario(scenario)

            let given =
                if index = 0 then
                    given
                else
                    given.WhenStateIs(string<int> index)

            // 状態を移す先を持たない登録に一致すると、状態が最初へ戻る。
            // 最後の返事を繰り返すために、最後の登録は自分の状態へ移す。
            let next = min (index + 1) lastIndex

            let given =
                if next = 0 then
                    given
                else
                    given.WillSetStateTo(string<int> next)

            given.RespondWith(messageResponse current))

    /// 受け取った全てのリクエスト。届いた順。
    member _.Request: Request list =
        server.LogEntries
        |> Seq.sortBy (fun (entry: ILogEntry) -> entry.RequestMessage.DateTime)
        |> Seq.map toRequest
        |> List.ofSeq

    /// Models APIが受け取ったリクエスト。
    member this.ModelRequest: Request list =
        this.Request |> List.filter (fun (request: Request) -> request.Path = modelPath)

    /// Messages APIが受け取ったリクエスト。
    member this.MessageRequest: Request list =
        this.Request
        |> List.filter (fun (request: Request) -> request.Path = messagePath)

    /// Messages APIが受け取ったリクエストのボディ。
    member this.MessageBody: MessageBody list =
        this.MessageRequest
        |> List.map (fun (request: Request) -> read<MessageBody> request.Body)

    interface IDisposable with
        member _.Dispose() =
            server.Stop()
            server.Dispose()
