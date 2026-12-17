# MESHDOS

**Alpha.** A chat, contacts, map and radio app for MeshCore radios, for Windows 11. Portable: no installer, nothing to set up.

MESHDOS is a spin-off of [MeshCore](https://github.com/meshcore-dev/MeshCore) and was built using MeshCore's open-source code from GitHub (MIT License, Copyright (c) 2025 Scott Powell / rippleradios.com). It is not an official MeshCore product. See [NOTICE.md](NOTICE.md) for all credits and licenses.

> This is an early test version. It has been used with a real MeshCore radio, but expect rough edges. Please report problems on the Issues page.

## What it does

- **Chats**: channels and private messages, replies, @mentions, emoji, search, "send again", share your location, mute and mark read, room server login, contact cards
- **Channels and regions (scopes)**: join hashtag channels like `#wny`, and pick a region per channel so your messages only travel through repeaters in that region
- **Map**: your contacts and repeaters on a street map (US and Canada included), trace a route with signal strength per hop
- **Reach**: see how far each repeater has been heard, to plan what you can reach
- **Waves** (Ctrl+6): every packet your radio hears, with its hex and signal
- **Radio**: name, location (pick it on the map or type it in), frequency and power, with a confirm before every change
- **Demo mode**: try everything with a pretend radio. Nothing is sent.
- Themes: Light, Dark, and DOS blue, green and amber

## What you need

- Windows 11, 64-bit
- Bluetooth on the PC
- A MeshCore radio running companion (Bluetooth) firmware
- Microsoft Edge WebView2 Runtime. It is already part of Windows 11. If MESHDOS says it is missing, get the "Evergreen Standalone Installer" from Microsoft's WebView2 page.

## First time use

1. **Get the app.** Download the zip from the Releases page and unzip it to a folder you can write to, for example `Documents\MESHDOS`. Keep every file together (`MESHDOS.EXE`, the three `.dll` files and the `web` folder).
   (No release yet? See "Build it yourself" below.)
2. **Start it.** Double-click `MESHDOS.EXE`. Windows SmartScreen may warn because the app is new and not signed. Choose "More info", then "Run anyway" only if you got the zip from this page.
3. **Close the MeshCore app on your phone** or turn off Bluetooth there. The radio talks to one device at a time.
4. **Connect.** Choose **Connect my radio**, pick your radio from the list. If Windows asks for a PIN, type the number shown on the radio's screen.
   Just looking? Choose **Try the demo**.
5. **Set your location** (optional): Radio page, then My location. Click your spot on the map, type the latitude and longitude, or keep the last known spot. If the radio's own GPS is on and has a fix, it replaces the location you set.
6. **Join your local channel**: Chats, then **Join a channel…**, type the name (for example `#wny`). Then pick the region for that channel, so your messages stay in your area. Ask your local mesh group which region names their repeaters use.

Next time, the start screen offers **Connect to** your last radio.

## Saving your chats

- Chats are saved on your PC automatically. You can switch this off in **Settings > Save chats on this PC** (then messages are gone when you close the app).
- Everything lives in one folder called `data`, next to `MESHDOS.EXE`. **Settings > Data folder > Open** takes you there.
  - `data\history\` your chats, one folder per radio
  - `data\meshdos.ini` your settings
  - `data\ui.json` look and feel, and your region choice per channel
  - `data\reach.json` which radios were heard linking (ids, times and signal, no messages)
- **To back up or move to a new PC:** close MESHDOS, copy the whole `data` folder, and put it next to `MESHDOS.EXE` on the new PC.
- **Updating MESHDOS:** close it, replace the program files, and keep your `data` folder.
- If the app's folder cannot be written to (for example inside Program Files), the data folder is made in `%LOCALAPPDATA%\MESHDOS\data` instead.
- Channel keys, your Bluetooth PIN and private keys are never saved or shown. Room passwords you choose to remember are encrypted for your Windows user.

## Privacy

Nothing you write, no name, no key and no position is sent anywhere except over your radio. The map loads map pictures from tiles.openfreemap.org (they see which area you look at). The MeshMapper coverage view loads only when you open it. No tracking, no telemetry.

## Coming soon

- **Live updates**: details to come.
- **Raspberry Pi OS version**: details to come.

## Build it yourself

In PowerShell on Windows 11, in this folder:

```powershell
.\build.ps1
```

It uses the C# compiler that ships with Windows. Nothing is downloaded. The app lands in `out\app`. Self-test: `out\app\MESHDOS.EXE /SELFTEST <full path of a result file>`.

## License

Copyright (C) 2026 Jay (jkops97)

MESHDOS is free software under the [GNU General Public License v3.0](LICENSE). You may download, change and share it. If you share a changed version, you must keep this copyright notice, say what you changed, and release your version under GPL-3.0 with its source code. It comes with no warranty.

Third-party parts keep their own licenses (MeshCore: MIT, MapLibre: BSD-3-Clause, WebView2 SDK: BSD-style). See [NOTICE.md](NOTICE.md).

## For developers

- Design and safety rules: [DESIGN.md](DESIGN.md)
- Handoff notes and history: [HANDOFF.md](HANDOFF.md)
- Never commit `data\` folders (chat history) or `out\` (build output).
