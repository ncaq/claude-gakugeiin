module ClaudeGakugeiin.Test.ServerToolSpec

open Xunit
open ClaudeGakugeiin.ServerTool

/// 読んだ結果を、表に書ける名前へ落とす。
let private describe (parsed: Result<Tool list, string>) : string =
    match parsed with
    | Ok tools -> tools |> List.map name |> String.concat ","
    | Error unknown -> $"unknown:%s{unknown}"

[<Fact>]
let ``every server tool is enabled when the option is omitted`` () =
    Assert.Equal<Tool list>([ WebSearch; WebFetch; CodeExecution ], all)

[<Fact>]
let ``server tools have the names the API uses`` () =
    Assert.Equal<string list>([ "web_search"; "web_fetch"; "code_execution" ], List.map name all)

[<Theory>]
[<InlineData("web_search,web_fetch,code_execution", "web_search,web_fetch,code_execution")>]
[<InlineData("web_fetch", "web_fetch")>]
[<InlineData("code_execution,web_search", "code_execution,web_search")>]
[<InlineData(" web_search , web_fetch ", "web_search,web_fetch")>]
[<InlineData("web_search,,web_fetch,", "web_search,web_fetch")>]
[<InlineData("none", "")>]
[<InlineData("", "")>]
[<InlineData("web_search,bing", "unknown:bing")>]
[<InlineData("bash", "unknown:bash")>]
[<InlineData("bing,yahoo", "unknown:bing")>]
let ``a tool list is read in the given order`` (specifier: string, expected: string) =
    Assert.Equal(expected, describe (tryParseList specifier))
