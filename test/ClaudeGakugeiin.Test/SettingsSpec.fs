module ClaudeGakugeiin.Test.SettingsSpec

open System
open Singulink.IO
open Xunit
open ClaudeGakugeiin
open ClaudeGakugeiin.Test.TestPath

/// 環境変数が1つも設定されていない環境。
let private bare (_: string) : string option = None

/// `name`の環境変数だけが`value`に設定されている環境。
let private only (name: string) (value: string) (requested: string) : string option =
    if requested = name then Some value else None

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
