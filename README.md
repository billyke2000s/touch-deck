# TouchDeck

A stream deck for a small HDMI + USB touchscreen on Windows. Touching it **doesn't take focus from your game** and **doesn't move your mouse**.

> **Status: v0.1, untested on real hardware.** It was built and compiled on Linux for Windows (x64). It has not been run on Windows or with the touchscreen yet. See [TESTING.md](TESTING.md) for what to check first.

## Features

- **Keys:** a grid (6 × 3 by default, up to 10 × 8) with multiple pages. Swipe left or right to change page.
- **Actions:**
  - Hotkeys (sent to the focused window, which is your game)
  - Type text
  - Open a program, file or website
  - Media and volume
  - OBS: switch scene, start/stop stream or recording, mute/unmute a source
  - Page navigation and "show screensaver"
- **Live keys:** clock, CPU, GPU usage and temperature, RAM, and now playing (album art and progress; tap to play/pause).
- **Screensaver:** shows after a set idle time. Styles are Dashboard (clock, music card, CPU/GPU/RAM/VRAM gauges, CPU/GPU history graph, network speed), Now playing (blurred album-art background), Big clock, or Auto.
- **Animations:** touch ripples, press bounce, swipe with drag-follow, animated gauges, drifting background, pulsing LIVE/REC dots. Set to Full, Reduced or Off.
- **Editing:** long-press a key on the touchscreen, or right-click it with a mouse, and its editor opens on your main monitor. Drag keys to swap them. Copy and paste keys.
- **Tray and startup:** sits in the system tray and starts with Windows (both can be turned off).
- **Preview mode:** with no touchscreen plugged in, the deck appears as a normal window so you can try it now.

## How "no focus / no mouse" works

1. The deck window has the `WS_EX_NOACTIVATE` style and answers `WM_MOUSEACTIVATE` / `WM_POINTERACTIVATE` with "don't activate". Touching it never makes it the active window.
2. Touches arrive as `WM_POINTER` messages. TouchDeck handles them itself and never passes them to `DefWindowProc`. That function is what turns touches into mouse movement, so the cursor stays where it is.

Refs: Raymond Chen, *How can I prevent the mouse from moving in response to touch input?* and *How can I have a window that rejects activation but still receives pointer input?* (The Old New Thing).

**Caveat:** this only works if Windows sees the screen as a **touchscreen**. Some cheap panels report themselves as a USB **mouse** instead. In that case touches still work and focus still stays on the game, but the cursor will jump to the deck. See TESTING.md step 1.

## Install / run

1. Copy `TouchDeck.exe` anywhere, for example `C:\Tools\TouchDeck\`. Don't run it straight from Downloads if you want auto-start to keep working after you clean that folder up.
2. Run it. It needs Windows 10 (2004) or Windows 11, x64. No .NET install is needed because it's self-contained.
3. Windows SmartScreen may warn because the exe isn't code-signed. Click *More info → Run anyway*.
4. The editor opens on first run. Settings are saved in `%APPDATA%\TouchDeck\config.json`. Errors are logged to `error.log` in the same folder.

### Touchscreen setup (one time)

- Plug the screen's **USB into the PC** using a **data** cable. HDMI only gives a picture.
- Run **"Calibrate the screen for pen or touch input"** from the Start menu, go to **Setup…**, and follow the prompts. This makes touches land on the small screen and not your main monitor.
- Set the small screen as an **extended** display, not duplicated, and keep your main monitor as **main display**.
- If Windows switched your sound to the screen's speaker, switch it back in Sound settings.
- Play games in **borderless windowed** mode if you can. Exclusive fullscreen can minimise when you touch another screen on some setups.

### OBS

OBS 28+ has the WebSocket server built in. Go to **Tools → WebSocket Server Settings**, tick **Enable**, then put the port (default 4455) and password into TouchDeck **Settings → OBS Studio**. The password is stored encrypted with Windows DPAPI for your user.

## Good to know

- **Hotkeys to games:** keys are sent as scan codes and held ~40 ms so games that poll once per frame still register them. If a game runs **as administrator**, Windows blocks input from non-admin apps. In that case, run TouchDeck as admin too.
- **F13–F24** don't exist on normal keyboards, so they never clash with game binds. Bind them in Discord, OBS and similar apps, then use them on keys.
- **GPU stats** use NVIDIA's NVML (comes with the driver) for usage, temperature and VRAM. Other GPUs fall back to Windows' GPU counters (usage and VRAM, no temperature).
- **CPU temperature** isn't shown. It needs a kernel driver, which this app deliberately doesn't install.
- **Win+L** can't be sent by apps, so the default "Lock PC" key runs `rundll32 user32.dll,LockWorkStation` instead.

## Build from source

Requires the .NET 8 SDK. It also builds on Linux/macOS thanks to `EnableWindowsTargeting`.

```
cd src
dotnet publish -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:EnableCompressionInSingleFile=true -o ../publish
```

### Code map

| Path | What |
|---|---|
| `src/Core/Config.cs` | Settings model, default keys, JSON load/save (atomic, backs up corrupt files) |
| `src/Core/Native.cs` | Win32 / NVML interop |
| `src/Core/InputSender.cs` | Hotkey parsing and SendInput |
| `src/Core/AutoStart.cs` | Start with Windows (HKCU Run key) |
| `src/Services/` | OBS websocket client, now playing (Windows media controls), system stats, action runner |
| `src/UI/DeckWindow.cs` | The touchscreen window: no-activate, WM_POINTER handling, pages, swipe, idle |
| `src/UI/DeckButtonView.cs` | A key and its live tiles and animations |
| `src/UI/AmbientView.cs` | Screensaver |
| `src/UI/EditorWindow.xaml(.cs)` | Key editor and settings |
| `src/AppHost.cs`, `src/App.xaml(.cs)` | App startup, tray, shared services |
