# TouchDeck

A touchscreen command centre for Windows: stream-deck keys, live widgets and an animated screensaver, on a small HDMI + USB touchscreen. Touching it **doesn't take focus from your game** and **doesn't move your mouse**.

> **Status: v0.5, untested on real hardware.** It was built on Linux for Windows x64. The cross-platform logic tests pass (`tests/LogicTests`). The app itself has **not been run on Windows or with the touchscreen yet**. See [TESTING.md](TESTING.md).

## Touchscreen stops responding after reboot?

In **Settings > Touchscreen recovery**, enable **Restart touchscreens when TouchDeck starts**. If Start TouchDeck with Windows is enabled, repair runs shortly after Windows login. Approve the Windows administrator prompt. You can also use **Restart deck and touchscreens (admin)** in Settings or **Restart deck (repair touch + re-detect screen)** in the tray menu. The tray also has **Check for updates**. The repair targets only present standard HID touchscreen collections, not USB hubs, keyboards, mice or display calibration. Some hardware faults or vendor-specific non-HID panels may still require physically reconnecting the USB cable.

## What's in it

### Layout
- The grid is 6 × 3 by default and changeable up to 10 × 8. Each tile is either a **key** or a **widget**, and widgets can span several cells.
- **Pages:** swipe left or right, with drag-follow. **Folder pages** are opened with a key and closed with Back or a right swipe.
- **Per-game pages:** a page can say "show me when `cs2` / `FortniteClient-Win64-Shipping` is in front". The deck jumps there and comes back when you leave the game.
- **Editing:** long-press any tile on the touchscreen, or right-click it with a mouse, and the editor opens on your main monitor. You can drag tiles to move or swap them, and copy and paste them.

### Scene sets and game auto-switching
- Make a **scene set** per game or overlay pack (Apex, Christmas…) in the **Scenes** tab. For each role (Gameplay, Starting Soon, BRB, Ending, Just Chatting, plus your own), pick the OBS scene by hand. Empty roles use the default set. Each set can have its own transition.
- **Role keys** follow the active set: one "BRB" key shows Apex BRB while playing Apex and Christmas BRB when the Christmas set is on.
- **Steam detection:** TouchDeck reads Steam's own running-game status (`HKCU\Software\Valve\Steam\RunningAppID`) [the value name comes from common usage, not official docs]. Non-Steam games are linked by program name.
- **Auto-switching:**
  - Launching a linked game activates its set and shows its Gameplay scene. It never interrupts Starting Soon / BRB / Ending.
  - Closing the game goes back to the default set and your chosen role (or stays).
  - Optional "only while live".
  - Experimental: create a Game Capture scene in OBS for a new Steam game.
- The **OBS scenes** widget shows the active set's roles (plus a set switcher), or every OBS scene live.

### Twitch
- One-time setup: dev.twitch.tv/console → Register Your Application. Use any name, OAuth Redirect URL `https://localhost` (the console rejects http even though Twitch's [Device Code Flow docs](https://dev.twitch.tv/docs/authentication/getting-tokens-oauth/#device-code-grant-flow) show `http://localhost:3000`; TouchDeck never uses it, sign-in is by code with no redirect), Category Application Integration, **Client Type: Public**. Paste the Client ID into Settings → Twitch and press **Sign in**. You approve a code at twitch.tv/activate, so TouchDeck never sees your password.
- **Keys:** clip that, stream marker, run ad, shoutout, set title/category.
- **Local Clip Bookmark:** available on the Apps page (or select it as any key's action). Logs the press date/time, active OBS stream and recording timecodes, and program scene to `%APPDATA%\TouchDeck\ClipBookmarks\bookmarks.jsonl`. The **timestamp + OBS screenshot** action additionally saves one 960px-wide JPEG of the OBS program scene when pressed. With OBS disconnected, the wall-clock time is still saved. No video recording or replay buffer is required.
- **Alerts on the deck:** follows, subs/gifts, bits and raids, with sound, even over the screensaver.
- **Auto title and category:** each scene set can have a Twitch title and category. When a game activates its set, your stream info updates. If a set has no category, the game's name is used.

### Phone remote
Settings → Phone remote → on. Open the address it shows on your phone (same Wi-Fi) and enter the PIN. Allow TouchDeck through Windows Firewall on **Private** networks when asked. Keys look exactly like the deck.

### Keys
- **Actions:**
  - Hotkeys (sent to your game as scan codes), type text, open a program, file or website
  - Media and volume
  - **Mute mic everywhere** (mutes the microphone in Windows, so Discord, OBS and games all go silent)
  - OBS: scene, stream, record, mute a source (OBS only)
  - Pages, folders and Back, show the screensaver
  - **Macros:** several steps written as a small script (see below)
- **Hold actions:** holding a key for ½ s runs a second macro (e.g. tap = Gameplay scene, hold = BRB + mute). Holding 2.5 s still opens the editor.
- **Cycle keys:** several states with their own look and steps, e.g. a Quiet / Normal / Loud volume key.
- **Toggle keys:** an off look and an on look (label, icon, colour), and optionally a different action when switching off.
- **Swipe for volume:** swipe up or down on a key to change PC volume.
- **Icons:** Segoe icons, emoji, any image, **animated GIFs**, or the program's own icon automatically for "Open program" keys.
- **Live key faces:** clock, CPU, GPU, RAM, now playing.

### Widgets
| Widget | What it does |
|---|---|
| Now playing | Album art, song, ⏮ ⏯ ⏭, and a **seek bar you can drag** |
| Audio visualiser | Bars, mirror or wave, moving to whatever your PC plays |
| Volume mixer | A touch slider per app (Discord, Spotify, the game…) plus master. Tap an icon to mute |
| PC sensors | CPU, GPU, GPU °C, RAM, VRAM, FPS, network, as gauges, bars or numbers |
| History graph | The last 90 s of CPU / GPU / FPS |
| Clock | Digital or analog |
| OBS preview | A live view of your program scene (or any source), with LIVE / REC badges |
| Web panel | Any web page: Twitch chat, StreamElements alerts, Proxmox, Crafty… |
| Webcam | Camera preview, shared with OBS |
| Weather | Current weather and forecast (Open-Meteo, free, no account) |
| Timer | Countdown, stopwatch, or **BRB**, which switches OBS to your BRB scene and back when it ends |
| Photo frame | Slideshow from a folder |
| Twitch stats | Live or offline, viewers, uptime, title (via DecAPI) |
| Minecraft server | Players online and names, MOTD, ping, icon. No plugin needed |
| Proxmox | Node CPU and RAM gauges, uptime, VMs and containers (API token) |
| OBS scenes | Role buttons for the active scene set plus a set switcher, or every OBS scene live |
| Mic meter | Live mic level in dB with peak hold. Tap it to mute everywhere |
| Stream health | Live time, bitrate, dropped frames, congestion, OBS FPS and CPU. Turns red when frames drop |

### Screensaver
Styles are **Dashboard** (clock, music, weather, gauges, graph), **Now playing**, **Audio visualiser**, **Sensor panel**, **Photo frame**, **Big clock**, **Auto**, or **Cycle** (rotates through them). A tap wakes it without pressing anything.

### Look and feel
- Backgrounds: accent glow, animated aurora, solid colour or your own image.
- Accent colour, an optional click sound (built-in or your own file), and animations set to Full, Reduced or Off.
- Export and import your whole layout.

## Macro script

One step per line:

```
key Ctrl+Shift+M          # press a hotkey
type gg wp                # type text
wait 500                  # milliseconds
launch C:\Games\thing.exe -args
url https://twitch.tv
media playpause           # next / previous / stop / volumeup / volumedown / mute
volume 40                 # set PC volume to 40 %
mic toggle                # mic mute / mic unmute (Windows-wide)
if live: role BRB         # conditions: live, recording, muted, obs, game, game Apex, set X, scene X
if not live: media playpause
powershell Start-Process notepad   # also: cmd <command>  (runs hidden)
obs.scene BRB             # one exact scene
role BRB                  # the active scene set's BRB scene
set Christmas             # make a scene set active
obs.mute Mic/Aux
obs.stream                # also obs.record
page next                 # page prev / page 3 / folder 4 / back
screensaver
```

## How "no focus / no mouse" works

1. The deck window has `WS_EX_NOACTIVATE` and answers `WM_MOUSEACTIVATE` / `WM_POINTERACTIVATE` with "don't activate". Touching it never makes it the active window.
2. Touches arrive as `WM_POINTER` messages. TouchDeck handles them and never passes them to `DefWindowProc`, to avoid mouse promotion. If Windows or a driver moves the cursor anyway, the last position outside the deck is restored during native touches and for a short period after release.
3. **If the panel acts like a mouse** (no touch support in Windows), Windows moves the cursor anyway. TouchDeck detects touch-promoted mouse input or a rapid cursor jump and restores the last position on another monitor after release. If a particular panel is not detected in Auto mode, choose Always restore cursor after deck input. Limitations of this mode:
   - The game still sees a mouse click.
   - If the game locks the cursor to its window, touches may land in the game.

Refs: Raymond Chen, *How can I prevent the mouse from moving in response to touch input?* and *How can I have a window that rejects activation but still receives pointer input?* (The Old New Thing).

## Install / run

1. Extract `TouchDeck.exe` somewhere permanent, for example `C:\Tools\TouchDeck\`, and run it. It needs Windows 10 (2004) or 11, x64. There's nothing else to install.
2. SmartScreen may warn because the exe isn't signed. Click *More info → Run anyway*.
3. Settings are saved in `%APPDATA%\TouchDeck\config.json`, and errors go to `error.log` in the same folder.

### Touchscreen setup (one time)
- Plug the screen's USB into the PC with a **data** cable.
- Run **"Calibrate the screen for pen or touch input" → Setup…** so touches land on the small screen.
- Set the small screen as an extended display, and keep your main monitor as main display.
- Switch the sound output back if Windows moved it to the screen's speaker.
- Use **borderless windowed** mode in games if you can.

### Feature setup notes
- **OBS:** OBS 28+ → Tools → WebSocket Server Settings → Enable. Put the port and password into Settings → OBS.
- **FPS:** needs **RivaTuner Statistics Server** running (it comes with MSI Afterburner). The reader uses RTSS's shared-memory layout as other open-source tools do, which hasn't been checked against official docs.
- **Web panel:** needs the Microsoft Edge WebView2 Runtime, which is already on Windows 11 and most Windows 10 PCs. It's view-only by default. "Interactive" lets you tap the page, but that can move your cursor. It is hidden during page swipes and the screensaver because Windows can't animate it.
- **Webcam:** Windows Settings → Privacy → Camera → allow desktop apps.
- **Proxmox:** create an API token (Datacenter → Permissions → API Tokens) with at least `PVEAuditor` on `/`. The secret is stored encrypted for your Windows user (DPAPI).
- **Twitch:** uses the public DecAPI service. If it's down, the widget shows "?".
- **Hotkeys to elevated games:** if a game runs as administrator, run TouchDeck as administrator too.
- **F13–F24** don't exist on normal keyboards, so they're perfect for binding in Discord or OBS without clashes.

## Build from source

Requires the .NET 8 SDK. It also builds on Linux/macOS via `EnableWindowsTargeting`.

```
dotnet publish src/TouchDeck.csproj -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o publish
dotnet run --project tests/LogicTests        # logic tests (any OS)
```

On GitHub, `.github/workflows/build.yml` builds the exe on every push. Publishing a GitHub release (e.g. tag `v0.5.1`) builds the exe and attaches it to that release. TouchDeck checks `billyke2000s/touch-deck` releases for updates (changeable in Settings → Updates).

## Download
Get the latest `TouchDeck.exe` from the [Releases page](https://github.com/billyke2000s/touch-deck/releases).

### Code map
| Path | What |
|---|---|
| `src/Core/Config.cs` | Settings model, defaults, migration, JSON load/save/import, DPAPI secrets |
| `src/Core/WidgetSchemas.cs` | Every widget's name, default size and options (drives the editor) |
| `src/Core/InputSender.cs`, `Native.cs`, `AutoStart.cs` | SendInput, Win32 interop, start with Windows |
| `src/Services/` | OBS websocket, media (now playing / seek), audio (NAudio: mixer and visualiser), stats (NVML / counters), FPS (RTSS), weather, Minecraft ping, Proxmox, Twitch, macros, sounds, foreground watcher, icons |
| `src/UI/DeckWindow.cs` | The touchscreen window: no-activate, WM_POINTER, pages, folders, swipe, per-game pages, idle, mouse-panel fallback |
| `src/UI/TileView.cs`, `KeyView.cs`, `Widgets/` | Tile base and touch routing, keys, all widgets |
| `src/UI/AmbientView.cs` | Screensaver styles |
| `src/UI/EditorWindow.xaml(.cs)` | Layout editor and settings |
| `tests/LogicTests` | Cross-platform tests for config, layout and Minecraft ping |
