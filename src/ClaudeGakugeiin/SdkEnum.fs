/// 公式SDKの列挙型と、APIのJSONに現れる名前との対応。
module ClaudeGakugeiin.SdkEnum

open System
open Anthropic.Core

/// 列挙型の値が、APIのJSONに現れる時の名前。
let name<'Enum
    when 'Enum: struct and 'Enum :> Enum and 'Enum: (new: unit -> 'Enum) and 'Enum :> ValueType>
    (value: 'Enum)
    : string =
    (ApiEnum<string, 'Enum>.op_Implicit value).Raw()

/// APIのJSONに現れる名前から、列挙型の値を引く。公式SDKが知らない名前は`None`。
let tryParse<'Enum
    when 'Enum: struct and 'Enum :> Enum and 'Enum: (new: unit -> 'Enum) and 'Enum :> ValueType>
    (specifier: string)
    : 'Enum option =
    Enum.GetValues<'Enum>()
    |> Array.tryFind (fun (value: 'Enum) -> name value = specifier)
