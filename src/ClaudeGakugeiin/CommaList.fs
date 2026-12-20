module ClaudeGakugeiin.CommaList

open System

/// カンマ区切りの指定を、前後の空白を落とした空でない項目に分ける。
let split (specifier: string) : string list =
    specifier.Split(',', StringSplitOptions.TrimEntries ||| StringSplitOptions.RemoveEmptyEntries)
    |> List.ofArray

/// 項目を、人が読む説明に書けるカンマ区切りの並びにする。`split`で元の項目へ戻せる。
let join (items: string list) : string = String.concat ", " items
