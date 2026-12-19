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

Last run: **41/41 passed** (Linux, .NET 8). New in v0.5: cycle-key states and the v0.5 migration.

The **phone remote page** was tested in headless Chrome (phone-sized, touch) against a stand-in server: PIN rejection, grid layout with a 2×2 tile, polling without duplicates, pressing a key (correct page/row/col sent) and switching page. The real server side (C#) wasn't run.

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
7. **Scene sets:** connect OBS, then open the **Scenes** tab.
   - Check that your scenes appear in the dropdowns.
   - Fill in the Default set, then make an "Apex" set (or any Steam game you own) and link the game with "+ Add".
   - Launch the game from Steam. Check that the status line shows it, the set switches and OBS goes to its Gameplay scene.
   - Put up BRB, then launch the game again. Check that BRB stays.
   - Close the game. Check that OBS goes back to Just Chatting.
   - Check that the role keys and the OBS scenes widget highlight the live scene.
   - If nothing happens when Steam runs a game, tell me. The registry value name is the one unverified part.
8. **New in v0.5:**
   - Setup wizard on first start
   - Twitch sign-in, "Test alert", clip / marker / ad / shoutout keys, title and category change when a game starts
   - Replay buffer (start it, then press Save replay), source / filter / virtual cam / studio mode keys
   - Mic meter (talk, check it moves) and Stream health while live
   - A hold-action key and the Volume cycle key on the Live page
   - Phone remote (Settings → Phone remote) and the icon browser (Icons… → All icons…)
9. **OBS:** connect it. On the Stream page, check the live preview and the LIVE / REC badges. Check that the BRB timer switches scenes.
10. **Integrations:** add a Web panel (for example Twitch popout chat), Webcam, Weather, Twitch, Minecraft (your server) and Proxmox (with an API token) widget.
11. **FPS:** start MSI Afterburner / RTSS and a game, and check that the FPS gauge and graph show values.
12. Restart the PC. Check that TouchDeck starts by itself and doesn't steal focus.

## With the touchscreen

1. Go to Settings → System → About → "Pen and touch".
   - "Touch support" means good.
   - "No pen or touch input" means the panel is acting as a mouse. Check that the "put my cursor back" fallback works (Settings → "Keep mouse cursor on its original monitor").
2. Run **Calibrate the screen… → Setup** so touches map to the small screen.
3. With Notepad focused on the main screen, tap deck keys:
   - [ ] Notepad stays focused
   - [ ] The cursor doesn't move (or, for mouse-type panels, comes straight back)
   - [ ] Hotkeys type into Notepad
4. In a game in borderless windowed mode, repeat. Then try exclusive fullscreen.
5. Check swiping, folders and Back, long-press to edit, mixer sliders, the seek bar, swipe-for-volume, and waking from the screensaver.

6. Verify cursor protection in Auto mode with the pointer on each other monitor, including a display left of the primary. Tap rapidly, swipe, hold a key, and drag a slider. Check that a real mouse can still cross onto the deck and click normally. Repeat after recovery and monitor hotplug.
7. From the tray, use Restart deck (repair touch + re-detect screen), approve Windows elevation, and confirm the deck returns to its intended screen. Use Check for updates and verify the release status or download prompt.

## Things to report
- Anything wrong, too small or too large on the 6" screen (screenshots help)
- Icons that show as empty boxes
- Widgets that show errors, with the message
- CPU or GPU use of TouchDeck in Task Manager while gaming, with animations set to Full and to Reduced
