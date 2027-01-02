# Capta design reference

This folder is the source of truth for how Capta looks and behaves. When building or changing UI, match these screens, not default WinUI styling. Updated 2026-10-10.

## What's here

- `screenshots/*.png`: rendered pictures of every approved screen at 1:1 size. **Look at these first.** They show the target exactly.
- `mockups/*.html`: the same screens as source. Every size, colour, radius and gap is an inline `style=""`, so read them for exact numbers. They need a canvas runtime to render, so treat them as specs, not pages to open. `{{accent}}` means `#FFB547`; `{{accentSoft}}` is the accent at about 17% opacity (`CaptaAccentSoftBrush`).
- `icons/`: the chosen "Aperture" icon as SVG, PNG at every size and `Capta.ico`, plus white and black 16 px tray icons (white for dark taskbars, black for light).

Colours, shapes and fonts are **not** here. They live in one place only: `src/Stirling.Shared/Themes/Colors.xaml`. Use its `Capta*` brushes and tokens; never hard-code a colour.

## Screen → screenshot → mockup → code

| Screen | Screenshot | Mockup | Code | Status |
|---|---|---|---|---|
| Floating toolbar | `02-toolbar-and-card.png` (top) | `Toolbar.html` | `Views/ToolbarWindow.xaml` | Built |
| After-capture card | `02-toolbar-and-card.png` (bottom right) | `Toolbar.html` | `Views/CaptureCardWindow.xaml` | Built (plus a video mode for recordings) |
| Copy menu (open) | `01-toolbar-with-copy-menu.png` | `Toolbar.html` | `CaptureCardWindow` flyout | Built |
| Capture overlay | `03-capture-overlay.png` | `Main.html` | `Overlay/OverlayWindow.xaml` | Built (settings button opens a Capture settings menu) |
| Pin to screen | `04-pin-to-screen.png` | `Pinned.html` | `Views/PinWindow.xaml` | Built |
| Tray flyout | `05-tray-flyout.png` | `Tray.html` | `Views/TrayFlyoutWindow.xaml` (left click); `Services/TrayIconService.cs` (right-click menu) | Built |
| Startup & shortcuts | `06-startup-and-shortcuts.png` | `Startup.html` | `Views/StartupSettingsWindow.xaml` | Built (plus an About section at the bottom: version, © Stephen Stirling, licence link) |
| Color & HDR settings | `07-colour-and-hdr.png` | `Hdr.html` | `Views/ColourHdrWindow.xaml` | Built (monitor correction off by default) |
| First-run setup | `08-first-run.png` | `FirstRun.html` | `Views/FirstRunWindow.xaml` | Built |
| App icon | `09-app-icon.png` | `Icon.html` | `Stirling.Shared/Assets/Capta` | Done (concept A) |
| Editor, dark / light | `10-…`, `11-…` | `Editor.html`, `EditorLight.html` | `Views/EditorWindow.xaml`, `Editor/` | Built without the Ocula parts (Decision 3) |
| Ocula captures folder | `12-ocula-captures-folder.png` | `Ocula.html` | **not in Capta** | Reference only; Ocula is discontinued |

Mockup details that are scenery, not UI to build: the grey placeholder windows and taskbar behind each screen, and the yellow "Display 1 is in HDR" tooltip (a hover tooltip on the HDR badge).

## Decisions (2026-10-07)

1. **Print Screen shortcuts.** These override `Startup.html` where they differ:

   | Keys | Action |
   |---|---|
   | PrtSc | Region capture |
   | Shift+PrtSc | Full screen, straight to the clipboard |
   | Alt+PrtSc | Active window |
   | Ctrl+PrtSc | Record video: choose an area, then Ctrl+PrtSc or Stop to finish. The floating toolbar is in the tray menu. |
   | Ctrl+Shift+PrtSc | Grab text from screen |
   | Ctrl+Alt+PrtSc | Repeat last region: captures the last Region selection again (same screen position), without the overlay. Also in the tray menu, which greys it out until a region has been captured. Alt+Shift+PrtSc is Windows' high contrast toggle, so it isn't used. |

2. **Region and Grab text capture when the drag ends**, like Snipping Tool, and copy with Auto-copy on. Only
   Scrolling and Record keep an adjustable selection with handles, confirmed with Enter, since finishing starts
   something long-running. The overlay's Enter hint shows only in those modes.
   **Esc** clears a selection that's being drawn or adjusted (and a drag in progress, so releasing the mouse then
   captures nothing); Esc again, or with nothing selected, cancels the capture. In Window mode Esc always cancels.
3. **Edit** opens Capta's markup editor (changed 2026-12-04; it used to open the default image app). The editor is
   `Editor.html` / `EditorLight.html` without the Ocula parts:
   - Tools: Select, Crop, Pen, Highlighter, Arrow, Box, Text, Numbered step, Pixelate and Eraser (keys V C P H A R T N
     B E), four mark colours (amber, `CaptaMarkupRed`, `CaptaMarkupBlue`, `CaptaMarkupWhite`), a 2/4/6/8 px width,
     undo and redo. The mockup's "Blur" tool is **Pixelate**: coarse blocks on a grid fixed to the image, because a
     blur can be undone (Decision 6). Text is an amber-style callout label, as in the mockup.
   - Marks are drawn in DIPs of the screen the capture came from, so 4 px looks the same on a 150% screen.
   - **Done**, the amber primary in place of "Send to Ocula", writes the marked-up image back to the capture, copies it
     and closes; the card reappears with it. Its menu has "Open in another app", the old Edit. Copy, Save as… and Pin
     work on the marked-up image without closing. Closing with marks that weren't kept asks first.
   - Side panel: Capture (source, window, mode, size, captured), the Personal info card (Undo / Redact again) and
     Text in image with Copy all. Status bar: zoom, size, format and the HDR badge.
   - Marks are SDR, so a marked-up capture has no HDR original; a crop alone keeps it.
4. **One theme file:** `src/Stirling.Shared/Themes/Colors.xaml`. There is no theme file in `design/`.
5. **Floating windows use a minimal shadow:** 2 px y-offset, 8 px blur, 22% black (`Interop.Shadow.Attach`). This
   overrides the mockups' `0 18px 44px` shadows. It applies to the toolbar, the after-capture card, the recording
   bar, the tray flyout and the tray menu. The transparent window margin around each panel is sized to match: 8 px left and right,
   4 px top, 8 px bottom (the 4 px blur plus the offset), so a window is no larger than its shadow needs. Pin
   windows and the capture overlay keep their deeper shadows.
6. **Personal info is redacted before the copy.** The "Personal info found" card from `Editor.html` appears in
   Capta's after-capture card, not in an editor (Capta has none, see Decision 3). On-device OCR finds email
   addresses, phone numbers and long digit runs (13 or more digits, for card-like numbers); they are covered with
   a solid black fill (not a blur, which leaves traces) before the clipboard, saves and Edit see the capture.
   The card says what was covered ("1 email address · redacted automatically") with **Review** (a switch per
   item) and **Undo** (which becomes "Redact again"). Off by default: a "Redact personal info" switch in Startup &
   shortcuts and in the overlay's Capture settings. Grab text and recordings are not touched.
7. **Window captures keep their shape.** Windows 11 windows are rounded, so a Window or Active window capture is
   transparent outside the corners (a PNG with alpha), not a rectangle with black corners. The cursor is not
   drawn unless "Include cursor in screenshots" is on (Startup & shortcuts, or the overlay's Capture settings; off by
   default). It then appears in window and full-screen captures; region captures never include it.
8. **The tray menu is compact and consistent** (`Views/TrayMenuWindow`, Capta's own window, not a MenuFlyout):
   - 32 px rows, 8 px padding above and below, 220–280 px wide, 10 px corners, `CaptaMenuSurfaceBrush`.
     Hover and pressed use `CaptaHoverOverlayBrush` / `CaptaPressedOverlayBrush`, so dark and light match.
   - Every row has the same 16 px icon column, so labels line up. "Start with Windows" has no icon of its own:
     its tick sits in that column.
   - Shortcut hints sit beside their labels, 12 px away, in the muted mono style (not at the far edge).
   - Order, with a divider at each `|`: Region, Window, Full screen, Record video, Repeat last region | Show
     toolbar | Start with Windows | Settings… | Check for updates | About Capta… | Exit.
   - "Print Screen still opens Snipping Tool" + a **Fix** link tops the menu while Windows owns the key. It
     wraps, never truncates.
   - Settings… opens Startup & shortcuts, which has a link to Color & HDR. "Set up Capta…" shows under
     Settings… only until first-run setup is done. "Check for updates" is hidden in Store builds. "Make
     pinned captures clickable" appears under Show toolbar while a pin is click-through.
9. **Updates are opt-out, local and passive** (website build only). Once a day in the background, and from the tray
   menu's "Check for updates", Capta reads the latest release from GitHub Releases (the public API: one GET, no
   account, no telemetry, its only network call). If it's newer than the running version a card says "Version 1.1.x
   is available" with **What's new** and **Download**, which open the release page in the browser. Capta never
   downloads or installs anything itself. Startup & shortcuts has an off switch. When running from the Microsoft
   Store (`Package.Current.SignatureKind == Store`) the check, the tray row and the switch are hidden and Settings
   says "Updates come from the Microsoft Store".
   When Integra installed Capta (it is in Integra's `installed.json`), Integra does the updating: there is no daily
   check, Settings says "Updates come from Integra" with an **Open Integra** link in place of the switch and Check
   now, and the tray menu's "Check for updates" opens Integra.
10. **The theme can be changed after setup.** Startup & shortcuts has an **Appearance** section (between Startup and
    Capture) with a "Theme" row: a System / Light / Dark segmented control, the same control and brushes as Color &
    HDR's highlight roll-off. System (the default) follows the Windows light or dark mode. Choosing one applies to every
    open Capta window at once (`ThemeService.SetTheme`). The first-run picker sets the same value. The capture overlay
    stays dark.

10. **"Save text found in captures" is a switch** (added 2026-10-16; not in the mockups). A row in Startup & shortcuts,
    in the Capture section beside "Redact personal info", with a one-line description in the same muted 12 px style. On by
    default, which is what Capta always did. Off: no OCR runs when a PNG is saved and the `Capta` metadata chunk has no
    `ocrText`, so image apps have nothing to index. It does not touch Grab text, Copy text or Redact personal info, which read the
    screen's text for their own purposes, and it is not in the overlay's Capture settings menu (it isn't a per-capture
    choice). Files already saved keep their text; Capta never edits a saved file.

11. **No Ocula** (2026-12-03). Ocula is discontinued, so the Ocula parts of the mockups are not built: no Send to Ocula
    button on the card, no "Open all captures in Ocula" in the tray, no Ocula setting in the overlay, and the first-run
    step 3 is just "Where captures go" (the capture folder).

12. **The capture delay counts down on screen** (2026-12-04; not in the mockups). While a 3, 5 or 10 second delay runs,
    a pill near the bottom of the screen under the cursor reads "Capturing in 3" with a **Cancel** button, styled like
    the recording bar (floating surface, minimal shadow, the number in the accent text colour, Cascadia Mono). It never
    takes focus, so a menu opened for the capture stays open; it is excluded from captures and closes before the capture
    runs. Cancel abandons the capture. Used by both delay routes: the toolbar or tray delay, and the overlay's delay menu.

13. **PNG is what Capta saves** (2027-01-01). This overrides `Hdr.html` and `07-colour-and-hdr.png`:
    - Save As always starts on PNG, whatever the HDR setting and the last choice. JPEG XR is second in the list, for
      captures with an HDR original.
    - "When capturing an HDR screen" has two options, **Tone-map to SDR** and **Save both**. Keep HDR is gone: its only
      effect was to start Save As on JPEG XR. Anyone who had it gets Save both, which still keeps the HDR original.
    - Save both never replaces a .jxr that is already there; the new one is "name (2).jxr".
    - Copy for chat stays a PNG: over 1 MB it is scaled to 85, 70, 60, then 50% of the chat size. Only if that is still
      over 1 MB is it a JPEG (quality 85), and the status line says "Copied for chat as JPEG".

14. **American spelling in what people see** (2027-01-01): "Color", "License". The mockups and the names in the code
    keep their spelling.

15. **The yellow border is explained once** (2027-01-01; not in the mockups). When Windows refuses a capture without its
    border (its "Screenshot borders" setting is off), a card like the update card says so after the first capture, above
    the after-capture card, with **Leave it** and **Open Windows setting** (`Views/BorderNoticeWindow`). Capta never
    changes that setting, and never shows the card again.

16. **Go back to Capta 1.1.5** (2027-01-02; not in the mockups). While the backup from before 1.2 is there, About in Startup &
    shortcuts has a row under Version: the title, a muted 12 px line, and a **Go back…** link, like "Open Integra". What
    follows are Windows' own message boxes, as when the move can't go on (`Services/Mover`).

## Visual rules

- **Fonts:** Segoe UI Variable Text for UI; Cascadia Mono for sizes, coordinates, hex values and shortcut keys.
- **Type:** section labels 11 px bold uppercase, letter spacing 0.08em, muted colour. Body 12.5–13.5 px. Dialog titles 20 px bold. First-run headings 26–30 px extra bold.
- **Accent:** amber `#FFB547` with `#1A1206` on top. Used for the primary action, the active tool, toggles that are on, and selection outlines. In the light theme, accent-coloured text and icons use `CaptaAccentTextBrush`.
- **Surfaces:** solid colours, not Mica. The floating toolbar and after-capture card use a near-opaque dark surface (`rgba(24,27,32,0.96)`) with a 1 px `#343A44` border and a soft shadow (minimal, see Decision 5); Acrylic is acceptable if it looks the same.
- **Corners:** windows 14 px, cards 12, buttons 10–11, floating toolbar and after-capture card 16, pills fully round.
- **Hit targets:** icon buttons 40–44 px square. Regular buttons 40 px tall.
- **Icons:** 1.8 px stroke line icons at about 18 px, matching the inline SVGs. Segoe Fluent Icons are fine where a close match exists.

## Per-screen checklist

**Floating toolbar** (one row, 6 px padding, 16 px corners)
drag grip · amber **New** button (Aperture glyph + "New") · dark inset group of icon-only mode buttons (Region active: soft-amber fill, amber icon; Window, Full screen, Freeform, Scrolling, Record) · **Repeat last region** icon button (greyed until a region has been captured) · divider · Delay dropdown ("Off") · Auto-copy toggle · "HDR → SDR" badge (shown only when a display is in HDR) · divider · keep-on-top (amber when on) · settings · hide to tray · close.

**After-capture card** (bottom right, 400 px wide, 14 px padding, 16 px corners)
Row 1: 96 × 60 thumbnail · green dot + "Copied to clipboard" (bold 14 px) with a muted line under it ("Region · 680 × 430 · tone-mapped from HDR") · dismiss ×.
Row 2: **Copy** split button (Copy + chevron opening the menu) · **Edit**, wide amber primary · Save and Pin as 44 × 40 icon buttons.
When personal info was redacted, a "Personal info found" block sits between row 1 and row 2 (`Editor.html`'s card: shield icon, "1 email address · redacted automatically", Review and Undo buttons; Decision 6).
Copy menu: Copy image (Ctrl+C, checked default) · Copy for chat (a smaller sRGB copy: long edge at most 1568 px, never scaled up, no metadata; a PNG of at most 1 MB, or a JPEG when none fits, Decision 13; status line "Copied for chat · 1568 × 980 · 412 KB") · Copy image as HDR · Copy text in image (Ctrl+Shift+C) · Copy as file · Copy file path · separator · "Copy automatically after capture" toggle.

**Capture overlay**
Dim `CaptaScrimBrush` outside the selection · 2 px amber frame · 8 white square handles with amber borders · thirds guides at 22% white · amber size badge with dark mono text above the top-left corner · circular 132 px loupe with white border, magnified pixels, amber crosshair and a centre-pixel box · readout pill below the loupe (coordinates · colour swatch · hex) · mode bar at the top matching the toolbar's modes · key hints under it (Space move, Shift square, Enter capture, Esc cancel). The mode bar and hints fade out (120 ms) while a selection is being dragged, so they never cover what is being selected, and return when the drag ends.

**Pin window**
Amber 2 px outline with offset and a deep shadow · resize corner mark · on hover, a bar above the top-right with opacity slider and %, click-through, copy, edit, unpin · hint text "Scroll to zoom · drag corner to resize · double-click to unpin".

## Behaviour the screens assume

- Starts with Windows (`windows.startupTask` in the package, a per-user `Run` entry in the plain program) and starts hidden in the tray; the toolbar appears only on request.
- Print Screen via a `WH_KEYBOARD_LL` hook. If `HKCU\Control Panel\Keyboard\PrintScreenKeyForSnippingEnabled` is 1, show the warning card and open `ms-settings:easeofaccess-keyboard`; never write that value.
- After capture, copy an SDR PNG to the clipboard automatically (on by default), then show the card.
- HDR: capture FP16 via Windows.Graphics.Capture, scale by `AdvancedColorInfo.SdrWhiteLevelInNits`, tone-map highlights, convert to sRGB.
- Pins are separate borderless always-on-top windows; click-through uses `WS_EX_LAYERED | WS_EX_TRANSPARENT`.
- Saved PNGs carry source app, window title, capture mode and OCR text in metadata for image apps. The OCR text is
  written only while "Save text found in captures" is on (Decision 10); the rest is always written.
