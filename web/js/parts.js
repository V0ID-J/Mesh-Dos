// Pieces that several pages share: avatars, batteries, signal bars, the contact panel and its actions.
import { h, icon, svg, iconBtn, redraw } from './dom.js';
import { S, contact, isReady, subscribe, changed } from './store.js';
import { call } from './bridge.js';
import { run, toast, confirm, copy, menu } from './ui.js';
import { ago, fullTime, hopsText, distance, coords, typeName, typeIcon, initials, hue, shortId, trip, signed, grade, gradeWord } from './format.js';
import { go } from './nav.js';

export function batteryIcon(p) {
  return svg('svg', { class: 'ic battery' + (p <= 20 ? ' low' : ''), viewBox: '0 0 24 20', 'aria-hidden': 'true' },
    svg('rect', { x: 2, y: 5.5, width: 17, height: 9, rx: 2 }), svg('path', { d: 'M21.5 8.5v3' }),
    svg('rect', { class: 'fill', x: 4, y: 7.5, width: Math.max(1, 13 * p / 100), height: 5, rx: .7 }));
}

/** Four bars; level 0..4 */
export function bars(level, label) {
  return h('span.bars', { role: 'img', aria: { label }, title: label }, [1, 2, 3, 4].map(i => h('i' + (i <= level ? '.on' : ''))));
}
export function rssiLevel(r) { return r >= -60 ? 4 : r >= -72 ? 3 : r >= -84 ? 2 : 1; }
export const rssiWord = r => ['', 'Weak signal', 'Fair signal', 'Good signal', 'Strong signal'][rssiLevel(r)];
export function snrBadge(v) {
  const g = grade(v);
  if (!g) return h('span.dim', 'No reading');
  return h('span.grade.' + g, h('i'), gradeWord[g], h('small', signed(v) + ' dB'));
}

export function avatar(c, size = 'm') {
  if (c.isChannel) return h('span.avatar.channel.' + size, icon('hash'));
  if (c.type && c.type !== 'person') return h('span.avatar.thing.t-' + c.type + '.' + size, icon(typeIcon[c.type]));
  const name = c.name || c.title || '?';
  return h('span.avatar.person.c' + hue(name) + '.' + size, { aria: { hidden: 'true' } }, initials(name));
}

export const heardClass = t => !t ? 'never' : Date.now() / 1000 - t < 86400 ? 'recent' : 'stale';
export const contactForConv = c => c && c.key ? contact(c.key) || { key: c.key, name: c.title, type: 'person', missing: true, route: null, hops: -1, conv: c.id } : null;

// ------------------------------------------------------------------ actions

export async function openChat(key) {
  const c = contact(key);
  if (c && c.conv && S.convById.has(c.conv)) { go('chats', { conv: c.conv }); return; }
  const r = await run('chat.open', { key });
  const id = r.data && (typeof r.data === 'string' ? r.data : r.data.conv || r.data.id);
  if (r.ok && id) go('chats', { conv: id });
}
export function showOnMap(key) { go('map', { key, fly: true }); }
export function canMessage(c) { return c && (c.type === 'person' || c.type === 'room' || c.type === 'unknown'); }

export async function startTrace(key) {
  const r = await call('trace.start', { key });
  if (r.ok) go('map', { key, trace: true });
  else toast(r.text || 'The trace could not be started.', { kind: 'error' });
}

async function resetPath(c) {
  if (!await confirm({
    title: 'Forget the route to ' + c.name + '?', text: 'Your radio forgets the saved route. The next message goes out to everyone nearby to find a new one.',
    note: 'Do this when messages stopped arriving, for example after someone moved.', ok: 'Forget route',
  })) return;
  run('contact.resetPath', { key: c.key }, 'Route forgotten. The next message finds a new one.');
}
async function removeContact(c) {
  if (!await confirm({
    title: 'Remove ' + c.name + '?', text: 'This takes the contact off your radio. Saved chats stay on this PC.',
    note: 'The contact can come back by itself when your radio hears it again.', ok: 'Remove', danger: true,
  })) return;
  run('contact.remove', { key: c.key }, 'Contact removed.');
}

export function contactMenu(anchor, c) {
  menu(anchor, [
    canMessage(c) && { label: 'Message', icon: 'chat', run: () => openChat(c.key) },
    { label: 'Show on map', icon: 'pin', disabled: !c.hasPos, hint: c.hasPos ? null : 'No location shared', run: () => showOnMap(c.key) },
    c.type === 'repeater' && { label: 'See its reach', icon: 'reach', testid: 'menu-reach', disabled: !c.hasPos, run: () => go('map', { view: 'reach', key: c.key }) },
    { label: 'Trace the route', icon: 'route', disabled: !!c.whyNoTrace || !isReady(), run: () => startTrace(c.key) },
    { label: 'Copy id', icon: 'copy', run: () => copy(c.keyFull || c.key, 'Id') },
    '-',
    { label: 'Forget the route', icon: 'refresh', testid: 'menu-reset-route', disabled: !isReady() || c.hops < 0, run: () => resetPath(c) },
    { label: 'Remove from radio', icon: 'trash', danger: true, testid: 'menu-remove', disabled: !isReady() || !c.onDevice, run: () => removeContact(c) },
  ].filter(Boolean), { label: 'More for ' + c.name, testid: 'contact-menu' });
}

// ------------------------------------------------------------------ routes

export function nodeName(n) {
  if (n.self) return 'Your radio';
  if (!n.name) return 'Unknown repeater' + (n.hash ? ' ' + n.hash.toUpperCase() : '');
  return n.name;
}
function nodeIcon(n) {
  if (n.self) return 'radio';
  const c = n.key && contact(n.key);
  return !n.name ? 'unknown' : c ? typeIcon[c.type] : 'repeater';
}

/** The stops of a route from top to bottom, with the measured links between them after a trace. */
export function routeList(nodes, { links, grades } = {}) {
  return h('ol.route' + (links ? '.measured' : ''), nodes.map((n, i) => h('li.' + (n.self ? 'self' : !n.name ? 'unknown' : n.guess ? 'guess' : 'sure'),
    h('span.stop', icon(nodeIcon(n))),
    h('span.stop-text',
      n.key && !n.self && contact(n.key) ? h('button.linkish', { data: { fid: 'stop' + i }, onclick: () => go('map', { key: n.key, fly: true }) }, nodeName(n)) : h('span', nodeName(n)),
      n.guess && n.name ? h('small', 'Probably. More than one contact fits this short id.') : !n.name && !n.self ? h('small', 'Not in your contacts, so its place is not known.') : null),
    links && links[i] ? leg(links[i], (grades && grades[i]) || links[i].grade || grade(worstOf(links[i]))) : null)));
}
const worstOf = l => l.out == null ? l.back : l.back == null ? l.out : Math.min(l.out, l.back);
function leg(l, g) {
  return h('span.leg', h('span.grade.' + (g || 'none'), h('i'), gradeWord[g] || 'No reading'),
    h('span.legnum', { title: 'Going out: how well the far stop heard the near one, in dB' }, 'out ', h('b', l.out == null ? '–' : signed(l.out))),
    h('span.legnum', { title: 'Coming back: how well the near stop heard the far one, in dB' }, 'back ', h('b', l.back == null ? '–' : signed(l.back))));
}

export function traceCard(t) {
  const c = contact(t.targetKey), name = c ? c.name : t.target || 'this contact';
  const busy = t.state === 'sending' || t.state === 'waiting';
  let worst = -1;
  if (t.state === 'done' && t.links) t.links.forEach((l, i) => { const v = worstOf(l); if (v != null && (worst < 0 || v < worstOf(t.links[worst]))) worst = i; });
  return h('section.trace-card.' + t.state, { data: { testid: 'trace-card', state: t.state } },
    h('header', busy ? h('span.spinner') : icon(t.state === 'done' ? 'check' : 'warn'),
      h('div', h('strong', busy ? 'Tracing the route…' : t.state === 'done' ? 'Trace finished' : t.state === 'noanswer' ? 'No answer came back' : 'The trace did not work'),
        h('small', t.state === 'done' ? 'There and back in ' + trip(t.tripMs) + '. Signal in dB, higher is better.' : busy ? (t.state === 'sending' ? 'Sending one small packet.' : 'Waiting for it to come back.') : t.state === 'noanswer' ? (t.text || '').replace(/^No answer came back\.\s*/, '') : t.text))),
    busy && t.timeoutMs ? h('div.progress', { vars: { ms: t.timeoutMs + 'ms', off: '-' + Math.max(0, Date.now() - t.startedMs) + 'ms' } }, h('i')) : null,
    t.state === 'done' && [
      routeList(t.nodes, t),
      worst >= 0 && t.links.length > 1 ? h('p.note', icon('info'), h('span', 'Weakest part: between ', h('b', nodeName(t.nodes[worst])), ' and ', h('b', nodeName(t.nodes[worst + 1])), '.')) : null,
      !t.reachesTarget ? h('p.note', icon('info'), h('span', 'The trace turns around at the last repeater, so the last step to ' + name + ' is not measured.')) : null],
    t.state === 'noanswer' ? h('p.note', icon('info'), h('span', 'Try again in a few seconds. If it keeps failing, choose Forget the route in the “…” menu and send a message to find a new one.')) : null);
}

// ------------------------------------------------------------------ the contact panel

/**
 * Facts and actions for one contact, the same everywhere.
 * opts: { where: 'map'|'contacts'|'chats', onclose }
 */
export function contactPanel(box, opts) {
  let key = null, fallback = null, sig = '';
  const close = () => opts.onclose && iconBtn('x', 'Close', opts.onclose, { data: { testid: 'panel-close', fid: 'close' } });
  function draw(force) {
    if (!key) return;
    const c = contact(key) || fallback;
    if (!c) {
      sig = '';
      box.replaceChildren(h('header.panel-head', h('div.panel-title', h('h2', 'Not in your contacts'), h('p', 'It may have been removed, or your radio is not connected.')), close() || ''));
      return;
    }
    const t = S.trace && S.trace.targetKey === key ? S.trace : null;
    const s = JSON.stringify([c, t, S.state.state, S.self && [S.self.lat, S.self.lon], S.fresh.has(key), S.settings.clock24, Math.floor(Date.now() / 30000)]);
    if (!force && s === sig) return;
    sig = s;
    const twin = c.type === 'repeater' && S.contacts.find(x => x.type === 'repeater' && x.key !== c.key && shortId(x.key) === shortId(c.key));
    const why = !isReady() ? 'Connect your radio to trace this route.' : c.whyNoTrace;
    const me = S.self && (S.self.lat || S.self.lon) ? S.self : null;
    const tracing = !!t && (t.state === 'sending' || t.state === 'waiting');
    redraw(box,
      h('header.panel-head', avatar(c, 'l'),
        h('div.panel-title', h('h2', { title: c.name }, c.name),
          h('p', typeName[c.type], S.fresh.has(c.key) && c.type === 'repeater' && h('span.tag.new', 'New'), c.favourite && h('span.fav', icon('star'), 'Favorite'))),
        close()),
      h('div.panel-actions',
        opts.where !== 'chats' && canMessage(c) && h('button.btn.primary', { data: { testid: 'act-message', fid: 'msg' }, onclick: () => openChat(c.key) }, icon('chat'), 'Message'),
        opts.where !== 'map' && h('button.btn', { disabled: !c.hasPos, title: c.hasPos ? null : 'This contact has not shared a location', data: { testid: 'act-map', fid: 'map' }, onclick: () => showOnMap(c.key) }, icon('pin'), 'Map'),
        !c.missing && h('button.btn', { disabled: !!why || tracing, data: { testid: 'act-trace', fid: 'trace' }, title: 'Sends one small packet along the route and back to measure every step', onclick: () => startTrace(c.key) }, icon('route'), 'Trace'),
        !c.missing && iconBtn('more', 'More', e => contactMenu(e.currentTarget, c), { data: { testid: 'act-more', fid: 'more' } })),
      why && !t && !c.missing ? h('p.note.why', { data: { testid: 'why-no-trace' } }, icon('info'), h('span', why)) : null,
      t ? traceCard(t) : null,
      c.missing ? h('p.note', icon('info'), h('span', 'This contact is not on the connected radio right now. Old messages are still here.')) :
      h('dl.facts',
        fact('Last heard', c.lastSeen ? h('span.heard.' + heardClass(c.lastSeen), h('i'), ago(c.lastSeen)) : 'Not heard yet', c.lastSeen ? fullTime(c.lastSeen) : null),
        fact('Reached', hopsText(c.hops)),
        fact('Distance', c.hasPos ? (me ? distance(me, c) : 'Your radio has no location set') : 'No location shared'),
        c.hasPos && fact('Location', h('button.linkish', { data: { fid: 'loc' }, title: 'Copy the location', onclick: () => copy(coords(c), 'Location') }, coords(c), icon('copy'))),
        c.type === 'repeater' && fact('Short id', h('code', shortId(c.key))),
        fact('Full id', h('button.linkish', { data: { testid: 'copy-id', fid: 'id' }, title: 'Copy the full id', onclick: () => copy(c.keyFull || c.key, 'Id') }, h('code', c.key.replace(/(.{4})/g, '$1 ').trim()), icon('copy'))),
        fact('Saved', c.onDevice ? 'On your radio' : 'Heard only, not saved on your radio')),
      twin ? h('p.note', icon('warn'), h('span', twin.name + ' uses the short id ' + shortId(c.key) + ' too, so routes through either one are a best guess.')) : null,
      c.route && c.route.length && !(t && t.state === 'done') ? h('section.panel-sec', h('h3', 'Saved route'), routeList(c.route)) : null);
  }
  subscribe(['contacts', 'trace', 'state', 'self', 'settings', 'clock'], () => { if (key && box.isConnected && box.getClientRects().length) draw(); });
  return {
    show(k, fb) { if (k !== key) { sig = ''; box.scrollTop = 0; } key = k; fallback = fb || null; draw(true); },
    clear() { key = null; box.replaceChildren(); },
    refresh() { draw(); },               // while its page is hidden the panel is not kept up to date
    get key() { return key; },
  };
}
export function fact(k, v, title) { return h('div', h('dt', k), h('dd', { title }, v)); }
setInterval(() => changed('clock'), 30000);
