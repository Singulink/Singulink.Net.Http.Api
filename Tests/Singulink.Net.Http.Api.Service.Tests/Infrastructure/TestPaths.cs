namespace Singulink.Net.Http.Api.Service;

/// <summary>
/// Parses the paths of tests, which are full paths, into Singulink.IO paths.
/// </summary>
internal static class TestPaths
{
    public static IAbsoluteDirectoryPath ToDirectory(string path) => DirectoryPath.ParseAbsolute(path, PathOptions.None);

    public static IAbsoluteFilePath ToFile(string path) => FilePath.ParseAbsolute(path, PathOptions.None);

    /// <summary>
    /// Gets a directory that a file in the system's temporary directory can only be moved to by copying, such as one on another volume: on Windows the
    /// temporary directory through the administrative share of its drive, and elsewhere <c>/dev/shm</c>. Makes the test inconclusive if there is none.
    /// </summary>
    public static string GetOtherVolumeTempPath()
    {
        var temp = DirectoryPath.GetTemp();
        var root = temp.RootDirectory;

        string other = OperatingSystem.IsWindows()
            ? $@"\\localhost\{root.PathDisplay[..1]}$\{Path.GetRelativePath(root.PathDisplay, temp.PathDisplay)}"
            : "/dev/shm";

        var probe = temp.CombineFile("httpapi-volume-" + Guid.NewGuid().ToString("N"), PathOptions.None);
        var moved = ToDirectory(other).CombineFile(probe.Name, PathOptions.None);

        try
        {
            probe.TryCreateNew().ThrowIfFailed();

            if (probe.TryMoveToExclusive(moved).Status is FileMoveStatus.RequiresCopy)
                return other;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException)
        {
        }
        finally
        {
            probe.TryDelete();
            moved.TryDelete();
        }

        throw new AssertInconclusiveException($"No directory on another volume than {temp.PathDisplay} was found.");
    }
}
