# Changelog

## 1.2.0

- **No administrator and no certificate any more.** Capta is now a plain signed program. Windows no longer has to trust a
  certificate for it, and installing or updating it asks for nothing.
- **Everything moves over by itself:** settings, shortcuts, recent captures and whether Capta starts with Windows. The old Capta
  is removed once the new one runs. If you're recording, or have markup you haven't kept, Capta says so and waits.
- **You can go back.** A backup stays for at least two weeks, and Settings has **Go back to Capta 1.1.5**.
- **The yellow border is explained.** When Windows draws one around captures, Capta says so once, with a button that opens
  the Windows setting.

## 1.1.5

- **Save As always starts on PNG,** whatever the HDR setting and whatever you picked last time. JPEG XR is the second
  choice for captures of an HDR screen.
- **Keep HDR is now part of Save both.** If you used Keep HDR, Capta switches you to Save both: saving writes a PNG plus
  the HDR original beside it. An HDR original that's already there is never replaced.
- **Copy for chat stays a PNG.** A copy over 1 MB is made smaller first, and is a JPEG only if it still doesn't fit. The
  message says so when it is. Text in scaled copies is also more even.
- **American spelling** throughout: Color & HDR, License.
- **Setup never force-closes Capta.** It asks Capta to quit and waits. If you're recording, or have markup in the editor
  you haven't kept, setup stops, says so and changes nothing.
- **Updating keeps your settings and Recent captures.** Setup used to remove the old version first, which could delete them.
- **Newer libraries:** Windows App SDK 2.7.2 and the current Windows SDK build tools.

## 1.1.4

- **Copying no longer fails when another app is using the clipboard.** Capta waits up to half a second for apps
  that briefly hold the clipboard (clipboard managers, remote desktop, password managers, Office). If it still
  can't copy, it says so plainly; press Copy on the capture card to try again.
- **A markup editor.** Edit on the capture card opens Capta's own editor: arrows, boxes, pen, highlighter, text,
  numbered steps, pixelate (blur) and crop, with undo.
- **Capture delay shows a countdown.**
- **Settings say when Integra keeps Capta up to date**, and Capta finds Integra wherever it is installed.
- **Ocula is gone from Capta.** The card's Send to Ocula button, the tray's "Open all captures in Ocula", the
  overlay's "Send captures to Ocula" and the first-run Ocula step are removed.
  Saved PNGs still carry their capture details and recognised text for any image app that reads them.

## 1.1.3

- **Integra can update Capta quietly.** Capta's own daily update check is skipped when Integra installed Capta, so
  there is one update prompt, not two. "Check for updates" in the tray menu and Settings still works.
- **Setup asks for administrator approval only when needed.** If this PC already trusts the release's
  certificate, setup installs without an approval prompt. Releases signed with the repository's one certificate
  need the approval the first time only.

## 1.1.2

- **Esc and Enter work in the capture overlay** whether or not Windows has given it the keyboard focus. Esc clears
  a selection, then cancels the capture; Enter starts a Record or Scrolling capture once an area is chosen.
- **The floating toolbar comes back after a capture started from its New button**, as it does for shortcuts.

## 1.1.1

- **Esc cancels a capture again** when the capture overlay doesn't have the keyboard focus, which could happen
  when a capture was started from a shortcut or a mouse button. The first Esc clears a selection and the next one
  cancels.
- **The floating toolbar comes back after a capture** (done or cancelled) if it was showing when the capture
  started. It stays out of the way while you capture.

## 1.1.0

- **Copy for chat:** put a smaller copy of a capture on the clipboard (long edge at most 1568 px, a JPEG if
  the PNG would be over 1 MB), ready to paste into AI chats and messaging apps.
- **Redact personal info (optional):** email addresses, phone numbers and card-like numbers found in a capture
  are covered with a solid fill before it's copied, with Review and Undo on the card. Off by default.
- **Repeat last region:** capture the same area again with Ctrl+Alt+Print Screen, from the tray menu or from
  the toolbar.
- **Window captures keep their rounded corners**, with a transparent background.
- **Include the mouse cursor** in screenshots (off by default).
- **Update check** for the website build: Capta looks for new releases on GitHub once a day and shows a card
  when one is available. Store builds get updates from the Microsoft Store and make no network connections.
- **About** section in Settings with the version, licence and links.
- **Get Ocula:** when Ocula isn't installed, Capta offers its Store page instead of a disabled button.
- A tidier tray menu: compact rows, shortcuts next to their names, and one Settings entry.
- Lighter shadows on the toolbar, capture card, recording bar and tray windows.
- The capture overlay's mode bar and key hints fade out while you drag a selection, so they can't cover it.
- **Theme setting:** Startup & shortcuts has an Appearance section to switch between System (follows Windows),
  Light and Dark at any time. Until now the theme could only be chosen during first-run setup.
- **Print Screen from keyboard software:** Capta now acts on Print Screen sent by keyboard utilities, such as a
  Logitech MX Keys screenshot key set to "Print screen" in Logi Options+, and by the on-screen keyboard. It still
  ignores every other key sent by software.
- **Save text found in captures (optional):** a switch in Settings, in the Capture section, to stop Capta saving the
  text it reads from a capture inside the PNG. It's on by default, as before. With it off Capta doesn't run OCR for
  saved files and the PNG carries no recognised text, so Ocula has nothing to search. Grab text, Copy text and Redact
  personal info are unaffected.

- **Setup program on GitHub:** `Capta-Setup-<version>-x64.exe` on the Releases page installs the self-signed
  package (it trusts that release's one-time certificate first). It's a stopgap until releases are signed through
  SignPath Foundation. Windows SmartScreen will warn about it.

## 1.0.0

First release.

### Capture

- Capta lives in the notification area and takes over the Print Screen key: Print Screen for a region,
  Shift for full screen, Alt for the active window, Ctrl to record video, Ctrl+Shift to grab text.
  Shortcuts can be changed in Settings. Win+Print Screen and Win+Shift+S stay with Windows.
- Region capture on a frozen screen, with a pixel loupe, size badge, handles, Space to move and Shift for
  a square. The capture is taken when the drag ends.
- Window, full-screen, active-window, freeform (transparent outside the shape) and scrolling capture.
- Grab text: select a region and its text is copied, using on-device OCR.
- Capture delay of 3, 5 or 10 seconds.
- Press C in the overlay to copy the colour under the cursor and pin it as a colour chip.

### HDR and colour

- HDR-correct captures: the screen is captured in high dynamic range and tone-mapped to SDR using the
  display's SDR white level, with a choice of highlight roll-off.
- Copy as HDR (JPEG XR), and options to keep HDR or save both when saving.
- Save in sRGB or Display P3, and optionally correct for each monitor's colour profile.

### After a capture

- A card with Copy, Edit, Save, Pin and Send to Ocula, plus Copy text, Copy as file and Copy file path.
- Pin captures above other windows: zoom, opacity, click-through.
- Saved PNGs carry capture metadata (app, window title, mode, recognised text) for Ocula.
- Recent captures in the tray, kept across restarts.

### Video

- Screen recording to MP4 (H.264 and AAC) with system audio and an optional microphone, a recording bar
  with a timer, and GIF export from the card.

### App

- Floating toolbar, tray flyout and tray menu; light, dark and high-contrast themes.
- First-run setup, start with Windows, and settings for startup, shortcuts, colour and HDR.
