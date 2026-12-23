namespace PIN.Tests;

/// <summary>Repository root for tests and generators that read or write repo files: the first folder above the
/// test binaries that contains PIN.sln (no machine-specific path).</summary>
internal static class RepoPaths
{
    public static string Root { get; } = Find();

    private static string Find()
    {
        var dir = new System.IO.DirectoryInfo(System.AppContext.BaseDirectory);
        while (dir != null && !System.IO.File.Exists(System.IO.Path.Combine(dir.FullName, "PIN.sln")))
        {
            dir = dir.Parent;
        }

        return dir?.FullName ?? System.IO.Directory.GetCurrentDirectory();
    }
}
