# Testing checklist

Nothing here has been run on Windows yet. Work through these in order and note what fails. Include `%APPDATA%\TouchDeck\error.log` if anything crashes.

## Before the screen arrives (preview mode)

1. Run `TouchDeck.exe`. Check that the editor opens and a **preview window** shows the deck.
2. Click keys in the preview with the mouse. Check that the press animation plays and actions run. Media keys should control Spotify or YouTube.
3. Play music. Check that the **Now playing** key shows the title and album art, and that the progress bar moves.
4. Check the CPU / GPU / RAM keys. The GPU key should show usage and °C on your RTX 3070.
5. Settings → Screensaver → 15 seconds. Wait. Check that the dashboard fades in, then click to wake it up. Try each style.
6. OBS: enable the WebSocket server, enter the password, and press Connect. The header should say "connected". Try the Go live (test with a dummy stream or recording), Record, Scene and Mute keys. Check that the red dot pulses while recording.
7. Editor: edit a key, drag keys to swap them, add, rename and move pages, and check the Hotkey recorder. Close TouchDeck and reopen it. Check that everything is still there.
8. Tray icon: Edit keys, Settings, Restart deck, Exit.
9. Restart the PC. Check that TouchDeck starts by itself and doesn't steal focus.

## With the touchscreen

1. **What does Windows think it is?** Go to Settings → System → About → "Pen and touch".
   - "Touch support with N touch points" means good, everything should work.
   - "No pen or touch input" means the panel is probably acting as a USB mouse. Tell me. The fix is to read the device directly (raw input), and I'll need to know.
2. Run **Calibrate the screen for pen or touch input → Setup** so touches map to the small screen.
3. Check that the deck appears fullscreen on the small screen (not in a preview window) and the key text is crisp and sized right.
4. Open Notepad on the main screen, click into it, then tap a deck key:
   - [ ] Notepad stays focused (its title bar stays active)
   - [ ] The mouse cursor does **not** move to the touchscreen
   - [ ] A hotkey key (try "Type text") types into Notepad
5. In a game in borderless windowed mode, repeat. Then try exclusive fullscreen and note whether the game minimises.
6. Swipe left and right to change pages. Long-press a key to check that the editor opens on the main monitor.
7. Leave it idle. Check that the screensaver appears and a tap wakes it without triggering a key.

## Things to report back

- Anything that looks wrong or too small or big on the 6" screen (screenshots help)
- Any icon that shows as an empty box (some Segoe glyph codes differ between Windows 10 and 11)
- Whether OBS buttons reflect the right state
