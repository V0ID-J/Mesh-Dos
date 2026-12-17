// "Heard 3 repeats" under your own channel messages: how often this radio heard a repeater pass the message on.
// The radio reports every packet it hears. Copies of one packet share a fingerprint (fp). Nothing is decrypted, so the first
// repeated channel packet that is new within 10 seconds after you sent something is taken to be yours.
import { S, onEvent, saveUi, changed } from './store.js';

const MATCH = 10000, COUNT = 120000, LISTEN = 30000, FORGET = 600000, KEEP = 300;

let pending = [];            // sent and not heard yet: { key, t }
const sentAt = new Map();    // key -> when it was sent, this session only
const seen = new Map();      // fp -> { key or null (somebody else's), t (first heard) }

const keyOf = (conv, m) => conv + '|' + m.time;

function sent(conv, m) {
  const c = S.convById.get(conv), key = keyOf(conv, m);
  if (!m.outgoing || !c || !c.isChannel) return;
  if (m.state === 'failed') { pending = pending.filter(p => p.key !== key); sentAt.delete(key); return; }
  if (S.ui.repeats[key]) return;
  // the clock starts again when the message leaves after waiting, or after "Try again"
  const t = Date.now(), p = pending.find(x => x.key === key);
  if (p) p.t = t; else pending.push({ key, t });
  sentAt.set(key, t);
  setTimeout(() => changed('messages'), LISTEN + 100);      // "Listening" becomes "No repeats heard"
}

function heard(d) {
  if (d.kind !== 'channel message' || !d.fp) return;
  const t = Date.now(), old = seen.get(d.fp);
  if (old) { if (old.key && t - old.t <= COUNT) add(old.key); return; }
  for (const [fp, x] of seen) if (t - x.t > FORGET) seen.delete(fp);
  pending = pending.filter(p => t - p.t < MATCH);
  // the radio does not report its own sending, so a packet without a repeater is never yours
  const mine = d.hops >= 1 ? pending.shift() : null;
  seen.set(d.fp, { key: mine ? mine.key : null, t });
  if (mine) add(mine.key);
}

function add(key) {
  const r = S.ui.repeats;
  r[key] = (r[key] || 0) + 1;
  const keys = Object.keys(r);                              // oldest first
  for (const k of keys.slice(0, Math.max(0, keys.length - KEEP))) delete r[k];
  saveUi('messages');
}

onEvent('message', sent);
onEvent('messageUpdate', (conv, m) => { if (m.state === 'sending' || m.state === 'sent' || m.state === 'failed') sent(conv, m); });
onEvent('heard', heard);

/** { n } when heard, 'listening', 'none', or null when nothing is known (older messages, private chats, not sent yet). */
export function repeatsOf(conv, m) {
  const c = S.convById.get(conv);
  if (!m.outgoing || !c || !c.isChannel) return null;
  const key = keyOf(conv, m), n = S.ui.repeats[key];
  if (n) return { n };
  const t = sentAt.get(key);
  return !t || m.state !== 'sent' ? null : Date.now() - t < LISTEN ? 'listening' : 'none';
}

/** After a chat is deleted its counts go, too. Without a chat: all of them. */
export function forgetRepeats(conv) {
  const of = k => !conv || k.startsWith(conv + '|');
  for (const k of Object.keys(S.ui.repeats)) if (of(k)) delete S.ui.repeats[k];
  pending = pending.filter(p => !of(p.key));
  for (const k of [...sentAt.keys()]) if (of(k)) sentAt.delete(k);
  for (const x of seen.values()) if (x.key && of(x.key)) x.key = null;
  saveUi('messages');
}
