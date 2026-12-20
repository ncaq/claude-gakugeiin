module ClaudeGakugeiin.Test.LibSpec

open Xunit
open ClaudeGakugeiin

[<Fact>]
let ``greet embeds the name`` () =
    Assert.Equal("Hello, World!", Lib.greet "World")
