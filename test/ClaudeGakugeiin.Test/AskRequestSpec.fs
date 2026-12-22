/// `ask`の入力が、Messages APIへ送るリクエストへどう写るか。
module ClaudeGakugeiin.Test.AskRequestSpec

open System
open System.IO
open System.Text
open System.Threading.Tasks
open Xunit
open ClaudeGakugeiin.Test.AskHarness
open ClaudeGakugeiin.Test.JsonContract

[<Fact>]
let ``the prompt is sent as the only message of a single user turn`` () : Task =
    task {
        use world = new World()
        let! outcome = ask world [ "--prompt"; "空はなぜ青いのですか?" ]

        success outcome |> ignore<AskOutput>
        let message = Assert.Single<MessageParam> (onlyMessageBody world).Messages
        Assert.Equal("user", message.Role)
        Assert.Equal("空はなぜ青いのですか?", plainText message.Content)
    }

[<Fact>]
let ``the defaults ask for 64000 tokens over a streaming response`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world []

        success outcome |> ignore<AskOutput>
        let body = onlyMessageBody world
        Assert.Equal(64000, body.MaxTokens)
        Assert.Equal(Some true, body.Stream)
    }

[<Fact>]
let ``automatic caching is enabled at the top level`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world []

        success outcome |> ignore<AskOutput>

        Assert.Equal(Some { Type = "ephemeral"; Ttl = None }, (onlyMessageBody world).CacheControl)
    }

[<Fact>]
let ``max-tokens sets the limit of the response`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world [ "--max-tokens"; "1234" ]

        success outcome |> ignore<AskOutput>
        Assert.Equal(1234, (onlyMessageBody world).MaxTokens)
    }

[<Fact>]
let ``no system prompt is sent unless one is given`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world []

        success outcome |> ignore<AskOutput>
        Assert.Equal(None, (onlyMessageBody world).System)
    }

[<Fact>]
let ``the system prompt is sent when given`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world [ "--system"; "簡潔に答えてください。" ]

        success outcome |> ignore<AskOutput>
        let system = (onlyMessageBody world).System |> Option.map plainText
        Assert.Equal(Some "簡潔に答えてください。", system)
    }

[<Fact>]
let ``no effort is sent unless one is given`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world []

        success outcome |> ignore<AskOutput>

        let effort =
            (onlyMessageBody world).OutputConfig
            |> Option.bind (fun (config: OutputConfig) -> config.Effort)

        Assert.Equal(None, effort)
    }

[<Fact>]
let ``effort none sends no effort`` () : Task =
    task {
        use world = new World()
        let! outcome = askHello world [ "--effort"; "none" ]

        success outcome |> ignore<AskOutput>

        let effort =
            (onlyMessageBody world).OutputConfig
            |> Option.bind (fun (config: OutputConfig) -> config.Effort)

        Assert.Equal(None, effort)
    }

[<Theory>]
[<InlineData("low")>]
[<InlineData("medium")>]
[<InlineData("high")>]
[<InlineData("xhigh")>]
[<InlineData("max")>]
let ``the given effort is sent in the output config`` (level: string) : Task =
    task {
        use world = new World()
        let! outcome = askHello world [ "--effort"; level ]

        success outcome |> ignore<AskOutput>

        let effort =
            (onlyMessageBody world).OutputConfig
            |> Option.bind (fun (config: OutputConfig) -> config.Effort)

        Assert.Equal(Some level, effort)
    }

[<Fact>]
let ``the prompt is read from a UTF-8 file`` () : Task =
    task {
        use world = new World()
        let file = world.Directory.File "prompt.md"
        File.WriteAllText(file.PathExport, "ファイルに書いた質問です。\n2行目です。\n", UTF8Encoding false)
        let! outcome = ask world [ "--prompt-file"; file.PathExport ]

        success outcome |> ignore<AskOutput>
        let message = Assert.Single<MessageParam> (onlyMessageBody world).Messages
        // 末尾の改行を落とすかどうかは実装に任せる。
        Assert.Equal("ファイルに書いた質問です。\n2行目です。", (plainText message.Content).TrimEnd())
    }

[<Fact>]
let ``a relative prompt file is resolved against the current directory`` () : Task =
    task {
        use world = new World()
        let file = world.Directory.File "prompt.md"
        File.WriteAllText(file.PathExport, "相対パスで渡した質問です。", UTF8Encoding false)
        // カレントディレクトリから一時ディレクトリへは、`..`で遡る相対パスになる。
        let relative = Path.GetRelativePath(Environment.CurrentDirectory, file.PathExport)
        Assert.False(Path.IsPathRooted relative)
        let! outcome = ask world [ "--prompt-file"; relative ]

        success outcome |> ignore<AskOutput>
        let message = Assert.Single<MessageParam> (onlyMessageBody world).Messages
        Assert.Equal("相対パスで渡した質問です。", plainText message.Content)
    }

[<Theory>]
[<InlineData("")>]
[<InlineData("   ")>]
[<InlineData("\n\t \n")>]
let ``a blank prompt is refused before anything is sent`` (prompt: string) : Task =
    task {
        use world = new World()
        let! outcome = ask world [ "--prompt"; prompt ]

        Assert.Equal("empty_prompt", (failure outcome).Type)
        assertUntouched world
    }

[<Fact>]
let ``a prompt file that holds only whitespace is refused before anything is sent`` () : Task =
    task {
        use world = new World()
        let file = world.Directory.File "prompt.md"
        File.WriteAllText(file.PathExport, "\n  \n", UTF8Encoding false)
        let! outcome = ask world [ "--prompt-file"; file.PathExport ]

        Assert.Equal("empty_prompt", (failure outcome).Type)
        assertUntouched world
    }

[<Fact>]
let ``a prompt file that does not exist fails before anything is sent`` () : Task =
    task {
        use world = new World()
        let file = world.Directory.File "missing.md"
        let! outcome = ask world [ "--prompt-file"; file.PathExport ]

        Assert.Equal(1, outcome.ExitCode)
        Assert.Equal("", outcome.Output)
        Assert.NotEqual<string>("", outcome.Error.Trim())
        assertUntouched world
    }

// 壊れたバイト列を置き換え文字にして送ると、質問が黙って変わってしまう。
[<Fact>]
let ``a prompt file that is not valid UTF-8 fails before anything is sent`` () : Task =
    task {
        use world = new World()
        let file = world.Directory.File "prompt.md"
        File.WriteAllBytes(file.PathExport, [| 0x68uy; 0x69uy; 0xFFuy; 0xFEuy; 0x21uy |])
        let! outcome = ask world [ "--prompt-file"; file.PathExport ]

        Assert.Equal(1, outcome.ExitCode)
        Assert.Equal("", outcome.Output)
        Assert.NotEqual<string>("", outcome.Error.Trim())
        assertUntouched world
    }
