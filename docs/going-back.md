# Going back from Capta 1.2 to 1.1.5

Capta 1.2 keeps a backup of what you had in 1.1: settings, shortcuts, recent captures and whether it starts with Windows. It
stays for at least two weeks, and until the new Capta has taken a capture. Until then you can go back:

1. In Capta, open **Settings** and scroll down to **About**. Choose **Go back…**
2. The first time, it offers the page with Capta 1.1.5. Download `Capta-Setup-1.1.5-x64.exe` and run it. It asks for an
   administrator, because 1.1.5 is the old kind of package.
3. Choose **Go back…** again, then **Yes**. Capta 1.1.5 gets its data back and starts, and Capta 1.2 closes.
4. Remove Capta 1.2: **Uninstall** in Integra, or delete its folder if you unzipped it yourself. Otherwise Integra keeps
   updating it.

Integra then offers the newest Capta as an update again. Leave it until you want it.

Screenshots and recordings you saved are never touched. Recent captures taken with 1.2 are kept in
`%LocalAppData%\Capta`, in a folder whose name starts with `before-going-back`.

**Changed your mind?** Start Capta 1.2 again. It moves everything over once more, with a new backup.

**No Go back… in Settings?** The backup is gone, because two weeks have passed. You can still install 1.1.5 the same way, but it
starts with its own default settings.

**Capta 1.2 doesn't start at all?** Install 1.1.5 as in step 2. The backup is in `%LocalAppData%\Capta\from-1.1`: copy the files in
its `Recent` folder to `%LocalAppData%\Packages\StephenStirling.Capta_pj0sf924kbv0r\LocalState\Recent` while Capta is closed.
Settings and shortcuts are in `settings.json` there, to set again by hand.
