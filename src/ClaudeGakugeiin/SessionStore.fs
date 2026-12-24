/// 続けられる会話を、ファイルとして読み書きする。
module ClaudeGakugeiin.SessionStore

open System
open System.IO
open System.Text.Json
open System.Threading.Tasks
open Anthropic.Models.Beta.Messages
open Singulink.IO

/// 会話のファイルの中身。
type Stored =
    {
        /// Messages APIへ送ったメッセージと、最後の応答のassistantのターン。
        /// thinkingブロックの署名やツールのブロックを改変するとAPIが断るので、公式SDKの型に読み直さずにJSONのまま持つ。
        Messages: JsonElement list
    }

/// 会話のファイルとディレクトリは、ツールで調べた非公開の内容を含みうるので、持ち主だけが読めるようにする。
let private directoryMode: UnixFileMode =
    UnixFileMode.UserRead ||| UnixFileMode.UserWrite ||| UnixFileMode.UserExecute

/// 会話のファイルの権限。
let private fileMode: UnixFileMode =
    UnixFileMode.UserRead ||| UnixFileMode.UserWrite

/// 会話のファイルのパス。
let private sessionFile
    (directory: IAbsoluteDirectoryPath)
    (session: Session.Id)
    : IAbsoluteFilePath =
    directory + FilePath.ParseRelative $"%s{Session.format session}.json"

/// 会話を保存できなかったことを、理由を添えて送出する。
let private unwritable (detail: string) : 'Value =
    AskFailure.fail (AskFailure.SessionUnwritable detail)

/// 会話を保存するディレクトリを用意する。
/// 回答を受け取ってから保存できないと分かることが無いように、APIへ問い合わせる前に呼ぶ。
let prepare (directory: IAbsoluteDirectoryPath) : unit =
    try
        if OperatingSystem.IsWindows() then
            Directory.CreateDirectory directory.PathExport |> ignore<DirectoryInfo>
        else
            Directory.CreateDirectory(directory.PathExport, directoryMode)
            |> ignore<DirectoryInfo>
    with (:? IOException | :? UnauthorizedAccessException) as error ->
        unwritable $"%s{directory.PathDisplay}を作れません: %s{error.Message}"

/// 保存した会話のメッセージを読む。
let load (directory: IAbsoluteDirectoryPath) (session: Session.Id) : Task<BetaMessageParam list> =
    let unreadable (detail: string) : 'Value =
        AskFailure.fail (AskFailure.SessionUnreadable(session, detail))

    task {
        let path = sessionFile directory session

        let! stored =
            task {
                try
                    use stream = File.OpenRead path.PathExport

                    return!
                        JsonSerializer.DeserializeAsync<Stored>(stream, JsonCodec.compactOptions)
                with
                | :? FileNotFoundException
                | :? DirectoryNotFoundException ->
                    return AskFailure.fail (AskFailure.SessionNotFound session)
                | :? JsonException as error -> return unreadable $"JSONとして読めません: %s{error.Message}"
                | (:? IOException | :? UnauthorizedAccessException) as error ->
                    return unreadable error.Message
            }

        // JSONの`null`は、例外にならずに`null`として読まれる。
        if isNull (box stored) then
            return unreadable "会話の内容がありません。"
        elif
            stored.Messages
            |> List.exists (fun (message: JsonElement) -> message.ValueKind <> JsonValueKind.Object)
        then
            return unreadable "メッセージがJSONのオブジェクトではありません。"
        else
            return stored.Messages |> List.map BetaMessageParam
    }

/// 会話を新しい識別子で保存して、その識別子を返す。
/// 書きかけのファイルを続きの会話から読まないように、別の名前で書き終えてから名前を変える。
let save (directory: IAbsoluteDirectoryPath) (messages: BetaMessageParam list) : Task<Session.Id> =
    task {
        let session = Session.create ()
        let target = sessionFile directory session

        let temporary =
            directory + FilePath.ParseRelative $"%s{Session.format session}.json.tmp"

        let stored =
            { Messages = messages |> List.map (fun (message: BetaMessageParam) -> message.Json) }

        let options =
            FileStreamOptions(
                Mode = FileMode.CreateNew,
                Access = FileAccess.Write,
                Share = FileShare.None
            )

        if not (OperatingSystem.IsWindows()) then
            options.UnixCreateMode <- Nullable fileMode

        try
            do!
                task {
                    use stream = new FileStream(temporary.PathExport, options)
                    do! JsonSerializer.SerializeAsync(stream, stored, JsonCodec.compactOptions)
                }

            File.Move(temporary.PathExport, target.PathExport)
        with (:? IOException | :? UnauthorizedAccessException) as error ->
            File.Delete temporary.PathExport
            unwritable $"%s{target.PathDisplay}へ書けません: %s{error.Message}"

        return session
    }
