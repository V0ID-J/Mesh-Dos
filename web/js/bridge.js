// The only way the page talks to the app. This file is the contract.
//
// Page -> app:   chrome.webview.postMessage({ id, cmd, args })
// App  -> page:  { id, ok, text, data }   once per command. text is plain language, ready to show.
// App  -> page:  { ev, data }             events, see EVENTS below.
// Both directions are JSON objects (PostWebMessageAsJson). A JSON string is accepted too.
// All field names are camelCase. Times are unix seconds, except where "ms" is written. Unknown = null.
//
// COMMANDS
//   hello {}                    -> data { version, settings, ui, bleAvailable, state }
//       settings: { sound, messageBeep, notify (flash the taskbar), saveHistory, clock24, autoClock, lastDeviceId (hex string), lastDeviceName }
//       ui:       the object last stored with ui.set, or {}
//       state:    same shape as the "state" event
//       After answering hello the app sends every event once (self, device, battery, stats, contacts, conversations,
//       heard is not repeated, trace, packets) when a radio is connected, so a reloaded page is complete again.
//   scan.start {} / scan.stop {}         results arrive as "scan" events until scan.stop, connect or scanError
//   connect { address, name }            progress arrives as "state" events
//   connect.demo {} / disconnect {}
//   chat.messages { conv, before?, limit } -> data { messages: [msg, oldest first], more: bool }
//       before = id of the oldest message already shown. more = true when older ones exist
//   chat.send { conv, text }             the new message arrives as a "message" event with outgoing true
//   chat.retry { conv, id }              also for own channel messages in state sent ("Send again")
//   chat.read { conv } or { all: true }        chat.clear { conv } or { all: true }
//   chat.open { key }                 -> data { conv }        chat.send and chat.retry -> data { msg }
//   room.login { key, password?, remember }   no password = the remembered one. room.logout { key }  room.forget { key }
//   scope.set { conv, scope: null (the radio's default) | "*" (everywhere) | region name }   region.default { name or null }  written to the radio
//   channel.join { name, key? } -> data { conv }   channel.leave { conv }   loc.set { lat, lon }  loc.clear {}  loc.share { on }
//   contact.add { key (64 hex), name, type: person|repeater|room|sensor }
//   contacts.refresh {}  contact.resetPath { key }  contact.remove { key }
//   trace.start { key }                  answers ok when the trace has started (or ok:false + why); steps arrive as "trace"
//   stats.refresh {}  advert { flood }  radio.set { freqKHz, bwHz, sf, cr }  radio.power { dbm }  device.name { name }
//   device.clock {}  device.beeper { on }  device.reboot {}
//   reach.clear {}                       forgets every saved link (the link book of the Reach map)
//   packets.clear {}  settings.set { key: value, ... }  ui.set { keys to change; null removes one }  data.open {}
//   win.theme { dark: bool, caption: "#rrggbb", text: "#rrggbb" }   clipboard { text }
//   sound { name, style? }               message | sent | delivered | error | connect | disconnect; style "dos" = PC speaker tones
//       The page decides when a sound is played. The app does not beep by itself (it only flashes the taskbar).
//   "key" is always the 12-digit hex id of a contact, in capitals.
//
// EVENTS
//   state          { state: Offline|Connecting|Syncing|Ready, status, linkName, demo, historyProblem, beeper: true|false|null (unknown), unread }
//   self           { name, keyHex, lat, lon, freqKHz, bwHz, sf, cr, txPower, maxTxPower } or null
//   device         { model, version, buildDate, maxContacts, maxChannels, clockUtc (sent again only when it drifts) } or null
//   battery        { mv, percent, usedKb, totalKb } or null
//   stats          { hasCore, hasRadio, hasPackets, batteryMv, uptimeSecs, errFlags, queueLen, noiseFloor, lastRssi, lastSnr,
//                    txAirSecs, rxAirSecs, recv, sent, sentFlood, sentDirect, recvFlood, recvDirect, recvErrors, updated }
//   contacts       [ { key, keyFull, name, type: person|repeater|room|sensor|unknown, lat, lon, hasPos, lastSeen, hops, favourite,
//                      onDevice, conv, whyNoTrace: null or text, route: [node, ...] or null, firstSeen (0 = known from the start), room: null or { open, saved } } ]     always the whole list
//       node       { name, key, hash, guess, self, lat, lon, hasPos }   name/key null when nobody in the list has this id
//   conversations  [ { id, title, isChannel, channelIndex, key, unread, available,
//                      last: { text, sender, outgoing, time } or null, lastActivity, maxBytes } ]  always the whole list
//   message        { conv, msg }     a new message (incoming or outgoing). The page adds or replaces by msg.id
//   messageUpdate  { conv, msg }     the delivery state changed
//       msg        { id, outgoing, sender, text, time (ms), state: received|queued|sending|sent|delivered|noack|failed,
//                    snr, hops, tripMs, attempt, error, scope: region a received channel text came with: "*" none, name, "?" not in the list, null not known }
//   scan           { address, name, rssi, paired, meshcore }     scanError { text }
//   heard          { utc, snr, rssi, kind, fp, hops, nodes: [node, ...] }  sender side first, this radio last
//                      fp = fingerprint of the payload, the same for every repeat of one packet. hops = repeaters passed
//   trace          { state: sending|waiting|done|noanswer|failed, text, target (name), targetKey, startedMs, timeoutMs, tripMs, reachesTarget,
//                    nodes: [this radio .. farthest], links: [{ out, back, grade: strong|fair|weak|null }], grades: [the same grades] } or null
//   regions        { supported, known, default: name or null, defaultSupported }   conversations[].scope, self.shareLoc, device.gps: see V4-PLAN.md
//   reach          { all: bool, links: [ { a, b (12 hex each, a < b), first, last (unix seconds, null = not known), times (packets and traces that used it),
//                    snr (last measured dB or null), best (dB or null), src: [heard|route|trace, ...], guess: bool } ] }
//                      all = true: the whole book, replaces what the page has. Otherwise only new and changed links.
//   packets        [ { seq, time, tx, code, name, summary, hex, redacted, scope (as above, for overheard flood packets) } ]   new ones only

const wv = window.chrome && window.chrome.webview;
const handlers = new Map();
const waiting = new Map();
let nextId = 1;
let post = null;

export const isMock = !wv;

function receive(m) {
  if (typeof m === 'string') { try { m = JSON.parse(m); } catch { return; } }
  if (!m || typeof m !== 'object') return;
  if (m.ev) {
    for (const fn of handlers.get(m.ev) || []) {
      try { fn(m.data); } catch (e) { console.error('event ' + m.ev, e); }
    }
    return;
  }
  const w = waiting.get(m.id);
  if (!w) return;
  waiting.delete(m.id);
  clearTimeout(w.timer);
  w.resolve({ ok: !!m.ok, text: m.text || '', data: m.data === undefined ? null : m.data });
}

export async function initBridge() {
  if (wv) {
    wv.addEventListener('message', e => receive(e.data));
    post = m => wv.postMessage(m);
  } else {
    const mock = await import('./mock.js');
    post = mock.start(receive);
  }
}

/** Sends a command. Never throws: resolves to { ok, text, data }. */
export function call(cmd, args = {}, timeoutMs = 60000) {
  return new Promise(resolve => {
    const id = nextId++;
    const timer = setTimeout(() => {
      waiting.delete(id);
      resolve({ ok: false, text: 'The app did not answer in time. Please try again.', data: null });
    }, timeoutMs);
    waiting.set(id, { resolve, timer });
    try { post({ id, cmd, args }); }
    catch (e) {
      clearTimeout(timer); waiting.delete(id);
      resolve({ ok: false, text: 'That did not work. Please try again.', data: null });
    }
  });
}

export function on(ev, fn) {
  if (!handlers.has(ev)) handlers.set(ev, []);
  handlers.get(ev).push(fn);
}
