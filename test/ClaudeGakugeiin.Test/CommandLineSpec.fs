module ClaudeGakugeiin.Test.CommandLineSpec

open System
open System.Threading.Tasks
open Anthropic.Models.Beta.Messages
open Anthropic.Models.Models
open Xunit
open ClaudeGakugeiin
open ClaudeGakugeiin.Test.AskHarness

/// `ask`が受け付けるオプション。ヘルプに並ぶ順。
let private askOption: string list =
    [ "--prompt"
      "--prompt-file"
      "--session"
      "--system"
      "--model"
      "--effort"
      "--max-tokens"
      "--timeout"
      "--tools"
      "--tool-max-uses"
      "--github-mcp"
      "--github-mcp-tools" ]

/// `text`の中で`word`が最初に現れる位置。現れなければ検査を落とす。
let private position (text: string) (word: string) : int =
    let index = text.IndexOf(word, StringComparison.Ordinal)
    Assert.True(index >= 0, $"%s{word}が見つかりません:\n%s{text}")
    index

[<Theory>]
[<InlineData("--help")>]
[<InlineData("-h")>]
[<InlineData("help")>]
let ``asking for help prints the subcommands to standard output and succeeds``
    (flag: string)
    : Task =
    task {
        use world = new World()
        let! outcome = run world [ flag ]

        Assert.Equal(0, outcome.ExitCode)
        Assert.Contains("ask", outcome.Output, StringComparison.Ordinal)
        assertUntouched world
    }

[<Fact>]
let ``the help of ask lists every option in the declared order`` () : Task =
    task {
        use world = new World()
        let! outcome = ask world [ "--help" ]

        Assert.Equal(0, outcome.ExitCode)
        let found = askOption |> List.map (position outcome.Output)
        Assert.Equal<int list>(List.sort found, found)
        assertUntouched world
    }

[<Fact>]
let ``the help of ask names every family in the order of the SDK`` () : Task =
    task {
        use world = new World()
        let! outcome = ask world [ "--help" ]

        let found =
            Enum.GetValues<ModelLine>()
            |> List.ofArray
            |> List.map (SdkEnum.name >> position outcome.Output)

        Assert.Equal<int list>(List.sort found, found)
    }

[<Fact>]
let ``the help of ask names every effort the SDK knows`` () : Task =
    task {
        use world = new World()
        let! outcome = ask world [ "--help" ]

        for level in Enum.GetValues<Effort>() do
            Assert.Contains(SdkEnum.name level, outcome.Output, StringComparison.Ordinal)

        Assert.Contains("none", outcome.Output, StringComparison.Ordinal)
    }

/// 使い方の誤りになるコマンドライン引数。空白で区切って書く。
[<Theory>]
[<InlineData("")>]
[<InlineData("bogus")>]
[<InlineData("models")>]
[<InlineData("latest")>]
[<InlineData("--prompt hello")>]
[<InlineData("ask")>]
[<InlineData("ask --unknown value")>]
[<InlineData("ask hello")>]
[<InlineData("ask --prompt")>]
[<InlineData("ask --prompt hello --max-tokens many")>]
[<InlineData("ask --prompt hello --timeout soon")>]
[<InlineData("ask --prompt hello --tool-max-uses few")>]
// 0以下の数は、外へ問い合わせた後でAPIに断られる前に、使い方の誤りにする。
[<InlineData("ask --prompt hello --max-tokens 0")>]
[<InlineData("ask --prompt hello --max-tokens -1")>]
[<InlineData("ask --prompt hello --timeout 0")>]
[<InlineData("ask --prompt hello --timeout -1")>]
[<InlineData("ask --prompt hello --tool-max-uses 0")>]
[<InlineData("ask --prompt hello --tool-max-uses -1")>]
[<InlineData("ask --prompt hello --effort extreme")>]
[<InlineData("ask --prompt hello --github-mcp everything")>]
// 識別子はファイル名に使うので、パスとして働く文字列を外へ触れる前に断る。
[<InlineData("ask --prompt hello --session ../../etc/passwd")>]
[<InlineData("ask --prompt hello --session 0192f0c0d4f17b5e8a3c6f2d1e0b9a87")>]
[<InlineData("ask --prompt hello --session")>]
[<InlineData("ask --prompt hello --prompt again")>]
[<InlineData("ask --prompt hello --model opus --model haiku")>]
let ``a usage error explains itself on standard error without touching the outside``
    (commandLine: string)
    : Task =
    task {
        use world = new World()

        let! outcome =
            run world (List.ofArray (commandLine.Split(' ', StringSplitOptions.RemoveEmptyEntries)))

        Assert.Equal(1, outcome.ExitCode)
        Assert.Equal("", outcome.Output)
        Assert.NotEqual<string>("", outcome.Error.Trim())
        assertUntouched world
    }
