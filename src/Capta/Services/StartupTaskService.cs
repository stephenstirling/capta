using Windows.ApplicationModel;

namespace Capta.Services;

/// <summary>
/// "Start with Windows": the startup task declared in Package.appxmanifest when Capta runs as a package, the per-user
/// Run entry (<see cref="StartupEntry"/>) when it is a plain program. Both are described by the same states.
/// </summary>
public static class StartupTaskService
{
    public const string TaskId = "CaptaStartup";

    public static async Task<StartupTaskState> GetStateAsync() =>
        AppFolders.IsPackaged ? (await StartupTask.GetAsync(TaskId)).State : ToState(StartupEntry.Current.Choice);

    /// <summary>
    /// The manifest declares Enabled="true", but Windows only honours that once the
    /// app has run. On first run, request enablement explicitly; never override a
    /// user's later choice in Settings > Apps > Startup.
    /// </summary>
    public static async Task EnsureEnabledOnFirstRunAsync()
    {
        if (!AppFolders.IsPackaged) StartupEntry.Current.PointHere();
        if (Settings.StartupFirstRunHandled)
            return;
        if (await GetStateAsync() == StartupTaskState.Disabled)
            await SetEnabledAsync(true);
        Settings.StartupFirstRunHandled = true;
    }

    /// <returns>The resulting state; may be DisabledByUser/DisabledByPolicy, which only Settings can change.</returns>
    public static async Task<StartupTaskState> SetEnabledAsync(bool enabled)
    {
        if (!AppFolders.IsPackaged)
            return ToState(StartupEntry.Current.Set(enabled));
        var task = await StartupTask.GetAsync(TaskId);
        if (enabled)
            return await task.RequestEnableAsync();
        task.Disable();
        return task.State;
    }

    private static StartupTaskState ToState(StartupChoice choice) => choice switch
    {
        StartupChoice.On => StartupTaskState.Enabled,
        StartupChoice.OffInWindows => StartupTaskState.DisabledByUser,
        _ => StartupTaskState.Disabled,
    };

    public static bool IsEnabled(StartupTaskState s) =>
        s is StartupTaskState.Enabled or StartupTaskState.EnabledByPolicy;

    public static bool IsLocked(StartupTaskState s) =>
        s is StartupTaskState.DisabledByUser or StartupTaskState.DisabledByPolicy or StartupTaskState.EnabledByPolicy;
}
