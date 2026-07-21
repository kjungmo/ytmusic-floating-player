# YouTube Music Floating Player

A tiny always-on-top Windows companion for YouTube Music.

> [!NOTE]
> This is an independent, unofficial project. It is not affiliated with,
> endorsed by, or sponsored by YouTube or Google.

It pairs a native Windows floating player with a Chrome extension:

- `app/` contains the WinForms floating player.
- `extension/` contains the Manifest V3 bridge that reads YouTube Music state
  and forwards popup controls back to the page.

## Status

This is a small prototype. It already works well enough for daily tinkering,
but YouTube Music can change its DOM and player internals at any time, so the
bridge is intentionally best-effort.

## Features

- Shows the current title, artist/subtitle, artwork, and next track when the
  queue is rendered in the page.
- Keeps a compact borderless player always on top.
- Sends previous, play/pause, next, and volume commands back to YouTube Music.
- Mirrors YouTube Music volume into the floating player when the page exposes a
  readable volume slider or player API.
- Shows simple volume diagnostics such as `Volume not linked` when the bridge
  cannot reach the active player.
- Uses DPI-aware rendering for sharper text and artwork on mixed-monitor setups.
- Runs without Electron, npm, or external packages.

## Quick Start

1. Build and start the Windows app:

   ```bat
   app\start.bat
   ```

   Or build the portable package:

   ```powershell
   powershell.exe -NoProfile -ExecutionPolicy Bypass -File .\Build-Portable.ps1
   ```

2. Load the Chrome extension:

   - Open `chrome://extensions`.
   - Enable `Developer mode`.
   - Click `Load unpacked`.
   - Select this folder:

     ```text
     <project-folder>\extension
     ```

3. Open YouTube Music in Chrome or the YouTube Music PWA:

   ```text
   https://music.youtube.com
   ```

4. Play a song. The floating app should update within a second.

## Window Controls

- Drag the artwork, title, or empty area to move the window.
- Drag the `Vol` slider or use the mouse wheel over it to adjust volume.
- Right-click the player to toggle `Always on top` or close the app.
- The `Next:` line is best-effort; if YouTube Music has not rendered the queue
  in the page, it stays blank.

## Build Outputs

Generated files are intentionally ignored by Git:

- `app/YtmFloatingPlayer.exe`
- `dist/ytmusic-floating-player-portable/`
- `dist/ytmusic-floating-player-portable.zip`

GitHub Actions builds the portable zip on Windows and uploads it as an artifact.
For a public release, attach that zip to a GitHub Release.

## How It Works

The extension reads YouTube Music's Media Session metadata, DOM player bar, and
available player API hints, then posts the current state to:

```text
http://127.0.0.1:41587/state
```

The floating app exposes a tiny local HTTP bridge. When you click controls in
the floating app, the extension polls:

```text
http://127.0.0.1:41587/commands
```

and clicks the matching YouTube Music player button or applies the requested
volume level.

## Troubleshooting

- If the window does not appear, run `app\start.bat`.
- If the window says it is waiting, make sure the app is running before opening
  YouTube Music.
- After editing the extension, reload it from `chrome://extensions`, then reload
  the YouTube Music tab.
- Startup errors are written to `app\floating-player.log`.
- If Chrome blocks the bridge, reload the extension from `chrome://extensions`.
- If controls stop working after a YouTube Music update, the selectors in
  `extension/content.js` may need to be adjusted.
- If the app shows `Volume not linked`, the extension is loaded but cannot find
  a usable YouTube Music volume control in the current page.

## Roadmap

- Package signed release builds.
- Add a small in-app diagnostics panel.
- Improve volume sync against future YouTube Music UI changes.
- Add optional compact and expanded layouts.
- Add a proper tray menu.

## License

Released under the [MIT License](LICENSE).
