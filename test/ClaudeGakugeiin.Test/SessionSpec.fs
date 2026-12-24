/// 保存した会話を続ける`ask`。
module ClaudeGakugeiin.Test.SessionSpec

open System
open System.IO
open System.Threading.Tasks
open Singulink.IO
open Xunit
open ClaudeGakugeiin.Test.AskHarness
open ClaudeGakugeiin.Test.FakeClaudeApi
open ClaudeGakugeiin.Test.JsonContract
open ClaudeGakugeiin.Test.TestPath

/// Web検索の途中で中断した応答。
let private searching: MessageStream.Reply =
    { greeting with
        Block =
            [ MessageStream.thinking "EqQBCgIYAhIMc2lnbmF0dXJlLTE="
              MessageStream.serverToolUse "srvtoolu_01" "web_search" """{"query":"今日の東京の天気"}"""
              MessageStream.webSearchResult "srvtoolu_01" ]
        StopReason = "pause_turn" }

/// 調べた結果を答えた応答。
let private answered: MessageStream.Reply =
    { greeting with
        Block =
            [ MessageStream.thinking "EqQBCgIYAhIMc2lnbmF0dXJlLTI="
              MessageStream.text "東京は晴れです。" ] }

/// 保存した会話のファイル。
let private sessionFile (world: World) (session: string) : IAbsoluteFilePath =
    world.Settings.SessionDirectory + parseRelativeFile $"%s{session}.json"

/// 形は正しいが、まだ保存されていない会話の識別子。
let private unsavedSession () : string = Guid.CreateVersion7().ToString "D"

/// メッセージが、応答のコンテンツブロックをそのまま持つassistantのターンであることを確かめる。
let private assertEcho (reply: MessageStream.Reply) (message: MessageParam) : unit =
    Assert.Equal("assistant", message.Role)
    let actual = contentBlocks message.Content
    Assert.Equal(List.length reply.Block, List.length actual)

    for block, element in List.zip reply.Block actual do
        assertSameJson (parse block.Complete) element

/// メッセージが、`text`を持つuserのターンであることを確かめる。
let private assertUser (text: string) (message: MessageParam) : unit =
    Assert.Equal("user", message.Role)
    Assert.Equal(text, plainText message.Content)

/// `ask`を実行して、成功した結果の識別子を返す。
let private askSession (world: World) (option: string list) : Task<string> =
    task {
        let! outcome = ask world option
        let output = success outcome
        Assert.Equal(None, output.Warning)

        match output.SessionId with
        | Some session -> return session
        | None -> return failwith "会話が保存されていません。"
    }

/// 持ち主だけが読み書きできるディレクトリの権限。
let private ownerOnly: UnixFileMode =
    UnixFileMode.UserRead ||| UnixFileMode.UserWrite ||| UnixFileMode.UserExecute

/// 保存先のディレクトリに何も無いことを確かめる。
let private assertNothingSaved (world: World) : unit =
    Assert.Empty(Directory.EnumerateFileSystemEntries world.Settings.SessionDirectory.PathExport)

// 中断したassistantのターンの直後にuserのターンを足した履歴は、APIが断るおそれがある。
[<Fact>]
let ``a turn given up while still paused is answered but not saved`` () : Task =
    task {
        use world = new World()
        world.Api.StubMessage [ stream searching ]
        let! outcome = ask world [ "--prompt"; "hello" ]

        let output = success outcome
        Assert.Equal("pause_turn", output.StopReason)
        Assert.Equal(None, output.SessionId)
        Assert.True(output.Warning.IsSome, "保存しなかった理由がありません。")
        assertNothingSaved world
    }

// 回答は課金を済ませて受け取ったものなので、保存できなくても捨てない。
[<Fact>]
let ``an answer that cannot be saved is still printed with a warning`` () : Task =
    task {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "ディレクトリの権限で書き込みを止められません。")
        use world = new World()
        let directory = world.Settings.SessionDirectory
        directory.Create()
        // 保存先のディレクトリは用意できるが、その中へは書けないようにする。
        File.SetUnixFileMode(
            directory.PathExport,
            UnixFileMode.UserRead ||| UnixFileMode.UserExecute
        )

        try
            // 権限を無視できる実行者では、保存に失敗する状況を作れない。
            let probe = directory + parseRelativeFile "probe"

            let writable =
                try
                    File.WriteAllText(probe.PathExport, "")
                    File.Delete probe.PathExport
                    true
                with :? UnauthorizedAccessException ->
                    false

            Assert.SkipWhen(writable, "保存先のディレクトリへの書き込みを権限で止められません。")
            let! outcome = ask world [ "--prompt"; "hello" ]

            let output = success outcome
            Assert.Equal("こんにちは", output.Text)
            Assert.Equal(None, output.SessionId)
            Assert.True(output.Warning.IsSome, "保存しなかった理由がありません。")
            assertNothingSaved world
        finally
            // 一時ディレクトリを片付けられるように、権限を戻す。
            File.SetUnixFileMode(directory.PathExport, ownerOnly)
    }

[<Fact>]
let ``every answer is saved as a session that can be continued`` () : Task =
    task {
        use world = new World()
        let! session = askSession world [ "--prompt"; "hello" ]

        Assert.True(fst (Guid.TryParseExact(session, "D")), session)
        Assert.True(File.Exists (sessionFile world session).PathExport)
    }

[<Fact>]
let ``a continued ask sends the earlier conversation before the new prompt`` () : Task =
    task {
        use world = new World()
        let! session = askSession world [ "--prompt"; "hello" ]
        let! _ = askSession world [ "--prompt"; "もう一度"; "--session"; session ]

        let continued = world.Api.MessageBody[1]
        Assert.Equal(3, List.length continued.Messages)
        assertUser "hello" continued.Messages[0]
        assertEcho greeting continued.Messages[1]
        assertUser "もう一度" continued.Messages[2]
    }

// thinkingブロックの署名やサーバーツールの結果を改変すると、APIが断る。
[<Fact>]
let ``the paused rounds and their tool results are kept unchanged in the session`` () : Task =
    task {
        use world = new World()
        world.Api.StubMessage [ stream searching; stream answered; stream greeting ]
        let! session = askSession world [ "--prompt"; "天気は?" ]
        let! _ = askSession world [ "--prompt"; "明日は?"; "--session"; session ]

        let continued = world.Api.MessageBody[2]
        Assert.Equal(4, List.length continued.Messages)
        assertUser "天気は?" continued.Messages[0]
        assertEcho searching continued.Messages[1]
        assertEcho answered continued.Messages[2]
        assertUser "明日は?" continued.Messages[3]
    }

[<Fact>]
let ``a conversation can be continued over several turns`` () : Task =
    task {
        use world = new World()
        let! first = askSession world [ "--prompt"; "one" ]
        let! second = askSession world [ "--prompt"; "two"; "--session"; first ]
        let! _ = askSession world [ "--prompt"; "three"; "--session"; second ]

        let last = world.Api.MessageBody[2]
        Assert.Equal(5, List.length last.Messages)
        assertUser "one" last.Messages[0]
        assertEcho greeting last.Messages[1]
        assertUser "two" last.Messages[2]
        assertEcho greeting last.Messages[3]
        assertUser "three" last.Messages[4]
    }

// 保存した会話を書き換えないので、同じ識別子から何度でも続けられる。
[<Fact>]
let ``a continuation is saved under a new session and leaves the earlier one as it was`` () : Task =
    task {
        use world = new World()
        let! first = askSession world [ "--prompt"; "hello" ]
        let saved = File.ReadAllBytes (sessionFile world first).PathExport
        let! second = askSession world [ "--prompt"; "a"; "--session"; first ]
        let! _ = askSession world [ "--prompt"; "b"; "--session"; first ]

        Assert.NotEqual<string>(first, second)
        Assert.Equal<byte array>(saved, File.ReadAllBytes (sessionFile world first).PathExport)
        let branched = world.Api.MessageBody[2]
        Assert.Equal(3, List.length branched.Messages)
        assertUser "b" branched.Messages[2]
    }

// APIは空のassistantのターンを断る。
[<Fact>]
let ``an answer without any content block is not kept as an empty turn`` () : Task =
    task {
        use world = new World()
        world.Api.StubMessage [ stream { greeting with Block = [] }; stream greeting ]
        let! session = askSession world [ "--prompt"; "hello" ]
        let! _ = askSession world [ "--prompt"; "again"; "--session"; session ]

        let continued = world.Api.MessageBody[1]
        Assert.Equal(2, List.length continued.Messages)
        assertUser "hello" continued.Messages[0]
        assertUser "again" continued.Messages[1]
    }

// 会話には、ツールで調べた非公開の内容が含まれうる。
[<Fact>]
let ``the session can be read only by its owner`` () : Task =
    task {
        if not (OperatingSystem.IsWindows()) then
            use world = new World()
            let! session = askSession world [ "--prompt"; "hello" ]

            Assert.Equal(
                UnixFileMode.UserRead ||| UnixFileMode.UserWrite,
                File.GetUnixFileMode (sessionFile world session).PathExport
            )

            Assert.Equal(ownerOnly, File.GetUnixFileMode world.Settings.SessionDirectory.PathExport)
    }

// 識別子は保存した時刻を含むので、一覧も他のユーザに見せない。
[<Fact>]
let ``an existing session directory open to others is narrowed to its owner`` () : Task =
    task {
        Assert.SkipWhen(OperatingSystem.IsWindows(), "Unixの権限がありません。")
        use world = new World()
        let directory = world.Settings.SessionDirectory
        directory.Create()

        File.SetUnixFileMode(
            directory.PathExport,
            ownerOnly
            ||| UnixFileMode.GroupRead
            ||| UnixFileMode.GroupExecute
            ||| UnixFileMode.OtherRead
            ||| UnixFileMode.OtherExecute
        )

        let! _ = askSession world [ "--prompt"; "hello" ]

        Assert.Equal(ownerOnly, File.GetUnixFileMode directory.PathExport)
    }

[<Fact>]
let ``a failed ask saves no session`` () : Task =
    task {
        use world = new World()
        world.Api.StubMessage [ ErrorStatus(400, errorBody "invalid_request_error" "bad") ]
        let! outcome = ask world [ "--prompt"; "hello" ]

        Assert.Equal("api_error", (failure outcome).Type)
        assertNothingSaved world
    }

// 回答を受け取った後で保存できないと分かることが無いように、APIへ問い合わせる前に保存先を用意する。
[<Fact>]
let ``a session directory that cannot be made fails before touching the outside`` () : Task =
    task {
        use world = new World()
        // 保存先のディレクトリと同じパスに通常のファイルを置いて、ディレクトリを作れなくする。
        File.WriteAllText((world.Directory.File "session").PathExport, "")
        let! outcome = ask world [ "--prompt"; "hello" ]

        Assert.Equal("session_unwritable", (failure outcome).Type)
        assertUntouched world
    }

[<Fact>]
let ``an unknown session fails before touching the outside`` () : Task =
    task {
        use world = new World()
        let session = unsavedSession ()
        let! outcome = ask world [ "--prompt"; "hello"; "--session"; session ]

        let error = failure outcome
        Assert.Equal("session_not_found", error.Type)
        Assert.Contains(session, error.Message, StringComparison.Ordinal)
        assertUntouched world
    }

[<Theory>]
[<InlineData("not json")>]
[<InlineData("null")>]
[<InlineData("{}")>]
[<InlineData("""{"messages":[1]}""")>]
let ``a broken session fails before touching the outside`` (content: string) : Task =
    task {
        use world = new World()
        let session = unsavedSession ()
        world.Settings.SessionDirectory.Create()
        File.WriteAllText((sessionFile world session).PathExport, content)
        let! outcome = ask world [ "--prompt"; "hello"; "--session"; session ]

        Assert.Equal("session_unreadable", (failure outcome).Type)
        assertUntouched world
    }

// 識別子の英字の大小は区別しないので、大文字で渡しても同じ会話を指す。
[<Fact>]
let ``a session written in upper case points at the same conversation`` () : Task =
    task {
        use world = new World()
        let! session = askSession world [ "--prompt"; "hello" ]
        let! _ = askSession world [ "--prompt"; "again"; "--session"; session.ToUpperInvariant() ]

        Assert.Equal(3, List.length world.Api.MessageBody[1].Messages)
    }
