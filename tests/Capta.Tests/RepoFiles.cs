using System.Runtime.CompilerServices;

namespace Capta.Tests;

/// <summary>The app's source files, for checking what can't be run without WinUI or a screen.</summary>
internal static class RepoFiles
{
    private static string Root([CallerFilePath] string here = "") =>
        Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", ".."));

    public static string PathTo(string relative) => Path.GetFullPath(Path.Combine(Root(), relative));

    public static string Read(string relative) => File.ReadAllText(PathTo(relative)).Replace("\r\n", "\n");

    /// <summary>The app's own files with this extension (no build output), as path and text.</summary>
    public static IEnumerable<(string Path, string Text)> AppSources(string extension) =>
        Directory.EnumerateFiles(Path.Combine(Root(), "src"), "*" + extension, SearchOption.AllDirectories)
            .Select(path => Path.GetRelativePath(Root(), path).Replace('\\', '/'))
            .Where(path => !path.Split('/').Any(part => part is "bin" or "obj" or "AppPackages" or "BundleArtifacts"))
            .Select(path => (path, Read(path)));
}
