module ClaudeGakugeiin.Test.TestPath

open System
open System.IO
open Singulink.IO

/// 相対パスの読み込みのオプション。既定の検査に`.`と`..`の拒否を足す。
let private relativeOptions: PathOptions =
    PathOptions.NoUnfriendlyNames ||| PathOptions.NoNavigation

/// テストの中で組み立てる相対のファイルパスを読む。
let parseRelativeFile (path: string) : IRelativeFilePath =
    FilePath.ParseRelative(path, relativeOptions)

/// テストの間だけ存在する一時ディレクトリ。
/// `use`で受けると、スコープを抜ける時に中身ごと消える。
type TemporaryDirectory() =
    let path =
        DirectoryPath.GetTemp()
        + DirectoryPath.ParseRelative(Path.GetRandomFileName(), relativeOptions)

    do path.Create()

    /// 一時ディレクトリのパス。
    member _.Path: IAbsoluteDirectoryPath = path

    /// 一時ディレクトリの下のファイルのパス。
    member _.File(name: string) : IAbsoluteFilePath = path + parseRelativeFile name

    interface IDisposable with
        member _.Dispose() = path.Delete(recursive = true)
