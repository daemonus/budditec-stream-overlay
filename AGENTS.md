# Budditec Stream Overlay - Agent Notes

Desktop overlay (not an OBS source) that shows chat and stream status on top of games, for the streamer
only. It only reads from OBS. Windows first, plus macOS and Linux (X11/XWayland); README's "Platform support"
lists the limits. Built with Avalonia; a Tauri prototype was compared and dropped (kept at the
`tauri-prototype` git tag).

## Layout

- `src/Budditec.Overlay.Core` - UI-free: chat models (`ChatMessage` with text/emote fragments), `ChatStyle`,
  settings store, Twitch IRC / Kick / YouTube chat clients (created by `ChatSources`) + 7TV/BTTV/FFZ emotes,
  obs-websocket v5 client and `ObsMonitor`. `OverlayRuntime` owns settings (`Apply` validates via
  `OverlaySettings.Validate`, saves, restarts changed services; outside edits to the file are reloaded) and
  raises chat/OBS/settings events on background threads.
- `src/Budditec.Overlay.Desktop` - the Avalonia app. `OverlayController` just marshals `OverlayRuntime`
  events to the UI thread.
- `tests/Budditec.Overlay.Core.Tests` - xUnit v3 tests for Core.
- `tests/x11-smoke` - Docker + Xvfb check of Linux click-through, edit mode and the hotkey against a
  `linux-x64` publish, with no WM, Openbox or Xfwm4 (how to run is at the top of `test.py`).

## Build & test

- Build: `dotnet build`
- Test: `dotnet test --project tests/Budditec.Overlay.Core.Tests` (Microsoft.Testing.Platform, set in
  `global.json`)
- Run: `dotnet run --project src/Budditec.Overlay.Desktop` (`-- --settings` opens settings)
- Publish: `dotnet publish src/Budditec.Overlay.Desktop -c Release -r win-x64 --self-contained -o publish`
  (about 200 MB, needs no .NET install). Smoke-test the exe with `BUDDITEC_OVERLAY_SETTINGS` (temp file),
  `BUDDITEC_OVERLAY_SIMULATE_CHAT=5` and `BUDDITEC_OVERLAY_STATS`; the simulator waits ~20 s before sending.
  `-r osx-arm64`, `osx-x64` and `linux-x64` publish from Windows too (no `.app` bundle yet).

App icon: `assets/icon/icon-512.png` is the master (made with IconKitchen; `icon-1024-square.png` is a spare).
`powershell -ExecutionPolicy Bypass -File assets/icon/make-ico.ps1` rebuilds
`src/Budditec.Overlay.Desktop/Assets/icon.ico` (exe, tray and settings-window icon) and, from
`icon-monochrome.png`, `Assets/tray-template.png` (the macOS menu bar template icon).

Package versions are central in `Directory.Packages.props`. Prefer versions published at least 7 days ago.

## Things that are easy to get wrong

- Twitch emote ids are opaque strings (`emotesv2_...`), and emote positions count Unicode code points,
  not UTF-16 chars (see `TwitchEmoteParser`).
- Kick chat is unofficial: chatroom id from `kick.com/api/v2/channels/{slug}`, then Kick's Centrifugo server
  (Pusher stopped working in October 2026). The WebSocket needs `Origin: https://kick.com`; guest tokens last
  45 minutes and are refreshed in place. 7TV's Kick lookup takes the Kick user id, not the channel id.
- YouTube chat polls the web client's `youtubei/v1/live_chat/get_live_chat` (no key; the Data API quota is too
  small). Use the "Live chat" continuation, not the default "Top chat", and skip the first (history) batch.
- obs-websocket: inputs without audio reject `GetInputMute`; `ObsMonitor` uses that as the "has audio"
  check. `InputVolumeMeters` is opt-in and fires ~every 50 ms. Audio-capable isn't enough to match OBS's mixer
  (game/window capture and browser sources usually send no audio), and v5 has no "audio active" request, so
  `ObsMonitor` only lists inputs whose meter entry has channels (`inputLevelsMul` non-empty).
- Verify UI from code and unit tests. Don't drive the user's desktop (mouse, UI Automation, focus-stealing
  windows); ask the user to check visuals instead.
- Native overlay behaviour is chosen at run time (`OperatingSystem.Is*` + `[SupportedOSPlatform]`, no `#if`)
  in `Platform/OverlayInterop.cs`, from the handle `Window.TryGetPlatformHandle()` returns:
  - Windows (`WindowsOverlay`): HWND; `WS_EX_LAYERED | WS_EX_TRANSPARENT` works with Avalonia 12's
    transparent windows without `SetLayeredWindowAttributes`.
  - macOS (`MacOverlay`): `IMacOSTopLevelPlatformHandle.NSWindow`, driven through `objc_msgSend`, with one
    `LibraryImport` per signature. Avalonia's Topmost sets the floating level, so the 2 s timer puts it back
    to the status level.
  - Linux (`X11Overlay`): descriptor `"XID"`; an empty XShape input region. Openbox frames windows after
    they open and misses the first change, so the 2 s timer re-applies it while locked.
  - `ShowInDock = false` (in `Program.cs`) makes the macOS app menu-bar only.
- Settings live in `settings.json` under `%AppData%`, `~/Library/Application Support` (macOS, set explicitly in
  `SettingsStore`) or `~/.config` (Linux), in `Budditec.Overlay`; the runtime watches the file and skips reloads
  of its own saves. The OBS password is stored there in plain text for now. Set `BUDDITEC_OVERLAY_SETTINGS`
  to point at a temp file when smoke-testing so the real one isn't touched.
- Widgets are keyed by `OverlayWidgets` ids (`recording`, `live`, `microphones`, `chat`) for both bounds and
  `DisabledWidgets`. Don't save bounds for hidden widgets (they may never have been laid out). The old combined
  `status` widget is migrated by `OverlaySettings.Upgrade` (run on load).
- In edit mode the widget frame isn't hit-testable (so content tooltips work); `OverlayWindow` starts drags from
  a tunnelling PointerPressed handler instead, by zone (`ZoneAt`): title bar moves, edges and grip resize, content
  with a tooltip can be hovered, the rest passes through. Windows passes through by answering WM_NCHITTEST with
  HTTRANSPARENT (a `Win32Properties` WndProc hook), which only reaches our own widgets behind, not the game; X11 sets
  the input shape to the other zones (`OverlayInterop.SetInputRegion`); macOS keeps the whole window clickable. Tooltips need `ToolTip.ShouldUseOverlayLayer`, since a popup
  window opens behind the topmost overlay.
- Browser source widgets (`BrowserWindow`, `OverlaySettings.BrowserWidgets`) can have any number of instances, with
  generated ids (`OverlayWidgets.BrowserPrefix`, e.g. `browser-1a2b3c4d`) used like the fixed widget ids.
  `Normalize` (also run on load) drops bounds and `DisabledWidgets` entries for removed ones. `App` opens, updates
  and closes their windows on every settings change. Pages use Avalonia's `NativeWebView` (WebView2 child HWND on
  Windows, data in `%LocalAppData%\Budditec.Overlay\WebView2`, muted with `--mute-audio`), with OBS's default
  browser source CSS injected. Avalonia can't draw over a native web view, so pages are hidden in edit mode.
  The package's offscreen WebView2 mode copies every frame through an undocumented capture API; avoid it.
- Audio source choice is a hide list (`AudioWidgetSettings.HiddenSources`), so new sources and other scenes'
  sources show by default. Settings lists hidden sources that aren't in the current scene so they can be re-shown.
- Colours must be `#RRGGBB` or `#AARRGGBB`.

## Comments

- Keep comments concise. Don't use XML-doc inline tags (`<c>`, `<see>`, `<paramref>`) inside comments;
  `<summary>`/`<remarks>` blocks are fine.
