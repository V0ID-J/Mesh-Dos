// A pretend app side for tests in a plain browser. Loaded only when chrome.webview is missing, never inside the real app.
// Address options: ?auto=1 connected at once, ?last=1 a radio was used before, ?ble=0 no Bluetooth, ?fail=1 connecting fails,
// ?factory=1 radio on the factory frequency, ?empty=1 no contacts, ?calm=1 no traffic by itself, ?ui={json} stored page settings.
// With ?auto=1 the packet log also starts with about 60 packets of the last 10 minutes. A room password "wrong" is refused, any other works.

const Q = new URLSearchParams(location.search);
const now = () => Math.floor(Date.now() / 1000);
const MIN = 60, HOUR = 3600, DAY = 86400;
let send = () => {};
const emit = (ev, data) => send(structuredClone({ ev, data }));

// name, type, key start, lat, lon, heard ago, hops (route as key starts), favourite, on device
const RAW = [
  ['Aki (Thunder Bay)', 'person', 'a1', 48.4120, -89.2380, 4 * MIN, [], 1],
  ['Marcus Minneapolis', 'person', '5c', 44.9530, -93.2900, 22 * MIN, ['3f', '7b', 'd2'], 1],
  ['Priya Toronto', 'person', 'c4', 43.6800, -79.4100, 2 * HOUR, ['3f', '91', 'e8', '42'], 1],
  ['Jean-Luc', 'person', '0e', 49.8880, -97.1600, 5 * HOUR, ['3f', '66', 'b0'], 0],
  ['Wren', 'person', 'f7', 46.7900, -92.1100, 50 * MIN, ['3f', '7b'], 0],
  ['Otis by the lake', 'person', '2b', 0, 0, 3 * HOUR, ['3f'], 0],
  ['Sam 😄 Vancouver', 'person', '8d', 49.2700, -123.1300, 2 * DAY, null, 0],
  ['Dana Dubuque', 'person', '73', 42.5006, -90.6646, 9 * HOUR, ['3f', '7b', 'd2', '1d'], 0],
  ['Zoë in Fargo', 'person', '39', 46.8770, -96.7890, 26 * HOUR, ['3f', '66'], 0],
  ['Mount McKay', 'repeater', '3f', 48.3430, -89.2870, 2 * MIN, [], 1],
  ['Sibley Ridge', 'repeater', '91', 48.4900, -88.7500, 31 * MIN, ['3f'], 0],
  ['Kakabeka Tower', 'repeater', '66', 48.4030, -89.6240, 18 * MIN, ['3f'], 0],
  ['Duluth Skyline', 'repeater', '7b', 46.7720, -92.1250, 12 * MIN, ['3f'], 0],
  ['Foshay North', 'repeater', 'd2', 44.9740, -93.2720, 47 * MIN, ['3f', '7b'], 0],
  ['Grandma’s Roof', 'repeater', '4a', 45.0050, -93.2400, 3 * HOUR, ['3f', '7b', 'd2'], 0],
  ['Saint Paul Hill', 'repeater', '4a', 44.9480, -93.1020, 40 * HOUR, ['3f', '7b', 'd2'], 0],
  ['Winnipeg Polo Park', 'repeater', 'b0', 49.8830, -97.1990, 65 * MIN, ['3f', '66'], 0],
  ['Sault Locks', 'repeater', 'e8', 46.5150, -84.3480, 5 * HOUR, ['3f', '91'], 0],
  ['CN Tower South', 'repeater', '42', 43.6420, -79.3860, 2 * HOUR, ['3f', '91', 'e8'], 0],
  ['Scarborough Bluffs', 'repeater', '57', 43.7110, -79.2330, 7 * HOUR, ['3f', '91', 'e8', '42'], 0],
  ['Madison Capitol', 'repeater', '1d', 43.0750, -89.3840, 8 * HOUR, ['3f', '7b', 'd2'], 0],
  ['Hilltop Ames', 'repeater', 'a9', 42.0310, -93.6320, 3 * DAY, ['3f', '7b', 'd2'], 0],
  ['North Shore Vancouver', 'repeater', '6e', 49.3400, -123.0700, 6 * DAY, null, 0],
  ['Lakehead Board', 'room', 'cc', 48.4210, -89.2610, 35 * MIN, ['3f'], 0],
  ['Superior Buoy', 'sensor', '18', 48.3000, -89.0500, 9 * MIN, ['3f'], 0],
  ['Trail Camera 2', 'sensor', '94', 48.5600, -89.4000, 4 * DAY, ['3f', '66'], 0],
  ['Ridge Walker', 'person', 'be', 0, 0, 11 * DAY, null, 0, false],
  // more repeaters, so that chains around Lake Superior, to Minneapolis, Winnipeg and Toronto look like a real mesh
  ['Marathon Hill', 'repeater', 'a2', 48.7200, -86.3800, 3 * HOUR, ['3f', '91'], 0],
  ['Wawa Goose Rptr', 'repeater', 'b7', 47.9900, -84.7800, 26 * HOUR, ['3f', '91', 'a2'], 0],
  ['Elliot Lake Rptr', 'repeater', 'cb', 46.3900, -82.6500, 2 * DAY, ['3f', '91', 'a2', 'b7', 'e8'], 0],
  ['Sudbury Big Nickel', 'repeater', 'b4', 46.4700, -81.0000, 5 * HOUR, ['3f', '91', 'a2', 'b7', 'e8', 'cb'], 0],
  ['Parry Sound Rptr', 'repeater', 'f0', 45.3500, -80.0400, 9 * HOUR, null, 0],
  ['Barrie Hill', 'repeater', 'd9', 44.3900, -79.6900, 12 * HOUR, null, 0],
  ['Grand Portage Rptr', 'repeater', '85', 47.9600, -89.6800, 50 * MIN, ['3f'], 0],
  ['Grand Marais Light', 'repeater', 'f2', 47.7500, -90.3300, 2 * HOUR, ['3f', '85'], 0],
  ['Two Harbors Light', 'repeater', 'c9', 47.0200, -91.6700, 4 * HOUR, ['3f', '85', 'f2'], 0],
  ['Hinckley Water Tower', 'repeater', '1f', 46.0100, -92.9400, 6 * HOUR, ['3f', '7b'], 0],
  ['Eau Claire Hill', 'repeater', 'e5', 44.8100, -91.5000, 30 * HOUR, null, 0],
  ['Black River Falls', 'repeater', 'f9', 44.2900, -90.8500, 2 * DAY, null, 0],
  ['Atikokan Ridge', 'repeater', 'ad', 48.7500, -91.6200, 3 * HOUR, ['3f', '66'], 0],
  ['Fort Frances Tower', 'repeater', '9a', 48.6100, -93.4100, 8 * HOUR, ['3f', '66', 'ad'], 0],
  ['Kenora Lake Rptr', 'repeater', 'c0', 49.7700, -94.4900, 20 * HOUR, ['3f', '66', 'ad', '9a'], 0],
];

function rnd(seed) { let x = seed * 2654435761 >>> 0; return () => ((x = Math.imul(x ^ x >>> 15, 2246822519) + 0x9e3779b9 >>> 0) / 4294967296); }
const keyOf = (start, i) => { const r = rnd(i + 11); let s = start; while (s.length < 64) s += Math.floor(r() * 16).toString(16); return s.toUpperCase(); };

const SELF = { name: 'Jay Pocket', keyHex: keyOf('5e', 99), lat: 48.3820, lon: -89.2460, freqKHz: Q.get('factory') ? 869618 : 910525, bwHz: 62500, sf: Q.get('factory') ? 8 : 7, cr: 5, txPower: 20, maxTxPower: 22, shareLoc: true };
let regionDefault = null;                 // ?oldfw=1: firmware too old for regions
const pushRegions = () => emit('regions', { supported: !Q.get('oldfw'), known: true, default: regionDefault, defaultSupported: !Q.get('oldfw') });
const REGION = /^[a-z0-9-]{1,29}$/;
const people = Q.get('empty') ? [] : RAW.map((r, i) => ({ name: r[0], type: r[1], keyFull: keyOf(r[2], i), key: keyOf(r[2], i).slice(0, 12), lat: r[3] || null, lon: r[4] || null, hasPos: !!r[3], lastSeen: now() - r[5], via: r[6], hops: r[6] ? r[6].length : -1, favourite: !!r[7], onDevice: r[8] !== false, start: r[2] }));

const selfNode = () => ({ name: SELF.name, key: null, hash: '', guess: false, self: true, lat: SELF.lat, lon: SELF.lon, hasPos: true });
const node = (c, guess) => ({ name: c.name, key: c.key, hash: c.start, guess: !!guess, self: false, lat: c.lat, lon: c.lon, hasPos: c.hasPos });
function hop(id) { const m = people.filter(p => p.type === 'repeater' && p.start === id); return m.length ? node(m[0], m.length > 1) : { name: null, key: null, hash: id, guess: true, self: false, lat: null, lon: null, hasPos: false }; }
const routeOf = c => c.via ? [selfNode(), ...c.via.map(hop), node(c)] : null;
const whyNot = c => st.state !== 'Ready' ? 'Not connected. Connect to your device first.' : tracing ? 'A trace is already running. Wait for it to finish.'
  : !c.via ? 'No route to this contact is known yet. Send it a message first, then try again.' : c.type !== 'repeater' && !c.via.length ? 'This contact is reached directly, with no repeater in between. There is nothing to trace.' : '';
const contactOut = c => ({ key: c.key, keyFull: c.keyFull, name: c.name, type: c.type, lat: c.lat, lon: c.lon, hasPos: c.hasPos, lastSeen: c.lastSeen, hops: c.hops, favourite: c.favourite, onDevice: c.onDevice, conv: 'c:' + c.key, firstSeen: ['66', '57'].includes(c.start) ? now() - 3 * DAY : 0, whyNoTrace: whyNot(c), route: routeOf(c), room: c.type === 'room' ? { open: !!c.rOpen, saved: !!c.rSaved } : null });

// ------------------------------------------------------------------ chats

let nextMsg = 1;
const convs = new Map();
function conv(id, title, extra) { const c = { id, title, isChannel: false, channelIndex: -1, key: null, unread: 0, available: true, maxBytes: 150, msgs: [], ...extra }; convs.set(id, c); return c; }
function msg(c, secsAgo, sender, text, o = {}) {
  const out = sender === null;
  const m = { id: nextMsg++, outgoing: out, sender: out ? '' : sender, text, time: Date.now() - secsAgo * 1000, state: out ? (c.isChannel ? 'sent' : 'delivered') : 'received', snr: out ? null : 4.5, hops: out ? null : 1, tripMs: out && !c.isChannel ? 3800 : 0, attempt: 0, error: '', ...o };
  if (!out && c.isChannel && m.scope === undefined) m.scope = ['*', '*', 'wny', 'yyz', null, 'onny', '?'][m.id % 7];
  c.msgs.push(m); return m;
}
const byName = n => people.find(p => p.name.startsWith(n));
const direct = n => { const p = byName(n); return conv('c:' + p.key, p.name, { key: p.key }); };

function fill() {
  const names = ['Public', '#northwest', '#weather', '#testing'];
  const ch = names.map((n, i) => conv('g:' + i + ':' + n, n, { isChannel: true, channelIndex: i, maxBytes: 140 }));
  if (Q.get('empty')) return;
  const talk = ['Morning from the north shore.', 'Copy, loud and clear here in Duluth.', 'Anyone on the road to Winnipeg today?', 'Roads are fine past Kenora.', 'New antenna is up, testing range this afternoon.', 'I hear you two repeaters out.', 'Battery lasted four days this time.', 'The Sibley repeater is back after the storm.'];
  const who = ['Aki', 'Wren', 'Marcus', 'Jean-Luc', 'Priya', 'Otis'];
  for (let i = 90; i > 0; i--) msg(ch[0], 2 * DAY + i * 47 * MIN, i % 11 === 0 ? null : byName(who[i % 6]).name, talk[i % 8], { snr: 8 - i % 15, hops: i % 4 });
  msg(ch[0], 26 * HOUR, 'Wren', 'Fog on the lake this morning. The signal across the water is amazing though.', { snr: 7.5, hops: 1 });
  msg(ch[0], 25.9 * HOUR, 'Wren', 'Got a reply from Marquette with a rubber duck antenna!', { snr: 7.2, hops: 1 });
  msg(ch[0], 25.5 * HOUR, null, 'Nice one. I will try from the marina later.');
  msg(ch[0], 25.3 * HOUR, null, '@[Wren] >Fog on the lake this mor…\nI saw it too from the pier. Worth a photo.');   // a reply
  msg(ch[0], 5 * HOUR, 'Marcus Minneapolis', 'Good morning mesh. Minneapolis is up, 3 repeaters to the lake.', { snr: -1.5, hops: 3 });
  msg(ch[0], 4.8 * HOUR, 'Jean-Luc', 'Bonjour from Winnipeg! First time I see Thunder Bay on my list.', { snr: -5.2, hops: 3 });
  msg(ch[0], 4.6 * HOUR, 'Marcus Minneapolis', 'Meet Dana Smith, new on the south shore: meshcore://contact/add?name=Dana+Smith&public_key=' + keyOf('d5', 200) + '&type=1', { snr: -2.5, hops: 3 });   // a contact card of somebody not in the list
  msg(ch[0], 3 * HOUR, null, 'Hello both! You come in fine here.');
  msg(ch[0], 2.9 * HOUR, 'Wren', '@[Jay Pocket] >Hello both! You come in…\nLoud and clear from Duluth too!', { snr: 6.5, hops: 1 });   // a reply to me
  msg(ch[0], 2 * HOUR, 'Otis by the lake', 'Ice check at the marina. My location: 48.38820, -89.21540', { snr: 7.8, hops: 1 });   // a shared location
  msg(ch[0], 42 * MIN, 'Aki (Thunder Bay)', 'Range test Saturday at 10 from Mount McKay. Who is in? Details: https://example.org/range-test', { snr: 9.8, hops: 0 });
  msg(ch[0], 30 * MIN, 'Aki (Thunder Bay)', 'Can you bring the second mast, @[' + SELF.name + ']? I will bring the coffee.', { snr: 9.6, hops: 0 });   // a mention of me
  msg(ch[0], 12 * MIN, 'Priya Toronto', 'I can listen from Toronto if the Sault repeater stays up.', { snr: 1.2, hops: 4 });
  ch[0].unread = 3;
  msg(ch[1], 7 * HOUR, 'Otis by the lake', 'Ice is forming along the marina.', { hops: 1 });
  msg(ch[2], 95 * MIN, 'Superior Buoy', 'Water 3.8 C, waves 0.6 m, wind NW 14 km/h', { hops: 1, snr: 5.1 });
  msg(ch[2], 33 * MIN, 'Wren', 'Snow squall coming off the lake, maybe an hour.', { hops: 2, snr: 2 }); ch[2].unread = 1;

  const aki = direct('Aki');
  msg(aki, 28 * HOUR, 'Aki (Thunder Bay)', 'Hey! I can see your radio on my list now.', { hops: 0, snr: 10.2 });
  msg(aki, 27.8 * HOUR, null, 'Finally. The new antenna helps a lot.', { tripMs: 1900 });
  msg(aki, 27.7 * HOUR, 'Aki (Thunder Bay)', 'Want to help with the range test on Saturday? I bring the mast, you bring coffee.', { hops: 0, snr: 9.9 });
  msg(aki, 27.6 * HOUR, null, 'Deal.', { tripMs: 2100 });
  msg(aki, 2.2 * HOUR, null, 'Do we meet at the lookout or the parking lot?', { tripMs: 2400 });
  msg(aki, 4 * MIN, 'Aki (Thunder Bay)', 'Parking lot at 9:30. Bring warm socks, it is windy up there.', { hops: 0, snr: 10.4 });
  aki.unread = 1;
  const mar = direct('Marcus');
  msg(mar, 6 * HOUR, 'Marcus Minneapolis', 'Did my last message reach you? I moved the radio to the window.', { hops: 3, snr: -3.8 });
  msg(mar, 5.6 * HOUR, null, 'Yes, it took a while but it came through.', { tripMs: 11400, attempt: 1 });
  msg(mar, 21 * MIN, null, 'Can you check if the Foshay repeater is up?', { state: 'noack', attempt: 2, tripMs: 0 });
  const pri = direct('Priya');
  msg(pri, 3 * DAY, 'Priya Toronto', 'Hello from Toronto, four repeaters away!', { hops: 4, snr: -2 });
  msg(pri, 3 * DAY - 600, null, 'That is a new record for me.', { tripMs: 14200 });
  const old = conv('c:0123456789AB', 'Hunter Camp', { key: '0123456789AB', available: false });
  msg(old, 40 * DAY, 'Hunter Camp', 'Closing the camp for the season. See you in spring.', { hops: 2 });
}

const last = c => { const m = c.msgs[c.msgs.length - 1]; return m ? { text: m.text, sender: m.sender, outgoing: m.outgoing, time: m.time } : null; };
const convOut = c => ({ id: c.id, title: c.title, isChannel: c.isChannel, channelIndex: c.channelIndex, key: c.key, unread: c.unread, available: c.available && st.state !== 'Offline', last: last(c), lastActivity: c.msgs.length ? Math.floor(c.msgs[c.msgs.length - 1].time / 1000) : 0, maxBytes: c.maxBytes, scope: c.isChannel ? c.scope || null : null });

// ------------------------------------------------------------------ the radio

const st = { state: 'Offline', status: '', linkName: '', demo: false, historyProblem: null, beeper: null, unread: 0 };
const settings = { sound: true, messageBeep: true, notify: true, saveHistory: true, clock24: false, autoClock: true, lastDeviceId: Q.get('last') ? 'F4A1B2C3D4E5' : '', lastDeviceName: Q.get('last') ? 'MeshCore-Jay' : '' };
let ui = {};
try { ui = Q.get('ui') ? JSON.parse(Q.get('ui')) : {}; } catch { /* keep {} */ }
const stats = { hasCore: true, hasRadio: true, hasPackets: true, batteryMv: 3980, uptimeSecs: 187400, errFlags: 0, queueLen: 0, noiseFloor: -112, lastRssi: -84, lastSnr: 6.5, txAirSecs: 412, rxAirSecs: 9120, recv: 4821, sent: 327, sentFlood: 80, sentDirect: 247, recvFlood: 4100, recvDirect: 721, recvErrors: 96, updated: now() };
let packets = [], seq = 1, trace = null, tracing = false, timers = [], scans = [];

const later = (ms, fn) => { const t = setTimeout(fn, ms); timers.push(t); return t; };
const pushState = o => { Object.assign(st, o, { unread: [...convs.values()].reduce((n, c) => n + c.unread, 0) }); emit('state', st); };
const pushConvs = () => emit('conversations', [...convs.values()].map(convOut));
const pushContacts = () => emit('contacts', people.filter(p => !p.gone).map(contactOut));
let p0;                                   // region of the next overheard packet
function packet(tx, code, name, summary, hex, redacted, when) { const p = { seq: seq++, time: when || now(), tx, code, name, summary, hex, redacted: !!redacted, scope: p0 === undefined ? null : p0 }; p0 = undefined; packets.push(p); if (packets.length > 500) packets.shift(); if (st.state !== 'Offline') emit('packets', [p]); }

function ready(demo, name) {
  if (!convs.size) fill();
  pushState({ state: 'Ready', status: demo ? 'Connected to the demo device.' : 'Connected.', demo, linkName: name, beeper: true });
  full();
  if (!Q.get('calm')) traffic();
}
function full() {
  emit('self', SELF);
  emit('device', { model: 'RAK WisMesh Pocket V3', version: 'v1.19.0', buildDate: '3 Dec 2026', maxContacts: 350, maxChannels: 8, gps: !!Q.get('gps'), clockUtc: now() });
  emit('battery', { mv: 3980, percent: 78, usedKb: 412, totalKb: 1404 });
  emit('stats', { ...stats, updated: now() });
  pushContacts(); pushConvs(); pushRegions();
  emit('trace', trace);
  emit('packets', packets);
  if (!book.size) initBook();
  sendAllReach();
}
function connect(demo, name) {
  stop();
  pushState({ state: 'Connecting', status: demo ? 'Starting the demo device...' : 'Connecting to ' + name + '...', demo, linkName: name });
  if (Q.get('fail') && !demo) { later(1500, () => pushState({ state: 'Offline', status: 'The radio did not answer. Switch it on, keep it close, and close the phone app.', demo: false })); return; }
  later(700, () => { pushState({ state: 'Syncing', status: 'Reading contacts and messages...' }); emit('self', SELF); });
  later(1500, () => ready(demo, name));
}
function stop() { for (const t of timers) clearTimeout(t); timers = []; tracing = false; trace = null; for (const p of people) p.rOpen = false; }

// ------------------------------------------------------------------ overheard packets (0x88 frames, the same bytes the radio sends)

const RP = rnd(4711);                       // the pretend air: signal, ids and filler bytes
const rb = n => Array.from({ length: n }, () => Math.floor(RP() * 256));
const hex2 = b => b.map(x => (x & 255).toString(16).padStart(2, '0').toUpperCase()).join(' ');
const le32 = v => [v & 255, (v >>> 8) & 255, (v >>> 16) & 255, (v >>> 24) & 255];
const AIR_SCOPES = ['wny', 'wny', 'us-ny', 'onny', 'yyz', 'can', '?'];
const PNAME = ['REQ', 'RESPONSE', 'TEXT', 'ACK', 'ADVERT', 'GROUP', 'GROUP DATA', 'ANON REQ', 'PATH', 'TRACE', 'MULTIPART', 'CONTROL'];
const TYPE_OF = { advert: 4, 'channel message': 5, message: 2, ack: 3, path: 8, trace: 9, request: 0, response: 1 };
const ADV = { person: 1, repeater: 2, room: 3, sensor: 4 };
const utf8 = s => [...new TextEncoder().encode(s)];
let air = { tx: stats.txAirSecs, rx: stats.rxAirSecs }, t0 = Date.now();

function advertBytes(p) {
  const loc = p.hasPos, pos = loc ? [...le32(Math.round(p.lat * 1e6)), ...le32(Math.round(p.lon * 1e6))] : [];
  const key = p.keyFull.match(/../g).map(x => parseInt(x, 16));
  return [...key, ...le32(now() - Math.floor(RP() * 60)), ...rb(64), (ADV[p.type] || 1) | 0x80 | (loc ? 0x10 : 0), ...pos, ...utf8(p.name).slice(0, 30)];
}
function payloadOf(type, p) {
  const cipher = n => rb(16 * n);
  switch (type) {
    case 4: return advertBytes(p);
    case 5: return [...rb(1), ...rb(2), ...cipher(1 + Math.floor(RP() * 4))];
    case 3: return rb(4);
    case 9: return [...rb(4), ...rb(4), 0, ...rb(1 + Math.floor(RP() * 3))];
    default: return [...rb(1), ...rb(1), ...rb(2), ...cipher(1 + Math.floor(RP() * 2))];       // text, request, response, path
  }
}
/** Signal gets weaker with every hop, with a little change from packet to packet. */
function signal(hops) {
  const snr = Math.max(-7.25, Math.min(12, Math.round((9.5 - hops * 2.1 + (RP() - 0.5) * 7) * 4) / 4));
  const rssi = Math.round(-68 - hops * 7 - RP() * 22);
  return { snr, rssi };
}
/** One overheard packet: the log line and the counters. pathIds are the repeaters it passed, in travel order. */
function radioPacket(type, route, pathIds, payload, sig, when) {
  const path = pathIds.map(id => parseInt(id, 16)), hdr = (type << 2) | route;
  const raw = [hdr, ...(route === 0 || route === 3 ? rb(4) : []), path.length, ...path, ...payload];
  const snr4 = Math.round(sig.snr * 4), frame = [0x88, snr4 & 255, sig.rssi & 255, ...raw];
  const hops = path.length, snrTxt = (sig.snr < 0 ? '' : '+') + sig.snr.toFixed(1);
  const summary = (PNAME[type] || 'TYPE ' + type) + (route >= 2 ? ' direct ' : ' flood ') + hops + (hops === 1 ? ' hop' : ' hops') + '  SNR ' + snrTxt + '  RSSI ' + sig.rssi + '  ' + raw.length + (raw.length === 1 ? ' byte' : ' bytes');
  p0 = route === 1 ? '*' : route === 0 ? AIR_SCOPES[RP() * AIR_SCOPES.length | 0] : null;
  packet(false, 0x88, 'Radio packet', summary, hex2(frame), false, when);
  stats.recv++; if (route <= 1) stats.recvFlood++; else stats.recvDirect++;
  const ms = raw.length * 3.5 + 25; air.rx += ms / 1000; stats.lastRssi = sig.rssi; stats.lastSnr = sig.snr;
}
const moveStats = () => {
  const t = (Date.now() - t0) / 1000;
  stats.noiseFloor = -112 + Math.round(Math.sin(t / 23) * 2 + (RP() - 0.5) * 2);
  stats.txAirSecs = Math.floor(air.tx); stats.rxAirSecs = Math.floor(air.rx);
  stats.uptimeSecs = 187400 + Math.floor(t); stats.updated = now();
};
const pushStats = () => { moveStats(); emit('stats', { ...stats }); };

const ROUTE_PATHS = () => people.filter(p => !p.gone && p.start && p.via && p.type !== 'unknown').map(p => [p.start, ...p.via.slice().reverse()]);
const unknownIds = n => Array.from({ length: n }, () => (16 + Math.floor(RP() * 240)).toString(16).padStart(2, '0'));
/** One packet from the air around: mostly other people's traffic, now and then an advert of somebody in the list. */
function ambient(when) {
  const routes = ROUTE_PATHS();
  if (!when && routes.length && RP() < 0.25) return heard(routes[Math.floor(RP() * routes.length)], 'advert');
  const t = RP(), pos = people.filter(x => x.hasPos);
  let type = t < 0.18 ? 4 : t < 0.5 ? 5 : t < 0.68 ? 2 : t < 0.8 ? 3 : t < 0.88 ? 8 : t < 0.93 ? 9 : t < 0.97 ? 0 : 1;
  if (type === 4 && !pos.length) type = 5;
  const route = type === 4 ? 1 : type === 9 ? 2 : (type === 3 || type === 8) && RP() < 0.5 ? 2 : RP() < 0.4 ? 0 : 1;
  const ids = type === 4 && routes.length && RP() < 0.6 ? routes[Math.floor(RP() * routes.length)].slice(1) : unknownIds(Math.floor(RP() * 5));
  radioPacket(type, route, ids, payloadOf(type, pos[Math.floor(RP() * pos.length)]), signal(ids.length), when);
}
function backlog() {
  for (let i = 0; i < 60; i++) ambient(now() - 600 + Math.floor(i * 10 + RP() * 8));
}

function traffic() {
  const routes = ROUTE_PATHS();
  let n = 0;
  const tick = () => {
    if (n % 4 === 1 && routes.length) heard(routes[(n * 5) % routes.length]);
    else ambient();
    if (n++ % 3 === 0) pushStats();
    later(1000 + Math.floor(RP() * 2000), tick);
  };
  later(1200, tick);
  later(9000, () => { incoming('c:' + byName('Aki').key, byName('Aki').name, 'Also, can you bring the spare battery?'); });
}
const newFp = () => Array.from({ length: 16 }, () => Math.floor(Math.random() * 16).toString(16)).join('');
function heard(ids, kind = 'advert', fp = newFp()) {
  const nodes = ids.map(id => { const p = people.find(x => x.start === id); return p ? node(p, id === '4a') : hop(id); });
  if (nodes[0] && nodes[0].key) { const p = people.find(x => x.key === nodes[0].key); p.lastSeen = now(); }
  const hops = kind === 'advert' ? ids.length - 1 : ids.length, sig = signal(hops);
  emit('heard', { utc: now(), snr: sig.snr, rssi: sig.rssi, kind, fp, hops, nodes: [...nodes, selfNode()] });
  const type = TYPE_OF[kind] ?? 4, origin = type === 4 ? people.find(x => x.start === ids[0] && x.hasPos) || people.find(x => x.start === ids[0]) : null;
  radioPacket(type === 4 && !origin ? 2 : type, 1, type === 4 ? ids.slice(1) : ids, payloadOf(type, origin), sig);
  seeLinks([...nodes, selfNode()], sig.snr);
}

// ------------------------------------------------------------------ link book (what the app has seen of who hears whom)

const book = new Map();
const keyOfNode = n => n.self ? SELF.keyHex.slice(0, 12) : n.key;
const bookKey = (a, b) => a < b ? a + '-' + b : b + '-' + a;
function link(a, b) {
  const k = bookKey(a, b);
  if (!book.has(k)) book.set(k, { a: a < b ? a : b, b: a < b ? b : a, first: null, last: null, times: 0, snr: null, best: null, src: [], guess: false });
  return book.get(k);
}
const addSrc = (l, s) => { if (!l.src.includes(s)) l.src.push(s); };
function sendReach(all, links) { emit('reach', { all, links: links.map(l => ({ ...l, src: [...l.src] })) }); }
/** Consecutive stops with a key are a link. The signal belongs to the last link only (the one that reaches this radio). */
function seeLinks(stops, snr) {
  const changed = [];
  for (let i = 0; i + 1 < stops.length; i++) {
    const x = stops[i], y = stops[i + 1], ka = keyOfNode(x), kb = keyOfNode(y);
    if (!ka || !kb || ka === kb) continue;
    const l = link(ka, kb);
    if (x.guess || y.guess) { if (!l.last) l.guess = true; } else l.guess = false;
    l.first = l.first || now(); l.last = now(); l.times++; addSrc(l, 'heard');
    if (i + 2 === stops.length && snr != null) { l.snr = snr; l.best = l.best == null ? snr : Math.max(l.best, snr); }
    changed.push(l);
  }
  if (changed.length) sendReach(false, changed);
}
function seeTrace(nodes, links) {
  const changed = [];
  for (let i = 0; i < links.length && i + 1 < nodes.length; i++) {
    const ka = keyOfNode(nodes[i]), kb = keyOfNode(nodes[i + 1]);
    if (!ka || !kb || ka === kb) continue;
    const l = link(ka, kb), s = Math.min(links[i].out, links[i].back);
    if (nodes[i].guess || nodes[i + 1].guess) { if (!l.last) l.guess = true; } else l.guess = false;
    l.first = l.first || now(); l.last = now(); l.times++; addSrc(l, 'trace');
    l.snr = s; l.best = l.best == null ? Math.max(links[i].out, links[i].back) : Math.max(l.best, links[i].out, links[i].back);
    changed.push(l);
  }
  if (changed.length) sendReach(false, changed);
}
const km = (a, b) => { const R = 6371, D = Math.PI / 180, dl = (b.lat - a.lat) * D, dn = (b.lon - a.lon) * D, x = Math.sin(dl / 2) ** 2 + Math.cos(a.lat * D) * Math.cos(b.lat * D) * Math.sin(dn / 2) ** 2; return 2 * R * Math.asin(Math.sqrt(x)); };

// chains of neighbors (every step 2 to 120 miles) and single links of people to the repeater they use
const CHAINS = [
  ['3f', '91', 'a2', 'b7', 'e8', 'cb', 'b4', 'f0', 'd9', '42', '57'],                          // Thunder Bay, the north shore, to Toronto
  ['3f', '85', 'f2', 'c9', '7b', '1f', 'd2', 'e5', 'f9', '1d'],                                 // along the Minnesota shore to Duluth, Minneapolis, Madison
  ['3f', '66', 'ad', '9a', 'c0', 'b0'],                                                         // west to Winnipeg
  ['d2', 'Grandma'], ['d2', 'Saint Paul'], ['d2', '5c'], ['7b', 'f7'], ['3f', 'a1'], ['3f', '18'], ['3f', 'cc'], ['66', '94'], ['1d', '73'], ['42', 'c4'], ['b0', '0e'], ['3f', '2b'],
];
const P = id => people.find(p => p.start === id) || people.find(p => p.name.startsWith(id));
const AGES = [3 * MIN, 8 * MIN, 25 * MIN, 2 * HOUR, 7 * HOUR, 20 * HOUR, 2 * DAY, 4 * DAY, 9 * DAY, 3 * 7 * DAY];
function initBook() {
  book.clear();
  if (!people.length) return;
  const r = rnd(31337);
  let n = 0;
  for (const ch of CHAINS) for (let i = 0; i + 1 < ch.length; i++) {
    const x = P(ch[i]), y = P(ch[i + 1]);
    if (!x || !y) continue;
    const d = x.hasPos && y.hasPos ? km(x, y) : 8, l = link(x.key, y.key), age = AGES[Math.floor(r() * AGES.length)] * (0.5 + r());
    const roll = r(), twin = x.start === '4a' || y.start === '4a';
    n++;
    if (roll < 0.14) { addSrc(l, 'route'); l.guess = true; continue; }                                   // saved on the radio, never seen
    l.last = Math.floor(now() - age); l.first = Math.floor(l.last - (1 + r() * 40) * DAY); l.times = 1 + Math.floor(r() * r() * 160);
    l.snr = Math.max(-7.25, Math.min(12, Math.round((11 - d * 0.07 + (r() - 0.5) * 5) * 4) / 4)); l.best = Math.min(13, l.snr + Math.round(r() * 12) / 4);
    addSrc(l, 'heard'); if (roll > 0.7 || l.times > 60) addSrc(l, 'trace'); if (roll > 0.88) addSrc(l, 'route');
    l.guess = twin;
  }
  for (const l of routeLinks()) { const o = link(l.a, l.b), had = o.src.length > 0; addSrc(o, 'route'); if (!had) o.guess = true; }
}
/** Links that follow from the routes saved on the radio: no time known. */
function routeLinks() {
  const out = [], me = SELF.keyHex.slice(0, 12);
  for (const c of people) {
    if (c.gone || !c.via) continue;
    const stops = [{ key: me, guess: false }, ...c.via.map(hop), { key: c.key, guess: false }];
    for (let i = 0; i + 1 < stops.length; i++) {
      const a = stops[i].key, b = stops[i + 1].key;
      if (!a || !b || a === b) continue;
      out.push({ a: a < b ? a : b, b: a < b ? b : a, first: null, last: null, times: 0, snr: null, best: null, src: ['route'], guess: true });
    }
  }
  return out;
}
const sendAllReach = () => sendReach(true, [...book.values()]);
function incoming(id, sender, text) {
  const c = convs.get(id); if (!c) return;
  const m = msg(c, 0, sender, text, { hops: 1, snr: 6.1 });
  c.unread++;
  packet(false, 7, 'Message', 'A message arrived', '07a1c3d4e5f60100' + [...text].slice(0, 24).map(x => x.charCodeAt(0).toString(16).padStart(2, '0')).join(''));
  emit('message', { conv: id, msg: m }); pushConvs(); pushState({});
}

function deliver(c, m, good) {
  const up = o => { Object.assign(m, o); emit('messageUpdate', { conv: c.id, msg: m }); pushConvs(); };
  later(250, () => up({ state: 'sending' }));
  later(900, () => up({ state: 'sent' }));
  if (c.isChannel) return;
  if (good) later(2600, () => { up({ state: 'delivered', tripMs: 2350 }); });
  else { later(2400, () => up({ state: 'sending', attempt: 1 })); later(4200, () => up({ state: 'noack' })); }
}

/** Repeaters nearby pass an own channel message on, and the radio hears some of them. */
function repeats() { const fp = newFp(); [['3f'], ['66', '3f'], ['5c', '7b', '3f']].forEach((p, i) => later([1200, 2500, 4000][i], () => heard(p, 'channel message', fp))); }

const cmds = {
  hello: () => {
    if (Q.get('auto')) setTimeout(() => ready(!Q.get('real'), Q.get('real') ? 'MeshCore-Jay' : 'Demo radio'), 0);
    else if (Q.get('last')) { fill(); setTimeout(pushConvs, 0); }
    return { version: '2.0', settings, ui, bleAvailable: Q.get('ble') !== '0', state: st };
  },
  'scan.start': () => {
    if (Q.get('ble') === '0') throw new Error('Bluetooth is not available on this PC.');
    const list = [['F4A1B2C3D4E5', 'MeshCore-Jay', -52, true, true], ['C0FFEE123456', 'MeshCore-Aki', -71, false, true], ['AA11BB22CC33', 'WisMesh Pocket 3F2A', -88, false, true], ['0011223344AA', '', -90, false, false]];
    list.forEach((d, i) => scans.push(setTimeout(() => emit('scan', { address: d[0], name: d[1], rssi: d[2], paired: d[3], meshcore: d[4] }), 500 + i * 450)));
  },
  'scan.stop': () => { scans.forEach(clearTimeout); scans = []; },
  connect: a => { settings.lastDeviceId = a.address; settings.lastDeviceName = a.name; connect(false, a.name || 'the radio'); },
  'connect.demo': () => connect(true, 'Demo radio'),
  disconnect: () => { stop(); pushState({ state: 'Offline', status: 'Disconnected.', demo: false, linkName: '', beeper: null }); pushConvs(); emit('contacts', []); },
  'chat.messages': a => {
    const c = convs.get(a.conv); if (!c) throw new Error('I cannot find that chat.');
    const end = a.before ? c.msgs.findIndex(m => m.id === a.before) : c.msgs.length, from = Math.max(0, end - a.limit);
    return { messages: c.msgs.slice(from, end), more: from > 0 };
  },
  'chat.send': a => {
    const c = convs.get(a.conv); if (!c) throw new Error('I cannot find that chat.');
    const m = msg(c, 0, null, a.text, { state: 'queued', tripMs: 0 });
    packet(true, c.isChannel ? 3 : 2, 'Send text', 'A message of ' + a.text.length + ' letters', '0200' + 'a1'.repeat(6));
    emit('message', { conv: c.id, msg: m }); pushConvs();
    deliver(c, m, !/fail/i.test(a.text));
    if (c.isChannel) repeats();
    air.tx += 0.2; stats.sent++; stats.sentFlood++;
    return { msg: m };
  },
  'chat.retry': a => {
    const c = convs.get(a.conv), m = c && c.msgs.find(x => x.id === a.id);
    if (!m) throw new Error('I cannot find that message.');
    if (!m.outgoing) throw new Error('This message cannot be sent again.');
    Object.assign(m, { state: 'queued', attempt: 0, error: '', time: Date.now() });          // a new time makes it a new packet
    emit('messageUpdate', { conv: c.id, msg: m }); pushConvs();
    deliver(c, m, true);
    if (c.isChannel) repeats();
    return { msg: m };
  },
  'chat.read': a => {
    let any = false;
    for (const c of convs.values()) if ((a.all || c.id === a.conv) && c.unread) { c.unread = 0; any = true; }
    if (any || a.all) { pushConvs(); pushState({}); }
  },
  'room.login': async a => {
    const c = people.find(x => x.key === a.key && x.type === 'room');
    if (!c) throw new Error('I cannot find that room.');
    if (st.state !== 'Ready') throw new Error('Not connected. Connect to your device first.');
    if (!a.password && !c.rSaved) throw new Error('Type the password of this room first.');
    await new Promise(r => setTimeout(r, 1500));
    if (a.password === 'wrong') throw new Error('The room did not accept that password.');
    if (st.state !== 'Ready') throw new Error('The connection to the radio was lost.');
    c.rOpen = true;
    if (a.password) c.rSaved = !!a.remember;
    pushContacts();
    const id = 'c:' + c.key;
    if (!convs.has(id)) { conv(id, c.name, { key: c.key }); pushConvs(); }
    later(1500, () => incoming(id, 'Wren', 'Welcome to the board! Say hi and tell us where you are.'));
    later(3200, () => incoming(id, 'Aki (Thunder Bay)', 'Range test is Saturday at 10 from Mount McKay. All welcome.'));
  },
  'room.logout': a => { const c = people.find(x => x.key === a.key && x.type === 'room'); if (!c) throw new Error('I cannot find that room.'); c.rOpen = false; pushContacts(); },
  'room.forget': a => { const c = people.find(x => x.key === a.key && x.type === 'room'); if (!c) throw new Error('I cannot find that room.'); c.rSaved = false; pushContacts(); },
  'scope.set': a => {
    const c = convs.get(a.conv); if (!c || !c.isChannel) throw new Error('I cannot find that channel.');
    const s = a.scope == null ? null : String(a.scope).trim().toLowerCase().replace(/^#/, '') || '*';
    if (s && s !== '*' && !REGION.test(s)) throw new Error('Use only the letters a to z, digits and hyphens in a region name.');
    c.scope = s; pushConvs();
  },
  'region.default': a => { const s = String(a.name || '').toLowerCase(); if (s && !REGION.test(s)) throw new Error('Use only the letters a to z, digits and hyphens in a region name.'); regionDefault = s || null; pushRegions(); },
  'channel.join': a => {
    let n = String(a.name || '').trim();
    if (!a.key && !/^public$/i.test(n)) { n = '#' + n.replace(/^#/, '').toLowerCase(); if (!/^#[a-z0-9-]{1,30}$/.test(n)) throw new Error('Use only the letters a to z, digits and hyphens after the #.'); }
    if (a.key && !/^([0-9a-f]{32}|[A-Za-z0-9+/]{22}(==)?)$/i.test(a.key.trim())) throw new Error('That key does not look right.');
    const all = [...convs.values()].filter(c => c.isChannel);
    if (all.some(c => c.available && c.title === n)) throw new Error('That channel is already on your radio.');
    let c = all.find(x => x.title === n);
    if (c) c.available = true;
    else { let i = 0; while (all.some(x => x.available && x.channelIndex === i)) i++; c = conv('g:' + i + ':' + n, n, { isChannel: true, channelIndex: i, maxBytes: 140 }); }
    pushConvs(); return { conv: c.id };
  },
  'channel.leave': a => { const c = convs.get(a.conv); if (!c || !c.isChannel || !c.available) throw new Error('That channel is not on your radio.'); c.available = false; pushConvs(); },
  'loc.set': a => { if (!(Math.abs(a.lat) <= 90 && Math.abs(a.lon) <= 180) || (!a.lat && !a.lon)) throw new Error('That is not a place on the earth.'); SELF.lat = a.lat; SELF.lon = a.lon; emit('self', SELF); },
  'loc.clear': () => { SELF.lat = SELF.lon = null; emit('self', SELF); },
  'loc.share': a => { SELF.shareLoc = !!a.on; emit('self', SELF); },
  'contact.add': a => {
    const key = String(a.key || '').toUpperCase(), name = String(a.name || '').trim().slice(0, 31) || 'New contact';
    if (!/^[0-9A-F]{64}$/.test(key)) throw new Error('That is not a complete contact key.');
    if (!['person', 'repeater', 'room', 'sensor'].includes(a.type)) throw new Error('I do not know this kind of contact.');
    if (key === SELF.keyHex) throw new Error('That is your own radio.');
    if (people.some(p => !p.gone && p.key === key.slice(0, 12))) throw new Error('This contact is already in your list.');
    people.push({ name, type: a.type, keyFull: key, key: key.slice(0, 12), lat: null, lon: null, hasPos: false, lastSeen: now(), via: null, hops: -1, favourite: false, onDevice: true, start: '' });
    pushContacts();
  },
  'reach.clear': () => { book.clear(); for (const l of routeLinks()) { const o = link(l.a, l.b); o.src = ['route']; o.guess = true; } sendAllReach(); },
  'chat.clear': a => { for (const c of convs.values()) if (a.all || c.id === a.conv) { c.msgs = []; c.unread = 0; } pushConvs(); },
  'chat.open': a => { const p = people.find(x => x.key === a.key), id = 'c:' + a.key; if (!convs.has(id)) { conv(id, p.name, { key: a.key }); pushConvs(); } return { conv: id }; },
  'contacts.refresh': () => new Promise(r => setTimeout(() => { pushContacts(); r(); }, 700)),
  'contact.resetPath': a => { const p = people.find(x => x.key === a.key); p.via = null; p.hops = -1; pushContacts(); },
  'contact.remove': a => { people.splice(people.findIndex(x => x.key === a.key), 1); pushContacts(); pushConvs(); },
  'trace.start': a => {
    const c = people.find(x => x.key === a.key), why = whyNot(c); if (why) throw new Error(why);
    const r = routeOf(c), nodes = c.type === 'repeater' ? r : r.slice(0, -1);
    tracing = true;
    trace = { state: 'sending', text: 'Sending the trace...', target: c.name, targetKey: c.key, startedMs: Date.now(), timeoutMs: 0, tripMs: 0, reachesTarget: c.type === 'repeater', nodes, links: [] };
    const push = o => { trace = { ...trace, ...o }; emit('trace', trace); pushContacts(); };
    push({});
    later(400, () => push({ state: 'waiting', timeoutMs: 9000, text: 'Waiting for the trace to come back...' }));
    const vals = [[9.5, 8.25], [4.75, -1.5], [-5.25, -6], [2.5, 1], [7, 6.5]];
    if (c.name === 'Hilltop Ames') later(4000, () => { tracing = false; push({ state: 'noanswer', text: 'No answer came back. The trace may have been lost, or a repeater on the way did not pass it on.' }); });
    else later(+(Q.get('trace') || 2600), () => { tracing = false; const links = nodes.slice(1).map((_, i) => { const [out, back] = vals[i % 5], m = Math.min(out, back) + 7.5; return { out, back, grade: m >= 10 ? 'strong' : m >= 4 ? 'fair' : 'weak' }; }); push({ state: 'done', tripMs: 2230, text: 'Trace finished.', links }); seeTrace(nodes, links); });
  },
  'stats.refresh': () => new Promise(r => setTimeout(() => { moveStats(); emit('stats', { ...stats }); r(); }, 300)),
  advert: () => new Promise(r => setTimeout(() => { packet(true, 7, 'Announce', 'Your radio announced itself', '0701'); r(); }, 500)),
  'radio.set': a => { Object.assign(SELF, a); emit('self', SELF); },
  'radio.power': a => { SELF.txPower = a.dbm; emit('self', SELF); },
  'device.name': a => { SELF.name = a.name; emit('self', SELF); },
  'device.clock': () => {}, 'device.beeper': a => pushState({ beeper: a.on }),
  'device.reboot': () => { later(600, () => { stop(); pushState({ state: 'Offline', status: 'The radio restarted. Connect again to carry on.', demo: false }); emit('contacts', []); }); },
  'packets.clear': () => { packets = []; },
  'settings.set': a => { Object.assign(settings, a); }, 'ui.set': a => { Object.assign(ui, a); window.__mockUi = ui; },
  'data.open': () => {}, 'win.theme': a => { window.__winTheme = a; }, clipboard: a => { window.__clipboard = a.text; }, sound: a => { (window.__sounds = window.__sounds || []).push(a.name); },
};

export function start(receive) {
  send = m => setTimeout(() => receive(m), 0);
  window.__mock = { heard, incoming, book, ambient, people, pushState, drop: () => { stop(); pushState({ state: 'Offline', status: 'The connection to the radio was lost.', demo: false }); emit('contacts', []); pushConvs(); }, log: [] };
  for (const [tx, name, sum, hex] of [[true, 'Start', 'The app says hello', '0103000000000000'], [false, 'Self info', 'Name, key and radio settings', '05011416'], [true, 'Device query', 'Asks for the model', '1603'], [false, 'Device info', 'Model and firmware', '0d0c????????57697', 1]]) packet(tx, parseInt(hex.slice(0, 2), 16), name, sum, hex, !!name.includes('Device info'), Q.get('auto') ? now() - 640 : 0);
  if (Q.get('auto') && !Q.get('empty')) backlog();
  return async m => {
    window.__mock.log.push(m.cmd);
    let r;
    try {
      const f = cmds[m.cmd];
      if (!f) throw new Error('I do not know the command ' + m.cmd + '.');
      r = { id: m.id, ok: true, text: '', data: (await f(m.args || {})) ?? null };
    } catch (e) { r = { id: m.id, ok: false, text: e.message, data: null }; }
    send(structuredClone(r));
  };
}
