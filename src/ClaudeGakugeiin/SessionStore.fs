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
        /// 最初のリクエストのメッセージと、各ラウンドの応答のassistantのターン。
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
            // 作成時の権限は新しく作ったディレクトリにしか付かないので、既にあったディレクトリも狭める。
            // 持ち主の外へ開いた権限だけを外し、持ち主の権限は利用者が付けたまま残す。
            let current = File.GetUnixFileMode directory.PathExport
            let narrowed = current &&& directoryMode

            if narrowed <> current then
                File.SetUnixFileMode(directory.PathExport, narrowed)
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

/// 書きかけの一時ファイルを消す。
/// 保存の失敗を報告する途中で呼ぶので、消せなくても元の失敗を隠さないように、消せない理由は捨てる。
/// 残った一時ファイルは、会話のファイルとは名前が違うので続きの会話からは読まれない。
let private discard (temporary: IAbsoluteFilePath) : unit =
    try
        File.Delete temporary.PathExport
    with
    | :? IOException
    | :? UnauthorizedAccessException -> ()

/// 会話を新しい識別子で保存する。
/// 書きかけのファイルを続きの会話から読まないように、別の名前で書き終えてから名前を変える。
/// 回答を受け取った後に呼ぶので、保存できなくても失敗にはせず、保存しなかった理由を返す。
let save
    (directory: IAbsoluteDirectoryPath)
    (messages: BetaMessageParam list)
    : Task<Session.Saving> =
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
            return Session.Saved session
        with (:? IOException | :? UnauthorizedAccessException) as error ->
            discard temporary

            return
                Session.NotSaved
                    $"会話を保存できないので、この会話は続けられません: %s{target.PathDisplay}: %s{error.Message}"
    }
