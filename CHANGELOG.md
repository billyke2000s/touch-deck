# Changelog

## 0.7.1
- **Clip Bookmark:** one-press local date/time and OBS stream/recording timestamps; optional single OBS scene screenshot. No replay buffer, continuous capture or Twitch login required. Existing layouts receive a button only if the Apps page has a free cell; either action can be assigned in the editor.

## 0.7.0
- **Status tab** (editor → Status): green/red checks for screens, deck screen and why it was chosen, touchscreen mapping, mouse wall (hook + screen-edge lock), windows-off-deck guard, OBS, Twitch, updates and backups, plus the last 80 lines of error.log. **Copy status + error log** puts it all on the clipboard for troubleshooting.
- **Automatic layout backups:** a copy of your layout and settings at most every 10 minutes while you change things, newest 10 kept (in the settings folder under backups). Restore from the Status tab; your current setup is saved first.
- **Twitch chat widget:** read-only chat (anonymous, no sign-in needed to read), newest at the bottom with each person's chat colour; deleted messages and timeouts disappear. Hold a message to shout out its sender (needs Twitch sign-in). Defaults to your own channel. Tested against live Twitch chat.
- **Night dimming:** darken the deck between two times (e.g. 23:00 to 07:00), with adjustable darkness, fading in and out. Settings → Look & feel.

## 0.6.9
- **Update pop-up on the deck:** when a new version is out, a card appears on the touchscreen with Install now / Later. Install downloads, verifies and restarts with a progress percentage. Later hides it for that version until TouchDeck restarts. It never appears while you're streaming or recording; it waits until you stop.
- TouchDeck now checks for updates every 6 hours while running, as well as at startup.

## 0.6.8
- **LIVE strip:** a thin strip across the top of the deck and the screensaver while OBS is streaming: "● LIVE 1:23:45 · 42 viewers". Live/offline comes from OBS (instant); viewers from Twitch when signed in (every 60 s). Turns amber with "DROPPING FRAMES" if more than 1% of frames dropped in the last second or the connection is congested (held 5 s). Grey "● REC" with a timer when only recording. Pages move down to make room, so nothing is covered. Settings → Look & feel to turn it off.
- Now-playing screensaver: CPU / GPU / RAM line is about 40% bigger and brighter.

## 0.6.7
- **Scene icon picker: far more icons and scrolling.** ~90 hand-picked stream icons first, then every other icon in Windows' icon font. Drag up/down to scroll; the bottom row is cut off at about 10% so you can see there's more. The header shows how many icons there are.

## 0.6.6
- **Scenes page shows OBS's own scenes.** The Scenes widget now defaults to every scene OBS reports, updated live as you add or rename scenes. No matching needed (the old roles view is still an option for automatic game switching). Existing default Scenes pages are switched over.
- **Hold a scene to give it an icon.** An icon picker opens right on the deck; tap an icon, "No icon", or Cancel. Icons are saved per scene.
- Widgets can now handle press-and-hold themselves; holding anywhere else still opens the editor.

## 0.6.5
- **Smoother OBS preview:** default 15 updates a second (was 4), up to 30. Frames are decoded off the UI thread so the rest of the deck doesn't stutter, and the request is capped at the tile's size. Tiles still on the old default of 4 are moved to 15.

## 0.6.4
- **About tile:** the last tile on the Main page now shows your TouchDeck version and a small thank-you / credit. Tapping it does nothing. Existing setups: the default "More" key there is swapped for it (a key you customised is left alone). It's also in the widget list, and the credit line is editable.

## 0.6.3
- Page dots only count pages that have something on them (empty pages are skipped when swiping), and the current page's name shows next to the dots.

## 0.6.2
- Twitch setup text: use `https://localhost` as the OAuth Redirect URL. Twitch's console now rejects http redirect URLs ("Redirect URIs must use HTTPS protocol"), even though its docs still show http://localhost:3000. The value is never used by TouchDeck.

## 0.6.1
- **Updates install inside the app.** Check for updates (tray or Settings → Updates) now downloads the new TouchDeck.exe, checks it against GitHub's SHA-256 checksum, swaps it in and restarts, with no web page. If TouchDeck's folder isn't writable (e.g. Program Files) it says so and offers the release page instead.

## 0.6.0
- **Updates work:** every version bump pushed to GitHub now publishes a GitHub release with the exe automatically, so Check for updates finds it.
- Check for updates says "No releases published yet" instead of an error when a repo has none.
- Includes everything since 0.5.0: cursor wall (ClipCursor), apps kept off the deck screen, deck locks on to the HID touchscreen, touchscreen recovery, Twitch setup text matching Twitch's docs.

## 0.5.9
- **Cursor wall rebuilt on ClipCursor.** The low-level hook alone could be silently dropped by Windows when it times out (documented for Windows 7+, e.g. under heavy game load), letting the mouse onto the deck. The cursor is now confined with ClipCursor to the area of your other screens (enforced by Windows itself), re-applied within 100 ms whenever a game or app releases it, and never overriding a game's own clip that already keeps off the deck. The hook stays as a second layer and is reinstalled every 5 s; mouse moves injected by mouse software no longer bypass it. ClipCursor is skipped if the screen layout makes a single rectangle impossible, or if the panel is forced to mouse mode. The chosen mode is written to error.log.

## 0.5.8
- Twitch setup text now matches Twitch's Device Code Flow docs exactly: OAuth Redirect URL `http://localhost:3000`, Client Type Public.

## 0.5.7
- Twitch setup text: the OAuth Redirect URL Twitch asks for is never used by TouchDeck (device code sign-in). Use https://localhost (the console rejected http://localhost for a user).

## 0.5.6
- **Other apps' windows can't sit on the deck screen.** Any window that opens on, is moved to, or is activated on the touchscreen is moved to the screen your mouse is on (keeping size and maximised state). Taskbars, desktop, Start and menus are left alone. Always on.

## 0.5.5
- Apps, files and links launched from the deck open on the screen your mouse is on, not the deck (ShellExecuteEx monitor hint). Apps that remember their own window position still reopen where they were.

## 0.5.4
- **Deck locks on to the touchscreen.** On Auto-detect, TouchDeck asks Windows which monitor the HID touchscreen is mapped to and puts the deck there; it only falls back to guessing by screen shape if no touchscreen is found. Plugging the touchscreen's USB in later moves the deck automatically.
- Settings and the setup wizard show how the deck screen was chosen, and warn (with the fix) if Windows has linked the touchscreen to the main screen.

## 0.5.3
- **Mouse can no longer go onto the deck screen.** A low-level mouse hook acts as a wall around the deck monitor: a real mouse slides along its edge instead of crossing. Always on. Touch input is unaffected. If the cursor ever ends up on the deck (e.g. at startup), it's moved back to the nearest other screen.

## 0.5.2
- System tray: one Restart deck command repairs HID touchscreens and re-detects the display. Added Check for updates (opens the release download page when newer).
- Cursor protection now covers native touch and delayed mouse promotion, as well as mouse-emulating panels. Normal mouse travel onto the deck is distinguished from rapid jumps.

## 0.5.1
- Optional touchscreen recovery on startup and manual repair in Settings / system tray. Discovers connected standard HID touchscreens by their HID usage, without vendor-specific IDs; requires administrator approval.

## 0.5.0
- **Twitch:**
  - Sign in with a code at twitch.tv/activate (device code flow, your own free Public app Client ID). Tokens are stored encrypted.
  - Keys: **clip that**, **stream marker**, **run ad**, **shoutout**, **set title / category**.
  - **Alerts on the deck** (follows, subs, gifts, bits, raids) via EventSub WebSocket, with sound. They show even over the screensaver.
  - **Auto title / category** when a game's scene set activates. The game name is used as the category if the set has none.
- **OBS:** keys for save replay, start/stop replay buffer, show/hide a source, filter on/off, virtual cam, studio mode. Key borders show their live state.
- **New widgets:**
  - **Mic meter** shows the Windows mic or an OBS source, in dB with peak hold. Tap it to mute everywhere.
  - **Stream health** shows live time, bitrate, dropped frames, congestion, OBS FPS and CPU, and turns red when frames drop.
- **Keys:**
  - **Hold actions:** hold ½ s to run a second macro. Holding 2.5 s still opens the editor.
  - **Cycle keys:** several states, and each press moves to the next state and runs its steps.
  - **Conditional macro lines:** `if live:`, `if not game:`, `if set Christmas:`, `if muted:`, `if scene BRB:`.
  - New macro commands: `powershell <command>` and `cmd <command>` (both run hidden).
- **Phone remote:** your deck in your phone's browser on the same Wi-Fi, protected by a 6-digit PIN with lockout after 5 wrong tries. Keys are rendered by the real deck code, so they look identical.
- **Setup wizard** on first run, covering screen, OBS, Twitch, phone and startup.
- **Icon browser** with every icon in the Windows icon font.
- **Update checker** for a GitHub repo you set.
- New **Live** page with example tiles and keys. Your pages are kept.

## 0.4.0
- **Scene sets** (you assign everything yourself in the new **Scenes** tab):
  - Each set says which OBS scene plays each role (Gameplay, Starting Soon, BRB, Ending, Just Chatting, plus any custom roles you add) for one game or overlay pack.
  - A set can have its own OBS transition.
  - Roles left empty fall back to the default set.
- **Role keys:** a "BRB" key shows the active set's BRB scene. There are also keys to switch set.
- **Steam game detection:** TouchDeck reads Steam's own "game running" status. Non-Steam games are linked by program name.
- **Auto scene switching:**
  - A linked game starting activates its set and switches to its Gameplay scene.
  - It never interrupts Starting Soon / BRB / Ending.
  - When the game closes, it goes back to the default set and the role you choose (or stays put).
  - Optional "only while live/recording".
  - Optional (experimental): create a scene with Game Capture for a new Steam game.
  - Optionally jumps to the game's deck page too.
- **OBS scenes widget:** big buttons for the active set's roles plus a set switcher, or every OBS scene loaded live. It updates when you add or rename scenes in OBS.
- An optional "Fill empty roles from scene names" button. It only runs when you press it.
- New macro commands: `role BRB`, `set Christmas`.
- The default scene keys become role keys, and a new **Scenes** page is added (migration keeps your own keys).

## 0.3.0
- **Mute mic now mutes your microphone in Windows**, so it's silent for every app (Discord, OBS, games, browsers). It mutes both the default and the default communications mic. The key shows a red slash and border while muted, and stays in sync if you mute some other way.
- OBS-only muting is still available as "OBS only: mute / unmute a source".
- Existing default "Mute mic" keys are switched over automatically. Your own OBS mute keys are left alone.
- New macro command: `mic mute | mic unmute | mic toggle`.

## 0.2.0
- **Layout engine:** tiles can be keys or widgets spanning several cells. The editor builds a widget's options from its schema.
- **New widgets:** now playing (with seek and controls), audio visualiser, volume mixer, PC sensors, history graph, clock (digital or analog), OBS preview, web panel, webcam, weather, timer/stopwatch/BRB, photo frame, Twitch stats, Minecraft server, Proxmox.
- **Keys:** toggle keys, macro scripts, folder pages with Back, swipe-for-volume, automatic program icons, animated GIF icons.
- **Per-game pages:** the deck jumps to a page while its game is in front.
- **Screensaver:** new Visualiser, Sensor panel, Photo frame and Cycle styles, plus a weather line on the Dashboard.
- **Look:** aurora, solid or image backgrounds, and an optional click sound (built-in or your own file).
- **Export/import:** layout files, with an automatic backup before import.
- **Mouse-type touch panels:** the cursor is put back after each touch.
- FPS from RTSS shared memory.
- The deck rebuild is debounced while you type in the editor.
- Config migration from v0.1 keeps your pages and adds the Widgets and Stream pages.
- Cross-platform logic tests (`tests/LogicTests`) and a GitHub Actions build workflow.

## 0.1.0
- First version: a 6 × 3 key grid with pages, hotkeys, launch, URLs, media, OBS, live key faces, the screensaver (dashboard, now playing, clock), a no-focus/no-mouse touch window, the editor, the tray and start with Windows.
