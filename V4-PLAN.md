# MESHDOS v4: regions (scope), channels, my location

Work only in <work folder>\mesh-app-v4. The hard rules, test methods and page building blocks of V3-PLAN.md apply unchanged (read it, with v4 in place of v3).

## Facts, checked in the radio's source (wismesh\meshcore\src, firmware v1.19.0, code 14) and the MeshCore docs
- A region (scope) limits only what you SEND: repeaters (v1.10+) pass a scoped packet on only when they carry that region. You still receive everything. No region = everywhere.
- Names: a-z, 0-9 and hyphen, at most 29 characters, exact match, "*" = everywhere. Key = first 16 bytes of SHA-256 of "#" + name.
- CMD 54 sets the region for the next floods: [54][0][key16]; [54][0] = back to the default; [54][1] = everywhere even when a default is set (code 12+). Needs code 8+. It also applies to private messages the radio floods, so it is set right before a channel message and taken back right after.
- CMD 63 [63][name, 31 bytes zero padded][key16] stores the default region on the radio, [63] alone clears it; CMD 64 reads it: [28] or [28][name31][key16]. Firmware 1.15+.
- Channels: CMD 32 [32][slot][name 32][secret 16]; leave = empty name and zero secret. Hashtag channel secret = first 16 bytes of SHA-256 of the name with "#" (known value: #test = 9cd8fcf22a47333b591d96a2b848b73f). The Public key is published in the docs.
- Location: CMD 14 [14][lat i32 x 1e6][lon i32 x 1e6]; 0,0 = none. Sharing: CMD 38 [38][manual add][telemetry][share 0 or 1][multi acks], the other values are kept as the radio reported them. When the GPS of the radio is on and has a fix, it replaces a typed location.
- The Western New York group (wnymeshcore.org/region-settings/channels) recommends: Public (no region), #wny with region wny, #test with wny, #ny with us-ny, #onny (Ontario and New York) with onny, #northeast with northeast, #east with east, #us with us, #na with na, #emergency (no region). Their channel Meshcore716 has its own key, which they publish.

## Bridge (lead: Bridge.cs, store.js, bridge.js, app.js, parts.js, mock.js, DemoLink.cs, all of src\, tests\tour*.js, index.html)
Events
  conversations[] get scope: for channels null = not chosen (the radio's default applies), "*" = everywhere, or a name. null for people.
  regions { supported, known, default: name or null, defaultSupported }   supported false = firmware too old. known false = the default was not read (yet).
  self gets shareLoc: true | false.   device gets gps: true | false | null (not known).
Commands (all answer ok/text in plain words)
  scope.set { conv, scope: null | "*" | name }      saved by the app, not on the radio
  region.default { name: null | name }              written to the radio: ask first
  channel.join { name, key? }                       "#name" or "Public"; with key (32 hex digits or base64) any name. Written to the radio: ask first. -> data { conv }. The key is never kept, logged or shown again.
  channel.leave { conv }                            takes the channel off the radio, saved messages stay: ask first
  loc.set { lat, lon }   loc.clear {}   loc.share { on }      written to the radio: ask first
Page settings: S.ui.hidden { conv: true } (hidden chats: not in the list, no badge, no sound), S.ui.regionsRecent [names, newest first, max 8], S.ui.lastLoc { lat, lon } or null (kept by store.js: the last location the radio had).
store.js: S.regions, topic 'regions'.