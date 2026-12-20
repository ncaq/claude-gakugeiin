/// 偽のGitHub CLIそのものが、意図した通りに振る舞うことを確かめる。
module ClaudeGakugeiin.Test.FakeGithubCliSpec

open System.Diagnostics
open System.Threading.Tasks
open Singulink.IO
open Xunit
open ClaudeGakugeiin.Test.TestPath

/// コマンドを実行した結果。
type private Execution =
    { ExitCode: int
      Output: string
      Error: string }

/// 偽のGitHub CLIを`auth token`の引数で実行する。
let private execute (cli: IAbsoluteFilePath) : Task<Execution> =
    task {
        let start =
            ProcessStartInfo(
                cli.PathExport,
                [ "auth"; "token" ],
                RedirectStandardOutput = true,
                RedirectStandardError = true
            )

        use running = Process.Start start
        let! output = running.StandardOutput.ReadToEndAsync()
        let! error = running.StandardError.ReadToEndAsync()
        do! running.WaitForExitAsync()

        return
            { ExitCode = running.ExitCode
              Output = output
              Error = error }
    }

[<Fact>]
let ``prints the token and records the arguments`` () : Task =
    task {
        use directory = new TemporaryDirectory()
        let cli = FakeGithubCli.install directory (FakeGithubCli.PrintToken "gho_one")
        Assert.Equal(None, FakeGithubCli.receivedArgument cli)

        let! execution = execute cli

        Assert.Equal(0, execution.ExitCode)
        Assert.Equal("gho_one\n", execution.Output)
        Assert.Equal(Some "auth token", FakeGithubCli.receivedArgument cli)
    }

[<Fact>]
let ``fails with the exit code and the message on both streams`` () : Task =
    task {
        use directory = new TemporaryDirectory()
        let cli = FakeGithubCli.install directory (FakeGithubCli.Fail(4, "not logged in"))

        let! execution = execute cli

        Assert.Equal(4, execution.ExitCode)
        Assert.Equal("not logged in\n", execution.Output)
        Assert.Equal("not logged in\n", execution.Error)
    }

[<Fact>]
let ``succeeds without printing anything`` () : Task =
    task {
        use directory = new TemporaryDirectory()
        let cli = FakeGithubCli.install directory FakeGithubCli.PrintNothing

        let! execution = execute cli

        Assert.Equal(0, execution.ExitCode)
        Assert.Equal("", execution.Output)
    }

[<Fact>]
let ``is absent when not installed`` () =
    use directory = new TemporaryDirectory()
    let cli = FakeGithubCli.install directory FakeGithubCli.NotInstalled

    Assert.False cli.Exists
