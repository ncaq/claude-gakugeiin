module ClaudeGakugeiin.Program

[<EntryPoint>]
let main (_argv: string array) : int =
    printfn "%s" (Lib.greet "World")
    0
