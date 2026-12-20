module ClaudeGakugeiin.JsonCodec

open System.Text.Encodings.Web
open System.Text.Json
open System.Text.Json.Serialization

/// 読み書きの全ての箇所に共通の設定。
/// キーはスネークケースにして、`None`の欄は書かず、欄が無いことも`null`も`None`として読む。
let private create (indented: bool) : JsonSerializerOptions =
    let options =
        JsonSerializerOptions(
            WriteIndented = indented,
            PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
            // 日本語をエスケープせずにそのまま書く。HTMLへ埋め込むJSONには使わない。
            Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping
        )

    JsonFSharpOptions
        .Default()
        .WithSkippableOptionFields(SkippableOptionFields.Always, deserializeNullAsNone = true)
        .AddToJsonSerializerOptions
        options

    options

/// 人が読む出力のための設定。字下げして書く。
let serializerOptions: JsonSerializerOptions = create true

/// 他のプログラムへ送るボディのための設定。1行に詰めて書く。
let compactOptions: JsonSerializerOptions = create false
