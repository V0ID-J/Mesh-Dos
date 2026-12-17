// Choosing the place of your radio: a small map with a pin, two number fields and a search for cities.
// pickLocation(start) -> { lat, lon } or null. Nothing is sent from here; the caller asks and writes.
import { h, icon } from './dom.js';
import { S } from './store.js';
import { dialog } from './ui.js';
import { PLACES } from './places.js';
import { loadStyle, plainStyle, styleFor } from './mapart.js';

const BUFFALO = { lat: 42.8864, lon: -78.8784 };
const round5 = v => Math.round(v * 1e5) / 1e5;
const txt = v => String(+v.toFixed(5));
export const hasLoc = p => !!p && typeof p.lat === 'number' && typeof p.lon === 'number' && (p.lat !== 0 || p.lon !== 0);

// One number with an optional N/S/E/W letter. Returns { v } or { bad: 'why' }.
const NUM = /([NSEWnsew])?\s*([-+]?\d+(?:[.,]\d+)?)\s*°?\s*([NSEWnsew])?/g;
function tokens(text) {
  const out = [];
  const t = String(text).replace(/−/g, '-');
  for (const m of t.matchAll(NUM)) {
    let v = parseFloat(m[2].replace(',', '.'));
    const letter = (m[1] || m[3] || '').toUpperCase();
    if (letter && /[SW]/.test(letter) && v > 0) v = -v;
    out.push({ v, letter });
  }
  return out;
}
function oneCoord(text, axis) {
  const t = String(text).trim();
  if (!t) return { empty: true };
  const k = tokens(t);
  if (k.length !== 1 || /[^\d\s.,+\-−°NSEWnsew]/.test(t)) return { bad: axis === 'lat' ? 'Type the latitude as a number, for example 42.8864.' : 'Type the longitude as a number, for example -78.8784.' };
  const { v, letter } = k[0];
  if (axis === 'lat' && /[EW]/.test(letter)) return { bad: 'Latitude goes north (N) or south (S).' };
  if (axis === 'lon' && /[NS]/.test(letter)) return { bad: 'Longitude goes east (E) or west (W).' };
  const max = axis === 'lat' ? 90 : 180;
  if (!(v >= -max && v <= max)) return { bad: (axis === 'lat' ? 'Latitude' : 'Longitude') + ' must be between -' + max + ' and ' + max + '.' };
  return { v: round5(v) };
}
/** Two numbers pasted into one field, like "42.8864, -78.8784" or "42.8864 N 78.8784 W". */
function pair(text) {
  const k = tokens(text);
  if (k.length !== 2 || /[^\d\s.,;+\-−°NSEWnsew]/.test(text)) return null;
  if (/[EW]/.test(k[0].letter) || /[NS]/.test(k[1].letter)) k.reverse();
  return k;
}

export function lookup(q) {
  const n = q.trim().toLowerCase();
  if (n.length < 2) return [];
  const score = p => { const a = p[0].toLowerCase(), b = (p[0] + ' ' + p[1]).toLowerCase(); return a.startsWith(n) ? 0 : a.split(/[ .]+/).some(w => w.startsWith(n)) ? 1 : b.includes(n) ? 2 : 9; };
  return PLACES.map(p => [score(p), p]).filter(x => x[0] < 9).sort((a, b) => a[0] - b[0]).slice(0, 5).map(x => x[1]);
}

export async function pickLocation(start) {
  const cur = hasLoc(start) ? start : null;
  const last = S.ui && hasLoc(S.ui.lastLoc) ? S.ui.lastLoc : null;
  const from = cur || last;
  let map = null, marker = null, gl = null, pin = from ? { lat: round5(from.lat), lon: round5(from.lon) } : null, dead = false, token = 0;
  const lastDiffers = last && (!cur || Math.abs(last.lat - cur.lat) > 1e-6 || Math.abs(last.lon - cur.lon) > 1e-6);

  const result = await dialog({
    title: 'My location', cls: 'locpick', label: 'Choose the location of your radio',
    build: done => {
      const err = h('p.field-error', { role: 'alert', id: 'lp-err', data: { testid: 'loc-error' } });
      const mapEl = h('div.lp-map', { tabIndex: 0, role: 'application', aria: { label: 'Map. Arrow keys move the map, plus and minus zoom, Enter uses the middle of the map.' }, data: { testid: 'loc-map' } });
      const note = h('p.lp-offline', { hidden: true }, icon('info'), h('span', 'The map pictures cannot load without internet. You can still click, type numbers or search for a city.'));
      const lat = h('input.field', { inputMode: 'decimal', autocomplete: 'off', spellcheck: false, value: pin ? txt(pin.lat) : '', data: { testid: 'loc-lat', first: '' }, aria: { label: 'Latitude', describedby: 'lp-err' }, placeholder: '42.8864' });
      const lon = h('input.field', { inputMode: 'decimal', autocomplete: 'off', spellcheck: false, value: pin ? txt(pin.lon) : '', data: { testid: 'loc-lon' }, aria: { label: 'Longitude', describedby: 'lp-err' }, placeholder: '-78.8784' });
      const found = h('div.lp-found', { role: 'listbox', aria: { label: 'Cities' }, hidden: true });
      const search = h('input.search', { type: 'search', autocomplete: 'off', placeholder: 'Find a city', aria: { label: 'Find a city' }, data: { testid: 'loc-search' } });
      const fuzzy = h('button.btn', { type: 'button', data: { testid: 'loc-fuzzy' }, onclick: () => { if (pin) { setPin(Math.round(pin.lat * 100) / 100, Math.round(pin.lon * 100) / 100, true); say(''); } } }, 'Move it a bit');
      const ok = h('button.btn.primary', { type: 'button', data: { testid: 'loc-ok' }, onclick: () => confirmIt() }, 'Use this place');
      const readout = h('p.lp-read', { 'aria-live': 'polite' });
      const say = m => { err.textContent = m; };

      const sync = (skip) => {
        if (skip !== lat) lat.value = pin ? txt(pin.lat) : '';
        if (skip !== lon) lon.value = pin ? txt(pin.lon) : '';
        readout.textContent = pin ? 'Pin at ' + txt(pin.lat) + ', ' + txt(pin.lon) : 'No pin yet. Click the map, search for a city, or type the numbers.';
        fuzzy.disabled = !pin || (Math.round(pin.lat * 100) / 100 === pin.lat && Math.round(pin.lon * 100) / 100 === pin.lon);
      };
      function setPin(la, lo, fly, skip) {
        pin = { lat: round5(la), lon: round5(lo) };
        if (map) {
          if (!marker && gl) {
            marker = new gl.Marker({ element: h('div.lp-pin', { aria: { hidden: 'true' } }), draggable: true }).setLngLat([pin.lon, pin.lat]).addTo(map);
            marker.on('dragend', () => { const p = marker.getLngLat(); setPin(p.lat, p.lng, false); say(''); });
          }
          else if (marker) marker.setLngLat([pin.lon, pin.lat]);
          if (fly) map.easeTo({ center: [pin.lon, pin.lat], zoom: Math.max(map.getZoom(), fly === 'city' ? 11 : 12), duration: 350 });
        }
        sync(skip);
      }
      const middle = () => { if (!map) return; const c = map.getCenter(); if (!bad00(c.lat, c.lng)) { setPin(c.lat, c.lng, false); say(''); } };
      const bad00 = (a, b) => round5(a) === 0 && round5(b) === 0 && (say('0, 0 is not a place. It means no location. Choose another spot.'), true);

      // the two fields follow each other
      const typed = field => {
        const t = field.value;
        if (field === lat && t.trim()) {
          const p = pair(t);
          if (p) { const a = oneCoord(String(p[0].v), 'lat'), b = oneCoord(String(p[1].v), 'lon'); if (a.v === undefined || b.v === undefined) { say(a.bad || b.bad); return; } if (bad00(a.v, b.v)) return; say(''); setPin(a.v, b.v, true); return; }
        }
        const a = oneCoord(lat.value, 'lat'), b = oneCoord(lon.value, 'lon');
        if (a.bad || b.bad) { say(a.bad || b.bad); return; }
        if (a.empty || b.empty) { say(''); return; }
        if (bad00(a.v, b.v)) return;
        say(''); setPin(a.v, b.v, true, field);
      };
      lat.addEventListener('input', () => typed(lat));
      lon.addEventListener('input', () => typed(lon));
      for (const f of [lat, lon]) f.addEventListener('keydown', e => { if (e.key === 'Enter') { e.preventDefault(); confirmIt(); } });

      const pick = p => { setPin(p[2], p[3], 'city'); say(''); search.value = p[0]; found.hidden = true; mapEl.focus(); };
      search.addEventListener('input', () => {
        const r = lookup(search.value);
        found.replaceChildren(...r.map(p => h('button.lp-place', { type: 'button', role: 'option', data: { testid: 'loc-place' }, onclick: () => pick(p) }, h('strong', p[0]), h('small', p[1]))));
        if (search.value.trim().length > 1 && !r.length) found.replaceChildren(h('p.dim.lp-none', 'No city of that name in the list. Click the map or type the numbers.'));
        found.hidden = !found.firstChild;
      });
      search.addEventListener('keydown', e => {
        if (e.key === 'Enter') { e.preventDefault(); const r = lookup(search.value); if (r.length) pick(r[0]); }
        else if (e.key === 'ArrowDown' && !found.hidden) { e.preventDefault(); found.firstChild.focus && found.firstChild.focus(); }
        else if (e.key === 'Escape' && !found.hidden) { e.stopPropagation(); found.hidden = true; }
      });
      found.addEventListener('keydown', e => {
        const f = [...found.querySelectorAll('button')], i = f.indexOf(document.activeElement);
        if (e.key === 'ArrowDown' && f.length) { e.preventDefault(); f[Math.min(i + 1, f.length - 1)].focus(); }
        if (e.key === 'ArrowUp') { e.preventDefault(); if (i <= 0) search.focus(); else f[i - 1].focus(); }
      });

      let lastBtn = null;
      if (lastDiffers) lastBtn = h('button.btn', { type: 'button', data: { testid: 'loc-last' }, onclick: () => { setPin(last.lat, last.lon, true); say(''); } }, icon('pin'), 'Use last known');

      function confirmIt() {
        if (!pin) { say('Click the map to place the pin, or type the latitude and longitude.'); lat.focus(); return; }
        if (err.textContent) { return; }
        const a = oneCoord(lat.value, 'lat'), b = oneCoord(lon.value, 'lon');
        if (a.v === undefined || b.v === undefined) { say(a.bad || b.bad || 'Fill in both numbers, or click the map.'); (a.v === undefined ? lat : lon).focus(); return; }
        done({ lat: pin.lat, lon: pin.lon });
      }

      // zoom and middle buttons
      const zoom = (d) => { if (map) map.easeTo({ zoom: map.getZoom() + d, duration: 200 }); };
      const midBtn = h('button.btn', { type: 'button', data: { testid: 'loc-middle' }, onclick: () => { middle(); } }, icon('pin'), 'Use the middle of the map');
      const zoomBtns = h('div.lp-zoom', h('button.btn.small', { type: 'button', aria: { label: 'Zoom in' }, data: { testid: 'loc-zoom-in' }, onclick: () => zoom(1) }, '+'), h('button.btn.small', { type: 'button', aria: { label: 'Zoom out' }, data: { testid: 'loc-zoom-out' }, onclick: () => zoom(-1) }, '−'));
      mapEl.addEventListener('keydown', e => { if (e.key === 'Enter') { e.preventDefault(); middle(); } });
      const cross = h('div.lp-cross', { aria: { hidden: 'true' } }, h('i.a'), h('i.b'));
      const stage = h('div.lp-stage', mapEl, cross, zoomBtns, note);

      sync();
      // the map starts after the dialog is on screen, because it needs a size
      setTimeout(async () => {
        if (dead) return;
        try {
          gl = await import('../vendor/maplibre/maplibre-gl.mjs');
          if (location.protocol === 'file:') gl.setWorkerUrl(new URL('../vendor/maplibre/maplibre-gl-worker.mjs', import.meta.url).href);
          if (dead) return;
          map = new gl.Map({ container: mapEl, style: plainStyle(), center: pin ? [pin.lon, pin.lat] : [BUFFALO.lon, BUFFALO.lat], zoom: pin ? 13 : 5, attributionControl: false, dragRotate: false, pitchWithRotate: false, touchPitch: false, maxPitch: 0, minZoom: 1.5, maxZoom: 18, fadeDuration: 0, doubleClickZoom: false });
        } catch (e) {
          console.error(e);
          stage.classList.add('broken');
          note.hidden = false; note.querySelector('span').textContent = 'The map cannot be shown on this PC. Search for a city or type the numbers.';
          return;
        }
        map.touchZoomRotate.disableRotation();
        map.keyboard.disableRotation();
        map.addControl(new gl.AttributionControl({ compact: true, customAttribution: '<a href="https://maplibre.org/">MapLibre</a>' }), 'bottom-right');
        map.on('click', e => { setPin(e.lngLat.lat, e.lngLat.lng, false); say(''); });
        map.on('error', e => { const m = String((e.error && e.error.message) || ''); if (e.sourceId || /fetch|network|load/i.test(m)) note.hidden = false; });
        map.once('load', () => { if (pin) setPin(pin.lat, pin.lon, false); });
        const mine = ++token;
        try {
          const st = await loadStyle(styleFor((S.ui.map || {}).style));
          if (!dead && mine === token) map.setStyle(st, { diff: false });
        } catch (e) { if (!dead) note.hidden = false; }
      }, 30);

      return [h('div.dialog-body',
        h('div.lp-top', h('div.lp-searchbox', h('div.search-wrap', icon('search'), search), found), lastBtn),
        stage,
        h('p.lp-help.dim', 'Click the map or drag the pin. With the keyboard: arrow keys move the map, Enter uses the middle.'),
        h('div.lp-actions', midBtn, readout),
        h('div.lp-fields', h('label.labeled', 'Latitude', lat), h('label.labeled', 'Longitude', lon)),
        err,
        h('p.note', icon('info'), h('span', 'While sharing is on, anyone who hears your announcement can see this place. If you share a spot near home, choose a corner nearby instead, or use the button below to round it to about half a mile.')),
        h('div.lp-fuzz', fuzzy)),
      h('footer.dialog-foot', h('button.btn', { type: 'button', onclick: () => done(null), data: { testid: 'loc-cancel' } }, 'Cancel'), ok)];
    },
  });
  dead = true;
  token++;
  if (map) { try { map.remove(); } catch (e) { /* closed anyway */ } map = null; marker = null; }
  return result && hasLoc(result) ? result : null;
}
