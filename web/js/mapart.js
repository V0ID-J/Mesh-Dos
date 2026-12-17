// Everything drawn for the map: markers, names and labels as canvas images, and the DOS colours for the base map.
// Image ids describe the picture completely ("m|repeater|3F|recent|..."), so they can be drawn again on demand
// after the map style was switched.
import { css, current, isDos } from './theme.js';

const R = 2;                         // images are drawn at double size and shown at half, crisp on every screen
let cacheTheme = '', C = null;

export function colours() {
  const t = current();
  if (C && cacheTheme === t) return C;
  cacheTheme = t;
  const v = n => css('--' + n);
  C = {
    dos: isDos(), dark: t !== 'light', accent: v('accent'), onAccent: v('on-accent'), text: v('map-text'), halo: v('map-halo'), chip: v('map-chip'), chipText: v('map-chip-text'),
    chipLine: v('map-chip-line'), recent: v('map-recent'), stale: v('map-stale'), fresh: v('map-new'), twin: v('map-twin'), strong: v('map-strong'), fair: v('map-fair'), weak: v('map-weak'), none: v('map-stale'),
    room: v('map-room'), sensor: v('map-sensor'), unknown: v('map-unknown'), live: v('map-live'), route: v('map-route'), bg: v('map-bg'),
    people: [0, 1, 2, 3, 4, 5, 6, 7].map(i => v((isDos() ? 'p' : 'a') + i)), font: v('font'), mono: v('font-mono'),
  };
  return C;
}

function canvas(w, hgt) {
  const c = document.createElement('canvas');
  c.width = Math.ceil(w * R); c.height = Math.ceil(hgt * R);
  const x = c.getContext('2d');
  x.scale(R, R);
  x.lineJoin = 'round'; x.lineCap = 'round';
  x.textAlign = 'center'; x.textBaseline = 'middle';
  return [c, x];
}
const done = c => ({ data: c.getContext('2d').getImageData(0, 0, c.width, c.height), pixelRatio: R });
const font = (px, w) => w + ' ' + px + 'px ' + (colours().dos ? colours().mono : colours().font);

function glyph(x, name, cx, cy, size, colour, width = 1.6) {
  x.save();
  x.translate(cx - size / 2, cy - size / 2); x.scale(size / 20, size / 20);
  x.strokeStyle = colour; x.lineWidth = width * 20 / size;
  for (const p of document.querySelectorAll('#i-' + name + ' path')) x.stroke(new Path2D(p.getAttribute('d')));
  for (const p of document.querySelectorAll('#i-' + name + ' circle')) { x.beginPath(); x.arc(+p.getAttribute('cx'), +p.getAttribute('cy'), +p.getAttribute('r'), 0, 7); x.stroke(); }
  for (const p of document.querySelectorAll('#i-' + name + ' rect')) x.strokeRect(+p.getAttribute('x'), +p.getAttribute('y'), +p.getAttribute('width'), +p.getAttribute('height'));
  x.restore();
}
function outlined(x, path, fill, line, width, halo) {
  x.strokeStyle = halo; x.lineWidth = width * 2 + 2.5; x.stroke(path);
  x.strokeStyle = line; x.lineWidth = width * 2; x.stroke(path);
  x.fillStyle = fill; x.fill(path);
}

/** label: short id or initials; tone: recent | stale | fresh | twin for repeaters, 0..7 for people */
function marker(type, label, tone) {
  const k = colours(), S = 40, m = S / 2;
  // 32 high, not 40: the name below a marker must not touch the marker's box, or the name is left out
  const [c, x] = canvas(S, 32);
  x.translate(0, -4);
  const p = new Path2D();
  if (type === 'self' || type === 'self-off') {
    const fill = type === 'self' ? k.accent : k.stale;          // grey: your radio is not connected
    if (k.dos) { p.rect(m - 12, m - 12, 24, 24); outlined(x, p, fill, k.halo, 2, fill); }
    else { p.arc(m, m, 12, 0, 7); outlined(x, p, fill, '#fff', 2.5, 'rgba(0,0,0,.35)'); }
    glyph(x, 'radio', m, m, 16, type === 'self' ? k.onAccent : k.chip, 1.5);
  } else if (type === 'repeater') {
    const w = 30, hh = 20;
    if (k.dos) p.rect(m - w / 2, m - hh / 2, w, hh); else p.roundRect(m - w / 2, m - hh / 2, w, hh, 5);
    outlined(x, p, k.chip, k[tone] || k.stale, 3, k.chipLine);       // a wide coloured edge reads from across the room
    x.fillStyle = tone === 'stale' && !k.dark ? '#c3cad2' : k.chipText; x.font = font(12, 700);
    x.fillText(label, m, m + .8);
  } else if (type === 'person') {
    const col = k.people[+tone] || k.people[0];
    if (k.dos) p.roundRect(m - 12, m - 10, 24, 20, 10); else p.arc(m, m, 12, 0, 7);
    outlined(x, p, k.dos ? k.bg : col, k.dos ? col : '#fff', k.dos ? 1.5 : 1.6, k.dos ? k.bg : 'rgba(0,0,0,.3)');
    x.fillStyle = k.dos ? col : '#fff'; x.font = font(11, 650);
    x.fillText(label, m, m + .6);
  } else if (type === 'room') {
    for (let i = 0; i < 6; i++) { const a = Math.PI / 3 * i + Math.PI / 6; p[i ? 'lineTo' : 'moveTo'](m + 13 * Math.cos(a), m + 13 * Math.sin(a)); }
    p.closePath();
    outlined(x, p, k.dos ? k.bg : k.room, k.dos ? k.room : '#fff', 1.6, k.dos ? k.bg : 'rgba(0,0,0,.3)');
    glyph(x, 'room', m, m - .5, 14, k.dos ? k.room : '#fff');
  } else if (type === 'sensor') {
    p.moveTo(m, m - 14); p.lineTo(m + 14, m); p.lineTo(m, m + 14); p.lineTo(m - 14, m); p.closePath();
    outlined(x, p, k.dos ? k.bg : k.sensor, k.dos ? k.sensor : '#fff', 1.6, k.dos ? k.bg : 'rgba(0,0,0,.3)');
    glyph(x, 'sensor', m, m, 14, k.dos ? k.sensor : '#fff');
  } else {
    p.arc(m, m, 10, 0, 7);
    outlined(x, p, k.dos ? k.bg : k.unknown, k.dos ? k.unknown : '#fff', 1.6, k.dos ? k.bg : 'rgba(0,0,0,.3)');
    x.fillStyle = k.dos ? k.unknown : '#fff'; x.font = font(12, 700); x.fillText('?', m, m + .6);
  }
  return done(c);
}

function name(text, colour) {
  const k = colours(), LIM = 120;
  const probe = document.createElement('canvas').getContext('2d');
  probe.font = font(12, 600);
  let s = text;
  if (probe.measureText(s).width > LIM) { const a = [...s]; while (a.length && probe.measureText(a.join('') + '…').width > LIM) a.pop(); s = a.join('').trimEnd() + '…'; }
  const w = probe.measureText(s).width + 10;
  const [c, x] = canvas(w, 18);
  x.font = font(12, 600);
  x.strokeStyle = k.halo; x.lineWidth = 3.5; x.strokeText(s, w / 2, 9.5);
  x.fillStyle = colour || k.text; x.fillText(s, w / 2, 9.5);
  return done(c);
}

/** A bubble of markers; its ring says whether anything inside was heard within a day. */
function cluster(n, live) {
  const k = colours(), d = n < 10 ? 30 : n < 50 ? 36 : 42, S = d + 8, m = S / 2;
  const [c, x] = canvas(S, S);
  const p = new Path2D();
  if (k.dos) p.rect(m - d / 2 + 1, m - d / 2 + 4, d - 2, d - 8); else p.arc(m, m, d / 2 - 2, 0, 7);
  outlined(x, p, k.chip, live ? k.recent : k.stale, 2.5, k.dos ? k.bg : 'rgba(255,255,255,.8)');
  x.fillStyle = k.chipText; x.font = font(13, 700); x.fillText(n > 999 ? '999+' : n, m, m + .8);
  return done(c);
}

function tagLabel(text, tone) {
  const k = colours();
  const probe = document.createElement('canvas').getContext('2d');
  probe.font = font(12, 700);
  const w = probe.measureText(text).width + 14, H = 22;
  const [c, x] = canvas(w + 4, H + 2);
  const p = new Path2D();
  if (k.dos) p.rect(2, 2, w, H - 2); else p.roundRect(2, 2, w, H - 2, 6);
  outlined(x, p, k.chip, k[tone] || k.stale, 1.2, k.chipLine);
  x.fillStyle = k.chipText; x.font = font(12, 700); x.fillText(text, w / 2 + 2, 12.6);
  return done(c);
}

function dot(tone) {
  const k = colours(), [c, x] = canvas(18, 18);
  const p = new Path2D();
  if (k.dos) p.rect(5, 5, 8, 8); else p.arc(9, 9, 4.5, 0, 7);
  outlined(x, p, k[tone] || k.live, k.dos ? k.bg : '#fff', 1.2, 'rgba(0,0,0,.3)');
  return done(c);
}

export function drawImage(id) {
  const a = id.split('|');
  switch (a[0]) {
    case 'm': return marker(a[1], a[2], a[3]);
    case 'n': return name(a.slice(2).join('|'));
    case 'c': return cluster(+a[1], a[2] === 'live');
    case 'r': return name(a.slice(2).join('|'), colours().accent);     // distance ring label: plain text, not a chip
    case 't': return tagLabel(a[1], a[2]);
    case 'd': return dot(a[1]);
  }
  return { data: { width: 1, height: 1, data: new Uint8ClampedArray(4) }, pixelRatio: 1 };     // a picture the base map forgot
}

// ------------------------------------------------------------------ base maps

export const STYLES = [
  { id: 'auto', name: 'Automatic', hint: 'Follows the theme' }, { id: 'liberty', name: 'Standard' }, { id: 'bright', name: 'Bright' }, { id: 'positron', name: 'Light' },
  { id: 'dark', name: 'Dark' }, { id: 'fiord', name: 'Slate', hint: 'Muted blue' }, { id: 'plain', name: 'Plain', hint: 'No map, works offline' },
];

export function styleFor(choice) {
  const known = STYLES.some(s => s.id === choice) ? choice : 'auto';
  if (known !== 'auto') return known;
  const t = current();
  return t === 'light' ? 'liberty' : t === 'dark' ? 'dark' : t;
}
export const plainStyle = () => ({ version: 8, sources: {}, layers: [{ id: 'background', type: 'background', paint: { 'background-color': colours().bg } }] });

const cache = new Map();
export async function loadStyle(id) {
  if (id === 'plain') return plainStyle();
  const file = id.startsWith('dos') ? 'dark' : id;
  if (!cache.has(file)) {
    const r = await fetch('https://tiles.openfreemap.org/styles/' + file, { signal: AbortSignal.timeout(12000), credentials: 'omit' });
    if (!r.ok) throw new Error('style ' + r.status);
    cache.set(file, await r.json());
  }
  const s = structuredClone(cache.get(file));
  if (id === 'dark') return recolour(s, { land: '#171a1e', soft: '#1d2126', water: '#22303d', road: '#424a54', road2: '#2c3239', border: '#68727e', text: '#a9b3be' });
  return id.startsWith('dos') ? recolour(s, dosPalette()) : s;
}

function dosPalette() {
  const v = n => css('--' + n);
  return { land: v('map-bg'), water: v('dos-water'), road: v('dos-road'), road2: v('dos-road2'), border: v('dos-border'), text: v('dos-label'), soft: v('dos-land2') };
}

/** The dark map in other colours: flat land and water, thin roads, readable labels. */
function recolour(s, { land, soft, water, road, road2, border, text }) {
  // only colours and widths are ours, the filters and the data stay as they come.
  // Road shields go: without their picture the bare numbers look like repeater ids.
  s.layers = s.layers.filter(l => l.type !== 'raster' && l.type !== 'fill-extrusion' && !/shield/.test(l.id) && !/pattern/.test(JSON.stringify(Object.keys(l.paint || {}))));
  // street names at city zoom, if the base map has none of its own
  const named = s.layers.find(l => l.type === 'symbol' && l.layout && l.layout['text-font']);
  const vector = Object.keys(s.sources || {}).find(k => s.sources[k].type === 'vector');
  if (named && vector && !s.layers.some(l => l['source-layer'] === 'transportation_name' && !/shield/.test(l.id))) {
    s.layers.push({ id: 'meshdos-street-names', type: 'symbol', source: vector, 'source-layer': 'transportation_name', minzoom: 12,
      layout: { 'symbol-placement': 'line', 'text-field': ['coalesce', ['get', 'name:latin'], ['get', 'name']], 'text-font': named.layout['text-font'], 'text-size': 11 } });
  }
  for (const l of s.layers) {
    const src = l['source-layer'] || '', id = l.id, p = l.paint = { ...(l.paint || {}) };
    if (l.type === 'background') { l.paint = { 'background-color': land }; continue; }
    if (l.type === 'fill') {
      const w = src === 'water';
      l.paint = { 'fill-color': w ? water : soft, 'fill-opacity': w ? 1 : src === 'building' ? .5 : .35, 'fill-antialias': true };
    } else if (l.type === 'line') {
      const col = src === 'boundary' ? border : /water/.test(src) ? water : /motorway|trunk|primary|major/.test(id) ? road : road2;
      const keep = p['line-width'];
      l.paint = { 'line-color': col, 'line-width': src === 'boundary' ? 1 : keep === undefined ? 1 : keep };
      if (p['line-dasharray'] || src === 'boundary') l.paint['line-dasharray'] = [3, 2];
      if (/casing/.test(id)) l.layout = { ...(l.layout || {}), visibility: 'none' };
    } else if (l.type === 'symbol') {
      l.paint = { 'text-color': text, 'text-halo-color': land, 'text-halo-width': 2, 'icon-opacity': 0 };
    }
  }
  return s;
}
