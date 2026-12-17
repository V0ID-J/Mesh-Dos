// What the page knows right now. Filled only by bridge events; pages read S and subscribe to topics.
import { call, on } from './bridge.js';

export const S = {
  version: '', ble: true, settings: { sound: true, messageBeep: true, saveHistory: true, notify: true, clock24: false, autoClock: true, lastDeviceId: '', lastDeviceName: '' },
  ui: {},
  state: { state: 'Offline', status: '', linkName: '', demo: false, historyProblem: null, beeper: null, unread: 0 },
  self: null, device: null, battery: null, stats: null, trace: null,
  contacts: [], byKey: new Map(), convs: [], convById: new Map(),
  regions: { supported: false, known: false, default: null, defaultSupported: false },
  reach: new Map(),     // 'A-B' -> link between two nodes that was really seen, see bridge.js "reach"
  heard: [], packets: [], scan: new Map(), scanError: '',
  msgs: new Map(),      // conv id -> { list, more, loaded, loading, error }
  fresh: new Set(),     // keys first seen in the last 14 days
  gotContacts: false,
  dataDemo: false,      // what is on screen came from the demo, also after the demo was left
  lastSelf: null,       // the last known name and place of your own radio, kept after a disconnect
};

const DEFAULT_UI = {
  theme: 'system', textSize: 1, compact: false, scanlines: false, notify: 'all', nav: 'auto',
  map: { style: 'auto', names: true, allRoutes: false, live: true, rings: false, region: '', within: 0, types: { person: true, repeater: true, room: true, sensor: true, unknown: true }, view: null },
  reach: { within: 0, repeatersOnly: false, view: null },
  waves: { minutes: 10 },
  contacts: { filter: 'all', sort: 'recent' },
  drafts: {}, lastConv: '', muted: {}, hidden: {}, regionsRecent: [], regionsKnown: [], lastLoc: null, emoji: [],
  repeats: {},          // conv id|time of an own channel message -> how often a repeat was heard (repeats.js)
};

const subs = [];
let dirty = new Set(), scheduled = false;

/** fn(changedTopics: Set) runs once after a burst of changes. */
export function subscribe(topics, fn) { subs.push({ topics, fn }); }

export function changed(...topics) {
  for (const t of topics) dirty.add(t);
  if (scheduled) return;
  scheduled = true;
  setTimeout(flush, 0);
}

// News must not redraw a button while it is being pressed, or the click is lost. A long press or a drag waits 600 ms at most.
let pressedAt = 0;
addEventListener('pointerdown', () => { pressedAt = Date.now(); }, true);
for (const ev of ['pointerup', 'pointercancel']) addEventListener(ev, () => { setTimeout(() => { pressedAt = 0; }, 0); }, true);       // the click itself comes first

function flush() {
  if (pressedAt && Date.now() - pressedAt < 600) { setTimeout(flush, 30); return; }
  scheduled = false;
  const d = dirty; dirty = new Set();
  for (const s of subs) {
    if (!s.topics.some(t => d.has(t))) continue;
    try { s.fn(d); } catch (e) { console.error(e); }
  }
}

export const isReady = () => S.state.state === 'Ready';
export const isOffline = () => S.state.state === 'Offline';
export const isBusy = () => S.state.state === 'Connecting' || S.state.state === 'Syncing';
export const unreadTotal = () => S.convs.reduce((n, c) => n + (S.ui.hidden && S.ui.hidden[c.id] ? 0 : c.unread || 0), 0);
export const contact = key => S.byKey.get(key) || null;

// ------------------------------------------------------------------ settings

let uiTimer = 0;
export function saveUi(...topics) {
  clearTimeout(uiTimer);
  uiTimer = setTimeout(() => call('ui.set', S.settings.saveHistory ? S.ui : { ...S.ui, drafts: {}, repeats: {} }), 400);
  changed('ui', ...topics);
}
export async function setSetting(key, value) {
  const before = S.settings[key];
  S.settings[key] = value;
  changed('settings');
  const r = await call('settings.set', { [key]: value });
  if (!r.ok) { S.settings[key] = before; changed('settings'); }
  return r;
}

const lowerFirst = o => { const r = {}; for (const k in o || {}) r[k[0].toLowerCase() + k.slice(1)] = o[k]; return r; };

function mergeUi(u) {
  const d = structuredClone(DEFAULT_UI);
  u = u && typeof u === 'object' && !Array.isArray(u) ? u : {};
  const out = { ...d, ...u };
  out.map = { ...d.map, ...(u.map || {}) };
  out.map.types = { ...d.map.types, ...((u.map || {}).types || {}) };
  out.reach = { ...d.reach, ...(u.reach || {}) };
  out.waves = { ...d.waves, ...(u.waves || {}) };
  out.contacts = { ...d.contacts, ...(u.contacts || {}) };
  for (const k of ['repeats', 'drafts', 'muted', 'hidden']) out[k] = u[k] && typeof u[k] === 'object' && !Array.isArray(u[k]) ? { ...u[k] } : {};
  if (!Array.isArray(out.emoji)) out.emoji = [];
  out.regionsRecent = (Array.isArray(out.regionsRecent) ? out.regionsRecent : []).filter(x => typeof x === 'string').slice(0, 8);
  out.regionsKnown = (Array.isArray(out.regionsKnown) ? out.regionsKnown : []).filter(x => typeof x === 'string').slice(0, 40);
  if (!out.lastLoc || typeof out.lastLoc.lat !== 'number' || typeof out.lastLoc.lon !== 'number') out.lastLoc = null;
  return out;
}

// ------------------------------------------------------------------ messages

export function thread(conv) {
  if (!S.msgs.has(conv)) S.msgs.set(conv, { list: [], more: false, loaded: false, loading: false, error: '' });
  return S.msgs.get(conv);
}

export async function loadMessages(conv, older) {
  const t = thread(conv);
  if (t.loading || (older && !t.more)) return;
  t.loading = true; t.error = '';
  changed('messages');
  const args = { conv, limit: 60 };
  if (older && t.list.length) args.before = t.list[0].id;
  const r = await call('chat.messages', args);
  t.loading = false;
  if (!r.ok) { t.error = r.text || 'These messages could not be loaded.'; changed('messages'); return; }
  const list = Array.isArray(r.data) ? r.data : (r.data && r.data.messages) || [];
  t.more = Array.isArray(r.data) ? false : !!(r.data && r.data.more);
  const have = new Set(list.map(m => m.id));
  // what arrived while the question was on its way is newer than the answer
  t.list = list.concat(t.list.filter(m => !have.has(m.id)));
  t.loaded = true;
  changed('messages');
}

function putMessage(conv, msg) {
  const t = S.msgs.get(conv);
  if (!t) return;
  const i = t.list.findIndex(m => m.id === msg.id);
  if (i >= 0) t.list[i] = msg; else t.list.push(msg);
  changed('messages');
}

// ------------------------------------------------------------------ first seen

const NEW_DAYS = 14;
/** The app keeps the book (contact.firstSeen: 0 = known from the start, null = unknown). */
function markFresh() {
  const limit = Date.now() / 1000 - NEW_DAYS * 86400;
  S.fresh = new Set(S.contacts.filter(c => c.firstSeen > limit).map(c => c.key));
}

// ------------------------------------------------------------------ events

const listeners = { message: [], messageUpdate: [], heard: [], state: [] };
export function onEvent(ev, fn) { listeners[ev].push(fn); }
const tell = (ev, ...a) => { for (const fn of listeners[ev]) { try { fn(...a); } catch (e) { console.error(e); } } };

function setState(d) {
  if (!d) return;
  const before = S.state;
  S.state = { ...S.state, ...d };
  if (S.state.state === 'Offline' && before.state !== 'Offline') {
    if (S.self) S.lastSelf = { name: S.self.name, key: (S.self.keyHex || '').slice(0, 12).toUpperCase(), lat: S.self.lat, lon: S.self.lon };
    S.self = S.device = S.battery = S.stats = S.trace = null;
    S.heard = []; S.gotContacts = false;
    changed('self', 'device', 'battery', 'stats', 'trace', 'heard');
  }
  // quick changes are sent as one, so Connecting may never show up here
  if (S.state.state !== 'Offline' && (before.state === 'Offline' || (S.state.state === 'Connecting' && before.state !== 'Connecting'))) { S.packets = []; S.msgs.clear(); changed('packets', 'messages'); }
  changed('state');
  if (before.state !== S.state.state) tell('state', S.state.state, before.state);
}

function setContacts(list) {
  S.contacts = list || [];
  S.byKey = new Map(S.contacts.map(c => [c.key, c]));
  S.gotContacts = true;
  if (S.state.state !== 'Offline') S.dataDemo = !!S.state.demo;
  markFresh();
  changed('contacts');
}

function setConvs(list) {
  S.convs = list || [];
  S.convById = new Map(S.convs.map(c => [c.id, c]));
  changed('conversations');
}

let lastKey = '';
function setSelf(d) {
  S.self = d;
  if (d) S.lastSelf = null;
  if (d && (d.lat || d.lon) && !S.state.demo && (!S.ui.lastLoc || S.ui.lastLoc.lat !== d.lat || S.ui.lastLoc.lon !== d.lon)) { S.ui.lastLoc = { lat: d.lat, lon: d.lon }; saveUi(); }
  if (d && d.keyHex !== lastKey) {                 // another radio has other chats, also under the same names
    if (lastKey) { S.msgs.clear(); changed('messages', 'conversations'); }
    lastKey = d.keyHex;
  }
  changed('self');
}
/** The clock of the radio right now (unix seconds) or null. The app sends it only when it drifts, so it is carried on here. */
export const radioClock = () => S.device && S.device.clockUtc ? S.device.clockUtc + (Date.now() - S.device.at) / 1000 : null;

function wire() {
  on('state', setState);
  on('self', setSelf);
  on('device', d => { S.device = d && { ...d, at: Date.now() }; changed('device'); });
  for (const k of ['battery', 'stats', 'trace']) on(k, d => { S[k] = d; changed(k); });
  on('contacts', setContacts);
  on('conversations', setConvs);
  on('message', d => { putMessage(d.conv, d.msg); tell('message', d.conv, d.msg); });
  on('messageUpdate', d => { putMessage(d.conv, d.msg); tell('messageUpdate', d.conv, d.msg); });
  on('scan', d => { S.scan.set(d.address, { ...d, at: Date.now() }); changed('scan'); });
  on('scanError', d => { S.scanError = (d && d.text) || 'The search for radios did not work.'; changed('scan'); });
  on('heard', d => { S.heard.push(d); if (S.heard.length > 400) S.heard.shift(); changed('heard'); tell('heard', d); });
  on('regions', d => { S.regions = d || { supported: false, known: false, default: null, defaultSupported: false }; changed('regions'); });
  on('reach', d => {
    if (!d) return;
    if (d.all) S.reach.clear();
    for (const l of d.links || []) S.reach.set(l.a + '-' + l.b, l);
    changed('reach');
  });
  on('packets', d => {
    const last = S.packets.length ? S.packets[S.packets.length - 1].seq : -1;
    S.packets.push(...(d || []).filter(p => p.seq > last));
    if (S.packets.length > 500) S.packets.splice(0, S.packets.length - 500);
    changed('packets');
  });
}

export async function boot() {
  S.ui = mergeUi(null);
  wire();
  const r = await call('hello', {});
  const d = r.data || {};
  S.version = d.version || '';
  S.ble = d.bleAvailable !== false;
  S.settings = { ...S.settings, ...lowerFirst(d.settings) };
  S.ui = mergeUi(d.ui);
  setState(d.state);
  changed('ui', 'settings');
  return r;
}
