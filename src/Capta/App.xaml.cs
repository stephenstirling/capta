using Capta.Capture;
using Capta.Interop;
using Capta.Services;
using Capta.Views;
using Capta.Overlay;
using Capta.Recording;
using Microsoft.UI.Dispatching;
using Microsoft.UI.Xaml;
using Microsoft.Windows.AppLifecycle;
using Windows.Graphics;

namespace Capta;

public partial class App : Application
{
    private TrayIconService? _tray;
    private PrintScreenHook? _hook;
    private PrintScreenOwnership? _ownership;
    private StartupSettingsWindow? _settings;
    private TrayFlyoutWindow? _flyout;
    private FirstRunWindow? _firstRun;
    private ColourHdrWindow? _colour;
    private readonly CaptureHistory _history = new();

    public CaptureHistory History => _history;
    private ToolbarWindow? _toolbar;
    private CaptureCoordinator? _capture;
    private readonly GraphicsCaptureSource _screenSource = new();
    private CaptureCardWindow? _card;
    private readonly List<PinWindow> _pins = [];
    private ScreenRecorder? _recorder;
    private RecordingBarWindow? _recordBar;
    private (MonitorInfo Monitor, RectInt32 Area) _recorded;
    private bool _recordingBusy;

    public static new App? Current => (App?)Application.Current;

    public DispatcherQueue Dispatcher { get; } = DispatcherQueue.GetForCurrentThread();

    public App()
    {
        InitializeComponent();
        // No main window: the process lives in the tray until the user chooses Exit.
        DispatcherShutdownMode = DispatcherShutdownMode.OnExplicitShutdown;
        // A tray app should survive a failing window: log it and keep the hook and tray alive.
        UnhandledException += (_, e) =>
        {
            Log.Error("Unhandled UI exception", e.Exception);
            e.Handled = true;
        };
    }

    protected override async void OnLaunched(LaunchActivatedEventArgs args)
    {
        // Starts in the tray; which windows appear is governed by Startup & shortcuts.
        Settings.ApplyCaptureOptions();
        _capture = new CaptureCoordinator(_screenSource);
        _capture.Captured += OnCaptured;
        _capture.ColourPicked += PinColour;
        _capture.RecordRequested += StartRecording;
        _capture.SettingsRequested += page =>
        {
            if (page == SettingsPage.ColourAndHdr) ShowColourAndHdr();
            else ShowSettings();
        };

        _tray = new TrayIconService(this);
        _tray.Create();

        Shortcuts.Load();
        _hook = new PrintScreenHook(Dispatcher);
        _hook.Pressed += OnHotkey;
        if (!AppFolders.IsPreview) _hook.Install(); // the preview leaves every key to the user's own Capta
        Log.Info(AppFolders.IsPreview ? "Preview: tray icon, no shortcuts" : "Tray icon and Print Screen hook installed");
        _ = _history.LoadAsync();
        StartUpdateChecks();

        if (AppFolders.IsPreview)
        {
            ShowToolbar();
            return;
        }

        _ownership = new PrintScreenOwnership();
        _ownership.Changed += owned => Dispatcher.TryEnqueue(() => OnPrintScreenOwnershipChanged(owned));
        _ownership.StartWatching();
        Log.Info($"Windows owns Print Screen: {_ownership.WindowsOwnsKey}");
        OnPrintScreenOwnershipChanged(_ownership.WindowsOwnsKey);

        // Explain the Print Screen conflict once; afterwards the tray menu carries the warning.
        var explainConflict = _ownership.WindowsOwnsKey && !Settings.PrintScreenExplained;
        if (explainConflict)
            Settings.PrintScreenExplained = true;
        if (!Settings.FirstRunDone)
            ShowFirstRun(); // covers the Print Screen conflict as its second step
        else if (explainConflict || !Settings.StartQuietly)
            ShowSettings();
        if (Settings.ShowToolbarAtStartup)
            ShowToolbar();

        await StartupTaskService.EnsureEnabledOnFirstRunAsync();
        await _tray.RefreshStartupStateAsync();
        _ = Task.Run(Mover.AfterStart); // Capta is up: a 1.1 whose data was moved can go now
    }

    private void OnHotkey(HotkeyAction action)
    {
        Log.Info($"Hotkey: {action}");
        switch (action)
        {
            case HotkeyAction.Region: StartCapture(CaptureMode.Region); break;
            case HotkeyAction.FullScreen: StartCapture(CaptureMode.FullScreen); break;
            case HotkeyAction.ActiveWindow: StartCapture(CaptureMode.ActiveWindow); break;
            case HotkeyAction.Record: ToggleRecording(); break;
            case HotkeyAction.GrabText: StartCapture(CaptureMode.GrabText); break;
            case HotkeyAction.RepeatRegion: RepeatLastRegion(); break;
        }
    }

    /// <summary>Captures the last Region selection again, without the overlay.</summary>
    public async void RepeatLastRegion()
    {
        _card?.Hide();
        try
        {
            if (!await _capture!.RepeatLastRegionAsync())
                _tray?.ShowInfo("No region to repeat", "Capture a region first. This captures the same area again.");
        }
        catch (Exception ex)
        {
            Log.Error("Repeat last region failed", ex);
            _tray?.ShowError("Capture failed", ex.Message);
        }
    }

    // ---- Updates (website build only; the Store updates Store builds) ----

    private UpdateCardWindow? _updateCard;
    private DispatcherQueueTimer? _updateTimer;

    /// <summary>
    /// Starts the background check: shortly after start-up, then every few hours while Capta runs. The
    /// check itself runs at most once a day and not at all when it's switched off.
    /// </summary>
    private void StartUpdateChecks()
    {
        if (AboutInfo.IsStoreBuild || AppFolders.IsPreview) return;
        _updateTimer = Dispatcher.CreateTimer();
        _updateTimer.Interval = TimeSpan.FromSeconds(45);
        _updateTimer.Tick += async (timer, _) =>
        {
            timer.Interval = TimeSpan.FromHours(6);
            await CheckForUpdatesInBackgroundAsync();
        };
        _updateTimer.Start();
    }

    private async Task CheckForUpdatesInBackgroundAsync()
    {
        var now = DateTimeOffset.UtcNow;
        if (AboutInfo.IsStoreBuild || !Settings.CheckForUpdates || !UpdateSchedule.IsDue(Settings.LastUpdateCheck, now))
            return;
        if (IntegraManagement.IsManagedByIntegra())
        {
            // Integra installed Capta and updates it: no second update card from here. "Check for updates" in the
            // tray menu opens Integra instead.
            Log.Info("Updates are handled by Integra; the daily update check is skipped");
            Settings.LastUpdateCheck = now;
            return;
        }
        Settings.LastUpdateCheck = now; // an attempt counts, so a failure isn't retried until tomorrow
        try
        {
            var release = await UpdateChecker.GetLatestAsync();
            if (release is not null && release.IsNewerThan(AboutInfo.CurrentVersion) && release.Tag != Settings.LastNotifiedUpdate)
            {
                Settings.LastNotifiedUpdate = release.Tag;
                ShowUpdateCard(release);
            }
        }
        catch (Exception ex)
        {
            Log.Info($"Update check skipped: {ex.Message}");
        }
    }

    /// <summary>Check for updates (tray menu, Settings): now, whether or not the daily check is on.</summary>
    public async void CheckForUpdates()
    {
        if (AboutInfo.IsStoreBuild) return;
        if (AppFolders.IsPreview)
        {
            _tray?.ShowInfo("This is a preview", "It doesn't update itself. Your installed Capta does.");
            return;
        }
        // Integra installs Capta's updates when it installed Capta, so "Check for updates" asks it rather than GitHub.
        if (IntegraManagement.IsManagedByIntegra() && IntegraManagement.OpenIntegra()) return;
        try
        {
            Settings.LastUpdateCheck = DateTimeOffset.UtcNow;
            var release = await UpdateChecker.GetLatestAsync();
            if (release is null)
                _tray?.ShowInfo("No release found", "There's no published release to compare with yet.");
            else if (release.IsNewerThan(AboutInfo.CurrentVersion))
                ShowUpdateCard(release);
            else
                _tray?.ShowInfo("Capta is up to date", $"You have the latest version ({AboutInfo.Version}).");
        }
        catch (Exception ex)
        {
            Log.Info($"Update check failed: {ex.Message}");
            _tray?.ShowError("Couldn't check for updates", "Check your internet connection and try again.");
        }
    }

    private void ShowUpdateCard(ReleaseInfo release)
    {
        _updateCard ??= new UpdateCardWindow();
        _updateCard.Show(release, AboutInfo.CurrentVersion);
    }

    public void ShowToolbar()
    {
        if (_toolbar is null)
        {
            _toolbar = new ToolbarWindow();
            _toolbar.CaptureRequested += StartCapture;
            _toolbar.RepeatRegionRequested += RepeatLastRegion;
            _toolbar.SettingsRequested += ShowSettings;
            _toolbar.ColourRequested += ShowColourAndHdr;
            _toolbar.CloseRequested += OnToolbarCloseRequested;
        }
        _toolbar.ShowOnCursorMonitor();
    }

    public void StartCapture(CaptureMode mode) => StartCapture(mode, 0);

    public async void StartCapture(CaptureMode mode, int delaySeconds)
    {
        if (mode == CaptureMode.Recording && _recorder is not null)
        {
            await StopRecordingAsync(); // Record again while recording stops it
            return;
        }
        Log.Info($"Capture requested: {mode}, delay {delaySeconds}s");
        // The toolbar stays out of the way until the capture is done or cancelled, then comes back if it was up.
        var restoreToolbar = _toolbar is { IsShown: true } && mode != CaptureMode.Recording;
        _toolbar?.Hide();
        _card?.Hide();
        try
        {
            if (await Views.CountdownWindow.RunAsync(delaySeconds))
                await _capture!.RunAsync(mode);
        }
        catch (Exception ex)
        {
            Log.Error("Capture failed", ex);
            _tray?.ShowError("Capture failed", ex.Message);
        }
        finally
        {
            if (restoreToolbar)
                _toolbar?.Restore();
        }
    }

    private bool _redactFailureShown;

    private async void OnCaptured(CaptureResult result)
    {
        if (result.Mode == CaptureMode.GrabText)
        {
            await GrabTextAsync(result);
            return;
        }

        // Before anything is copied, saved or sent: the clipboard gets the redacted image.
        if (await AutoRedact.ApplyAsync(result) == RedactOutcome.Failed && !_redactFailureShown)
        {
            // Redaction is on but the text couldn't be read: say so once, rather than copy unchecked in silence.
            _redactFailureShown = true;
            _tray?.ShowInfo("Couldn't check for personal info",
                "This capture wasn't scanned, so nothing was covered. Redaction needs a text-recognition language (Windows Settings > Time & language).");
        }

        var copied = false;
        string? status = null;
        try
        {
            if (Settings.AutoCopy)
            {
                if (Settings.CopyForChat)
                    status = (await ImageExport.CopyForChatAsync(result.Image)).Describe();
                else
                    await ImageExport.CopyToClipboardAsync(result.Image);
                copied = true;
            }
            Log.Info($"Captured {result.Image.Width}x{result.Image.Height}, copied: {copied}");
        }
        catch (Exception ex)
        {
            Log.Error("Clipboard failed", ex);
            _tray?.ShowError("Couldn't copy to the clipboard", ClipboardWriter.Explain(ex));
        }

        try
        {
            _history.Add(result);
            ShowCard(result, copied, status);
            ExplainBorderOnce();
            Mover.CaptureTaken();
        }
        catch (Exception ex)
        {
            Log.Error("Showing the capture card failed", ex);
            _tray?.ShowError("Couldn't show the capture", ex.Message);
        }
    }

    /// <summary>Grab text: copy the selection's text (on-device OCR) and say how it went on the card.</summary>
    private async Task GrabTextAsync(CaptureResult result)
    {
        _history.Add(result);
        string status;
        var success = false;
        try
        {
            var text = await CaptureActions.CopyTextInImageAsync(result.Image);
            if (text is null)
            {
                status = "No text found";
            }
            else
            {
                var lines = text.Split(Environment.NewLine).Length;
                status = lines == 1 ? "Copied 1 line of text" : $"Copied {lines} lines of text";
                success = true;
            }
            Log.Info($"Grab text: {status}");
        }
        catch (Exception ex)
        {
            Log.Error("Grab text failed", ex);
            status = ex.Message;
        }
        ShowCard(result, copied: false, status, success);
    }

    /// <summary>Shows the after-capture card; from Recent in the tray flyout, nothing new was copied.</summary>
    // ---- Recording ----

    /// <summary>Ctrl+PrtSc: choose an area and start recording, or stop the current recording.</summary>
    public async void ToggleRecording()
    {
        if (_recorder is not null) await StopRecordingAsync();
        else StartCapture(CaptureMode.Recording);
    }

    private async void StartRecording(MonitorInfo monitor, RectInt32 area)
    {
        if (_recorder is not null || _recordingBusy) return;
        _recordingBusy = true;
        try
        {
            var path = CaptureActions.NewRecordingPath();
            var item = WinRTInterop.CreateItemForMonitor(monitor.Handle);
            var crop = new RectInt32(area.X - monitor.Bounds.X, area.Y - monitor.Bounds.Y, area.Width, area.Height);
            var microphone = Settings.RecordMicrophone && await MicrophoneAccess.RequestAsync();
            await BorderAccess.RequestAsync();
            _recorder = await ScreenRecorder.StartAsync(item, crop, path, Settings.RecordSystemAudio, microphone);
            _recorded = (monitor, new RectInt32(area.X, area.Y, _recorder.Width, _recorder.Height));
            Log.Info($"Recording {_recorder.Width}x{_recorder.Height} to {path}");

            if (_recordBar is null)
            {
                _recordBar = new RecordingBarWindow();
                _recordBar.StopRequested += async () => await StopRecordingAsync();
                _recordBar.PauseRequested += TogglePauseRecording;
                _recordBar.SystemAudioChanged = on =>
                {
                    Settings.RecordSystemAudio = on;
                    return Task.FromResult(_recorder?.SetSystemAudio(on) ?? false);
                };
                _recordBar.MicrophoneChanged = async on =>
                {
                    if (on && !await MicrophoneAccess.RequestAsync())
                    {
                        _tray?.ShowError("Microphone not available",
                            AppFolders.IsPackaged
                                ? "Allow Capta to use the microphone in Settings > Privacy & security > Microphone."
                                : "Turn on \"Let desktop apps access your microphone\" in Settings > Privacy & security > Microphone.");
                        return false;
                    }
                    Settings.RecordMicrophone = on;
                    return _recorder?.SetMicrophone(on) ?? false;
                };
            }
            var recorder = _recorder;
            _recordBar.Show(_recorded.Area, monitor, () => recorder.Elapsed, recorder.SystemAudio, recorder.Microphone);
        }
        catch (Exception ex)
        {
            Log.Error("Recording failed to start", ex);
            _tray?.ShowError("Couldn't start recording", ex.Message);
            await ReleaseRecorderAsync();
        }
        finally
        {
            _recordingBusy = false;
        }
    }

    private void TogglePauseRecording()
    {
        if (_recorder is not { } recorder || _recordingBusy) return;
        if (recorder.IsPaused) recorder.Resume();
        else recorder.Pause();
        _recordBar?.SetPaused(recorder.IsPaused);
        Log.Info(recorder.IsPaused ? "Recording paused" : "Recording resumed");
    }

    private async Task StopRecordingAsync()
    {
        if (_recorder is not { } recorder || _recordingBusy) return;
        _recordingBusy = true;
        _recordBar?.Hide();
        try
        {
            var length = await recorder.StopAsync();
            await recorder.DisposeAsync();
            _recorder = null;

            // Card and Recent show a frame from the recording.
            var (monitor, area) = _recorded;
            double scale = Math.Min(1, 640.0 / Math.Max(area.Width, area.Height));
            var thumbnail = await VideoTools.ThumbnailAsync(recorder.Path, Math.Max(2, (int)(area.Width * scale)), Math.Max(2, (int)(area.Height * scale)));
            var under = WindowFinder.At(new PointInt32(area.X + area.Width / 2, area.Y + area.Height / 2));
            var (app, title) = under is null ? (null, null) : WindowFinder.Describe(under.Handle);
            var result = new CaptureResult(thumbnail, monitor, area, CaptureMode.Recording, false)
            {
                VideoPath = recorder.Path,
                VideoLength = length,
                SavedPath = recorder.Path,
                SourceApp = app,
                WindowTitle = title,
            };
            _history.Add(result);
            ShowCard(result, status: $"Saved to {Path.GetFileName(Path.GetDirectoryName(recorder.Path))}");
            ExplainBorderOnce();
        }
        catch (Exception ex)
        {
            Log.Error("Recording failed", ex);
            _tray?.ShowError("Recording failed", ex.Message);
            await ReleaseRecorderAsync();
        }
        finally
        {
            _recordingBusy = false;
        }
    }

    /// <summary>Disposes the recorder after a failure, so its capture session and GPU resources aren't left behind.</summary>
    private async Task ReleaseRecorderAsync()
    {
        var recorder = _recorder;
        _recorder = null;
        if (recorder is null) return;
        try { await recorder.DisposeAsync(); }
        catch (Exception ex) { Log.Error("Releasing the recorder failed", ex); }
    }

    public void ShowCard(CaptureResult result, bool copied = false, string? status = null, bool success = true)
    {
        if (_card is null)
        {
            _card = new CaptureCardWindow();
            _card.PinRequested += Pin;
        }
        _card.Show(result, copied, status, success);
    }

    private BorderNoticeWindow? _borderNotice;

    /// <summary>Windows put its yellow border around the capture because its own setting says so: say where that is, once.</summary>
    private void ExplainBorderOnce()
    {
        if (!BorderAccess.Refused || Settings.BorderExplained) return;
        Settings.BorderExplained = true;
        Log.Info("Windows' screenshot border setting is off; telling the user once");
        _borderNotice = new BorderNoticeWindow();
        _borderNotice.Closed += (_, _) => _borderNotice = null;
        _borderNotice.Show(_card?.AppWindow);
    }

    private readonly List<EditorWindow> _editors = []; // open ones

    /// <summary>
    /// Opens the markup editor on a capture (the card's and a pin's Edit). Done writes the marked-up image back to the
    /// capture, so the card that reappears, recent captures and later pins show it.
    /// </summary>
    public void OpenEditor(CaptureResult result)
    {
        try
        {
            var editor = new EditorWindow(result);
            editor.PinRequested += Pin;
            editor.Applied += applied =>
            {
                _history.ImageChanged(applied);
                ShowCard(applied, copied: true, status: "Marked-up capture copied");
            };
            _editors.Add(editor);
            editor.Closed += (_, _) => _editors.Remove(editor);
            editor.ShowOnMonitor();
        }
        catch (Exception ex)
        {
            Log.Error("Opening the editor failed", ex);
            _tray?.ShowError("Couldn't open the editor", ex.Message);
        }
    }

    public void ShowTrayFlyout()
    {
        _flyout ??= new TrayFlyoutWindow(this);
        _flyout.ShowNearTray(_history.Items);
    }

    private async void Pin(CaptureResult result)
    {
        PinWindow? pin = null;
        try
        {
            pin = new PinWindow(result);
            _pins.Add(pin);
            pin.ClickThroughChanged += _ => UpdateClickThroughItem();
            var created = pin;
            pin.Closed += (_, _) =>
            {
                _pins.Remove(created);
                UpdateClickThroughItem();
            };
            await pin.ShowAsync();
        }
        catch (Exception ex)
        {
            Log.Error("Pinning the capture failed", ex);
            if (pin is not null)
            {
                _pins.Remove(pin);
                try { pin.Close(); } catch (Exception closeEx) { Log.Info($"Closing the failed pin: {closeEx.Message}"); }
            }
            _tray?.ShowError("Couldn't pin the capture", ex.Message);
        }
    }

    /// <summary>C in the overlay: copy the colour's hex code and pin it as a chip.</summary>
    private void PinColour(Windows.UI.Color colour, Windows.Graphics.PointInt32 at)
    {
        var chip = new ColourChipWindow(colour);
        CaptureActions.CopyText(chip.Hex);
        Log.Info($"Picked color {chip.Hex}");
        chip.ShowAt(at);
    }

    private void UpdateClickThroughItem() => _tray?.SetClickThroughPins(_pins.Any(p => p.IsClickThrough));

    /// <summary>Click-through pins can't be hovered, so the tray offers the way back.</summary>
    public void ReleaseClickThroughPins()
    {
        foreach (var pin in _pins.Where(p => p.IsClickThrough).ToArray())
            pin.SetClickThrough(false);
    }

    private void OnToolbarCloseRequested()
    {
        if (Settings.KeepRunningWhenToolbarClosed)
            _toolbar?.Hide();
        else
            Quit();
    }

    private void OnPrintScreenOwnershipChanged(bool windowsOwnsKey)
    {
        _tray?.SetPrintScreenWarning(windowsOwnsKey);
        _settings?.SetPrintScreenOwnership(windowsOwnsKey);
        _firstRun?.SetPrintScreenOwnership(windowsOwnsKey);
    }

    public void ShowColourAndHdr()
    {
        _colour ??= new ColourHdrWindow();
        _colour.ShowCentered();
    }

    public void ShowFirstRun()
    {
        if (_firstRun is null)
        {
            _firstRun = new FirstRunWindow(this);
            _firstRun.Closed += (_, _) => _firstRun = null;
        }
        _firstRun.ShowCentered(_ownership?.WindowsOwnsKey ?? false);
    }

    /// <summary>Startup &amp; shortcuts, which also explains the Print Screen conflict.</summary>
    public void ShowSettings() => ShowSettings(toAbout: false);

    /// <summary>The same window scrolled to its About section.</summary>
    public void ShowAbout() => ShowSettings(toAbout: true);

    private void ShowSettings(bool toAbout)
    {
        _settings ??= new StartupSettingsWindow(this);
        _settings.ShowCentered(_ownership?.WindowsOwnsKey ?? false, toAbout);
    }

    /// <summary>Captures the next key chord for changing a shortcut (null = cancelled with Esc).</summary>
    public void RecordShortcut(Action<Chord?> callback) => _hook?.Record(callback);

    public void CancelShortcutRecording() => _hook?.CancelRecording();

    public Task RefreshTrayAsync() => _tray?.RefreshStartupStateAsync() ?? Task.CompletedTask;

    /// <summary>Called on a background thread when a second instance redirects to us.</summary>
    internal void OnRedirectedActivation(AppActivationArguments args)
    {
        if (args.Kind == ExtendedActivationKind.Launch
            && args.Data is Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs launch
            && LaunchSwitches.AsksToQuit(launch.Arguments))
        {
            Dispatcher.TryEnqueue(QuitForUpdate);
            return;
        }
        // Already running, and started again quietly (sign-in, or Integra after an update): nothing to show.
        if (args.Kind == ExtendedActivationKind.Launch
            && args.Data is Windows.ApplicationModel.Activation.ILaunchActivatedEventArgs quiet
            && LaunchSwitches.Has(quiet.Arguments, StartupEntry.Switch)) return;
        Dispatcher.TryEnqueue(ShowToolbar);
    }

    /// <summary>
    /// <c>Capta.exe --quit</c> (Integra or the setup program, before an update). Never ends a recording in progress or
    /// drops markup that isn't kept: Capta stays open, and they say so.
    /// </summary>
    private void QuitForUpdate()
    {
        if (_recorder is not null || _recordingBusy)
        {
            Log.Info(LaunchSwitches.RefusedRecording);
            return;
        }
        if (_editors.Any(e => e.HasUnkeptMarkup))
        {
            Log.Info(LaunchSwitches.RefusedMarkup);
            return;
        }
        Quit();
    }

    /// <summary>How long Quit waits for a recording to finish before exiting anyway.</summary>
    private static readonly TimeSpan QuitRecordingTimeout = TimeSpan.FromSeconds(10);

    /// <summary>How long Quit waits for the Recent list to finish saving before exiting anyway.</summary>
    private static readonly TimeSpan QuitHistoryTimeout = TimeSpan.FromSeconds(3);

    private bool _quitting;

    private bool _goingBack;

    /// <summary>Settings' "Go back": gives Capta 1.1 its data back, starts it and exits (docs/going-back.md).</summary>
    public async void GoBack()
    {
        if (_goingBack) return;
        _goingBack = true;
        await _history.FlushAsync();
        var exit = await Task.Run(Mover.GoBack);
        _goingBack = false;
        if (exit) Quit();
    }

    public void Quit()
    {
        if (_quitting) return;
        _quitting = true;
        _ = QuitAsync();
    }

    private async Task QuitAsync()
    {
        // Finish the recording file so it stays playable. This is awaited rather than blocked on: the UI
        // thread has a synchronization context, so waiting on StopAsync here could deadlock, and a stuck
        // encoder must not stop Capta from exiting.
        if (_recorder is { } recorder)
        {
            try
            {
                var stop = recorder.StopAsync();
                if (await Task.WhenAny(stop, Task.Delay(QuitRecordingTimeout)) == stop)
                    await stop;
                else
                {
                    Log.Info("Stopping the recording on exit timed out; exiting anyway");
                    _ = stop.ContinueWith(t => Log.Error("Stopping the recording on exit failed", t.Exception),
                        TaskContinuationOptions.OnlyOnFaulted);
                }
            }
            catch (Exception ex)
            {
                Log.Error("Stopping the recording on exit failed", ex);
            }
        }
        // Let a capture that is still being saved finish, so the last one isn't missing from Recent next time.
        await Task.WhenAny(_history.FlushAsync(), Task.Delay(QuitHistoryTimeout));
        _recordBar?.Close();
        _hook?.Dispose();
        _ownership?.Dispose();
        _settings?.Close();
        _flyout?.Close();
        _firstRun?.Close();
        _colour?.Close();
        _toolbar?.Close();
        _card?.Close();
        _borderNotice?.Close();
        foreach (var pin in _pins.ToArray()) pin.Close();
        _tray?.Dispose();
        _tray = null;
        _screenSource.Dispose();
        Exit();
    }
}
