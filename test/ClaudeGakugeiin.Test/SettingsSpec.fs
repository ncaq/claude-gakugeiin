module ClaudeGakugeiin.Test.SettingsSpec

open System
open System.Threading.Tasks
open Singulink.IO
open Xunit
open ClaudeGakugeiin
open ClaudeGakugeiin.Test.AskHarness
open ClaudeGakugeiin.Test.TestPath

/// テストの環境の`HOME`。
let private home: string = "/home/tester"

/// 環境変数が1つも設定されていない環境。
let private empty (_: string) : string option = None

/// 会話の保存先を決めるのに要る`HOME`だけが設定されている環境。
let private bare (requested: string) : string option =
    if requested = "HOME" then Some home else None

/// `HOME`に加えて、`name`の環境変数だけが`value`に設定されている環境。
let private only (name: string) (value: string) (requested: string) : string option =
    if requested = name then Some value else bare requested

[<Fact>]
let ``the defaults point at the production API and the authd of the Muse runtime`` () =
    let settings = Settings.fromEnvironment bare

    Assert.Equal(Uri "https://api.anthropic.com/", settings.ApiBaseUrl)
    Assert.Equal<Set<string>>(Set.singleton "api.anthropic.com", settings.AllowedHost)

    Assert.Equal<IAbsoluteFilePath>(
        FilePath.ParseAbsolute "/run/hatch/auth/authd.sock",
        settings.AuthdSocket
    )

    Assert.Equal(TimeSpan.FromSeconds 5.0, settings.AuthdTimeout)
    Assert.Equal("gh", settings.GithubCli)

[<Fact>]
let ``JARVIS_AUTHD_SOCK overrides the authd socket`` () =
    let settings =
        Settings.fromEnvironment (only "JARVIS_AUTHD_SOCK" "/tmp/elsewhere/authd.sock")

    Assert.Equal<IAbsoluteFilePath>(
        FilePath.ParseAbsolute "/tmp/elsewhere/authd.sock",
        settings.AuthdSocket
    )

[<Fact>]
let ``a relative JARVIS_AUTHD_SOCK is resolved against the current directory`` () =
    let settings = Settings.fromEnvironment (only "JARVIS_AUTHD_SOCK" "../authd.sock")

    Assert.Equal<IAbsoluteFilePath>(
        DirectoryPath.GetCurrent().ParentDirectory + parseRelativeFile "authd.sock",
        settings.AuthdSocket
    )

// 読めない値で例外のまま落ちると、失敗がJSONで報告されずにスタックトレースになる。
[<Theory>]
[<InlineData("/run/hatch/auth/")>]
[<InlineData("..")>]
let ``a JARVIS_AUTHD_SOCK that is not a file path is a setting failure`` (path: string) =
    let failure =
        Assert.Throws<AskFailure.AskFailed>(
            Action(fun () ->
                Settings.fromEnvironment (only "JARVIS_AUTHD_SOCK" path)
                |> ignore<Settings.Settings>)
        )

    Assert.Equal("setting_error", AskFailure.kind failure.reason)
    Assert.Contains("JARVIS_AUTHD_SOCK", AskFailure.describe failure.reason)

/// 読めない`JARVIS_AUTHD_SOCK`を持つ環境から、設定を読む。
let private loadBroken () : Settings.Settings =
    Settings.fromEnvironment (only "JARVIS_AUTHD_SOCK" "/run/hatch/auth/")

[<Theory>]
[<InlineData("--help")>]
[<InlineData("ask --help")>]
let ``help is printed even when the settings cannot be read`` (commandLine: string) : Task =
    task {
        let! outcome = runLoading loadBroken (List.ofArray (commandLine.Split ' '))

        Assert.Equal(0, outcome.ExitCode)
        Assert.Equal("", outcome.Error)
    }

[<Fact>]
let ``settings that cannot be read are reported as a failure of ask`` () : Task =
    task {
        let! outcome = runLoading loadBroken [ "ask"; "--prompt"; "hello" ]

        let error = failure outcome
        Assert.Equal("setting_error", error.Type)
        Assert.Contains("JARVIS_AUTHD_SOCK", error.Message, StringComparison.Ordinal)
        // authdへは問い合わせていないので、サロゲートを受け取れなかったとは報告しない。
        Assert.DoesNotContain("サロゲート", error.Message, StringComparison.Ordinal)
    }

// 公式SDKは`ANTHROPIC_BASE_URL`で送り先を変えられる。
// 環境変数だけでサロゲートを別のホストへ送らせることができないように、送り先は固定する。
[<Fact>]
let ``ANTHROPIC_BASE_URL does not move the API away from the production host`` () =
    let settings =
        Settings.fromEnvironment (only "ANTHROPIC_BASE_URL" "https://example.com/")

    Assert.Equal(Uri "https://api.anthropic.com/", settings.ApiBaseUrl)
    Assert.Equal<Set<string>>(Set.singleton "api.anthropic.com", settings.AllowedHost)

[<Fact>]
let ``the authd socket does not change the other settings`` () =
    let untouched = Settings.fromEnvironment bare

    let overridden =
        Settings.fromEnvironment (only "JARVIS_AUTHD_SOCK" "/tmp/elsewhere/authd.sock")

    Assert.Equal(untouched.ApiBaseUrl, overridden.ApiBaseUrl)
    Assert.Equal<Set<string>>(untouched.AllowedHost, overridden.AllowedHost)
    Assert.Equal(untouched.AuthdTimeout, overridden.AuthdTimeout)
    Assert.Equal(untouched.GithubCli, overridden.GithubCli)
    Assert.Equal<IAbsoluteDirectoryPath>(untouched.SessionDirectory, overridden.SessionDirectory)

[<Fact>]
let ``sessions are saved under the default state directory in HOME`` () =
    let settings = Settings.fromEnvironment bare

    Assert.Equal<IAbsoluteDirectoryPath>(
        DirectoryPath.ParseAbsolute "/home/tester/.local/state/claude-gakugeiin/session",
        settings.SessionDirectory
    )

[<Fact>]
let ``XDG_STATE_HOME moves the session directory`` () =
    let settings = Settings.fromEnvironment (only "XDG_STATE_HOME" "/var/tmp/state")

    Assert.Equal<IAbsoluteDirectoryPath>(
        DirectoryPath.ParseAbsolute "/var/tmp/state/claude-gakugeiin/session",
        settings.SessionDirectory
    )

[<Fact>]
let ``XDG_STATE_HOME alone is enough to decide the session directory`` () =
    let lookup (requested: string) : string option =
        if requested = "XDG_STATE_HOME" then
            Some "/var/tmp/state"
        else
            None

    let settings = Settings.fromEnvironment lookup

    Assert.Equal<IAbsoluteDirectoryPath>(
        DirectoryPath.ParseAbsolute "/var/tmp/state/claude-gakugeiin/session",
        settings.SessionDirectory
    )

// XDG Base Directoryの決まりでは、絶対パスでない値は無視する。
[<Theory>]
[<InlineData("relative/state")>]
[<InlineData("")>]
let ``an XDG_STATE_HOME that is not an absolute path is ignored`` (path: string) =
    let settings = Settings.fromEnvironment (only "XDG_STATE_HOME" path)

    Assert.Equal<IAbsoluteDirectoryPath>(
        DirectoryPath.ParseAbsolute "/home/tester/.local/state/claude-gakugeiin/session",
        settings.SessionDirectory
    )

[<Fact>]
let ``without HOME nor XDG_STATE_HOME the session directory is a setting failure`` () =
    let failure =
        Assert.Throws<AskFailure.AskFailed>(
            Action(fun () -> Settings.fromEnvironment empty |> ignore<Settings.Settings>)
        )

    Assert.Equal("setting_error", AskFailure.kind failure.reason)
    Assert.Contains("HOME", AskFailure.describe failure.reason)
