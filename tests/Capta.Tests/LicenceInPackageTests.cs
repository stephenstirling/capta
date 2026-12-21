using System.Runtime.CompilerServices;

namespace Capta.Tests;

/// <summary>The MIT licence is packaged as LICENSE.txt in the app package the setup program installs, and a release without it fails.</summary>
public class LicenceInPackageTests
{
    private static string RepoFile(string relative, [CallerFilePath] string here = "") =>
        File.ReadAllText(Path.GetFullPath(Path.Combine(Path.GetDirectoryName(here)!, "..", "..", relative))).Replace("\r\n", "\n");

    [Fact]
    public void The_licence_is_packaged_and_every_release_build_checks_for_it()
    {
        Assert.StartsWith("MIT License", RepoFile("LICENSE"));
        Assert.Contains("<Content Include=\"..\\..\\LICENSE\" Link=\"LICENSE.txt\" CopyToOutputDirectory=\"PreserveNewest\" />", RepoFile("src/Capta/Capta.csproj"));
        Assert.Contains("throw \"Capta's LICENSE.txt is missing from $($entry.FullName).\"", RepoFile("tools/Test-PackageLicense.ps1"));
        // The bundle sent for signing, and the self-signed bundle the setup program installs.
        Assert.Contains("./tools/Test-PackageLicense.ps1 -Bundle $bundle.FullName", RepoFile(".github/workflows/release.yml"));
        Assert.Contains("& (Join-Path $repo 'tools\\Test-PackageLicense.ps1') -Bundle $built.FullName", RepoFile("tools/selfsign/Build-SelfSigned.ps1"));
    }
}
