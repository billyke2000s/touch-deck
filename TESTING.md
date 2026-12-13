# Testing

## Automated (any OS)

`dotnet run --project tests/LogicTests` covers:
- Config round trip
- v0.1 → v0.2 migration
- Span and overlap logic
- Default pages fit the grid
- Widget schemas
- Corrupt-import rejection
- Minecraft ping against a fake server
- Weather code mapping

Last run: **19/19 passed** (Linux, .NET 8).

Everything below needs Windows and hasn't been run yet. Note what fails and include `%APPDATA%\TouchDeck\error.log`.

## Before the screen arrives (preview window)

1. Run it. Check that the editor and a preview window open. There are four pages: Main, Apps, Widgets, Stream. If you ran v0.1, your own pages are kept and Widgets and Stream are added.
2. **Keys:** click them and check that the press animation plays. Media keys should work, and so should a hotkey key (test with Notepad focused).
3. **Widgets page:**
   - Play music and check Now playing (art, ⏮ ⏯ ⏭, drag the seek bar).
   - Check that the visualiser moves.
   - Drag the mixer sliders and tap an icon to mute.
   - Check the sensors and clock.
   - Start and stop the stopwatch.
4. **Editor:**
   - Change a cell's Type to each widget and resize it. Check the overlap message.
   - Drag tiles to move and swap them.
   - Make a toggle key, a macro key, and a folder page with an "Open folder" key.
   - Set a page to auto-show for a running app, switch to that app, and check that the deck follows.
5. **Settings:**
   - Try each background, the click sound, and each screensaver style (set idle to 15 s).
   - Set a weather city and a photo folder.
   - Export and then import your layout.
6. **Mic mute:** press "Mute mic", then check:
   - Windows Sound settings shows the mic muted, and Discord and OBS show no input
   - The key shows a red slash
   - Pressing it again unmutes
   - Muting from Windows itself also updates the key within about a second
7. **OBS:** connect it. On the Stream page, check the live preview and the LIVE / REC badges. Check that the BRB timer switches scenes.
8. **Integrations:** add a Web panel (for example Twitch popout chat), Webcam, Weather, Twitch, Minecraft (your server) and Proxmox (with an API token) widget.
9. **FPS:** start MSI Afterburner / RTSS and a game, and check that the FPS gauge and graph show values.
10. Restart the PC. Check that TouchDeck starts by itself and doesn't steal focus.

## With the touchscreen

1. Go to Settings → System → About → "Pen and touch".
   - "Touch support" means good.
   - "No pen or touch input" means the panel is acting as a mouse. Check that the "put my cursor back" fallback works (Settings → "If the panel acts like a mouse").
2. Run **Calibrate the screen… → Setup** so touches map to the small screen.
3. With Notepad focused on the main screen, tap deck keys:
   - [ ] Notepad stays focused
   - [ ] The cursor doesn't move (or, for mouse-type panels, comes straight back)
   - [ ] Hotkeys type into Notepad
4. In a game in borderless windowed mode, repeat. Then try exclusive fullscreen.
5. Check swiping, folders and Back, long-press to edit, mixer sliders, the seek bar, swipe-for-volume, and waking from the screensaver.

## Things to report
- Anything wrong, too small or too large on the 6" screen (screenshots help)
- Icons that show as empty boxes
- Widgets that show errors, with the message
- CPU or GPU use of TouchDeck in Task Manager while gaming, with animations set to Full and to Reduced
