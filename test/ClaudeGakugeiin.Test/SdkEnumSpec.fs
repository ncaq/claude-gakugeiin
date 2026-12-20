module ClaudeGakugeiin.Test.SdkEnumSpec

open System
open Anthropic.Models.Beta.Messages
open Anthropic.Models.Models
open Xunit
open ClaudeGakugeiin

[<Fact>]
let ``an enum value is named as the API writes it`` () =
    Assert.Equal("xhigh", SdkEnum.name Effort.Xhigh)
    Assert.Equal("opus", SdkEnum.name ModelLine.Opus)
    Assert.Equal("pause_turn", SdkEnum.name BetaStopReason.PauseTurn)

[<Fact>]
let ``an enum value is found by the name the API writes`` () =
    Assert.Equal(Some Effort.Max, SdkEnum.tryParse<Effort> "max")
    Assert.Equal(Some ModelLine.Haiku, SdkEnum.tryParse<ModelLine> "haiku")

[<Theory>]
[<InlineData("extreme")>]
[<InlineData("")>]
[<InlineData("High")>]
[<InlineData("none")>]
let ``a name the SDK does not know is not found`` (specifier: string) =
    Assert.Equal(None, SdkEnum.tryParse<Effort> specifier)

[<Fact>]
let ``every effort is found by its own name`` () =
    for level in Enum.GetValues<Effort>() do
        Assert.Equal(Some level, SdkEnum.tryParse<Effort> (SdkEnum.name level))
