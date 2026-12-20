module FSharpProject.Test.LibSpec

open Xunit
open FSharpProject

[<Fact>]
let ``greet embeds the name`` () =
    Assert.Equal("Hello, World!", Lib.greet "World")
