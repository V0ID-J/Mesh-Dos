# Version 4 round (2026-12-16, evening): regions, channels, my location

- This folder (mesh-app-v4) started as a copy of mesh-app-v3. NOT installed into MESHDOS-New yet: that needs the owner's yes.
- Facts, commands and contracts: V4-PLAN.md. Radio side: src/core/RegionKit.cs, SessionRegions.cs, Proto.cs. Pages: channels.js, locpick.js, radio.js, settings.js, chats.js.
- A region is set right before each channel message (CMD 54) and taken back right after. If it cannot be set, the message is not sent. The choice per channel name is in data/ui.json under "_scopes".
- Channel keys are never kept: hashtag keys are made from the name, a typed key goes to the radio and nowhere else.
- Seeing scopes (2026-12-17): RegionKit.PacketScope reads the region of every overheard flood packet; Session.ProveScope gives a channel message a region only when packing its text again yields exactly the bytes of an overheard packet (Public and hashtag channels only, nothing is decrypted). Kept in data/scopes.json (ScopeBook.cs). Page: regions.js, chats.js (tag, show by region), waves.js (Regions you hear), settings.js (names to recognize). Review of the WNY setup: docs/WNY-scope-review.md.
- Tests: 1695 self-tests; tests/tour.ps1 (whole app); tests/tour.ps1 -Script tests/tour-v4.js -Out out/v4-pics (new things).
- Not verified: a real radio, and whether the repeaters near the owner carry the region wny. GPS: when it is on in the radio it replaces a typed location.

# Version 3 round (2026-12-16): Reach map, Waves page, messaging

- This folder (mesh-app-v3) started as a copy of mesh-app-next. Installed into MESHDOS-New on 2026-12-16 after the owner's yes (old program files: MESHDOS-New-backup-2026-12-16c). Update it again only after a new yes, with the app closed, program files only, never its data folder.
- Contracts: V3-PLAN.md (link book, page modules, test scripts) and V3-MESSAGING.md (what goes over the air, new commands). bridge.js is the full list of commands and events.
- Reach: web/js/pages/reach.js + reachgraph.js inside the Map page (mapview.js holds the switch). Links are collected by the app in ReachBook.cs and saved in data/reach.json (ids, times, signal; demo links never).
- Waves: web/js/pages/waves.js, wavedata.js (collects from the start of the app), airpacket.js (decoder), wavedraw.js, wavechirp.js. Ctrl+6.
- Messaging: chats.js, msgkit.js, emoji.js, RoomVault.cs (remembered room passwords, encrypted for the Windows user, data/rooms.json), Session.cs (RoomLogin, RoomLogout, AddContact, send again on channels).
- Picture sending was asked for and then dropped by the owner. No code for it is in here.
- Tests: 1523 self-tests; tests/tour.ps1 (whole app) and tests/tour.ps1 -Script tests/tour-new.js -Out out/v3-pics (new views). tests/try.ps1 runs a small script against web/ without a build.
- Not verified: anything with the owner's real radio. First things to try there: log in to a real room (a wrong password gives no answer at all, that is how rooms work), add a contact from a card, send again on a channel, whether other MeshCore apps show the contact link as a contact.
- Known limits: "Heard n repeats" can count somebody else's packet on a busy channel; a room can end a login without telling; 1-byte ids can match the wrong repeater, so links over 250 miles count as guesses.

# Handoff: modern MESHDOS (paused 2026-12-15, evening)

Read DESIGN.md (specification and contract) and FINDINGS.md (25 open design findings) next.

## Where it stands
- A portable Windows 11 app for MeshCore radios: C# 5 host (src/app) with a WebView2 page (web/), the tested radio core (src/core), MapLibre with OpenFreeMap maps.
- First version built: 1285 self-tests passed, and a full demo-mode walkthrough (tests/tour.ps1) passed 3 times in a row. The owner has it in `<work folder>\MESHDOS-New`, with a copy of the old chats.
- The source here is the same as that version. The fix round and the safety review had only just been started when the owner paused, and changed nothing.

## Round of 2026-12-16 (cloud, no Windows)
- Fixed D01 to D12 and the quick minor findings (see FINDINGS.md for what is open).
- Map: saved route lines show only for the selected contact. Layers has "All saved routes" (off by default, new key ui.map.allRoutes; the old key routes is ignored).
- Chats: every received message shows how it arrived under its bubble ("Direct" or "2 repeaters away"), testid msg-hops.
- Message notices sit inside the page area and never cover the menu (also in a narrow window, where they sit at the top).
- Safety review done on the source: page never turns radio text into HTML or links; CSP and host blocking match; every device write asks first, and the Radio page now refuses a second change while one is on its way; no secrets, PIN or keys shown or logged; history files are append-only. Changed: the bridge now reports an unwritable data folder from the start (Bridge.cs FolderProblem), not only after connecting.
- Not done here: build, /SELFTEST, tests\tour.ps1, real radio. Bridge.cs changed without a compiler.

## Left to do, in order (before the round above)
1. Fix D01 to D12 (major), then quick minor ones. Also: show saved route lines only for the selected contact by default; message notices must never cover the navigation.
2. Safety review: hostile names and messages never become HTML or links; CSP and host blocking hold; every device write asks first and cannot fire twice; no secrets, PIN or keys shown or logged; old data folders with 500+ messages load and new messages are saved; unwritable data folder warns; Bluetooth scan, connect and disconnect are wired like the old app.
3. Build, self-test, tour, look at the pictures, show them to the owner.
4. Update MESHDOS-New: program files only, never its data folder, and only while the app is closed.

## Not verified
- The owner's real radio with the new app, unless the owner says otherwise. Only demo mode was tested.
- The MeshMapper coverage page inside the app, real sounds, taskbar flash, opening the data folder, loading older messages in long chats.

## Rules from the owner
- Easy to navigate, feels like a real application, DOS stays as a theme, real map like MeshMapper including Canada. Use existing tools, do not hand-build maps. Keep it quick: the owner found the long process too slow.
- No web hosting, no installer, no CLAUDE.md file.
- Never flash, erase, factory reset or open the serial port of the Pocket.
- No app windows popping up during tests. Use /SELFTEST and /UITEST, started from PowerShell only.
- Show pictures before replacing anything the owner uses. Never change or delete their chats.
- Never show or store channel secrets, the Bluetooth PIN or private keys. Do not weaken Defender or SmartScreen.

## Building
`.\build.ps1` in PowerShell on Windows (it uses the C# compiler that ships with Windows). Output: out\app. Self-test: `MESHDOS.EXE /SELFTEST <full path of a result file>`. Walkthrough: `tests\tour.ps1`. A Linux cloud machine can edit the source and the page, but cannot build or test the Windows app.