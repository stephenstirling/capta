# Plan for Capta 1.2.0: a plain signed program

Status: approved. Steps 1, 2 and 4 of the order of work are built on the branch `move-to-program`; nothing is released.

## Goal

Capta stops adding a certificate to Windows' trusted list and never needs an administrator to install or update. It is
packaged like Porta and Arca: a zip holding a self-contained `Capta.exe`, signed with Capta's own certificate. Integra
unpacks it and checks the signature against the thumbprint in `integra-app.json`. Windows is never asked to trust it.

## What a release contains

`Capta-<version>-win-x64.zip`, `SHA256SUMS.txt`, `Capta-signing.cer` (only to compare with) and `integra-app.json`
(`stopCommand`: `Capta.exe --quit`, `registerCommand`: `Capta.exe --register`). `Capta-Setup.exe` ends with 1.1.x.

One certificate is made once, on the owner's PC, and kept in two repository secrets, as for Porta. It must stay the same:
Integra refuses an update signed by a different one. A leaked key could no longer make Windows trust a package, because no
PC trusts the certificate; someone would also need to publish a release in this repository.

People who download the zip themselves may see SmartScreen's "unrecognized app" warning, as with Porta and Arca.

## What changes in Capta

| Part | Now (package) | 1.2.0 (plain program) |
| --- | --- | --- |
| Startup | Windows startup task from the package | A per-user `Run` entry, as Porta has. `--register` points it at the new version's folder after each update. Windows' own switch in Settings > Apps > Startup still works and is never overridden. |
| Print Screen | Keyboard hook and Windows' setting | The same code; neither needs a package. The old and new Capta must never run together, or both would take the key. |
| Settings | Package settings store | `%LocalAppData%\Capta\settings.json`, written to a temporary file first. `Settings.cs` is the only class that changes; defaults stay the same. |
| Recent captures | `LocalState\Recent` in the package's folder | `%LocalAppData%\Capta\Recent`, same files and index |
| Log, temporary files | Package folders | `%LocalAppData%\Capta` and the temporary folder |
| Borderless capture | Two capabilities in the package's manifest | No manifest, so nothing to declare. Windows' "Let desktop apps turn off the screenshot border" setting decides; see Risks. |
| Microphone | Capta's own switch in Windows' privacy settings | Windows' shared switch, "Let desktop apps access your microphone" |
| Version, Store check | Read from the package | Read from the program; "Store build" means it has a package signed by the Store |
| Start menu, uninstall | Made by Windows | Integra's shortcut and Uninstall. `Capta.exe --uninstall-cleanup` removes the `Run` entry, as in Porta. |
| Download size | About 34 MB | Larger: the Windows App SDK travels inside. Porta's zip is about 117 MB; Capta is trimmed, so measure it. |

**ARM64.** No change for users at first: today's setup is x64 only, and Integra accepts only x64 descriptions. The x64
program runs on ARM64 PCs under Windows' emulation, but capture and recording there have never been tested. A native ARM64 zip
is easy to build, but needs Integra to choose between two files, so it comes after 1.2.0. The Store package has both.

**Store.** The Store plan stays. The same code is also built as a package (x64 and ARM64), which Microsoft signs, so it
needs no certificate on the PC. Startup, settings and version each get two small versions behind one interface, chosen by
whether Capta is running as a package. The Store edition has a different identity, so it imports settings by the same
route as below. The SignPath plan is dropped: it existed so that a package could be trusted, and Integra needs a fixed
thumbprint.

## Moving existing users over

Capta does the move itself on its first start, so it works with any Integra version and for people who unzip by hand.
Integra closes the old Capta with `--quit` as it does today, unpacks 1.2.0 and starts it. Then Capta:

1. Looks for the old package for this user. None: a normal first run.
2. Asks it to quit if it runs. If it is recording or has unkept markup, 1.2.0 says so, exits and changes nothing.
3. Copies the settings, shortcuts and Recent captures to `%LocalAppData%\Capta`. An ordinary program of the same user can read
   them through Windows' `ApplicationDataManager`, without an administrator (checked with 1.1.4).
4. Notes whether the old startup task was on, including when the user had turned it off in Windows, and sets the new `Run`
   entry to match.
5. Reads everything back and compares it. Only then does it write "moved".
6. Once its tray icon and Print Screen work, removes the old package for this user (no administrator needed). If that fails,
   it tries again at the next start. If the old Capta was used again meanwhile, its data is backed up again first.

If steps 3 to 5 fail, the old Capta stays installed and untouched, and 1.2.0 says what went wrong. Saved screenshots and
recordings are in the user's own folders and are never touched. A complete
copy of the old settings, shortcuts, startup choice and Recent captures stays in `%LocalAppData%\Capta\from-1.1` until the new
Capta has worked: the old package is gone, a capture was taken with the new one, and two weeks have passed.

People without Integra: 1.1.x's update card opens the release page, which explains the zip. They unzip it, start
`Capta.exe`, and the same move runs. Their notes must say to put the folder where it will stay.

## Removing the old certificates

Each of 1.1.0 to 1.1.4 added its own certificate to the PC's Trusted People store, and so will any 1.1.x released before
1.2.0. Their keys were thrown away with the build machine, so they can't sign anything new. They should still go.

Windows lets only an administrator remove them, so this is one optional approval, separate from the move:

- After the move, Capta checks (no administrator needed) whether any are there. If so, Settings shows "Remove Capta's old
  certificates", and one card offers it once. Saying no changes nothing else, and Capta doesn't ask again.
- It removes only certificates whose thumbprint is on a list built from the `.cer` files of every 1.1.x release. It never removes
  by name alone: the name `CN=StephenStirling` is also on certificates made by `Build-SelfSigned.ps1`, which a developer may want.
  Those are shown with the command to remove them.
- It waits until the old package is gone from this account, and warns if another account on the PC still has it.
- Afterwards it checks the store again and says what was removed.

| Release | Thumbprint |
| --- | --- |
| 1.1.0 | `1884202927E42DA06A31AB86387FF7D71BA56460` |
| 1.1.1 | `13F188C65BDA04085506D59D540381426EF7AACA` |
| 1.1.2 | `F2F518985683F7047B465502C8E89B0E30011191` |
| 1.1.3 | `DF9B43C26DE047CFE17324D55C7027458AACBAA0` |
| 1.1.4 | `D8C935D8F8A63088FABCD0520A94E80E77331655` |
| 1.1.5 | `630FDBAB5BBA15A0735286363B8D503E1CA97895` |
| later 1.1.x | add from the release |

## Changes in Integra

- The catalog entry prefers the zip, and marks Capta as running in the background so updates restart it.
- After 1.2.0 is installed, an old package that is still there must not show as a second Capta or as an update.
- Later: ARM64 descriptions.

1.2.0 must also work with an Integra that has none of this, so Integra's change can ship first or second.

## Risks, in the order to test them

1. **Yellow capture border: tested, not a blocker.** A program without a package (branch `border-test`) turned the border off
   for the screen and for a window on Windows 11 25H2 (x64 and ARM64 builds). Windows' own setting decides, not the package:
   Settings > Privacy & security > Screenshot borders, "Let desktop apps turn off the screenshot border". Windows Server 2022 and
   2025 have it off; the border stayed there until it was turned on. Capta asks for borderless capture as before, and when
   Windows refuses, says so once with a button that opens the setting (decided). Not tested: Windows 11 22H2 to 24H2.
2. **The move.** Test 1.1.0 and the last 1.1.x, with startup on, off, and off in Windows; full, empty and damaged history; a
   recording in progress; power loss between each step.
3. **Going back** from 1.2.0 to 1.1.x.
4. **Antivirus** reactions to a new self-signed program with a keyboard hook.

## Order of work

1. The border test (done). 2. Settings, startup and paths behind interfaces, still shipped as the package. 3. The release workflow,
with the certificate made by the owner. 4. The move, with tests. 5. The certificate removal. 6. Integra's catalog. 7. A
pre-release, tried on one PC, before 1.2.0.
