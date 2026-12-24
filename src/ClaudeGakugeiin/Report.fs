/// `ask`の結果と失敗を、呼び出し側のプログラムが読むJSONとして書き出す。
module ClaudeGakugeiin.Report

open System.IO
open System.Text.Json
open System.Threading.Tasks

/// 全てのラウンドを合計したトークンの使用量。
type UsageOutput =
    { InputTokens: int64
      CacheCreationInputTokens: int64
      CacheReadInputTokens: int64
      OutputTokens: int64 }

/// 全てのラウンドを合計した、サーバーツールの使用回数。
type ServerToolUseOutput =
    { WebSearchRequests: int64
      WebFetchRequests: int64 }

/// 成功した時に標準出力へ出すJSON。
type AskOutput =
    {
        /// このターンまでの会話を保存した識別子。`--session`へ渡すと、この続きから会話できる。
        /// 保存しなかった時は欄ごと省く。
        SessionId: string option
        /// 会話を保存しなかった理由。保存した時は欄ごと省く。
        Warning: string option
        /// 応答が伝えてきた、実際に使われたモデルのID。
        Model: string
        /// 指定したeffort。指定を省いた時は欄ごと省く。
        Effort: string option
        StopReason: string option
        Usage: UsageOutput
        /// 全てのラウンドのtextブロックを、順に繋げたもの。
        Text: string
        ServerToolUse: ServerToolUseOutput
        /// ツールの呼び出しのブロックの数。
        /// サーバーツールは名前ごと、MCPのツールは`mcp:<サーバ名>:<ツール名>`ごとに数える。
        ToolBlocks: Map<string, int>
    }

/// 失敗の内訳。
type ErrorDetail =
    {
        /// 失敗の種類を表す、決まった名前。
        Type: string
        Message: string
        /// APIが返したHTTPステータス。APIが断った失敗でなければ欄ごと省く。
        Status: int option
    }

/// 失敗した時に標準エラー出力へ出すJSON。
type ErrorOutput = { Error: ErrorDetail }

/// 値をJSONにして、末尾に改行を付けて書き出す。
let private write (writer: TextWriter) (value: 'Output) : Task =
    JsonSerializer.Serialize(value, JsonCodec.serializerOptions)
    |> writer.WriteLineAsync

/// 成功した結果を書き出す。
/// モデルが書いた本文に秘密が写っていても出さないように、覚えている秘密を消す。
let writeResult (writer: TextWriter) (secret: Secret.Registry) (output: AskOutput) : Task =
    write
        writer
        { output with
            Text = secret.Redact output.Text
            Warning = Option.map secret.Redact output.Warning }

/// 失敗の理由を書き出す。
/// APIは送ったリクエストの一部をエラーの説明へ写して返すことがあるので、覚えている秘密を消す。
let writeFailure (writer: TextWriter) (secret: Secret.Registry) (reason: AskFailure.Reason) : Task =
    write
        writer
        { Error =
            { Type = AskFailure.kind reason
              Message = secret.Redact(AskFailure.describe reason)
              Status = AskFailure.status reason |> Option.map int } }
