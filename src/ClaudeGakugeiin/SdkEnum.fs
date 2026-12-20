/// 公式SDKの列挙型と、APIのJSONに現れる名前との対応。
module ClaudeGakugeiin.SdkEnum

open System
open Anthropic.Core

/// 列挙型の値を、公式SDKがリクエストと応答に使う型へ包む。
let wrap<'Enum
    when 'Enum: struct and 'Enum :> Enum and 'Enum: (new: unit -> 'Enum) and 'Enum :> ValueType>
    (value: 'Enum)
    : ApiEnum<string, 'Enum> =
    ApiEnum<string, 'Enum>.op_Implicit value

/// 列挙型の値が、APIのJSONに現れる時の名前。
let name<'Enum
    when 'Enum: struct and 'Enum :> Enum and 'Enum: (new: unit -> 'Enum) and 'Enum :> ValueType>
    (value: 'Enum)
    : string =
    (wrap value).Raw()

/// 公式SDKが知っている全ての値。公式SDKの並びのまま返す。
let values<'Enum
    when 'Enum: struct and 'Enum :> Enum and 'Enum: (new: unit -> 'Enum) and 'Enum :> ValueType>
    : 'Enum list =
    Enum.GetValues<'Enum>() |> List.ofArray

/// APIのJSONに現れる名前から、列挙型の値を引く。公式SDKが知らない名前は`None`。
let tryParse<'Enum
    when 'Enum: struct and 'Enum :> Enum and 'Enum: (new: unit -> 'Enum) and 'Enum :> ValueType>
    (specifier: string)
    : 'Enum option =
    values<'Enum> |> List.tryFind (fun (value: 'Enum) -> name value = specifier)
