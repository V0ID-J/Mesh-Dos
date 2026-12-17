// Ctrl+K: one search for people, channels, places and actions.
import { h, icon } from './dom.js';
import { S, isReady, isOffline, saveUi } from './store.js';
import { dialog } from './ui.js';
import { avatar, openChat, showOnMap, canMessage } from './parts.js';
import { typeName, ago, plural } from './format.js';
import { PLACES } from './places.js';
import { THEMES } from './theme.js';
import { go, openConnectPanel } from './nav.js';

const norm = s => s.toLowerCase().normalize('NFD').replace(/[̀-ͯ]/g, '');

function actions() {
  const a = (name, ic, run, words = '') => ({ kind: 'Actions', name, icon: ic, run, words });
  return [
    a('Go to Chats', 'chat', () => go('chats'), 'messages'), a('Go to Map', 'map', () => go('map', { view: 'map' })), a('Reach map', 'reach', () => go('map', { view: 'reach' }), 'reach range radius repeater far distance coverage'), a('Go to Waves', 'waves', () => go('waves'), 'signal noise packets hex spectrum waterfall chirp lora'), a('Go to Contacts', 'people', () => go('contacts'), 'people'),
    a('Go to Radio', 'radio', () => go('radio'), 'battery signal frequency restart reboot power name rename beeper clock bluetooth disconnect announce'), a('Go to Settings', 'settings', () => go('settings'), 'options preferences theme dark light dos colors text size sounds help keyboard'),
    isOffline() ? a('Connect a radio', 'bluetooth', openConnectPanel, 'bluetooth demo') : a('Connection and disconnect', 'bluetooth', openConnectPanel),
    isReady() && a('Announce yourself nearby', 'announce', () => go('radio', { do: 'advert' }), 'advert'),
    isReady() && a('Rename my radio', 'edit', () => go('radio', { do: 'name' }), 'name'),
    a('Watch packets', 'list', () => go('radio', { tab: 'packets' }), 'monitor log'),
    a('MeshMapper coverage', 'signal', () => go('map', { coverage: true }), 'reach range'),
    a('Keyboard shortcuts', 'keyboard', () => go('settings', { section: 'keys' }), 'keys'),
    a('Help', 'help', () => go('settings', { section: 'help' })),
    ...THEMES.map(t => a('Theme: ' + t.name, 'palette', () => { S.ui.theme = t.id; saveUi(); }, 'look color dark light')),
  ].filter(Boolean);
}

function search(q) {
  const out = [], n = norm(q);
  const hit = s => norm(s).includes(n);
  const starts = s => norm(s).split(/\s+/).some(w => w.startsWith(n)) ? 0 : 1;
  const convs = S.convs.filter(c => c.isChannel || !S.byKey.has(c.key));
  const people = S.contacts.map(c => ({ kind: c.type === 'person' ? 'People' : 'Repeaters, rooms and sensors', name: c.name, c, sub: c.type === 'person' ? 'Heard ' + ago(c.lastSeen) : typeName[c.type] + ', heard ' + ago(c.lastSeen), t: c.lastSeen || 0, words: c.key,
    run: () => canMessage(c) ? openChat(c.key) : c.hasPos ? showOnMap(c.key) : go('contacts', { key: c.key }), does: canMessage(c) ? 'Open chat' : c.hasPos ? 'Show on map' : 'Open' }));
  const chans = convs.map(c => ({ kind: c.isChannel ? 'Channels' : 'People', name: c.title, c, sub: c.unread ? plural(c.unread, 'new message') : c.isChannel ? 'Channel' : 'Saved chat', t: c.lastActivity || 0, run: () => go('chats', { conv: c.id }), does: 'Open chat' }));
  if (!n) {
    const recent = S.convs.filter(c => c.last).sort((a, b) => (b.unread ? 1 : 0) - (a.unread ? 1 : 0) || b.lastActivity - a.lastActivity).slice(0, 5)
      .map(c => ({ kind: 'Recent', name: c.title, c: c.isChannel ? c : S.byKey.get(c.key) || { ...c, type: 'person', name: c.title }, sub: c.unread ? plural(c.unread, 'new message') : c.isChannel ? 'Channel' : 'Person', run: () => go('chats', { conv: c.id }), does: 'Open chat' }));
    return [...recent, ...actions().slice(0, 11)];
  }
  const pick = (list, max) => list.filter(x => hit(x.name) || (x.words && norm(x.words).split(' ').some(w => w.startsWith(n)))).sort((a, b) => starts(a.name) - starts(b.name) || (b.t || 0) - (a.t || 0)).slice(0, max);
  out.push(...pick(people.filter(p => p.kind === 'People').concat(chans.filter(c => c.kind === 'People')), 6), ...pick(chans.filter(c => c.kind === 'Channels'), 5), ...pick(actions(), 5), ...pick(people.filter(p => p.kind !== 'People'), 6));
  out.push(...pick(PLACES.filter(p => norm(p[0]).split(/[ .]+/).some(w => w.startsWith(n)) || norm(p[0]).startsWith(n)).map(p => ({ kind: 'Places', name: p[0], icon: 'pin', sub: p[1], run: () => go('map', { place: { name: p[0], lat: p[2], lon: p[3] } }), does: 'Show on map' })), 5));
  const order = ['People', 'Channels', 'Actions', 'Repeaters, rooms and sensors', 'Places'];
  return out.sort((a, b) => order.indexOf(a.kind) - order.indexOf(b.kind));
}

export function openPalette() {
  let items = [], at = 0;
  dialog({
    label: 'Search', cls: 'palette', build: done => {
      const input = h('input.palette-input', { type: 'text', spellcheck: false, placeholder: 'Search people, channels, places and actions', role: 'combobox', aria: { label: 'Search', expanded: 'true', controls: 'pal-list' }, data: { testid: 'palette-input', first: '' }, oninput: () => draw(true), onkeydown: key });
      const list = h('div.palette-list', { id: 'pal-list', role: 'listbox', data: { testid: 'palette-list' } });
      function pick(it) { done(it); }
      function key(e) {
        if (e.key === 'ArrowDown' || e.key === 'ArrowUp') { e.preventDefault(); if (items.length) at = (at + (e.key === 'ArrowDown' ? 1 : items.length - 1)) % items.length; mark(); }
        if (e.key === 'Enter' && items[at]) { e.preventDefault(); pick(items[at]); }
      }
      function mark() {
        list.querySelectorAll('[role=option]').forEach((o, i) => { o.setAttribute('aria-selected', String(i === at)); if (i === at) { o.scrollIntoView({ block: 'nearest' }); input.setAttribute('aria-activedescendant', o.id); } });
      }
      function draw(reset) {
        if (reset) at = 0;
        items = search(input.value.trim());
        const rows = [];
        let kind = '';
        items.forEach((it, i) => {
          if (it.kind !== kind) { kind = it.kind; rows.push(h('h3', { role: 'presentation' }, kind)); }
          rows.push(h('div.pal-row', { id: 'pal' + i, role: 'option', data: { testid: 'palette-item' }, onmousemove: () => { if (at !== i) { at = i; mark(); } }, onclick: () => pick(it) },
            it.c ? avatar(it.c, 's') : h('span.avatar.plain-ic.s', icon(it.icon)), h('span.grow', h('strong', it.name), it.sub && h('small', it.sub)), h('span.does', it.does || '')));
        });
        list.replaceChildren(...(rows.length ? rows : [h('p.quiet', 'Nothing found. Try a name, a city or a page.')]));
        mark();
      }
      draw();
      return [h('div.palette-head', icon('search'), input, h('kbd', 'Esc')), list, h('div.palette-foot', h('span', h('kbd', '↑'), h('kbd', '↓'), ' move'), h('span', h('kbd', 'Enter'), ' open'))];
    },
  }).then(it => { if (it && it.run) it.run(); });
}
