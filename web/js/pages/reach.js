// The Reach view: how far each repeater was heard, which devices it reached, and the best known way to get somewhere.
// Own MapLibre map. Everything drawn here comes from the link book (S.reach), nothing is guessed beyond what the radios announced.
import { h, icon, iconBtn, arrowNav, reducedMotion } from '../dom.js';
import { S, subscribe, saveUi, isReady, isOffline, changed } from '../store.js';
import { call } from '../bridge.js';
import { popover, menu, segmented, toast, confirm } from '../ui.js';
import { avatar, startTrace, heardClass } from '../parts.js';
import { ago, shortId, initials, hue, typeName, plural, signed } from '../format.js';
import { colours, drawImage, loadStyle, plainStyle, styleFor } from '../mapart.js';
import { openConnectPanel } from '../nav.js';
import { buildGraph, radii, findChain, nearestReached, miles, kmOf, fmtMi, MAX_MI } from '../reachgraph.js';

const HOME = { center: [-94.5, 46], zoom: 3.1 };
let root, els = {}, gl = null, map = null, ready = false, visible = false, pending = null;
let selected = '', styleNow = '', netBad = false, retryTimer = 0, styleTry = 0, pickedBySearch = false, panelSig = '';
let G = null, RAD = new Map(), CHAIN = null, byKey = new Map();
const O = () => S.ui.reach;
const styleKey = () => document.documentElement.dataset.theme;
const lower = k => String(k || '').toLowerCase();

export function init(el) {
  root = el;
  els.canvas = h('div.reach-canvas', { data: { testid: 'reach-canvas' } });
  els.search = h('input.search', { type: 'search', placeholder: 'Find a node', role: 'combobox', aria: { label: 'Find a node', expanded: 'false', controls: 'reach-results' }, spellcheck: false, data: { testid: 'reach-search' },
    oninput: results, onmousedown: () => setTimeout(results, 0), onkeydown: searchKeys });
  els.results = h('div.reach-results', { id: 'reach-results', hidden: true });
  arrowNav(els.results, '.mini-row');
  els.within = segmented([{ id: 24, name: 'Day' }, { id: 168, name: 'Week' }, { id: 720, name: 'Month' }, { id: 0, name: 'All' }], O().within, v => { O().within = v; saveUi('reachui'); drawAll(); }, { label: 'Heard within', testid: 'reach-within' });
  els.rep = h('button.reach-chip', { aria: { pressed: String(!!O().repeatersOnly) }, data: { testid: 'reach-repeaters-only' },
    onclick: () => { O().repeatersOnly = !O().repeatersOnly; els.rep.setAttribute('aria-pressed', String(O().repeatersOnly)); saveUi('reachui'); drawAll(); } }, icon('repeater'), 'Repeaters only');
  els.count = h('span.reach-count', { role: 'status', data: { testid: 'reach-count' } });
  els.hint = h('p.reach-hint', { hidden: true });
  els.top = h('div.reach-top',
    h('div.reach-search', { onfocusout: e => { if (!els.top.contains(e.relatedTarget)) closeResults(); } }, h('div.search-wrap', icon('search'), els.search), els.results),
    h('div.reach-filters', els.within, els.rep), els.count, els.hint);
  els.panelBox = h('div.panel-scroll');
  els.panel = h('aside.reach-panel', { hidden: true, tabIndex: -1, aria: { label: 'Selected node' }, data: { testid: 'reach-panel' } }, els.panelBox);
  els.empty = h('div.reach-empty', { hidden: true, data: { testid: 'reach-empty' } });
  els.note = h('p.reach-note', { data: { testid: 'reach-note' } }, icon('info'), h('span', 'Distances are straight lines between the positions the radios announced.'));
  els.left = h('div.reach-left', els.top, els.empty, els.panel);
  els.controls = h('div.reach-controls', { role: 'toolbar', aria: { label: 'Reach map controls', orientation: 'vertical' } },
    h('div.ctl-group', iconBtn('plus', 'Zoom in', () => map && map.zoomIn(), { data: { testid: 'reach-zoom-in' } }), iconBtn('minus', 'Zoom out', () => map && map.zoomOut(), { data: { testid: 'reach-zoom-out' } })),
    h('div.ctl-group', iconBtn('locate', 'Go to my radio', goHome, { data: { testid: 'reach-home' } }), iconBtn('fit', 'Show everything', () => fitAll(true), { data: { testid: 'reach-fit' } })),
    h('div.ctl-group', iconBtn('help', 'What the drawing means', e => legend(e.currentTarget), { data: { testid: 'reach-help' }, aria: { expanded: 'false' } }),
      iconBtn('more', 'More', e => menu(e.currentTarget, [{ label: 'Forget what was seen', icon: 'trash', danger: true, testid: 'reach-clear', run: forget }], { align: 'left', label: 'More' }), { data: { testid: 'reach-more' }, aria: { expanded: 'false' } })));
  els.offline = h('div.reach-offline', { role: 'status', hidden: true, data: { testid: 'reach-offline' } });
  els.tip = h('div.reach-tip', { hidden: true });
  els.loading = h('div.reach-loading', { role: 'status' }, h('span.spinner.big'), h('p', 'Opening the map…'));
  root.append(els.canvas, els.left, els.controls, els.offline, els.note, els.tip, els.loading);
  root.addEventListener('mousedown', e => { if (!els.top.contains(e.target)) els.results.hidden = true; });
  // a busy mesh brings new links many times a second: draw at most once a second
  let last = 0, timer = 0;
  const later = () => { clearTimeout(timer); timer = setTimeout(() => { last = Date.now(); if (visible) drawAll(); }, Math.max(0, 1000 - (Date.now() - last))); };
  subscribe(['reach', 'contacts', 'self', 'state', 'clock', 'trace'], d => { if (!visible) return; if (d.has('self') || d.has('state')) { last = Date.now(); drawAll(); } else later(); });
  addEventListener('online', () => { if (netBad) setBase(true); });
  start();
}

export function show(p) {
  visible = true;
  if (map) map.resize();
  if (p && p.key) select(lower(p.key), true);
  whenReady(() => { base(); drawAll(); });
  drawAll();
}
export function hide() { visible = false; els.results.hidden = true; }
export function resize() { if (map && visible) map.resize(); }
export function find() { els.search.focus(); els.search.select(); }
export function escape() {
  if (!els.results.hidden) { els.results.hidden = true; return true; }
  if (selected) { deselect(); return true; }
  return false;
}
export function themed() { whenReady(() => { base(); drawAll(); }); }
function whenReady(fn) { if (ready) fn(); else (pending = pending || []).push(fn); }

// ------------------------------------------------------------------ map and base style

async function start() {
  try {
    gl = await import('../../vendor/maplibre/maplibre-gl.mjs');
    if (location.protocol === 'file:') gl.setWorkerUrl(new URL('../../vendor/maplibre/maplibre-gl-worker.mjs', import.meta.url).href);
    const v = O().view;
    map = new gl.Map({ container: els.canvas, style: plainStyle(), center: v ? v.center : HOME.center, zoom: v ? v.zoom : HOME.zoom,
      attributionControl: false, dragRotate: false, pitchWithRotate: false, touchPitch: false, maxPitch: 0, minZoom: 1.5, maxZoom: 18, fadeDuration: 0 });
  } catch (e) {
    console.error(e);
    root.classList.add('broken');
    root.dataset.state = 'broken';
    els.loading.replaceChildren(icon('warn'), h('h3', 'The map cannot be shown on this PC'), h('p', 'It needs the graphics driver. Everything else works.'));
    return;
  }
  map.touchZoomRotate.disableRotation();
  map.keyboard.disableRotation();
  map.addControl(new gl.AttributionControl({ compact: false, customAttribution: '<a href="https://maplibre.org/">MapLibre</a>' }), 'bottom-right');
  map.addControl(new gl.ScaleControl({ unit: 'imperial', maxWidth: 90 }), 'bottom-left');
  map.setMissingStyleImageResolver(id => { if (!map.hasImage(id)) { const i = drawImage(id); map.addImage(id, i.data, { pixelRatio: i.pixelRatio }); } });
  map.on('style.load', () => { overlays(); drawAll(); });
  map.on('error', e => {
    const m = String((e.error && e.error.message) || '');
    if (e.sourceId && !e.sourceId.startsWith('reach')) offline(true);
    else if (/fetch|network|load/i.test(m)) offline(true);
    else console.error('reach map', m);
  });
  map.on('moveend', () => { const c = map.getCenter(); O().view = { center: [+c.lng.toFixed(5), +c.lat.toFixed(5)], zoom: +map.getZoom().toFixed(2) }; saveUi('reachui'); });
  map.on('click', onClick);
  map.on('mousemove', onMove);
  map.on('mouseout', () => { els.tip.hidden = true; });
  map.on('movestart', () => { els.tip.hidden = true; });
  map.once('load', () => {
    ready = true;
    els.loading.remove();
    root.dataset.state = 'ready';
    if (!O().view) fitAll(false);
    for (const f of pending || []) f();
    pending = null;
  });
}

async function base() { if (styleFor(S.ui.map.style) !== styleNow) setBase(); }
async function setBase(again) {
  const want = styleFor(S.ui.map.style), n = ++styleTry;
  styleNow = want;
  clearTimeout(retryTimer);
  let style, bad = false;
  try { style = await loadStyle(want); } catch (e) { style = plainStyle(); bad = true; }
  if (n !== styleTry) return;
  offline(bad, again && bad);
  if (bad && again && map.getStyle().layers.length) { retry(); return; }
  map.setStyle(style, { diff: false });
  if (bad) retry();
}
function retry() { clearTimeout(retryTimer); retryTimer = setTimeout(() => { if (visible && netBad) setBase(true); else if (netBad) retry(); }, 30000); }
function offline(bad, tried) {
  if (bad === netBad && !tried && !els.offline.hidden === bad) return;
  netBad = bad;
  els.offline.hidden = !bad;
  if (bad) {
    els.offline.replaceChildren(icon('offline'), h('span', tried ? 'Still no map pictures. Is this PC online?' : 'The map pictures need the internet and could not be loaded. The reach drawing is still shown.'),
      h('button.btn.small', { data: { testid: 'reach-retry' }, onclick: () => setBase(true) }, 'Try again'));
    retry();
  }
}

// ------------------------------------------------------------------ overlays

const FC = f => ({ type: 'FeatureCollection', features: f });
const pt = (p, props) => ({ type: 'Feature', geometry: { type: 'Point', coordinates: [p.lon, p.lat] }, properties: props });
const line = (pts, props) => ({ type: 'Feature', geometry: { type: 'LineString', coordinates: pts.map(p => [p.lon, p.lat]) }, properties: props });
const poly = (pts, props) => ({ type: 'Feature', geometry: { type: 'Polygon', coordinates: [pts.map(p => [p.lon, p.lat])] }, properties: props });
function put(src, f) { const s = map && map.getSource(src); if (s) s.setData(FC(f)); }

function overlays() {
  const k = { ...colours() }, empty = FC([]);
  const darkMap = /^(dark|fiord|dos)/.test(styleNow), lightMap = /^(liberty|bright|positron)$/.test(styleNow);
  if (darkMap && !k.dark) Object.assign(k, { route: '#c3ccd6', accent: '#74b3f2', halo: '#101214' });
  if (lightMap && k.dark) Object.assign(k, { route: '#3d4a5a', accent: '#0b5cad', halo: '#ffffff' });
  for (const s of ['circles', 'edges', 'chain', 'nodes', 'stops']) if (!map.getSource('reach-' + s)) map.addSource('reach-' + s, { type: 'geojson', data: empty });
  const layer = l => { if (!map.getLayer(l.id)) map.addLayer(l); };
  const round = { 'line-cap': k.dos ? 'butt' : 'round', 'line-join': 'round' };
  layer({ id: 'reach-fill', type: 'fill', source: 'reach-circles', paint: { 'fill-color': k.accent, 'fill-opacity': ['get', 'fo'] } });
  layer({ id: 'reach-ring-sure', type: 'line', source: 'reach-circles', filter: ['get', 'certain'], layout: round, paint: { 'line-color': k.accent, 'line-opacity': ['get', 'lo'], 'line-width': ['get', 'lw'] } });
  layer({ id: 'reach-ring-guess', type: 'line', source: 'reach-circles', filter: ['!', ['get', 'certain']], layout: { 'line-join': 'round' }, paint: { 'line-color': k.accent, 'line-opacity': ['get', 'lo'], 'line-width': ['get', 'lw'], 'line-dasharray': [3, 2.5] } });
  layer({ id: 'reach-edge-sure', type: 'line', source: 'reach-edges', filter: ['!', ['get', 'guess']], layout: round, paint: { 'line-color': k.route, 'line-opacity': ['get', 'o'], 'line-width': ['get', 'w'] } });
  layer({ id: 'reach-edge-guess', type: 'line', source: 'reach-edges', filter: ['get', 'guess'], layout: { 'line-join': 'round' }, paint: { 'line-color': k.route, 'line-opacity': ['get', 'o'], 'line-width': ['get', 'w'], 'line-dasharray': [1.5, 1.8] } });
  layer({ id: 'reach-chain-edge', type: 'line', source: 'reach-chain', layout: round, paint: { 'line-color': k.halo, 'line-width': 9, 'line-opacity': .85 } });
  layer({ id: 'reach-chain-sure', type: 'line', source: 'reach-chain', filter: ['!', ['get', 'guess']], layout: round, paint: { 'line-color': k.accent, 'line-width': 5 } });
  layer({ id: 'reach-chain-guess', type: 'line', source: 'reach-chain', filter: ['get', 'guess'], layout: { 'line-join': 'round' }, paint: { 'line-color': k.accent, 'line-width': 5, 'line-dasharray': [1.4, 1.4] } });
  const label = { 'icon-image': ['get', 'name'], 'icon-anchor': 'top', 'icon-offset': [0, 18], 'icon-padding': 1, 'symbol-sort-key': ['get', 'lz'] };
  layer({ id: 'reach-name', type: 'symbol', source: 'reach-nodes', minzoom: 5, filter: ['!', ['get', 'focus']], layout: label, paint: { 'icon-opacity': ['get', 'o'] } });
  layer({ id: 'reach-name-focus', type: 'symbol', source: 'reach-nodes', filter: ['get', 'focus'], layout: { ...label, 'icon-allow-overlap': true } });
  layer({ id: 'reach-node', type: 'symbol', source: 'reach-nodes', layout: { 'icon-image': ['get', 'img'], 'icon-allow-overlap': true, 'icon-padding': 0, 'symbol-sort-key': ['get', 'z'] }, paint: { 'icon-opacity': ['get', 'o'] } });
  layer({ id: 'reach-sel', type: 'circle', source: 'reach-nodes', filter: ['get', 'sel'], paint: { 'circle-radius': 21, 'circle-color': k.accent, 'circle-opacity': .22, 'circle-stroke-width': 2, 'circle-stroke-color': k.accent } });
  layer({ id: 'reach-stops', type: 'symbol', source: 'reach-stops', layout: { 'icon-image': ['get', 'img'], 'icon-allow-overlap': true, 'icon-ignore-placement': true, 'icon-offset': [0, -24] } });
}

function circle(o, km) {
  const r = Math.PI / 180, d = km / 6371, la = o.lat * r, lo = o.lon * r, out = [];
  for (let i = 0; i <= 72; i++) {
    const b = i * 5 * r, y = Math.asin(Math.sin(la) * Math.cos(d) + Math.cos(la) * Math.sin(d) * Math.cos(b));
    out.push({ lat: y / r, lon: (lo + Math.atan2(Math.sin(b) * Math.sin(d) * Math.cos(la), Math.cos(d) - Math.sin(la) * Math.sin(y))) / r });
  }
  return out;
}

const me = () => { const s = S.self || S.lastSelf; return s && (s.lat || s.lon) ? s : null; };
const selfKey = () => lower(((S.self && S.self.keyHex) || (S.lastSelf && S.lastSelf.key) || '').slice(0, 12));
const contactOf = key => byKey.get(key) || null;

function compute() {
  byKey = new Map();
  for (const c of S.contacts) byKey.set(lower(c.key), c);
  const links = [];
  for (const l of S.reach.values()) links.push({ ...l, a: lower(l.a), b: lower(l.b) });
  const m = me();
  G = buildGraph({ links, get: k => contactOf(k), selfKey: selfKey(), selfPos: m ? { lat: m.lat, lon: m.lon } : null, selfName: (S.self || S.lastSelf || {}).name,
    now: Date.now() / 1000, within: O().within, repeatersOnly: !!O().repeatersOnly });
  RAD = radii(G);
  const sk = selfKey();
  CHAIN = selected && sk && selected !== sk && G.nodes.has(selected) ? findChain(G, sk, selected) : null;
}

function drawAll() {
  if (!root) return;
  compute();
  drawStatus();
  if (visible) drawPanel();
  if (!map || !ready || !map.getSource('reach-nodes')) return;
  const sel = selected, selRad = RAD.get(sel);
  const focus = new Set(sel ? [sel] : []);
  if (selRad) for (const r of selRad.reached) focus.add(r.key);
  if (CHAIN) for (const s of CHAIN.stops) focus.add(s);
  const dim = !!sel;

  const circles = [];
  for (const [key, r] of RAD) {
    const n = G.nodes.get(key);
    if (!n || !n.pos || r.mi <= 0) continue;
    if (n.self && key !== sel) continue;
    const mine = key === sel;
    circles.push(poly(circle(n.pos, kmOf(r.mi)), { certain: r.certain, fo: mine ? .16 : dim ? .015 : .05, lo: mine ? 1 : dim ? .18 : .55, lw: mine ? 3 : 1.4 }));
  }
  put('reach-circles', circles);

  const edges = [];
  for (const e of G.edges) {
    const a = G.nodes.get(e.a), b = G.nodes.get(e.b);
    if (!a.pos || !b.pos) continue;
    const mine = dim && (e.a === sel || e.b === sel);
    edges.push(line([a.pos, b.pos], { guess: e.guess, o: mine ? .95 : dim ? .08 : .6, w: mine ? 2.2 : 1.3 }));
  }
  put('reach-edges', edges);

  const chain = [], stops = [];
  if (CHAIN) {
    CHAIN.edges.forEach(e => {
      const a = G.nodes.get(e.a), b = G.nodes.get(e.b);
      if (a.pos && b.pos) chain.push(line([a.pos, b.pos], { guess: e.guess }));
    });
    CHAIN.stops.forEach((k, i) => { const n = G.nodes.get(k); if (n.pos && i > 0) stops.push(pt(n.pos, { img: 't|' + i + '|accent|' + styleKey() })); });
  }
  put('reach-chain', chain);
  put('reach-stops', stops);

  const nodes = [];
  for (const n of G.nodes.values()) {
    if (!n.pos) continue;
    const c = contactOf(n.key), isSelf = n.self;
    const f = !dim || focus.has(n.key);
    const img = isSelf ? (S.self ? 'm|self|||' : 'm|self-off|||') + styleKey()
      : ['m', n.type, n.type === 'repeater' ? shortId(n.key) : n.type === 'person' ? initials(n.name).replace('|', '') : '', n.type === 'repeater' ? (c && heardClass(c.lastSeen) === 'recent' ? 'recent' : 'stale') : hue(n.name), styleKey()].join('|');
    nodes.push(pt(n.pos, { key: n.key, img, name: 'n|' + styleKey() + '|' + n.name, o: f ? 1 : .3, focus: f && dim, sel: n.key === sel, z: n.key === sel ? 1e13 : f ? 1e12 : (c && c.lastSeen) || 0, lz: n.key === sel ? -2 : n.type === 'repeater' ? 0 : 5 }));
  }
  put('reach-nodes', nodes);
}

function drawStatus() {
  const reps = [...G.nodes.values()].filter(n => n.type === 'repeater').length, nl = G.edges.length;
  els.count.textContent = nl ? plural(reps, 'repeater') + ', ' + plural(nl, 'link') + ' shown' : '';
  const w = O().within;
  els.hint.hidden = !w;
  if (w) els.hint.textContent = G.hidden ? plural(G.hidden, 'link') + ' hidden by this time window.' + (G.unknownTimeHidden ? ' Links with a time not known only show under All.' : '') : 'Links with a time not known only show under All.';
  let msg = null;
  if (!S.reach.size) {
    msg = isOffline() && !S.contacts.length
      ? [h('h3', 'No radio connected'), h('p', 'Connect your radio. Reach fills up while you listen: every packet it hears shows which nodes can hear each other.'), h('button.btn.primary', { onclick: openConnectPanel }, 'Connect my radio')]
      : [h('h3', 'No links yet'), h('p', 'This fills up while you listen. Each packet your radio hears adds the nodes it passed through.')];
  } else if (!nl) msg = [h('h3', 'Nothing in this view'), h('p', O().repeatersOnly ? 'No links between repeaters in this time window. Turn off Repeaters only, or choose All.' : 'No links in this time window. Choose All to see everything that was seen.')];
  const key = msg ? msg.map(x => x.textContent).join('|') : '';
  if (els.empty.dataset.k !== key) { els.empty.dataset.k = key; if (msg) els.empty.replaceChildren(...msg); else els.empty.replaceChildren(); }
  els.empty.hidden = !msg || !els.panel.hidden;
}

// ------------------------------------------------------------------ the panel

const add = (box, ...xs) => box.append(...xs.filter(Boolean));
const dist = mi => mi === null || mi === undefined ? 'distance not known' : fmtMi(mi) + ' mi (' + fmtMi(kmOf(mi)) + ' km)';
const srcWord = { heard: 'was heard', route: 'saved route', trace: 'trace' };
function howKnown(l) { const w = (l.src || []).map(s => srcWord[s]).filter(Boolean); return (w.length ? w.join(', ') : 'was heard') + (l.guess ? ' (one end uncertain)' : ''); }
function signalOf(l) {
  if (l.snr === null || l.snr === undefined) return h('span.dim', 'not measured');
  return h('span', { title: l.best !== null && l.best !== undefined ? 'Best measured: ' + signed(l.best) + ' dB' : 'Best measured: not known' }, signed(l.snr) + ' dB');
}
const seenWord = l => l.last ? ago(l.last) : 'time not known';
const nameOf = k => { const n = G.nodes.get(k); const c = contactOf(k); return (n && n.name) || (c && c.name) || 'Unknown ' + k.slice(0, 4); };

function drawPanel() {
  if (!selected) { if (!els.panel.hidden) closePanel(); return; }
  const sk = selfKey(), c = contactOf(selected), n = G.nodes.get(selected);
  const sig = [selected, G.edges.length, G.edges.reduce((a, e) => a + (e.link.times || 0) + (e.link.last || 0), 0), CHAIN && CHAIN.stops.join(), isReady(), c && c.whyNoTrace, O().within, O().repeatersOnly, Math.floor(Date.now() / 30000)].join('|');
  if (sig === panelSig && !els.panel.hidden) return;
  panelSig = sig;
  const keep = els.panelBox.scrollTop;
  const rad = RAD.get(selected), isSelf = selected === sk;
  const name = (n && n.name) || (c && c.name) || 'Unknown ' + selected.slice(0, 4);
  const type = isSelf ? 'Your radio' : typeName[(n && n.type) || (c && c.type) || 'unknown'] || 'Unknown';
  els.panelBox.replaceChildren(
    h('header.panel-head', c ? avatar(c, 'l') : h('span.avatar.thing.l', icon(isSelf ? 'radio' : 'unknown')),
      h('div.panel-title', h('h2', { title: name }, name), h('p', type)),
      iconBtn('x', 'Close', () => deselect(), { data: { testid: 'reach-close' } })),
    reachedSection(rad, n, isSelf),
    !isSelf && howSection(c, n));
  els.panelBox.scrollTop = keep;
}

function reachedSection(rad, n, isSelf) {
  const t = n && n.type;
  if (!rad) {
    return h('section.reach-sec', h('h3', 'Reached'),
      h('p', { data: { testid: 'reach-list' } }, n && !n.pos && (t === 'repeater' || isSelf) ? 'This node has not shared a location, so its reach cannot be drawn.'
        : t === 'repeater' || isSelf ? 'Nothing was seen linking to this node in this time window.' : 'Only repeaters get a circle. This node was seen next to ' + plural((G.adj.get(selected) || []).length, 'other node') + '.'));
  }
  const rows = rad.reached.filter(r => r.mi !== null);
  const far = rad.farKey ? nameOf(rad.farKey) : '';
  return h('section.reach-sec',
    h('p.reach-far', rad.mi > 0 ? ['Farthest link seen: ', h('strong', dist(rad.mi)), far ? ', to ' + far + '.' : '.']
      : rad.reached.some(r => r.mi !== null) ? 'Only links over ' + MAX_MI + ' miles were seen, which are probably a wrong match.' : 'No link to a located node was seen yet.'),
    rad.mi > 0 && !rad.certain ? h('p.reach-warn', icon('warn'), h('span', 'Only guessed links so far, so the circle is dashed. A short id can match the wrong node.')) : null,
    h('h3', 'Reached', h('span.reach-n', rows.length ? ' ' + rows.length : '')),
    rad.unlocatedCount ? h('p.dim', plural(rad.unlocatedCount, 'linked node') + ' without a location ' + (rad.unlocatedCount === 1 ? 'is' : 'are') + ' not listed or drawn.') : null,
    h('div.reach-list', { data: { testid: 'reach-list' } }, rows.length ? rows.map(r => {
      const l = r.edge.link, tn = G.nodes.get(r.key);
      return h('button.reach-row', { data: { key: r.key, testid: 'reach-row' }, onclick: () => select(r.key, true) },
        h('span.reach-row-main', h('strong', nameOf(r.key)), h('span', dist(r.mi) + (r.edge.guess ? ', guess' : ''))),
        h('span.reach-row-sub', h('span', (tn && tn.self ? 'Your radio' : (tn && typeName[tn.type]) || 'Unknown') + ', last seen ' + seenWord(l)), signalOf(l), h('span.dim', howKnown(l))));
    }) : h('p.dim', 'Nothing located yet.')));
}

function howSection(c, n) {
  const sk = selfKey(), box = h('section.reach-sec', { data: { testid: 'reach-how' } }, h('h3', 'How to reach'));
  if (!sk || !G.nodes.has(sk)) {
    add(box, h('p', isOffline() ? 'Connect your radio to see how it can reach this node.' : 'Your radio has not been seen linking to anybody in this time window, so no chain is known.'));
  } else if (CHAIN) {
    const stops = CHAIN.stops;
    add(box, h('p', { data: { testid: 'reach-chain' } }, h('strong', plural(CHAIN.hops, 'hop')), ', about ' + dist(CHAIN.mi) + ' in total' + (CHAIN.unknownLegs ? ' (' + plural(CHAIN.unknownLegs, 'leg') + ' without a known location not counted)' : '') + '. '
      + 'Fewest hops first, then shortest, certain links preferred.'),
      CHAIN.guesses ? h('p.reach-warn', icon('warn'), h('span', plural(CHAIN.guesses, 'leg') + ' of this chain ' + (CHAIN.guesses === 1 ? 'is a guess (dashed)' : 'are guesses (dashed)') + ', so it may not work.')) : null,
      h('ol.reach-stops', stops.map((k, i) => {
        const e = i ? CHAIN.edges[i - 1] : null;
        return h('li', h('button.reach-stop', { data: { key: k, testid: 'reach-stop' }, onclick: () => select(k, true) },
          h('span.reach-num', i === 0 ? 'Me' : String(i)), h('span.reach-row-main', h('strong', i === 0 ? nameOf(k) + ' (your radio)' : nameOf(k)),
            e ? h('span', dist(e.mi) + ' from the stop before, ', signalOf(e.link), e.guess ? ', guess' : '') : h('span', 'Start'))));
      })));
  } else {
    let more = '';
    if (O().within) {
      const all = buildGraph({ links: [...S.reach.values()].map(l => ({ ...l, a: lower(l.a), b: lower(l.b) })), get: k => contactOf(k), selfKey: sk, selfPos: me(), selfName: '', now: Date.now() / 1000, within: 0, repeatersOnly: !!O().repeatersOnly });
      if (findChain(all, sk, selected)) more = ' A chain is known over a longer time window: choose All at the top.';
    }
    const near = nearestReached(G, selected, sk);
    add(box, h('p', { data: { testid: 'reach-chain' } }, 'No chain from your radio to ' + (n ? n.name : 'this node') + ' is known' + (O().within ? ' in this time window.' : ' yet.') + more),
      near ? h('p', 'The nearest repeater your radio can reach is ' + near.name + ', ' + dist(near.mi) + ' from here.') : h('p.dim', 'No repeater with a location is known to be reachable from your radio yet.'),
      near ? h("button.btn", { onclick: () => select(near.key, true) }, "Show " + near.name) : null);
  }
  // trace
  if (c) {
    const why = !isReady() ? 'Connect your radio to trace.' : c.whyNoTrace;
    add(box, h('div.reach-trace', h('button.btn.primary', { disabled: !!why, data: { testid: 'reach-trace' }, onclick: () => startTrace(c.key) }, icon('route'), 'Trace'),
      why ? h('p.reach-why', { data: { testid: 'reach-trace-why' } }, icon('info'), h('span', why)) : null,
      h('p.dim', 'Your radio traces only along the route it has saved for this contact. That can differ from the chain shown above.' + savedRouteNote(c))));
  }
  return box;
}

function savedRouteNote(c) {
  const route = c.route;
  if (!route || !route.length) return ' No route is saved for this contact right now.';
  if (!CHAIN) return ' A route is saved on your radio, but it is not shown as a chain here.';
  const mid = CHAIN.stops.slice(1, -1), saved = route.filter(x => !x.self && lower(x.key) !== lower(c.key)).map(x => lower(x.key || x.hash));
  const same = mid.length === saved.length && mid.every((k, i) => lower(saved[i]) === k || (saved[i] && k.startsWith(saved[i])));
  return same ? ' The saved route matches this chain.' : ' The saved route goes through different repeaters than this chain.';
}

// ------------------------------------------------------------------ selecting

const pad = () => {
  const w = root.clientWidth, hh = root.clientHeight, small = w < 640, open = !els.panel.hidden;
  return small ? { top: 150, left: 60, right: 60, bottom: open ? Math.round(hh * .5) + 30 : 70 } : { top: 150, left: open ? 440 : 90, right: 90, bottom: 80 };
};
function select(key, fly) {
  key = lower(key);
  selected = key;
  els.panel.hidden = false;
  els.empty.hidden = true;
  root.classList.add('has-panel');
  panelSig = '';
  drawAll();
  els.panel.focus({ preventScroll: true });
  whenReady(() => {
    if (!fly) return;
    const n = G.nodes.get(key), pts = [];
    if (n && n.pos) pts.push(n.pos);
    if (CHAIN) for (const s of CHAIN.stops) { const x = G.nodes.get(s); if (x && x.pos) pts.push(x.pos); }
    const r = RAD.get(key);
    if (r && n && n.pos && r.mi > 0) for (const q of circle(n.pos, kmOf(r.mi)).filter((_, i) => i % 18 === 0)) pts.push(q);
    if (pts.length > 1) bounds(pts, 12);
    else if (pts.length) map.easeTo({ center: [pts[0].lon, pts[0].lat], zoom: Math.max(map.getZoom(), 9), padding: pad(), duration: reducedMotion() ? 0 : 600 });
    else toast('This node has not shared a location, so it is not on the map.', { id: 'reach-nopos' });
  });
}
function closePanel() {
  const hadFocus = els.panel.contains(document.activeElement);
  els.panel.hidden = true; root.classList.remove('has-panel');
  els.panelBox.replaceChildren();
  if (hadFocus) (pickedBySearch ? els.search : map ? map.getCanvas() : root).focus({ preventScroll: true });
  pickedBySearch = false; panelSig = '';
}
function deselect() {
  selected = '';
  closePanel();
  drawAll();
  if (ready) map.easeTo({ padding: { top: 0, left: 0, right: 0, bottom: 0 }, duration: 0 });
}
function bounds(pts, maxZoom, instant) {
  const b = new gl.LngLatBounds();
  for (const p of pts) b.extend([p.lon, p.lat]);
  map.fitBounds(b, { padding: pad(), maxZoom: maxZoom || 11, duration: instant || reducedMotion() ? 0 : 700 });
}
function fitAll(smooth) {
  if (!map || !G) return;
  const p = [...G.nodes.values()].filter(n => n.pos).map(n => n.pos);
  if (me()) p.push(me());
  if (p.length > 1) bounds(p, 11, !smooth);
  else if (p.length) map.easeTo({ center: [p[0].lon, p[0].lat], zoom: 9, duration: 0 });
  else map.easeTo({ ...HOME, duration: 0 });
}
function goHome() {
  if (!me()) { toast(isOffline() ? 'Connect your radio first.' : 'Your radio has no location set. You can set one in the MeshCore phone app.', { id: 'reach-nohome' }); return; }
  if (map) map.flyTo({ center: [me().lon, me().lat], zoom: Math.max(9.5, map.getZoom()), duration: reducedMotion() ? 0 : 800 });
}

const hit = e => {
  if (!map.getLayer('reach-node')) return null;
  const b = 5;
  return map.queryRenderedFeatures([[e.point.x - b, e.point.y - b], [e.point.x + b, e.point.y + b]], { layers: ['reach-node'] })[0] || null;
};
function onClick(e) {
  els.results.hidden = true;
  const f = hit(e);
  if (!f) { if (selected) deselect(); return; }
  select(f.properties.key);
}
function onMove(e) {
  const f = hit(e);
  map.getCanvas().style.cursor = f ? 'pointer' : '';
  if (!f) { els.tip.hidden = true; return; }
  const k = f.properties.key, n = G.nodes.get(k);
  els.tip.replaceChildren(h('strong', n ? n.name : k), h('span', n && n.self ? 'Your radio' : n ? typeName[n.type] || '' : ''));
  els.tip.hidden = false;
  els.tip.style.transform = 'translate(' + Math.round(Math.min(e.point.x + 16, root.clientWidth - els.tip.offsetWidth - 8)) + 'px,' + Math.round(Math.max(8, e.point.y - 46)) + 'px)';
}

// ------------------------------------------------------------------ search, help, forget

function closeResults() { els.results.hidden = true; els.search.setAttribute('aria-expanded', 'false'); }
function results() {
  const q = els.search.value.trim().toLowerCase();
  const list = S.contacts.filter(c => !q || c.name.toLowerCase().includes(q) || c.key.toLowerCase().startsWith(q))
    .sort((a, b) => (b.name.toLowerCase().startsWith(q) ? 1 : 0) - (a.name.toLowerCase().startsWith(q) ? 1 : 0) || (b.hasPos ? 1 : 0) - (a.hasPos ? 1 : 0) || (b.lastSeen || 0) - (a.lastSeen || 0)).slice(0, 30);
  const open = !!q || document.activeElement === els.search;
  els.results.hidden = !open || (!q && !list.length);
  els.search.setAttribute('aria-expanded', String(!els.results.hidden));
  els.results.replaceChildren(...(list.length ? list.map(c => h('button.mini-row', { tabIndex: -1, data: { key: lower(c.key), testid: 'reach-result' }, onclick: () => { els.search.value = ''; closeResults(); pickedBySearch = true; select(c.key, true); } },
    avatar(c, 's'), h('span.grow', h('strong', c.name), h('small', typeName[c.type] + (c.hasPos ? '' : ', no location'))))) : [h('p.quiet', 'Nobody called “' + els.search.value.trim() + '” in your contacts.')]));
}
function searchKeys(e) {
  if (e.key === 'ArrowDown' && els.results.hidden) { e.preventDefault(); results(); return; }
  const first = els.results.querySelector('.mini-row');
  if (e.key === 'ArrowDown' && first) { e.preventDefault(); first.focus(); }
  if (e.key === 'Enter' && first) { e.preventDefault(); first.click(); }
}

function legend(anchor) {
  const pic = id => { const i = drawImage(id), c = h('canvas.leg-pic', { width: i.data.width, height: i.data.height }); c.getContext('2d').putImageData(i.data, 0, 0); return c; };
  const row = (p, a, b) => h('div.leg-row', p, h('span', a, b && h('small', b)));
  popover(anchor, h('div.sheet.legend', h('h3', 'What you see'),
    row(h('span.reach-leg.ring'), 'Circle around a repeater', 'As far as the farthest located node it was seen linking with'),
    row(h('span.reach-leg.ring.dash'), 'Dashed circle', 'Only guessed links so far'),
    row(h('span.reach-leg.edge'), 'Line: was seen linking', 'Dashed means one end is a guess'),
    row(h('span.reach-leg.chain'), 'Thick line: a way to get there', 'Numbers are the stops, in order'),
    row(pic('m|repeater|3F|recent'), 'Repeater', 'Letters are its short id'), row(pic('m|person|AB|0'), 'Person, room or sensor'),
    h('p.dim', 'Only links that were heard, saved in a route or measured by a trace are shown. A circle does not promise coverage. Pick a node to see details. Distances are straight lines.')),
  { align: 'left', label: 'What the drawing means', testid: 'reach-legend' });
}
async function forget() {
  const ok = await confirm({ title: 'Forget what was seen?', text: 'This empties the list of links your radio has overheard, saved routes and traces. It starts filling up again while you listen. Routes still saved on your radio come back the next time you start MESHDOS.',
    note: 'Your chats and contacts stay as they are.', ok: 'Forget', danger: true });
  if (!ok) return;
  const r = await call('reach.clear', {});
  if (r && r.ok === false) { toast(r.text || 'Could not forget the links.', { kind: 'error' }); return; }
  S.reach.clear(); changed('reach');
  toast('Forgot the links. Chats and contacts are unchanged.');
}
