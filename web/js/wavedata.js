// Collects what the radio hands over, from the moment the app starts: heard packets and the noise and air seconds from stats.
// The data lives here, not in the page, so the Waves page shows the past when it opens.
import { S, subscribe } from './store.js';
import { parseFrame } from './airpacket.js';

export const MAX_PACKETS = 3000, MAX_AGE = 2 * 3600;
export const W = { packets: [], noise: [], air: [], startAir: null, demo: false, lastSeq: -1, gen: 0 };
const listeners = [];
export const onWaveData = fn => { listeners.push(fn); };
const tell = () => { for (const fn of listeners) { try { fn(); } catch (e) { console.error(e); } } };
const now = () => Date.now() / 1000;

function reset() {
  W.packets = []; W.noise = []; W.air = []; W.startAir = null; W.lastSeq = -1; W.gen++;
}

function takePackets() {
  const src = S.packets || [];
  if (S.state.demo !== W.demo) { reset(); W.demo = !!S.state.demo; }
  if (!src.length) { if (W.lastSeq >= 0) { W.lastSeq = -1; } return; }
  if (src[src.length - 1].seq < W.lastSeq) { reset(); W.demo = !!S.state.demo; }   // a new connection starts counting again
  let added = false;
  for (const p of src) {
    if (p.seq <= W.lastSeq) continue;
    W.lastSeq = p.seq;
    if (p.code !== 0x88 || p.tx) continue;
    const f = parseFrame(p.hex);
    if (!f.ok || f.rssi === null) continue;
    W.packets.push({ seq: p.seq, t: +p.time || now(), rssi: f.rssi, snr: f.snr, type: f.type, route: f.route, len: f.frameLen, scope: p.scope || null, hex: p.hex, redacted: !!p.redacted, name: p.name, summary: p.summary });
    added = true;
  }
  const old = now() - MAX_AGE;
  let cut = 0;
  while (cut < W.packets.length - MAX_PACKETS || (cut < W.packets.length && W.packets[cut].t < old)) cut++;
  if (cut) W.packets.splice(0, cut);
  if (added) tell();
}

function takeStats() {
  const st = S.stats;
  if (!st) return;
  const t = now();
  if (typeof st.noiseFloor === 'number' && st.hasRadio) {
    const last = W.noise[W.noise.length - 1];
    if (!last || t - last.t > 0.5) W.noise.push({ t, v: st.noiseFloor });
  }
  if (typeof st.txAirSecs === 'number' && typeof st.rxAirSecs === 'number' && st.hasRadio) {
    const last = W.air[W.air.length - 1];
    if (last && (st.txAirSecs < last.tx || st.rxAirSecs < last.rx)) { W.air = []; W.startAir = null; }   // the radio restarted
    const l2 = W.air[W.air.length - 1];
    if (!l2 || t - l2.t > 0.5) W.air.push({ t, tx: st.txAirSecs, rx: st.rxAirSecs, up: st.uptimeSecs || 0 });
    if (!W.startAir) W.startAir = { t, tx: st.txAirSecs, rx: st.rxAirSecs, up: st.uptimeSecs || 0 };
  }
  const old = t - MAX_AGE;
  while (W.noise.length && W.noise[0].t < old) W.noise.shift();
  while (W.air.length && W.air[0].t < old) W.air.shift();
  tell();
}

let wasOffline = true;
subscribe(['state'], () => {
  const off = S.state.state === 'Offline';
  if (off) { W.noise = []; W.air = []; W.startAir = null; tell(); }
  else if (wasOffline) { reset(); W.demo = !!S.state.demo; tell(); }       // a new connection: older data belongs to another radio
  wasOffline = off;
});
subscribe(['packets', 'state'], takePackets);
subscribe(['stats'], takeStats);
