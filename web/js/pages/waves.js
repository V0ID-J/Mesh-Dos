// Waves: what your radio really heard, over time. Not the radio waves themselves: the radio hands over finished packets only.
import { h, icon, keyed, arrowNav, reducedMotion } from '../dom.js';
import { S, subscribe, saveUi, isReady, isOffline, changed } from '../store.js';
import { call } from '../bridge.js';
import { segmented, empty } from '../ui.js';
import { css } from '../theme.js';
import { clock, plural, signed, khz } from '../format.js';
import { openConnectPanel } from '../nav.js';
import { scopeChip, scopeName, scopeWords, tally } from '../regions.js';
import { W, onWaveData } from '../wavedata.js';
import { parseFrame, kindOf, KINDS, ROUTES, pathIds, nameStop, decodeAdvert, decodeTrace, traceSnrs, airtime, hex2 } from '../airpacket.js';
import { readColors, drawSignal, drawSnr, drawTimeline, SLOT, ageLabel, kindColor } from '../wavedraw.js';
import { drawChirp, symbolMs } from '../wavechirp.js';

const RANGES = [{ id: '2', name: '2 min' }, { id: '10', name: '10 min' }, { id: '60', name: '1 hour' }];
let root, els = {}, visible = false, dirty = true, listDirty = true, detailDirty = true, airDirty = true, colors = null;
let paused = null, sel = null, hoverT = 0, pollTimer = 0, polling = false, tickN = 0, sweep = null, sweepFrom = 0, timeline = { shown: [], x0: 0 }, geo = null, snrGeo = null;
const ro = typeof ResizeObserver === 'function' ? new ResizeObserver(() => { dirty = true; }) : null;
const minutes = () => ({ 2: 2, 10: 10, 60: 60 })[S.ui.waves && S.ui.waves.minutes] || 10;
const nowT = () => paused || Date.now() / 1000;
const noiseAt = t => { let v = null; for (const n of W.noise) { if (n.t <= t + 20) v = n.v; else break; } return v === null && W.noise.length ? W.noise[0].v : v; };
const gapOf = p => { const n = noiseAt(p.t); return Math.max(0, n === null ? p.snr : p.rssi - n); };
const inWindow = () => { const t1 = nowT(), t0 = t1 - minutes() * 60; return W.packets.filter(p => p.t >= t0 && p.t <= t1 + 1); };
const fmtP = v => (v < 10 ? v.toFixed(1) : Math.round(v)) + '%';
const fmtS = v => v < 1 ? Math.round(v * 1000) + ' ms' : v.toFixed(2) + ' s';

export function init(el) {
  root = el;
  els.range = h('div');
  els.pause = h('button.btn.small', { data: { testid: 'wave-pause' }, onclick: () => { paused = paused ? null : Date.now() / 1000; paint(); dirty = true; } });
  els.honest = h('p.wave-honest', { data: { testid: 'wave-honest' } }, icon('info'), h('span',
    'Your radio decodes the radio waves itself and passes on only finished packets, so real waveforms cannot be shown. That would need a separate receiver (an SDR). Below is what is real: the packets your radio heard, and how strong they were at your radio.'));
  els.readout = h('p.wave-readout', { aria: { live: 'off' }, data: { testid: 'wave-readout' } }, 'Move over the chart to read a value.');
  els.chart = h('canvas.wv-chart', { data: { testid: 'wave-chart' }, role: 'img', aria: { label: 'Chart of the signal strength of each packet your radio heard, and the noise floor' } });
  els.snr = h('canvas.wv-snr', { data: { testid: 'wave-snr' }, role: 'img', aria: { label: 'Chart of the SNR of each packet your radio heard' } });
  els.time = h('canvas.wv-time', { tabIndex: 0, data: { testid: 'wave-timeline' }, role: 'group', aria: { label: 'Timeline of heard packets, one bar each. Use the left and right arrow keys to pick one.' } });
  els.legend = h('ul.wave-legend', { data: { testid: 'wave-legend' } });
  els.list = h('div.wave-list', { role: 'list', data: { testid: 'wave-list' } });
  els.air = h('section.card', { data: { testid: 'wave-air' } });
  els.scopes = h('section.card', { data: { testid: 'wave-scopes' } });
  els.detail = h('section.card.wave-detail', { data: { testid: 'wave-detail' }, aria: { live: 'polite' } });
  els.chirp = h('canvas.wv-chirp', { data: { testid: 'wave-chirp' }, role: 'img', aria: { label: 'A drawing of how LoRa signals look with your settings, not a recording' } });
  els.chirpNote = h('p.dim');
  els.chirpCard = h('section.card', h('header', icon('waves'), h('h2', 'How a LoRa signal looks')),
    h('div.card-body', els.chirp, h('p.wave-fine', 'A drawing of how LoRa signals look with your settings, not a recording'), els.chirpNote,
      h('button.btn.small', { data: { testid: 'wave-replay' }, onclick: () => replay() }, icon('play'), 'Show it sweeping')));
  els.signal = h('section.card', h('header', icon('waves'), h('h2', 'Signal over time')),
    h('div.card-body', h('p.dim', 'Each dot is one packet your radio heard, placed by when it came and how strong it was. Dots are not joined: they are separate packets. The dashed line is the background noise. A dot far above the line is easy to read. These numbers are measured at your radio, so they describe only the last hop of the packet.'),
      els.chart, els.snr, els.readout));
  els.emptyBox = h('div');
  els.timeCard = h('section.card', h('header', icon('list'), h('h2', 'Packet timeline')),
    h('div.card-body', els.time, els.legend, h('h3.wave-sub', 'Latest packets'), els.list));
  els.grid = h('div.waves-grid', els.emptyBox, els.signal, els.timeCard, els.detail, els.scopes, els.air, els.chirpCard);
  els.scroll = h('div.scroll', els.grid);
  root.append(h('header.pane-head.wide', h('h1', 'Waves'), h('div.wave-tools', els.range, els.pause)), els.honest, els.scroll);
  els.range.append(segmented(RANGES, String(minutes()), v => { S.ui.waves = { ...S.ui.waves, minutes: +v }; saveUi(); dirty = true; listDirty = true; }, { label: 'Time shown', testid: 'wave-range' }));
  for (const cv of [els.chart, els.snr, els.time, els.chirp]) if (ro) ro.observe(cv);
  els.chart.addEventListener('mousemove', e => hover(e, els.chart));
  els.snr.addEventListener('mousemove', e => hover(e, els.snr));
  for (const cv of [els.chart, els.snr]) {
    cv.addEventListener('mouseleave', () => { hoverT = 0; els.readout.textContent = 'Move over the chart to read a value.'; dirty = true; });
    cv.addEventListener('click', e => { const p = nearest(e, cv); if (p) pick(p.seq); });
  }
  els.time.addEventListener('click', e => {
    const r = els.time.getBoundingClientRect(), i = Math.floor((e.clientX - r.left - timeline.x0) / SLOT);
    if (i >= 0 && i < timeline.shown.length) pick(timeline.shown[i].seq);
  });
  els.time.addEventListener('keydown', e => {
    const s = timeline.shown; if (!s.length) return;
    let i = s.findIndex(p => p.seq === sel);
    if (e.key === 'ArrowLeft') i = i < 0 ? s.length - 1 : Math.max(0, i - 1);
    else if (e.key === 'ArrowRight') i = i < 0 ? s.length - 1 : Math.min(s.length - 1, i + 1);
    else if (e.key === 'Home') i = 0; else if (e.key === 'End') i = s.length - 1; else return;
    e.preventDefault(); pick(s[i].seq);
  });
  arrowNav(els.list, 'button.wave-packet');
  onWaveData(() => { dirty = true; listDirty = true; airDirty = true; });
  subscribe(['state', 'self', 'contacts', 'settings'], () => { dirty = true; listDirty = true; detailDirty = true; airDirty = true; });
  subscribe(['stats'], () => { airDirty = true; });
  setInterval(tick, 100);
}

export function show() {
  visible = true; colors = readColors(css); dirty = listDirty = detailDirty = airDirty = true;
  paint();
  clearInterval(pollTimer);
  pollTimer = setInterval(poll, 15000);
  poll();
  if (!sweep && !reducedMotion()) replay(); else sweep = null;
  tick();
}
export function hide() { visible = false; clearInterval(pollTimer); sweep = null; }
export function resize() { dirty = true; }
export function themed() { colors = readColors(css); dirty = listDirty = true; }

async function poll() {
  if (polling || !visible || document.hidden || !isReady()) return;
  polling = true;
  try { await call('stats.refresh'); } catch (e) { /* the next try follows in 15 seconds */ } finally { polling = false; }
}

function replay() { if (reducedMotion()) { sweep = null; dirty = true; return; } sweepFrom = performance.now(); sweep = 0; dirty = true; }

function pick(seq) { sel = seq; dirty = listDirty = detailDirty = airDirty = true; tick(); }

function paint() {
  els.pause.replaceChildren(icon(paused ? 'play' : 'pause'), paused ? 'Continue' : 'Pause');
  els.pause.title = paused ? 'The charts move again' : 'Stop the charts moving. Packets are still collected.';
}

// ------------------------------------------------------------------ the loop: at most ten drawings a second

function tick() {
  if (!visible) return;
  if (++tickN % 10 === 0 && !paused) dirty = true;          // the charts slide on once a second
  if (sweep !== null) {
    sweep = Math.min(1, (performance.now() - sweepFrom) / 6000);
    dirty = true;
    if (sweep >= 1) sweep = null;
  }
  if (listDirty) { listDirty = false; buildList(); }
  if (detailDirty) { detailDirty = false; buildDetail(); buildChirpNote(); }
  if (airDirty) { airDirty = false; buildAir(); }
  if (dirty) { dirty = false; draw(); }
}

function draw() {
  if (!colors) colors = readColors(css);
  const off = isOffline();
  const pts = inWindow();
  const has = !off && (pts.length || W.noise.length);
  const nothing = off || !pts.length;
  const ekey = off ? "off" : !pts.length ? "none" : "";
  if (els.emptyBox._k !== ekey) {
    els.emptyBox._k = ekey;
    els.emptyBox.replaceChildren(...(off ? [empty({ icon: "radio", title: "No radio connected", text: "Connect your radio to see the packets it hears.", actions: h("button.btn.primary", { onclick: openConnectPanel }, icon("bluetooth"), "Connect a radio"), testid: "wave-empty" })]
      : !pts.length ? [empty({ icon: "waves", title: "Nothing heard yet", text: "When your radio hears a packet it shows up here. The dashed noise line appears after the first reading.", testid: "wave-empty" })] : []));
  }
  els.signal.hidden = off || !has && !pts.length;
  els.timeCard.hidden = nothing; els.scopes.hidden = nothing; els.detail.hidden = off;
  if (!nothing) buildScopes(pts); els.air.hidden = off;
  els.chirpCard.hidden = !S.self;
  const t1 = nowT(), t0 = t1 - minutes() * 60;
  if (!els.signal.hidden) {
    const d = { pts, noise: W.noise.filter(n => n.t >= t0 - 180 && n.t <= t1), t0, t1, sel, hoverT };
    geo = drawSignal(els.chart, d, colors);
    const sf = S.self ? S.self.sf : 7;
    snrGeo = drawSnr(els.snr, d, colors, -7.5 - 2.5 * (sf - 7));
  }
  if (!els.timeCard.hidden) {
    const list = pts.map(p => ({ ...p, gap: gapOf(p) }));
    timeline = drawTimeline(els.time, { list, sel }, colors);
    buildLegend(pts);
  }
  if (!els.chirpCard.hidden && S.self) {
    const f = fitChirp();
    if (f) drawChirp(f.ctx, f.w, f.h, { sf: S.self.sf, bwHz: S.self.bwHz, colors: { bg: colors.bg, line: colors.text2, dim: colors.text3, text: colors.text, accent: colors.accent }, font: '12px ' + colors.font, sweep });
  }
}

function fitChirp() {
  const cv = els.chirp, w = cv.clientWidth, hh = cv.clientHeight;
  if (!w || !hh) return null;
  const dpr = Math.max(1, window.devicePixelRatio || 1);
  if (cv.width !== Math.round(w * dpr) || cv.height !== Math.round(hh * dpr)) { cv.width = Math.round(w * dpr); cv.height = Math.round(hh * dpr); }
  const ctx = cv.getContext('2d'); ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  return { ctx, w, h: hh };
}

function buildChirpNote() {
  if (!S.self) return;
  const ms = symbolMs(S.self.sf, S.self.bwHz);
  els.chirpNote.textContent = 'SF' + S.self.sf + ' and ' + khz(S.self.bwHz) + ' kHz wide: one symbol takes ' + (ms < 1 ? ms.toFixed(2) : ms.toFixed(1)) + ' ms. Each symbol is a sweep over the whole bandwidth. Data is carried by where in the sweep the line starts.';
}

// ------------------------------------------------------------------ hover and reading

function nearest(e, cv) {
  const r = cv.getBoundingClientRect(), mx = e.clientX - r.left, my = e.clientY - r.top, g = cv === els.chart ? geo : snrGeo;
  if (!g) return null;
  let best = null, bd = 18 * 18;
  const t1 = nowT(), t0 = t1 - minutes() * 60;
  for (const p of W.packets) {
    if (p.t < t0 || p.t > t1) continue;
    const dx = g.x(p.t) - mx, dy = g.y(cv === els.chart ? p.rssi : p.snr) - my, d = dx * dx + dy * dy;
    if (d < bd) { bd = d; best = p; }
  }
  return best;
}
function hover(e, cv) {
  const r = cv.getBoundingClientRect(), g = cv === els.chart ? geo : snrGeo;
  if (!g) return;
  const t1 = nowT(), t0 = t1 - minutes() * 60, mx = e.clientX - r.left;
  const p = nearest(e, cv);
  hoverT = p ? p.t : t0 + (mx - 46) / (r.width - 56) * (t1 - t0);
  if (p) {
    const n = noiseAt(p.t);
    els.readout.textContent = clock(p.t, true) + ': ' + kindOf(p.type).name + ', signal ' + p.rssi + ' dBm' + (n !== null ? ', noise ' + n + ' dBm' : '') + ', SNR ' + signed(p.snr) + ' dB. Click for details.';
  } else {
    const n = noiseAt(hoverT);
    els.readout.textContent = clock(hoverT, true) + (n !== null ? ': noise floor ' + n + ' dBm' : '') + '. No packet here.';
  }
  dirty = true;
}

// ------------------------------------------------------------------ legend and list

function buildLegend(pts) {
  const n = new Map();
  for (const p of pts) n.set(p.type, (n.get(p.type) || 0) + 1);
  const types = [...n.keys()].sort((a, b) => n.get(b) - n.get(a));
  const key = types.map(t => t + ':' + n.get(t)).join() + '|' + (colors && colors.p.join());
  if (els.legend._k === key) return;
  els.legend._k = key;
  els.legend.replaceChildren(...types.map(t => {
    const k = kindOf(t);
    return h('li', h('span.wave-chip', { vars: { c: kindColor(colors, t) } }, k.letter), h('span', k.name + ' ', h('b', String(n.get(t)))));
  }));
}

/** How much of what this radio hears was sent with which region. Read from every flood packet, also those whose content is secret. */
function buildScopes(pts) {
  const flood = pts.filter(p => p.route < 2 && p.scope), counts = tally(flood), key = JSON.stringify([counts, minutes()]);
  if (els.scopes._k === key) return;
  els.scopes._k = key;
  const top = counts.length ? counts[0][1] : 1, unscoped = flood.filter(p => p.scope === '*').length;
  els.scopes.replaceChildren(h('header', icon('globe'), h('h2', 'Regions you hear')),
    h('div.card-body',
      h('p.dim', 'Every packet that is sent to everyone either names a region or has none. This counts all kinds of packets your radio heard, repeats included.'),
      flood.length ? h('div.scope-table', counts.map(([s, n]) => h('div.scope-row', { data: { testid: 'wave-scope', scope: s }, title: scopeWords(s) }, scopeChip(s), h('span.scope-bar', { aria: { hidden: 'true' } }, h('i', { vars: { w: Math.max(2, n / top * 100) + '%' } })), h('span', n + ', ' + Math.round(n / flood.length * 100) + '%')))) : h('p.dim', 'No such packet in this time yet.'),
      flood.length ? h('p.dim', unscoped + ' of ' + flood.length + ' had no region. Repeaters pass those on without looking at any region, unless their owner switched that off.') : null));
}

function buildList() {
  const t1 = nowT(), t0 = t1 - minutes() * 60;
  const list = [];
  for (let i = W.packets.length - 1; i >= 0 && list.length < 30; i--) { const p = W.packets[i]; if (p.t >= t0 && p.t <= t1 + 1) list.push(p); }
  keyed(els.list, list, p => p.seq, p => (p.seq === sel ? 's' : '') + S.settings.clock24 + (colors ? colors.p[0] : ''), p => {
    const k = kindOf(p.type), on = p.seq === sel;
    return h('div', { role: 'listitem' }, h('button.wave-packet' + (on ? '.on' : ''), { data: { seq: p.seq, testid: 'wave-packet', fid: 'wp' + p.seq }, aria: { pressed: String(on) }, onclick: () => pick(p.seq) },
      h('span.wave-chip', { vars: { c: kindColor(colors || readColors(css), p.type) } }, k.letter), h('time', clock(p.t, true)), h('strong', k.name), h('span.dim', (p.scope ? scopeName(p.scope) + ', ' : '') + p.rssi + ' dBm, SNR ' + signed(p.snr))));
  });
}

// ------------------------------------------------------------------ airtime

function share(a, b) {
  const dt = b.t - a.t;
  if (dt < 10) return null;
  const tx = (b.tx - a.tx) / dt * 100, rx = (b.rx - a.rx) / dt * 100;
  return { dt, tx: Math.max(0, Math.min(100, tx)), rx: Math.max(0, Math.min(100, rx)) };
}
function bars(label, sub, v) {
  return h('div.wave-airrow', h('div.row-between', h('span', label), h('b', v ? fmtP(v.tx) + ' sending, ' + fmtP(v.rx) + ' hearing' : 'Collecting…')), v && h('div.wave-bar', { aria: { hidden: 'true' } }, h('i.tx', { vars: { w: Math.max(0.5, v.tx) + '%' } })),
    v && h('div.wave-bar', { aria: { hidden: 'true' } }, h('i.rx', { vars: { w: Math.max(0.5, v.rx) + '%' } })), h('small.dim', sub));
}
function buildAir() {
  const A = W.air, st = S.stats, self = S.self;
  let recent = null, since = null;
  if (A.length > 1) {
    const last = A[A.length - 1], limit = last.t - 300;
    const first = A.find(x => x.t >= limit) || A[0];
    recent = share(first, last);
  }
  if (st && st.uptimeSecs > 60 && typeof st.txAirSecs === 'number') since = { tx: Math.min(100, st.txAirSecs / st.uptimeSecs * 100), rx: Math.min(100, st.rxAirSecs / st.uptimeSecs * 100) };
  const mine = inWindow();
  let total = 0, known = !!self;
  if (self) for (const p of mine) { const a = airtime(p.len, self.sf, self.bwHz, self.cr); if (a !== null) total += a; }
  els.air.replaceChildren(h('header', icon('clock'), h('h2', 'Airtime')),
    h('div.card-body',
      h('p.dim', 'The air is shared. While your radio sends, nobody near you can send. Airtime is the share of the time your radio was busy sending (Sending) or busy receiving (Hearing). Keep Sending low.'),
      bars('Last few minutes', recent ? 'Over the last ' + (recent.dt < 90 ? Math.round(recent.dt) + ' seconds' : Math.round(recent.dt / 60) + ' minutes') + ', from the radio counters.' : 'The radio is read every 15 seconds. This fills in a moment.', recent),
      bars('Since the radio started', 'Over its whole time switched on.', since),
      known && h('p.dim', 'The ' + plural(mine.length, 'packet') + ' shown above need about ' + fmtS(total) + ' on the air together. This is figured from the size of each packet and your radio settings (SF' + self.sf + ', ' + khz(self.bwHz) + ' kHz), so it is about right, not exact.')));
}

// ------------------------------------------------------------------ one packet

function buildDetail() {
  const p = W.packets.find(x => x.seq === sel);
  const head = h('header', icon('list'), h('h2', 'Packet detail'));
  if (!p) { els.detail.replaceChildren(head, h('div.card-body', h('p.dim', 'Pick a packet on the charts, the timeline or the list to see what is in it.'))); return; }
  const f = parseFrame(p.hex), k = kindOf(f.type >= 0 ? f.type : p.type);
  if (!f.ok) { els.detail.replaceChildren(head, h('div.card-body', h('p', f.why || 'This packet could not be read.'), hexBlock(f, [], null))); return; }
  const adv = f.type === 4 ? decodeAdvert(f) : null, tr = f.type === 9 ? decodeTrace(f) : null;
  const a = self_airtime(f);
  const rows = [
    ['What it is', k.name + '. ' + k.text],
    ['Heard', clock(p.t, true) + ', signal ' + p.rssi + ' dBm, SNR ' + signed(p.snr) + ' dB. Measured at your radio, so this is the last hop only.'],
    ['Route', ROUTES[f.route] + (f.route < 2 ? ', sent to everyone' : ', sent along a fixed way')],
    ['Version', String(f.version)],
    f.route < 2 && ['Region', p.scope ? [scopeChip(p.scope, 'wave-region'), ' ', h('span.dim', scopeWords(p.scope))] : 'Not known'],
    f.transport && ['Region code', f.transport.map(hex2).join(' ')],
    ['Size', f.frameLen + ' bytes on the air, payload ' + (f.bytes.length - f.payloadStart) + ' bytes'],
    a !== null && ['Time on air', 'about ' + fmtS(a)],
    p.redacted && ['Hidden bytes', 'Some bytes are hidden because they are secret.'],
  ];
  const stops = pathBlock(f);
  const payload = adv ? h('div', h('h3.wave-sub', 'Announcement (public)'), h('dl.wave-dl', adv.info.map(r => [h('dt', r[0]), h('dd', r[1])])), h('p.dim', 'The signature is shown as bytes only.'))
    : tr ? h('div', h('h3.wave-sub', 'Trace'), h('p', 'Trace number, auth code' + (tr.secret ? ' (hidden: ••)' : ' (zero)') + ', flags, then the stops to visit.'))
      : h('p.wave-lock', icon('lock'), 'The content is encrypted. Only the bytes are shown, never the text.');
  const fields = f.fields.filter(x => !(x.id === 'payload' && (adv || tr)));
  if (adv) fields.push(...adv.fields); if (tr) fields.push(...tr.fields);
  fields.sort((x, y) => x.from - y.from);
  const secret = tr && tr.secret ? tr.fields.find(x => x.id === 'auth') : null;
  els.detail.replaceChildren(head, h('div.card-body', h('dl.wave-dl', rows.filter(Boolean).map(r => [h('dt', r[0]), h('dd', r[1])])), stops, payload, hexBlock(f, fields, secret)));
}
const self_airtime = f => S.self ? airtime(f.frameLen, S.self.sf, S.self.bwHz, S.self.cr) : null;

function pathBlock(f) {
  if (f.type === 9) {
    const v = traceSnrs(f);
    return h('div', h('h3.wave-sub', 'Path'), v.length ? h('ol.wave-path', v.map((x, i) => h('li', 'Stop ' + (i + 1) + ': ' + (x === null ? 'hidden' : signed(x) + ' dB')))) : h('p.dim', 'No stops yet.'), h('p.dim', 'In a trace the path bytes are signal values, not names.'));
  }
  const ids = pathIds(f), direct = f.route >= 2;
  if (!ids.length) return h('div', h('h3.wave-sub', 'Path'), h('p.dim', direct ? 'No repeaters left on the way.' : 'No repeater passed it on. It came straight from the sender.'));
  const list = ids.map(id => nameStop(id, S.contacts));
  return h('div', h('h3.wave-sub', direct ? 'Still ahead (repeaters left on the way)' : 'Passed through, first to last'),
    h('ol.wave-path', ids.map((id, i) => h('li', list[i].name, ' ', h('span.dim', '(' + (id || '••') + ')')))),
    h('p.dim', 'Names are matched from the first bytes of repeater keys. “Probably” means more than one repeater fits.'));
}

function hexBlock(f, fields, secret) {
  const b = f.bytes, dump = h('div.wave-hex', { tabIndex: 0, role: 'group', aria: { label: 'The bytes of the packet' }, data: { testid: 'wave-hex' } });
  const spans = [];
  const owner = new Array(b.length).fill(-1);
  fields.forEach((x, i) => { for (let j = x.from; j < x.to && j < b.length; j++) owner[j] = i; });
  for (let r = 0; r < b.length; r += 16) {
    const row = h('div.wave-row', h('span.off', r.toString(16).padStart(4, '0')));
    for (let j = r; j < Math.min(b.length, r + 16); j++) {
      const hide = b[j] < 0 || (secret && j >= secret.from && j < secret.to);
      const s = h('span.by' + (owner[j] >= 0 ? '.f' + (owner[j] % 4) : ''), { data: { i: j }, title: owner[j] >= 0 ? fields[owner[j]].label : 'Unmarked' }, hide ? '••' : hex2(b[j]));
      spans.push(s); row.append(s);
    }
    dump.append(row);
  }
  const light = (i, on) => { spans.forEach((s, j) => s.classList.toggle('on', on && owner[j] === i)); };
  const list = h('ul.wave-fields');
  fields.forEach((x, i) => {
    const n = x.to - x.from;
    const b1 = h('button.wave-field', { data: { testid: 'wave-field', from: x.from, to: x.to }, onmouseenter: () => light(i, true), onmouseleave: () => light(i, false), onfocus: () => light(i, true), onblur: () => light(i, false), onclick: () => light(i, true) },
      h('b', x.label), h('span.dim', ' bytes ' + x.from + (n > 1 ? '–' + (x.to - 1) : '') + (x.note ? ', ' + (secret && x.id === 'auth' ? 'hidden' : x.note) : '')));
    list.append(h('li.f' + (i % 4), b1));
  });
  dump.addEventListener('mouseover', e => { const t = e.target.closest('.by'); if (t) { const o = owner[+t.dataset.i]; light(o, o >= 0); } });
  dump.addEventListener('mouseleave', () => light(-1, false));
  return h('div', h('h3.wave-sub', 'The bytes'), h('p.dim', 'Hover or click a part below to light up its bytes. The first three bytes are added by your radio.'), dump, list);
}
