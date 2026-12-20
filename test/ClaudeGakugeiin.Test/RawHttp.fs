/// 接続から生のHTTPリクエストを読む。偽のサーバが、受け取ったものを検査できるようにする。
module ClaudeGakugeiin.Test.RawHttp

open System
open System.Globalization
open System.IO
open System.Text
open System.Threading.Tasks

/// 受け取った1つのリクエスト。
type Request =
    {
        /// `POST /v1/credentials/surrogate HTTP/1.1`のような、最初の行。
        RequestLine: string
        /// ヘッダ。名前は小文字に揃える。
        Header: Map<string, string>
        /// 転送の符号化を解いた後のボディ。
        Body: string
    }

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
let receive (stream: Stream) : Task<Request option> =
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
