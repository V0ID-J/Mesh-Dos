// Everyone the radio knows: people first, then the machines.
import { h, icon, iconBtn, keyed, arrowNav } from '../dom.js';
import { S, subscribe, contact, saveUi, isReady, isOffline } from '../store.js';
import { run, menu, empty, segmented } from '../ui.js';
import { ago, typeName, plural, shortId, km, hopsText } from '../format.js';
import { avatar, contactPanel, heardClass, openChat, canMessage, contactMenu } from '../parts.js';
import { openConnectPanel, go } from '../nav.js';

let root, els = {}, visible = false, query = '', selected = '', panel = null, picking = false, busy = false, keepFilter = null;
const U = () => S.ui.contacts;
const SORTS = { recent: 'Last heard', name: 'Name', near: 'Distance', hops: 'Fewest repeaters' };
const GROUPS = [['person', 'People'], ['room', 'Rooms'], ['repeater', 'Repeaters'], ['sensor', 'Sensors'], ['unknown', 'Others']];

export function init(el) {
  root = el;
  els.search = h('input.search', { type: 'search', placeholder: 'Search by name or id', aria: { label: 'Search contacts' }, spellcheck: false, data: { testid: 'contact-search' }, oninput: e => { query = e.target.value.trim().toLowerCase(); draw(); },
    onkeydown: e => { const f = els.list.querySelector('.person-row'); if (f && (e.key === 'ArrowDown' || e.key === 'Enter')) { e.preventDefault(); if (e.key === 'Enter') f.click(); else f.focus(); } } });
  els.tabs = h('div');
  els.sort = h('button.btn.small.quiet-btn', { data: { testid: 'contact-sort' }, title: 'Sort by', aria: { expanded: 'false' }, onclick: e => menu(e.currentTarget, Object.keys(SORTS).map(k => ({ label: SORTS[k], checked: U().sort === k, disabled: k === 'near' && !me(), hint: k === 'near' && !me() ? 'Your radio has no location' : null, run: () => { U().sort = k; saveUi(); draw(); } })), { testid: 'sort-menu', align: 'end' }) });
  els.refresh = iconBtn('refresh', 'Read the list from the radio again', refresh, { data: { testid: 'contacts-refresh' } });
  els.title = h('h1', 'Contacts'); els.sub = h('p.pane-sub');
  els.list = h('div.person-list', { role: 'list', data: { testid: 'contact-list' } });
  els.none = h('div');
  arrowNav(els.list, '.person-row');
  els.box = h('div.panel-scroll');
  els.panel = h('aside.side-panel', { hidden: true, aria: { label: 'Contact details' }, data: { testid: 'contact-panel' } }, els.box);
  els.blank = h('div.side-panel.blank', empty({ icon: 'person', title: 'Pick a contact', text: 'See when they were last heard, how far away they are, and send a message.' }));
  root.append(h('div.contacts-pane',
    h('header.pane-head', h('div', els.title, els.sub), els.refresh),
    h('div.pane-tools.across', h('div.search-wrap', icon('search'), els.search), els.tabs, els.sort),
    h('div.scroll', els.list, els.none)), els.blank, els.panel);
  panel = contactPanel(els.box, { where: 'contacts', onclose: close });
  subscribe(['contacts', 'self', 'state', 'clock', 'settings'], () => { if (visible) draw(); });
}

export function show(p) {
  visible = true;
  picking = !!p.pick;
  if (p.pick) { if (keepFilter === null) keepFilter = U().filter; U().filter = 'person'; close(); } else unpick();
  if (p.key) { selected = p.key; panel.show(p.key); } else panel.refresh();
  if (p.filter) U().filter = p.filter;
  drawTabs(); draw(); place();
  if (p.pick) els.search.focus();
  if (p.key) { const r = els.list.querySelector('[aria-current]'); if (r) r.scrollIntoView({ block: 'nearest' }); }
}
function unpick() { if (keepFilter !== null) { U().filter = keepFilter; keepFilter = null; } }
export function hide() { visible = false; picking = false; unpick(); }
export function find() { els.search.focus(); els.search.select(); }
export function escape() {
  if (selected) { const k = selected; close(); const r = els.list.querySelector('[data-key="' + k + '"]'); if (r) r.focus(); return true; }
  if (query) { els.search.value = ''; query = ''; draw(); return true; }
  return false;
}
export function resize() { if (visible) place(); }
function close() { selected = ''; panel.clear(); draw(); place(); }
function place() {
  root.classList.toggle('one', root.clientWidth < 720);
  root.classList.toggle('has-open', !!selected);
  els.panel.hidden = !selected;
  els.blank.hidden = !!selected || root.clientWidth < 720 || !S.contacts.length;
}
const me = () => S.self && (S.self.lat || S.self.lon) ? S.self : null;

async function refresh() {
  if (!isReady() || busy) return;
  busy = true; draw();
  const r = await run('contacts.refresh', {}, 'Contacts are up to date.');
  busy = false; void r; draw();
}

function drawTabs() {
  const n = t => S.contacts.filter(c => c.type === t).length;
  const tabs = [{ id: 'all', name: 'All' }, { id: 'person', name: 'People' }, { id: 'repeater', name: 'Repeaters' }, { id: 'room', name: 'Rooms' }, { id: 'sensor', name: 'Sensors' }];
  if (!tabs.some(t => t.id === U().filter)) U().filter = 'all';
  const k = U().filter + tabs.map(t => n(t.id)).join();
  if (els.tabs._k === k) return;
  els.tabs._k = k;
  els.tabs.replaceChildren(segmented(tabs, U().filter, v => { U().filter = v; saveUi(); draw(); }, { label: 'Show', testid: 'contact-filter' }));
}

function rank(a, b) {
  const s = U().sort, m = me();
  if (s === 'name') return a.name.localeCompare(b.name);
  if (s === 'near' && m) return (a.hasPos ? km(m, a) : 1e9) - (b.hasPos ? km(m, b) : 1e9) || a.name.localeCompare(b.name);
  if (s === 'hops') return (a.hops < 0 ? 99 : a.hops) - (b.hops < 0 ? 99 : b.hops) || a.name.localeCompare(b.name);
  return (b.lastSeen || 0) - (a.lastSeen || 0) || a.name.localeCompare(b.name);
}

function draw() {
  drawTabs();
  els.title.textContent = picking ? 'Who do you want to write to?' : 'Contacts';
  els.sub.textContent = S.contacts.length ? plural(S.contacts.length, 'contact') + (S.device && S.device.maxContacts ? ', room for ' + S.device.maxContacts + ' on your radio' : '') : '';
  els.sort.replaceChildren(icon('sort'), h('span', SORTS[U().sort] || SORTS.recent));
  els.refresh.disabled = !isReady() || busy;
  els.refresh.classList.toggle('busy', busy);
  const f = U().filter;
  const hits = S.contacts.filter(c => (f === 'all' || c.type === f) && (!query || c.name.toLowerCase().includes(query) || (c.keyFull || c.key).toLowerCase().startsWith(query.replace(/\s/g, ''))));
  const items = [];
  for (const [type, title] of GROUPS) {
    const g = hits.filter(c => c.type === type).sort(rank);
    if (!g.length) continue;
    if (f === 'all') items.push({ head: title, n: g.length });
    items.push(...g);
  }
  const m = me();
  keyed(els.list, items, i => i.head ? 'h' + i.head : i.key,
    i => i.head ? i.n : [i.name, i.type, ago(i.lastSeen), heardClass(i.lastSeen), i.hops, i.hasPos && i.lat, i.favourite, i.key === selected, picking, isReady(), S.fresh.has(i.key), i.conv, !!i.whyNoTrace, m && m.lat].join('|'),
    i => i.head ? h('h3.group', i.head, h('small', i.n)) : row(i, m));
  let none = '';
  if (!items.length) {
    if (!S.contacts.length) none = isOffline()
      ? empty({ icon: 'people', title: 'No contacts to show', text: 'Contacts live on your radio. Connect it to see them.', actions: h('button.btn.primary', { onclick: openConnectPanel }, 'Connect a radio'), testid: 'contacts-empty' })
      : empty({ icon: 'people', title: isReady() ? 'Nobody heard yet' : 'Reading contacts…', text: isReady() ? 'Contacts appear by themselves when other radios announce themselves. Announce yours on the Radio page, so others can see you too.' : 'This takes a few seconds.', actions: isReady() && h('button.btn', { data: { testid: 'empty-to-radio' }, onclick: () => go('radio') }, icon('radio'), 'Go to Radio'), testid: 'contacts-empty' });
    else none = empty({ title: 'Nothing found', text: query ? 'No contact matches “' + query + '”.' : 'There are no contacts of this kind.', actions: h('button.btn', { onclick: () => { query = ''; els.search.value = ''; U().filter = 'all'; draw(); } }, 'Show all contacts'), testid: 'contacts-none' });
  }
  const k = none && none.textContent;
  if (els.none._k !== k) { els.none._k = k; els.none.replaceChildren(none); }
  els.blank.hidden = !!selected || root.clientWidth < 720 || !S.contacts.length;
}

function row(c, m) {
  const act = () => { if (picking && canMessage(c)) { openChat(c.key); return; } selected = c.key; panel.show(c.key); draw(); place(); };
  return h('div.person-line', { role: 'listitem' },
    h('button.person-row', { data: { key: c.key, testid: 'contact', fid: c.key }, aria: { current: c.key === selected ? 'true' : null }, onclick: act, ondblclick: () => { if (canMessage(c)) openChat(c.key); } },
      avatar(c),
      h('span.grow', h('strong', h('span.nm', c.name), c.favourite && icon('star', 'fav'), S.fresh.has(c.key) && c.type === 'repeater' && h('span.tag.new', 'New')),
        h('small', [c.type === 'person' ? '' : typeName[c.type] + (c.type === 'repeater' ? ' ' + shortId(c.key) : ''), c.hops >= 0 ? hopsText(c.hops) : 'Route not known', c.hasPos && m ? dist(km(m, c)) : ''].filter(Boolean).join(' · '))),
      h('span.heard.' + heardClass(c.lastSeen), h('i'), c.lastSeen ? ago(c.lastSeen) : 'not heard')),
    h('div.row-tools', canMessage(c) && iconBtn('chat', 'Message ' + c.name, () => openChat(c.key)), iconBtn('more', 'More for ' + c.name, e => contactMenu(e.currentTarget, contact(c.key) || c))));
}
const dist = k => { const mi = k * .621371; return (mi < 10 ? mi.toFixed(1) : Math.round(mi).toLocaleString('en-US')) + ' mi'; };
