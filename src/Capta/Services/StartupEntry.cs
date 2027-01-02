using Microsoft.Win32;

namespace Capta.Services;

/// <summary>The two places Windows keeps about a program that starts at sign-in, for this user.</summary>
public interface IStartupRegistry
{
    /// <summary>The command under ...\CurrentVersion\Run, or null.</summary>
    string? Command { get; set; }

    /// <summary>Windows' own switch (Settings > Apps > Startup): null when never used. Capta only reads it.</summary>
    byte[]? Approved { get; }
}

public enum StartupChoice
{
    Off,
    On,
    /// <summary>Turned off in Windows' own settings, which only the user may turn on again, there.</summary>
    OffInWindows,
}

/// <summary>
/// "Start with Windows" for the plain program: a per-user Run entry, as Porta has. It needs no administrator. The
/// package has a startup task instead (see <see cref="StartupTaskService"/>).
/// </summary>
public sealed class StartupEntry(IStartupRegistry registry, string exe, bool isInstalledCopy)
{
    public const string Switch = "--startup";

    private string OurCommand => $"\"{exe}\" {Switch}";

    public StartupChoice Choice =>
        registry.Command is null ? StartupChoice.Off
        : registry.Approved is { Length: > 0 } state && (state[0] & 1) == 1 ? StartupChoice.OffInWindows // odd: off
        : StartupChoice.On;

    /// <summary>Only the installed copy changes what starts at sign-in, never a build or a copy in the temporary folder.</summary>
    public StartupChoice Set(bool on)
    {
        if (!isInstalledCopy) Log.Info($"Start with Windows left alone: this is not the installed Capta ({exe})");
        else registry.Command = on ? OurCommand : null;
        return Choice;
    }

    /// <summary>An update puts Capta in a new folder: an entry that is there is pointed at this copy.</summary>
    public void PointHere()
    {
        if (isInstalledCopy && registry.Command is { } command && !command.Equals(OurCommand, StringComparison.OrdinalIgnoreCase))
            registry.Command = OurCommand;
    }

    /// <param name="integraInstalled">The Capta.exe Integra installed, or null when Integra didn't.</param>
    public static bool IsInstalledCopy(string exe, string? integraInstalled, string tempFolder)
    {
        exe = Path.GetFullPath(exe);
        if (integraInstalled is not null) return exe.Equals(Path.GetFullPath(integraInstalled), StringComparison.OrdinalIgnoreCase);
        return !exe.Contains(@"\bin\", StringComparison.OrdinalIgnoreCase)
            && !exe.StartsWith(Path.GetFullPath(tempFolder), StringComparison.OrdinalIgnoreCase);
    }

    private static readonly Lazy<bool> s_thisIsInstalled = new(() =>
        !AppFolders.IsPreview && Environment.ProcessPath is { } path && IsInstalledCopy(path, IntegraManagement.InstalledProgram(), Path.GetTempPath()));

    public static bool ThisIsInstalledCopy => s_thisIsInstalled.Value;

    public static StartupEntry Current => new(new StartupRegistry(), Environment.ProcessPath ?? "", ThisIsInstalledCopy);
}

public sealed class StartupRegistry : IStartupRegistry
{
    private const string RunKey = @"Software\Microsoft\Windows\CurrentVersion\Run";
    private const string ApprovedKey = @"Software\Microsoft\Windows\CurrentVersion\Explorer\StartupApproved\Run";
    private const string ValueName = "Capta";

    public string? Command
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(RunKey);
            return key?.GetValue(ValueName) as string;
        }
        set
        {
            using var key = Registry.CurrentUser.CreateSubKey(RunKey);
            if (value is null) key.DeleteValue(ValueName, throwOnMissingValue: false);
            else key.SetValue(ValueName, value);
            key.Flush(); // Windows writes the registry to disk later; the move counts on this being there after a power loss
        }
    }

    public byte[]? Approved
    {
        get
        {
            using var key = Registry.CurrentUser.OpenSubKey(ApprovedKey);
            return key?.GetValue(ValueName) as byte[];
        }
    }
}
