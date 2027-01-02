"""Breaks Capta on purpose, one way at a time, to see that the tests notice. Temporary branch only; never merged."""
import sys
D, M, S, O, A, X = ('src/Capta/' + p for p in ('Services/DataMove.cs', 'Services/Mover.cs', 'Services/StartupEntry.cs', 'Services/OldCaptaPackage.cs', 'App.xaml.cs', 'Views/ToolbarWindow.xaml'))
MOVED = '        WriteState(new State { Stage = Stage.Moved, FromVersion = info.Version, MovedAt = now, OldRemoved = old is null });\n'
BREAKS = {
    'none': [],
    # power loss
    'moved-too-early': [(D, '        Apply(info);\n' + MOVED, MOVED + '        Apply(info);\n', 1)],
    'trusts-half-copies': [(D, '        DeleteFolder(temp);\n', '', 2),
                           (D, 'private static void CopyFile(string from, string to)\n    {\n', 'private static void CopyFile(string from, string to)\n    {\n        if (File.Exists(to)) return;\n', 1),
                           (D, 'private static bool SameFiles(string a, string b)\n    {\n', 'private static bool SameFiles(string a, string b)\n    {\n        if (a.Length > 0) return true;\n', 1)],
    'removes-old-too-early': [(D, '            TakeBackup(old, now);\n        }\n        // else', '            TakeBackup(old, now);\n            old.Remove();\n        }\n        // else', 1)],
    'not-flushed': [(D, 'target.Flush(flushToDisk: true);', 'target.Flush();', 1), (S, 'key.Flush();', '', 1),
                    ('src/Capta/Services/SettingsStore.cs', 'file.Flush(flushToDisk: true);', 'file.Flush();', 1)],
    'rebackup-half-deleted': [(D, 'if (!state.Removing && ', 'if (', 1)],
    # going back
    'holds-old-settings': [(O, 'using var data = ', 'var data = ', 1)],
    'restores-nothing': [(D, '        old.Restore(settings, recent, info.StartWithWindows);\n', '', 1),
                         (D, 'if (!SameSettings(settings, Supported(old.ReadSettings())) || !SameFiles(recent, old.RecentFolder))', 'if (info.Version.Length == 0)', 1)],
    'forgets-it-went-back': [(D, '        WriteState(ReadState()! with { Stage = Stage.WentBack });\n', '', 1)],
    'keeps-own-startup': [(D, '        setStartWithWindows(false);\n', '', 1)],
    'startup-choice-lost': [(O, 'task.SetValue("State", startWithWindows ? 2 : 0', 'task.SetValue("State", startWithWindows ? 0 : 2', 1)],
    'no-button-names': [(X, ' AutomationProperties.Name="Startup &amp; shortcuts"', '', 1)],
    # Integra
    'register-does-not-move': [(M, 'if (!Applies || !Move.IsDue(', 'if (Applies || !Move.IsDue(', 1)],
    'startup-not-updated': [(S, 'if (isInstalledCopy && registry.Command is', 'if (!isInstalledCopy && registry.Command is', 1)],
    'quit-ignored': [(A, '            Dispatcher.TryEnqueue(QuitForUpdate);\n', '', 1)],
}
for path, old, new, count in BREAKS[sys.argv[1]]:
    with open(path, encoding='utf-8-sig', newline='') as f: text = f.read()
    crlf = '\r\n' in text
    text = text.replace('\r\n', '\n')
    assert text.count(old) == count, (path, text.count(old), old)
    text = text.replace(old, new)
    with open(path, 'w', encoding='utf-8', newline='') as f: f.write(text.replace('\n', '\r\n') if crlf else text)
print('Broken:', sys.argv[1])
