module ClaudeGakugeiin.Paths

open Singulink.IO

/// 利用者が渡したファイルのパスを絶対パスにする。
/// 相対パスはカレントディレクトリを基準に解決する。
let resolveFile (path: string) : IAbsoluteFilePath =
    match FilePath.Parse path with
    | :? IAbsoluteFilePath as absolute -> absolute
    | :? IRelativeFilePath as relative -> DirectoryPath.GetCurrent() + relative
    | parsed -> invalidArg (nameof path) $"絶対パスとも相対パスとも読めません: %s{parsed.PathDisplay}"
