module ClaudeGakugeiin.CommaList

open System

/// カンマ区切りの指定を、前後の空白を落とした空でない項目に分ける。
let split (specifier: string) : string list =
    specifier.Split(',', StringSplitOptions.TrimEntries ||| StringSplitOptions.RemoveEmptyEntries)
    |> List.ofArray
