/// GitHub CLIのログインから、GitHubのトークンを取り出す。
module ClaudeGakugeiin.GithubCli

open System
open System.ComponentModel
open System.Diagnostics
open System.Threading
open System.Threading.Tasks

/// GitHub CLIの応答を待つ時間。
/// 手元のログインの情報を読むだけなので、すぐに返らなければ止まっていると見なす。
let private timeout: TimeSpan = TimeSpan.FromSeconds 30.0

/// トークンを取り出せなかったことを、理由を添えて送出する。
/// GitHub CLIは失敗した時に資格情報を含む文章を出すことがあるので、
/// 標準出力も標準エラー出力も、理由には入れない。
let private unavailable (detail: string) : 'Value =
    raise (AskFailure.AskFailed(AskFailure.GithubTokenUnavailable detail))

/// `<command> auth token`を実行して、GitHubのトークンを取り出す。
let fetchToken (command: string) (cancellation: CancellationToken) : Task<Secret.Text> =
    task {
        let start =
            ProcessStartInfo(
                command,
                [ "auth"; "token" ],
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                UseShellExecute = false
            )

        use running =
            try
                Process.Start start
            with :? Win32Exception as error ->
                unavailable $"%s{command}を実行できません: %s{error.Message}"

        use limit = CancellationTokenSource.CreateLinkedTokenSource cancellation
        limit.CancelAfter timeout

        try
            // 片方の出力だけを読んでいると、もう片方のパイプが詰まって終わらなくなる。
            let output = running.StandardOutput.ReadToEndAsync limit.Token
            let error = running.StandardError.ReadToEndAsync limit.Token
            do! running.WaitForExitAsync limit.Token
            let! output = output
            // 標準エラー出力は、パイプを詰まらせないために読むだけで、中身は使わない。
            let! _ = error

            let token = output.Trim()

            if running.ExitCode <> 0 then
                return unavailable $"%s{command} auth tokenが終了コード%d{running.ExitCode}で失敗しました。"
            elif String.IsNullOrEmpty token then
                return unavailable $"%s{command} auth tokenがトークンを出しませんでした。"
            else
                return Secret.Text token
        with :? OperationCanceledException when not cancellation.IsCancellationRequested ->
            running.Kill(entireProcessTree = true)
            return unavailable $"%s{command} auth tokenが%g{timeout.TotalSeconds}秒以内に終わりませんでした。"
    }
