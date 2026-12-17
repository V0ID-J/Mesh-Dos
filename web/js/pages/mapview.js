// The Map page: two views behind one switch. Map = who is where (map.js). Reach = how far each repeater was really heard (reach.js).
// Each view has its own MapLibre map and is started the first time it is opened.
import { h } from '../dom.js';
import { segmented } from '../ui.js';
import * as map from './map.js';
import * as reach from './reach.js';

const VIEWS = { map: { mod: map }, reach: { mod: reach } };
let bar, mode = 'map', shown = false;

export function init(el) {
  bar = h('div.map-bar');
  el.classList.add('with-bar');
  el.append(bar, h('div.map-stage', Object.entries(VIEWS).map(([id, v]) => (v.el = h('div.map-view.view-' + id, { hidden: true, data: { testid: 'view-' + id } })))));
}
const cur = () => VIEWS[mode].mod;

/** go('map', { view: 'map' | 'reach', key, fly, trace, place, coverage }). A contact or a place without a view means the map. */
export function show(p) {
  const want = VIEWS[p.view] ? p.view : p.key || p.place || p.coverage ? 'map' : mode;
  if (want !== mode && shown) cur().hide();
  mode = want; shown = true;
  bar.replaceChildren(segmented([{ id: 'map', name: 'Map', icon: 'map' }, { id: 'reach', name: 'Reach', icon: 'reach' }], mode, v => show({ view: v }), { label: 'Map view', testid: 'map-mode' }),
    h('span.map-bar-hint', mode === 'map' ? 'Who is where right now' : 'How far each repeater was heard, and how to get somewhere'));
  for (const id in VIEWS) VIEWS[id].el.hidden = id !== mode;
  const v = VIEWS[mode];
  if (!v.ready) { v.ready = true; v.mod.init(v.el); }
  v.mod.show(p);
}
export function hide() { shown = false; cur().hide(); }
export function resize() { if (cur().resize) cur().resize(); }
export function find() { if (cur().find) cur().find(); }
export function escape() { return cur().escape ? cur().escape() : false; }
export function themed() { for (const id in VIEWS) if (VIEWS[id].ready && VIEWS[id].mod.themed) VIEWS[id].mod.themed(); }