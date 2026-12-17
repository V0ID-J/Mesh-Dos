// The map: who is where, routes, traces and live traffic on an OpenFreeMap base map.
import { h, icon, iconBtn, arrowNav, radioNav, reducedMotion } from '../dom.js';
import { S, subscribe, contact, saveUi, onEvent, isOffline } from '../store.js';
import { popover, toggle, segmented, toast } from '../ui.js';
import { avatar, contactPanel, nodeName, heardClass } from '../parts.js';
import { ago, shortId, initials, hue, typeName, plural, count, signed, grade } from '../format.js';
import { colours, drawImage, loadStyle, plainStyle, styleFor, STYLES } from '../mapart.js';
import { PLACES } from '../places.js';
import { openConnectPanel, go } from '../nav.js';

const HOME = { center: [-94.5, 46], zoom: 3.1 };
let root, els = {}, gl = null, map = null, ready = false, visible = false;
let selected = '', traceOn = false, panel = null, pending = null, styleNow = '', netBad = false, retryTimer = 0, styleTry = 0;
const O = () => S.ui.map;

export function init(el) {
  root = el;
  els.canvas = h('div.map-canvas', { data: { testid: 'map-canvas' } });
  els.search = h('input.search', { type: 'search', placeholder: 'Search the map', role: 'combobox', aria: { label: 'Search the map', expanded: 'false', controls: 'map-results' }, spellcheck: false, data: { testid: 'map-search' },
    oninput: results, onmousedown: () => setTimeout(results, 0), onkeydown: searchKeys });
  els.results = h('div.map-results', { id: 'map-results', hidden: true, data: { testid: 'map-results' } });
  arrowNav(els.results, '.mini-row');
  els.count = h('button.map-count', { data: { testid: 'map-count' }, onclick: e => filterPanel(e.currentTarget) });
  els.panelBox = h('div.panel-scroll');
  els.panel = h('aside.map-panel', { hidden: true, tabIndex: -1, aria: { label: 'Selected contact' }, data: { testid: 'map-panel' } }, els.panelBox);
  els.empty = h('div.map-empty', { hidden: true, data: { testid: 'map-empty' } });
  els.left = h('div.map-left', h('div.map-search', { onfocusout: e => { if (!els.left.firstChild.contains(e.relatedTarget)) closeResults(); } },
    h('div.search-wrap', icon('search'), els.search), els.results), els.count, els.empty, els.panel);
  els.controls = h('div.map-controls', { role: 'toolbar', aria: { label: 'Map controls', orientation: 'vertical' } },
    h('div.ctl-group', iconBtn('plus', 'Zoom in', () => map && map.zoomIn(), { data: { testid: 'zoom-in' } }), iconBtn('minus', 'Zoom out', () => map && map.zoomOut(), { data: { testid: 'zoom-out' } })),
    h('div.ctl-group', iconBtn('locate', 'Go to my radio', goHome, { data: { testid: 'map-locate' } }), iconBtn('fit', 'Show everyone', () => fitAll(true), { data: { testid: 'map-fit' } })),
    h('div.ctl-group', iconBtn('layers', 'Map style and layers', e => layersPanel(e.currentTarget), { data: { testid: 'map-layers' }, aria: { expanded: 'false' } }),
      els.filter = iconBtn('filter', 'Filter', e => filterPanel(e.currentTarget), { data: { testid: 'map-filter' }, aria: { expanded: 'false' } }),
      iconBtn('help', 'What the colors mean', e => legend(e.currentTarget), { data: { testid: 'map-legend' }, aria: { expanded: 'false' } })));
  els.note = h('div.map-note', { role: 'status', hidden: true, data: { testid: 'map-offline' } });
  els.live = h('div.map-live', { hidden: true, data: { testid: 'map-live' } });
  els.tip = h('div.map-tip', { hidden: true });
  els.loading = h('div.map-loading', { role: 'status' }, h('span.spinner.big'), h('p', 'Opening the map…'));
  els.coverage = h('div.coverage', { hidden: true, data: { testid: 'coverage' } });
  root.append(els.canvas, els.left, els.controls, els.note, els.live, els.tip, els.loading, els.coverage);
  root.addEventListener('mousedown', e => { if (!els.left.firstChild.contains(e.target)) els.results.hidden = true; });
  panel = contactPanel(els.panelBox, { where: 'map', onclose: () => deselect() });

  subscribe(['contacts', 'self', 'trace', 'clock', 'state'], d => { if (visible) { drawAll(); if (d.has('trace')) onTrace(); } });
  subscribe(['mapui'], () => { if (visible) drawAll(); });
  onEvent('heard', onHeard);
  addEventListener('online', () => { if (netBad) setBase(true); });
  start();
}

export function show(p) {
  visible = true;
  if (map) map.resize();
  if (p.key) select(p.key, p.fly || p.trace, p.trace);
  else if (selected) panel.refresh();
  if (p.place) toPlace(p.place.lat, p.place.lon);
  whenReady(() => { base(); drawAll(); });
  if (p.coverage) coverage();
}
export function hide() { visible = false; els.results.hidden = true; stopAnim(); }
export function resize() { if (map && visible) map.resize(); }
export function find() { if (!els.coverage.hidden) closeCoverage(); els.search.focus(); els.search.select(); }
export function escape() {
  if (!els.results.hidden) { els.results.hidden = true; return true; }
  if (!els.coverage.hidden) { closeCoverage(); return true; }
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
    map = new gl.Map({
      container: els.canvas, style: plainStyle(), center: v ? v.center : HOME.center, zoom: v ? v.zoom : HOME.zoom,
      attributionControl: false, dragRotate: false, pitchWithRotate: false, touchPitch: false, maxPitch: 0, minZoom: 1.5, maxZoom: 18, fadeDuration: 0,
    });
  } catch (e) {
    console.error(e);
    root.classList.add('broken');
    els.loading.replaceChildren(icon('warn'), h('h3', 'The map cannot be shown on this PC'), h('p', 'It needs the graphics driver. Everything else works: use Contacts to see who is out there.'));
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
    if (e.sourceId && !e.sourceId.startsWith('mesh')) offline(true);
    else if (/fetch|network|load/i.test(m)) offline(true);
    else console.error('map', m);
  });
  map.on('zoomend', () => { if (activeTrace() || O().allRoutes) drawAll(); });   // label offsets and cluster ends depend on the zoom
  map.on('moveend', () => { const c = map.getCenter(); O().view = { center: [+c.lng.toFixed(5), +c.lat.toFixed(5)], zoom: +map.getZoom().toFixed(2) }; saveUi(); });
  map.on('click', onClick);
  map.on('mousemove', onMove);
  map.on('mouseout', () => { els.tip.hidden = true; });
  map.on('movestart', () => { els.tip.hidden = true; });
  map.once('load', () => {
    ready = true;
    els.loading.remove();
    if (!O().view) fitAll(false);
    for (const f of pending || []) f();
    pending = null;
  });
}

/** Loads the chosen base map. Without internet the overlays stay on a plain background. */
async function base() { const want = styleFor(O().style); if (want !== styleNow) setBase(); }
async function setBase(again) {
  const want = styleFor(O().style), n = ++styleTry;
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
  if (bad === netBad && !tried && !els.note.hidden === bad) return;
  netBad = bad;
  els.note.hidden = !bad;
  if (bad) {
    els.note.replaceChildren(icon('offline'), h('span', tried ? 'Still no map pictures. Is this PC online?' : 'The map pictures need the internet and could not be loaded. Your contacts are still shown.'),
      h('button.btn.small', { data: { testid: 'map-retry' }, onclick: () => setBase(true) }, 'Try again'));
    retry();
  }
}

// ------------------------------------------------------------------ overlays

const FC = f => ({ type: 'FeatureCollection', features: f });
const pt = (p, props, id) => ({ type: 'Feature', id, geometry: { type: 'Point', coordinates: [p.lon, p.lat] }, properties: props });
const line = (pts, props) => ({ type: 'Feature', geometry: { type: 'LineString', coordinates: pts.map(p => [p.lon, p.lat]) }, properties: props });
function put(src, f) { const s = map && map.getSource(src); if (s) s.setData(FC(f)); }

function overlays() {
  const k = { ...colours() }, empty = FC([]);
  // a dark map in the light theme, or the other way round: the lines must still stand out
  const darkMap = /^(dark|fiord|dos)/.test(styleNow), lightMap = /^(liberty|bright|positron)$/.test(styleNow);
  if (darkMap && !k.dark) Object.assign(k, { route: '#c3ccd6', accent: '#74b3f2', halo: '#101214', live: '#4fd0ef' });
  if (lightMap && k.dark) Object.assign(k, { route: '#3d4a5a', accent: '#0b5cad', halo: '#ffffff', live: '#0a86a4' });
  const src = (id, more) => { if (!map.getSource(id)) map.addSource(id, { type: 'geojson', data: empty, ...more }); };
  const layer = l => { if (!map.getLayer(l.id)) map.addLayer(l); };
  src('mesh-nodes', { cluster: true, clusterRadius: 26, clusterMinPoints: 4, clusterMaxZoom: 9, clusterProperties: { live: ['+', ['case', ['get', 'live'], 1, 0]] } });
  for (const s of ['top', 'routes', 'rings', 'live', 'dots', 'trace', 'labels']) src('mesh-' + s);
  const round = { 'line-cap': k.dos ? 'butt' : 'round', 'line-join': 'round' };
  layer({ id: 'mesh-rings', type: 'line', source: 'mesh-rings', paint: { 'line-color': k.accent, 'line-opacity': .55, 'line-width': 1.2, 'line-dasharray': [4, 3] } });
  layer({ id: 'mesh-route-all', type: 'line', source: 'mesh-routes', filter: ['!', ['get', 'sel']], layout: round, paint: { 'line-color': k.route, 'line-opacity': k.dos ? .7 : .45, 'line-width': 1.4 } });
  layer({ id: 'mesh-route-edge', type: 'line', source: 'mesh-routes', filter: ['get', 'sel'], layout: round, paint: { 'line-color': k.halo, 'line-width': 7, 'line-opacity': .8 } });
  layer({ id: 'mesh-route-sure', type: 'line', source: 'mesh-routes', filter: ['all', ['get', 'sel'], ['!', ['get', 'guess']]], layout: round, paint: { 'line-color': k.accent, 'line-width': 3.5 } });
  layer({ id: 'mesh-route-guess', type: 'line', source: 'mesh-routes', filter: ['all', ['get', 'sel'], ['get', 'guess']], layout: { 'line-join': 'round' }, paint: { 'line-color': k.accent, 'line-width': 3.5, 'line-dasharray': [1.5, 1.5] } });
  layer({ id: 'mesh-live', type: 'line', source: 'mesh-live', layout: round, paint: { 'line-color': k.live, 'line-width': 3, 'line-opacity': ['get', 'o'] } });
  layer({ id: 'mesh-trace-edge', type: 'line', source: 'mesh-trace', layout: round, paint: { 'line-color': k.halo, 'line-width': 9, 'line-opacity': .85 } });
  const tr = (g, dash) => layer({ id: 'mesh-trace-' + g, type: 'line', source: 'mesh-trace', filter: ['==', ['get', 'g'], g], layout: dash ? { 'line-join': 'round' } : round, paint: { 'line-color': k[g], 'line-width': 5, ...(dash ? { 'line-dasharray': dash } : {}) } });
  tr('strong'); tr('fair', [3, 1]); tr('weak', [1, .8]); tr('none', [.6, 1.6]);
  layer({ id: 'mesh-dots', type: 'symbol', source: 'mesh-dots', layout: { 'icon-image': ['get', 'img'], 'icon-allow-overlap': true, 'icon-ignore-placement': true }, paint: { 'icon-opacity': ['get', 'o'] } });
  // MapLibre places symbols from the top layer down: markers are added after the names so they claim their room first,
  // and the trace results go on top of everything, because the measured signal is the point of a trace
  const marks = { 'icon-image': ['get', 'img'], 'icon-allow-overlap': true, 'icon-padding': 0 };
  const label = { 'icon-image': ['get', 'name'], 'icon-anchor': 'top', 'icon-offset': [0, 18], 'icon-padding': 1, 'symbol-sort-key': ['get', 'lz'] };
  layer({ id: 'mesh-ring-labels', type: 'symbol', source: 'mesh-labels', filter: ['!=', ['get', 'k'], 'db'], layout: { 'icon-image': ['get', 'img'], 'icon-padding': 0 } });
  layer({ id: 'mesh-name', type: 'symbol', source: 'mesh-nodes', filter: ['!', ['has', 'point_count']], minzoom: 4, layout: label });
  layer({ id: 'mesh-top-name', type: 'symbol', source: 'mesh-top', filter: ['!', ['get', 'sel']], layout: label });
  layer({ id: 'mesh-cluster', type: 'symbol', source: 'mesh-nodes', filter: ['has', 'point_count'], layout: { ...marks, 'icon-image': ['concat', 'c|', ['get', 'point_count'], '|', ['case', ['>', ['get', 'live'], 0], 'live', 'quiet'], '|' + styleKey()] } });
  layer({ id: 'mesh-node', type: 'symbol', source: 'mesh-nodes', filter: ['!', ['has', 'point_count']], layout: { ...marks, 'symbol-sort-key': ['get', 'z'] } });
  layer({ id: 'mesh-sel', type: 'circle', source: 'mesh-top', filter: ['get', 'sel'], paint: { 'circle-radius': 21, 'circle-color': k.accent, 'circle-opacity': .22, 'circle-stroke-width': 2, 'circle-stroke-color': k.accent } });
  layer({ id: 'mesh-top', type: 'symbol', source: 'mesh-top', layout: { ...marks, 'symbol-sort-key': ['get', 'z'] } });
  // the name of the contact you picked is always shown
  layer({ id: 'mesh-sel-name', type: 'symbol', source: 'mesh-top', filter: ['get', 'sel'], layout: { ...label, 'icon-allow-overlap': true } });
  layer({ id: 'mesh-db', type: 'symbol', source: 'mesh-labels', filter: ['==', ['get', 'k'], 'db'], layout: { 'icon-image': ['get', 'img'], 'icon-allow-overlap': true, 'icon-ignore-placement': true, 'icon-offset': ['get', 'off'] } });
}
const styleKey = () => document.documentElement.dataset.theme;

function tone(c) {
  if (S.contacts.some(x => x.type === 'repeater' && x.key !== c.key && x.key.slice(0, 2) === c.key.slice(0, 2))) return 'twin';
  if (S.fresh.has(c.key)) return 'fresh';
  return heardClass(c.lastSeen) === 'recent' ? 'recent' : 'stale';
}
function nodeProps(c) {
  const img = ['m', c.type, c.type === 'repeater' ? shortId(c.key) : c.type === 'person' ? initials(c.name).replace('|', '') : '', c.type === 'repeater' ? tone(c) : hue(c.name), styleKey()].join('|');
  return { key: c.key, img, name: 'n|' + styleKey() + '|' + c.name, z: c.key === selected ? 1e13 : c.lastSeen || 0, lz: c.key === selected ? -2 : (c.type === 'person' ? 0 : 1e10) - (c.lastSeen || 0), sel: c.key === selected, live: heardClass(c.lastSeen) === 'recent' };
}
export function passes(c) {
  const f = O();
  if (f.types[c.type] === false) return false;
  return !f.within || (c.lastSeen && Date.now() / 1000 - c.lastSeen < f.within * 3600);
}
const placed = () => S.contacts.filter(c => c.hasPos);
// after a disconnect the last known place stays, drawn as not connected, so routes do not end in empty space
const me = () => { const s = S.self || S.lastSelf; return s && (s.lat || s.lon) ? s : null; };

/** Splits a list of stops into lines between those with a known place. A jump over an unknown stop is a guess. */
function hopsOf(nodes) {
  const out = [];
  let last = null, gap = false;
  nodes.forEach((n, i) => {
    const p = n.self && !n.hasPos && me() ? { ...n, lat: me().lat, lon: me().lon, hasPos: true } : n;
    if (!p.hasPos) { gap = true; return; }
    if (last) out.push({ a: last.p, b: p, from: last.i, to: i, guess: gap || !!last.p.guess || !!p.guess });
    last = { p, i }; gap = false;
  });
  return out;
}

const activeTrace = () => traceOn && S.trace && S.trace.targetKey === selected ? S.trace : null;

function drawAll() {
  drawCount();
  if (!map || !ready || !map.getSource('mesh-nodes')) return;
  const t = activeTrace(), sel = contact(selected);
  const onTop = new Set(selected ? [selected] : []);
  const path = t && t.nodes ? t.nodes : sel && sel.route;
  for (const n of path || []) if (n.key && !n.self) onTop.add(n.key);
  const show = placed().filter(c => passes(c) || onTop.has(c.key));
  put('mesh-nodes', show.filter(c => !onTop.has(c.key)).map(c => pt(c, nodeProps(c))));
  const top = show.filter(c => onTop.has(c.key)).map(c => pt(c, nodeProps(c)));
  if (me()) top.push(pt(me(), { key: 'self', img: (S.self ? 'm|self|||' : 'm|self-off|||') + styleKey(), name: 'n|' + styleKey() + '|' + (me().name || 'Your radio'), z: 9e9, lz: -1, sel: false }));
  put('mesh-top', top);

  const names = O().names ? 'visible' : 'none';
  if (map.getLayer('mesh-name') && map.getLayoutProperty('mesh-name', 'visibility') !== names) map.setLayoutProperty('mesh-name', 'visibility', names);

  // saved routes: by default only the one of the contact you picked; "All saved routes" in Layers shows every one
  const routes = [];
  if (O().allRoutes && !t) {
    const seen = new Set(), hidden = clusteredKeys();
    for (const c of S.contacts) {
      if (!c.route || c.key === selected || !passes(c)) continue;
      for (const x of hopsOf(c.route)) {
        if (hidden.has(x.a.key) || hidden.has(x.b.key)) continue;       // a line into a bubble ends in empty space
        const id = [x.a.lat, x.a.lon, x.b.lat, x.b.lon].join();
        if (seen.has(id)) continue;
        seen.add(id);
        routes.push(line([x.a, x.b], { sel: false, guess: x.guess }));
      }
    }
  }
  if (!t && sel && sel.route) for (const x of hopsOf(sel.route)) routes.push(line([x.a, x.b], { sel: true, guess: x.guess }));
  put('mesh-routes', routes);

  const tl = [], labels = [];
  if (t && t.nodes) {
    for (const x of hopsOf(t.nodes)) {
      let g = 'none', text = '';
      if (t.state === 'done') {
        const links = t.links.slice(x.from, x.to), vals = links.flatMap(l => [l.out, l.back]).filter(v => v != null);
        if (vals.length) {
          const w = Math.min(...vals);
          g = (x.to - x.from === 1 && ((t.grades && t.grades[x.from]) || links[0].grade)) || grade(w);
          text = signed(w) + ' dB';
        }
      }
      tl.push(line([x.a, x.b], { g }));
      if (text) labels.push(pt({ lat: (x.a.lat + x.b.lat) / 2, lon: (x.a.lon + x.b.lon) / 2 }, { img: 't|' + text + '|' + g + '|' + styleKey(), k: 'db', off: labelOffset(x.a, x.b) }));
    }
  }
  put('mesh-trace', tl);
  const rings = [];
  if (O().rings && me()) for (const mi of [5, 10, 25, 50, 100, 200]) {
    const c = circle(me(), mi * 1.609344);
    rings.push(line(c, {}));
    labels.push(pt(c[27], { img: 'r|' + styleKey() + '|' + mi + ' mi', k: 'ring' }));   // lower right of the ring, plain text
  }
  put('mesh-rings', rings);
  put('mesh-labels', labels);
  if (t && (t.state === 'sending' || t.state === 'waiting')) runAnim();
}

/** Keys of the markers that are inside a cluster bubble at the current zoom. */
function clusteredKeys() {
  const out = new Set();
  if (!map || map.getZoom() > 9) return out;
  const loose = new Set(map.querySourceFeatures('mesh-nodes').filter(f => !f.properties.point_count).map(f => f.properties.key));
  for (const c of placed()) if (!loose.has(c.key)) out.add(c.key);
  return out;
}
/** A dB label sits in the middle of its link; on a short link it moves aside so the markers stay readable. */
function labelOffset(a, b) {
  if (!map) return [0, 0];
  const p = map.project([a.lon, a.lat]), q = map.project([b.lon, b.lat]), dx = q.x - p.x, dy = q.y - p.y, d = Math.hypot(dx, dy);
  if (d >= 70 || d < .5) return [0, 0];
  return [Math.round(-dy / d * 16), Math.round(dx / d * 16)];
}

function circle(o, km) {
  const r = Math.PI / 180, d = km / 6371, la = o.lat * r, lo = o.lon * r, out = [];
  for (let i = 0; i <= 72; i++) {
    const b = i * 5 * r, y = Math.asin(Math.sin(la) * Math.cos(d) + Math.cos(la) * Math.sin(d) * Math.cos(b));
    out.push({ lat: y / r, lon: (lo + Math.atan2(Math.sin(b) * Math.sin(d) * Math.cos(la), Math.cos(d) - Math.sin(la) * Math.sin(y))) / r });
  }
  return out;
}

function drawCount() {
  const none = !S.contacts.length;
  els.count.hidden = none;
  els.empty.hidden = !none || !els.panel.hidden;
  if (none && !els.empty.firstChild) {
    els.empty.append(h('h3', 'Nobody on the map yet'), h('p', 'Radios appear here when they announce themselves with a location.'),
      els.emptyBtn = h('button.btn.primary', { onclick: () => isOffline() ? openConnectPanel() : go('radio', { do: 'advert' }) }));
  }
  if (none) els.emptyBtn.textContent = isOffline() ? 'Connect my radio' : 'Announce my radio';
  const all = placed(), shown = all.filter(passes), away = S.contacts.length - all.length;
  const filtered = shown.length < all.length;
  els.filter.classList.toggle('on', filtered);
  const text = !S.contacts.length ? (isOffline() ? 'Connect a radio to see people here' : 'No contacts yet') : filtered ? shown.length + ' of ' + all.length + ' shown' : count(all.length) + ' on the map' + (away ? ', ' + away + ' without a location' : '');
  if (els.count.textContent !== text) els.count.textContent = text;
  els.count.onclick = !S.contacts.length && isOffline() ? openConnectPanel : null;
  els.count.disabled = !S.contacts.length && !isOffline();
}

// ------------------------------------------------------------------ moving things

let anims = [], raf = 0, lastFrame = 0;
const LIFE = 7000;

function onHeard(e) {
  if (!visible || !ready || !O().live || document.hidden) return;
  const legs = hopsOf(e.nodes || []);
  els.live.hidden = false;
  // the whole path must fit: the first stop by name (it may shrink), the stops between by the short id on their chip
  const stops = (e.nodes || []).length > 1 ? e.nodes : [{}, { self: true }];
  const word = (n, i) => n.self ? 'you' : i === 0 ? (n.name || 'unknown') : (n.key ? shortId(n.key) : n.hash ? String(n.hash).slice(0, 2).toUpperCase() : n.name || '?');
  els.live.title = 'Heard: ' + stops.map(n => n.self ? 'you' : (n.name || 'unknown') + (n.guess ? '?' : '')).join(' › ');
  els.live.replaceChildren(h('span.pulse'), h('span.live-path', h('span.live-word', 'Heard'),
    ...stops.flatMap((n, i) => [i ? h('span.live-sep', '›') : null, h('span' + (i === 0 ? '.live-first' : '.live-stop'), word(n, i) + (n.guess && !n.self ? '?' : ''))])));
  clearTimeout(els.live._t);
  els.live._t = setTimeout(() => { els.live.hidden = true; }, LIFE);
  if (!legs.length) return;
  anims.push({ pts: [legs[0].a, ...legs.map(l => l.b)], t0: performance.now() });
  if (anims.length > 12) anims.shift();
  runAnim();
}
function along(pts, f) {
  let total = 0; const d = [];
  for (let i = 1; i < pts.length; i++) { const v = Math.hypot(pts[i].lat - pts[i - 1].lat, (pts[i].lon - pts[i - 1].lon) * .7) + 1e-9; d.push(v); total += v; }
  let x = Math.max(0, Math.min(1, f)) * total;
  for (let i = 0; i < d.length; i++) {
    if (x <= d[i]) { const k = x / d[i], a = pts[i], b = pts[i + 1]; return { lat: a.lat + (b.lat - a.lat) * k, lon: a.lon + (b.lon - a.lon) * k }; }
    x -= d[i];
  }
  return pts[pts.length - 1];
}
function runAnim() { if (!raf && visible) raf = requestAnimationFrame(frame); }
function stopAnim() { cancelAnimationFrame(raf); raf = 0; anims = []; if (ready) { put('mesh-live', []); put('mesh-dots', []); } }
function frame(now) {
  raf = 0;
  if (!visible || !ready) return;
  if (now - lastFrame < 33) { raf = requestAnimationFrame(frame); return; }
  lastFrame = now;
  const calm = reducedMotion(), lines = [], dots = [];
  anims = anims.filter(a => now - a.t0 < LIFE);
  for (const a of anims) {
    const age = now - a.t0, o = +Math.max(0, 1 - age / LIFE).toFixed(3);
    lines.push(line(a.pts, { o: o * .8 }));
    const f = age / 2200;
    if (!calm && f < 2) for (const lag of [0, .07, .14]) { const g = f % 1 - lag; if (g > 0) dots.push(pt(along(a.pts, g), { img: 'd|live|' + styleKey(), o: 1 - lag * 4 })); }
  }
  const t = activeTrace();
  const busy = t && (t.state === 'sending' || t.state === 'waiting');
  if (busy && !calm) {
    const legs = hopsOf(t.nodes || []);
    if (legs.length) {
      const pts = [legs[0].a, ...legs.map(l => l.b)], f = (now % 3600) / 1800;
      dots.push(pt(along(pts, f < 1 ? f : 2 - f), { img: 'd|accent|' + styleKey(), o: 1 }));
    }
  }
  put('mesh-live', lines); put('mesh-dots', dots);
  if (anims.length || (busy && !calm)) raf = requestAnimationFrame(frame);
}

// ------------------------------------------------------------------ selecting

const pad = () => {
  const w = root.clientWidth, hh = root.clientHeight, small = w < 620, open = !els.panel.hidden;
  return small ? { top: 90, left: 80, right: 80, bottom: open ? Math.round(hh * .5) + 30 : 70 } : { top: 120, left: open ? 440 : 90, right: 110, bottom: 80 };
};
const hitLayers = ['mesh-top', 'mesh-node', 'mesh-cluster'];
function hit(e) {
  const b = 4, l = hitLayers.filter(x => map.getLayer(x));
  return l.length ? map.queryRenderedFeatures([[e.point.x - b, e.point.y - b], [e.point.x + b, e.point.y + b]], { layers: l })[0] : null;
}
async function onClick(e) {
  els.results.hidden = true;
  const f = hit(e);
  if (!f) { if (selected) deselect(); return; }
  if (f.properties.point_count) {
    const z = await map.getSource('mesh-nodes').getClusterExpansionZoom(f.properties.cluster_id);
    map.easeTo({ center: f.geometry.coordinates, zoom: Math.min(z + .4, 17), duration: reducedMotion() ? 0 : 500 });
    return;
  }
  if (f.properties.key === 'self') { openConnectPanel(); return; }
  select(f.properties.key);
}
function onMove(e) {
  const f = hit(e);
  map.getCanvas().style.cursor = f ? 'pointer' : '';
  if (!f) { els.tip.hidden = true; return; }
  const p = f.properties;
  let a, b;
  if (p.point_count) { a = plural(p.point_count, 'contact'); b = 'Click to zoom in'; }
  else if (p.key === 'self') { a = (me() && me().name) || 'Your radio'; b = S.self ? 'Your radio' : 'Your radio, not connected'; }
  else { const c = contact(p.key); if (!c) return; a = c.name; b = typeName[c.type] + ', heard ' + ago(c.lastSeen); }
  els.tip.replaceChildren(h('strong', a), h('span', b));
  els.tip.hidden = false;
  els.tip.style.transform = 'translate(' + Math.round(Math.min(e.point.x + 16, root.clientWidth - els.tip.offsetWidth - 8)) + 'px,' + Math.round(Math.max(8, e.point.y - 46)) + 'px)';
}

// a trace that was just started may not have arrived from the app yet, so it is announced here
let pickedBySearch = false;
function select(key, fly, tracing) {
  if (tracing) traceOn = true;
  else if (key !== selected) traceOn = traceOn && !!S.trace && S.trace.targetKey === key;
  if (S.trace && S.trace.targetKey === key) traceOn = true;
  selected = key;
  els.panel.hidden = false;
  root.classList.add('has-panel');
  panel.show(key);
  els.panel.focus({ preventScroll: true });
  const c = contact(key);
  whenReady(() => {
    drawAll();
    if (!fly || !c) return;
    const t = activeTrace();
    const stops = ((t && t.nodes) || c.route || []).filter(n => n.hasPos);
    if (stops.length > 1) bounds(stops, 11);
    else if (c.hasPos) map.easeTo({ center: [c.lon, c.lat], zoom: Math.max(map.getZoom(), 9), padding: pad(), duration: reducedMotion() ? 0 : 700 });
    else toast(c.name + ' has not shared a location, so it is not on the map.', { id: 'nopos' });
  });
}
function deselect() {
  const hadFocus = els.panel.contains(document.activeElement);
  selected = ''; traceOn = false;
  els.panel.hidden = true; root.classList.remove('has-panel');
  if (hadFocus) (pickedBySearch ? els.search : map ? map.getCanvas() : root).focus({ preventScroll: true });
  pickedBySearch = false;
  panel.clear();
  if (ready) { drawAll(); map.easeTo({ padding: { top: 0, left: 0, right: 0, bottom: 0 }, duration: 0 }); }
}
let tracedAt = 0;
function onTrace() {
  const t = activeTrace();
  if (t && t.startedMs !== tracedAt) { tracedAt = t.startedMs; const s = (t.nodes || []).filter(n => n.hasPos); if (s.length > 1) whenReady(() => bounds(s, 11)); }
}

function bounds(pts, maxZoom, instant) {
  const b = new gl.LngLatBounds();
  for (const p of pts) b.extend([p.lon, p.lat]);
  map.fitBounds(b, { padding: pad(), maxZoom: maxZoom || 11, duration: instant || reducedMotion() ? 0 : 800 });
}
function fitAll(smooth) {
  if (!map) return;
  const p = placed().filter(passes);
  if (me()) p.push(me());
  if (p.length) bounds(p, 11, !smooth);
  else map.easeTo({ ...HOME, duration: 0 });
}
function goHome() {
  if (!me()) { toast(isOffline() ? 'Connect your radio first.' : 'Your radio has no location set. You can set one in the MeshCore phone app.', { id: 'nohome' }); return; }
  if (map) map.flyTo({ center: [me().lon, me().lat], zoom: Math.max(9.5, map.getZoom()), duration: reducedMotion() ? 0 : 900 });
}

// ------------------------------------------------------------------ search

function closeResults() { els.results.hidden = true; els.search.setAttribute('aria-expanded', 'false'); }
function results() {
  const q = els.search.value.trim().toLowerCase();
  const list = S.contacts.filter(c => !q || c.name.toLowerCase().includes(q) || c.key.toLowerCase().startsWith(q))
    .sort((a, b) => (b.name.toLowerCase().startsWith(q) ? 1 : 0) - (a.name.toLowerCase().startsWith(q) ? 1 : 0) || (b.hasPos ? 1 : 0) - (a.hasPos ? 1 : 0) || (b.lastSeen || 0) - (a.lastSeen || 0)).slice(0, 30);
  const open = !!q || document.activeElement === els.search;
  els.results.hidden = !open || (!q && !list.length);
  els.search.setAttribute('aria-expanded', String(!els.results.hidden));
  const places = q.length > 1 ? PLACES.filter(p => p[0].toLowerCase().startsWith(q)).slice(0, 4) : [];
  els.results.replaceChildren(...(list.length || places.length ? list.map(c => h('button.mini-row', { tabIndex: -1, data: { key: c.key, testid: 'map-result' }, onclick: () => { els.search.value = ''; closeResults(); pickedBySearch = true; select(c.key, true); } },
    avatar(c, 's'), h('span.grow', h('strong', c.name), h('small', c.hasPos ? typeName[c.type] + ', heard ' + ago(c.lastSeen) : 'No location shared')))).concat(places.map(p => h('button.mini-row', { tabIndex: -1, data: { testid: 'map-place' }, onclick: () => { els.search.value = ''; closeResults(); toPlace(p[2], p[3]); } }, h('span.avatar.thing.s', icon('pin')), h('span.grow', h('strong', p[0]), h('small', p[1]))))) : [h('p.quiet', 'Nobody called “' + els.search.value.trim() + '” in your contacts.')]));
}
function toPlace(lat, lon) { whenReady(() => { const to = { center: [lon, lat], zoom: 10 }; if (reducedMotion()) map.jumpTo(to); else map.flyTo({ ...to, duration: 1200 }); }); }
function searchKeys(e) {
  if (e.key === 'ArrowDown' && els.results.hidden) { e.preventDefault(); results(); return; }
  const first = els.results.querySelector('.mini-row');
  if (e.key === 'ArrowDown' && first) { e.preventDefault(); first.focus(); }
  if (e.key === 'Enter' && first) { e.preventDefault(); first.click(); }
}

// ------------------------------------------------------------------ panels

function set(k, v) { O()[k] = v; saveUi('mapui'); }

function layersPanel(anchor) {
  const box = h('div.sheet', h('h3', 'Map style'),
    radioNav(h('div.style-grid', { role: 'radiogroup', aria: { label: 'Map style' } }, STYLES.map(s => h('button.style-card', { role: 'radio', aria: { checked: String(O().style === s.id) }, data: { style: s.id, testid: 'map-style' },
      onclick: e => { for (const b of e.currentTarget.parentNode.children) b.setAttribute('aria-checked', String(b === e.currentTarget)); set('style', s.id); base(); } },
    h('span.swatch.s-' + s.id), h('span', s.name))))),
    h('h3', 'Show on the map'),
    toggle('Names', O().names, v => set('names', v), { testid: 'ov-names' }),
    toggle('All saved routes', O().allRoutes, v => set('allRoutes', v), { hint: 'Off: only the route of the contact you pick', testid: 'ov-routes' }),
    toggle('Live traffic', O().live, v => { set('live', v); if (!v) { stopAnim(); els.live.hidden = true; } }, { hint: 'What your radio hears right now. Nothing is sent.', testid: 'ov-live' }),
    toggle('Distance rings', O().rings, v => { if (v && !me()) toast('Rings need the location of your radio.', { id: 'nohome' }); set('rings', v); }, { hint: 'Miles around your radio', testid: 'ov-rings' }),
    h('button.menu-item', { data: { testid: 'open-coverage' }, onclick: () => { anchor._pop(); coverage(); } }, icon('signal'), h('span', 'MeshMapper coverage', h('small', 'Opens a map from the internet')), icon('right', 'end')));
  popover(anchor, box, { align: 'left', label: 'Map style and layers', testid: 'layers-panel' });
}

function filterPanel(anchor) {
  const box = h('div.sheet', h('h3', 'Show'),
    ['person', 'repeater', 'room', 'sensor'].map(t => toggle({ person: 'People', repeater: 'Repeaters', room: 'Rooms', sensor: 'Sensors' }[t], O().types[t] !== false, v => { O().types[t] = v; saveUi('mapui'); },
      { testid: 'type-' + t, hint: plural(placed().filter(c => c.type === t).length, 'on the map', 'on the map') })),
    h('h3', 'Heard within'),
    segmented([{ id: 0, name: 'Any time' }, { id: 24, name: 'A day' }, { id: 168, name: 'A week' }, { id: 720, name: 'A month' }], O().within, v => set('within', v), { label: 'Heard within', testid: 'map-within' }),
    h('button.btn.wide', { data: { testid: 'filter-reset' }, onclick: () => { O().types = { person: true, repeater: true, room: true, sensor: true, unknown: true }; set('within', 0); anchor._pop(); } }, 'Show everything'));
  popover(anchor, box, { align: anchor === els.count ? 'start' : 'left', label: 'Filter', testid: 'filter-panel' });
}

function legend(anchor) {
  const pic = id => { const i = drawImage(id), c = h('canvas.leg-pic', { width: i.data.width, height: i.data.height }); c.getContext('2d').putImageData(i.data, 0, 0); return c; };
  const row = (p, a, b) => h('div.leg-row', p, h('span', a, b && h('small', b)));
  const ln = g => h('span.leg-line.' + g);
  popover(anchor, h('div.sheet.legend', h('h3', 'Markers'),
    row(pic('m|self'), 'Your radio'), row(pic('m|person|AB|0'), 'Person'), row(pic('m|repeater|3F|recent'), 'Repeater, heard today', 'The letters are its short id'),
    row(pic('m|repeater|3F|stale'), 'Repeater, quiet for over a day'), row(pic('m|repeater|3F|fresh'), 'New in the last 14 days'), row(pic('m|repeater|3F|twin'), 'Two repeaters share this short id'),
    row(pic('m|room'), 'Room', 'A message board on the air'), row(pic('m|sensor'), 'Sensor', 'Weather, water and the like'),
    h('h3', 'Signal after a trace'), row(ln('strong'), 'Strong'), row(ln('fair'), 'Fair'), row(ln('weak'), 'Weak')), { align: 'left', label: 'What the colors mean', testid: 'legend' });
}

// ------------------------------------------------------------------ MeshMapper

function coverage() {
  els.coverage.hidden = false;
  const input = h('input.field.code', { maxLength: 3, value: (O().region || '').toUpperCase(), placeholder: 'YYZ', aria: { label: 'Airport code' }, spellcheck: false, data: { testid: 'coverage-region' }, onkeydown: e => { if (e.key === 'Enter') load(); } });
  const view = h('div.coverage-view');
  const err = h('p.field-error', { role: 'alert' });
  function load() {
    const code = input.value.trim().toLowerCase();
    if (!/^[a-z]{3}$/.test(code)) { err.textContent = 'Type three letters, for example YYZ.'; input.focus(); return; }
    err.textContent = '';
    set('region', code);
    // rounded to about 10 km: the middle of the map may be the owner's own radio
    const c = map ? map.getCenter() : { lat: HOME.center[1], lng: HOME.center[0] }, z = map ? map.getZoom() : 8;
    const f = h('iframe', { title: 'MeshMapper coverage', sandbox: 'allow-scripts allow-same-origin', referrerPolicy: 'no-referrer',
      src: 'https://' + code + '.meshmapper.net/embed.php?lat=' + c.lat.toFixed(1) + '&lon=' + c.lng.toFixed(1) + '&zoom=' + Math.round(Math.min(9, Math.max(6, z))) });
    const wait = h('div.map-loading', h('span.spinner.big'), h('p', 'Opening MeshMapper…'));
    f.addEventListener('load', () => wait.remove());
    view.replaceChildren(f, wait);
  }
  view.append(h('div.empty', h('div.empty-icon', icon('signal')), h('h3', 'Where has the mesh been heard?'),
    h('p', 'MeshMapper is a website where people share coverage they measured. Type the code of a big airport near you and choose Show.'),
    h('p.dim', 'Examples: YYZ Toronto, YWG Winnipeg, YQT Thunder Bay, YVR Vancouver, MSP Minneapolis, ORD Chicago. Not every area has a map yet.')));
  els.coverage.replaceChildren(
    h('header.coverage-head', iconBtn('left', 'Back to the map', closeCoverage, { data: { testid: 'coverage-close' } }), h('h2', 'MeshMapper coverage'),
      h('label.inline', 'Airport code', input), h('button.btn.primary', { data: { testid: 'coverage-show' }, onclick: load }, 'Show'), err),
    h('p.coverage-note', icon('info'), h('span', 'This comes from meshmapper.net. They can see which area you look at. Your messages, names and contacts are not sent.')), view);
  input.focus();
}
function closeCoverage() { els.coverage.hidden = true; els.coverage.replaceChildren(); }
export { nodeName };
