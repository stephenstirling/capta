using System.Diagnostics;
using System.Security.Cryptography.X509Certificates;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace Capta.Tests;

/// <summary>What a release needs to be right before it is built: integra-app.json, the versions and the certificate script.</summary>
public class ReleaseFilesTests
{
    [Fact]
    public void Integra_is_told_only_switches_Capta_has()
    {
        using var manifest = JsonDocument.Parse(RepoFiles.Read("integra-app.json"));
        string Value(string name) => manifest.RootElement.GetProperty(name).GetString()!;
        Assert.Equal("capta", Value("id"));
        Assert.Equal($"Capta.exe {Services.LaunchSwitches.Quit}", Value("stopCommand"));
        Assert.Equal($"Capta.exe {Services.LaunchSwitches.Register}", Value("registerCommand"));
        Assert.Matches("^([0-9A-F]{40})?$", Value("signerThumbprint")); // empty until the certificate exists
        Assert.False(manifest.RootElement.TryGetProperty("version", out _)); // the release adds it
    }

    [Fact]
    public void The_program_the_package_and_the_changelog_have_one_version()
    {
        var version = Regex.Match(RepoFiles.Read("src/Capta/Capta.csproj"), "<Version>([0-9.]+)</Version>").Groups[1].Value;
        Assert.Contains($"Version=\"{version}.0\"", RepoFiles.Read("src/Capta/Package.appxmanifest"));
        Assert.Matches($@"(?m)^## {Regex.Escape(version)}\r?$", RepoFiles.Read("CHANGELOG.md"));
    }

    [Fact]
    public void The_certificate_script_leaves_nothing_in_Windows_and_never_shows_the_password()
    {
        var folder = Directory.CreateTempSubdirectory("capta-cert").FullName;
        try
        {
            var keys = Keys();
            var password = Path.Combine(folder, "password.txt");
            string Make(out int code)
            {
                var start = new ProcessStartInfo("powershell.exe") { RedirectStandardOutput = true, RedirectStandardError = true, UseShellExecute = false, CreateNoWindow = true };
                start.Environment.Remove("PSModulePath"); // PowerShell 7's, when the tests are started from it
                foreach (var argument in new[] { "-NoProfile", "-ExecutionPolicy", "Bypass", "-File", RepoFiles.PathTo("tools/New-SigningCert.ps1"), "-FilesOnly", "-Folder", folder, "-PasswordFile", password })
                    start.ArgumentList.Add(argument);
                using var process = Process.Start(start)!;
                var errors = process.StandardError.ReadToEndAsync();
                var said = process.StandardOutput.ReadToEnd() + errors.Result;
                process.WaitForExit();
                code = process.ExitCode;
                return said;
            }

            var output = Make(out var exit);
            Assert.True(exit == 0, output);
            var secret = File.ReadAllText(password);
            Assert.Matches("^[A-Za-z0-9]{28}$", secret);
            Assert.DoesNotContain(secret, output);

            using var certificate = X509CertificateLoader.LoadPkcs12FromFile(Path.Combine(folder, "Capta-signing.pfx"), secret, X509KeyStorageFlags.EphemeralKeySet);
            Assert.True(certificate.HasPrivateKey);
            Assert.Equal("CN=Capta, O=Stephen Stirling", certificate.Subject);
            Assert.Contains(certificate.Thumbprint, output);
            foreach (var location in new[] { StoreLocation.CurrentUser, StoreLocation.LocalMachine })
                foreach (var name in Enum.GetValues<StoreName>())
                {
                    using var store = new X509Store(name, location);
                    store.Open(OpenFlags.ReadOnly);
                    Assert.Empty(store.Certificates.Find(X509FindType.FindByThumbprint, certificate.Thumbprint, validOnly: false));
                }
            Assert.Empty(Keys().Except(keys));

            Make(out exit); // a second run must not replace it
            Assert.NotEqual(0, exit);
            Assert.Equal(secret, File.ReadAllText(password));
        }
        finally
        {
            Directory.Delete(folder, recursive: true);
        }
    }

    /// <summary>Where Windows saves this user's keys.</summary>
    private static List<string> Keys()
    {
        var folder = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "Microsoft", "Crypto", "Keys");
        return Directory.Exists(folder) ? [.. Directory.GetFiles(folder)] : [];
    }
}
