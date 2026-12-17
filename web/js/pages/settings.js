// Settings, short help and credits.
import { h, icon, redraw, radioNav } from '../dom.js';
import { S, subscribe, saveUi, setSetting, isReady } from '../store.js';
import { run, toggle, segmented, confirm, toast, sound } from '../ui.js';
import { THEMES, isDos } from '../theme.js';
import { forgetRepeats } from '../repeats.js';
import { recognized, regionPlace } from '../regions.js';

const SECTIONS = [['look', 'Look', 'palette'], ['alerts', 'Sounds and notices', 'bell'], ['chats', 'Chats and data', 'chat'], ['regions', 'Regions', 'globe'], ['keys', 'Keyboard', 'keyboard'], ['help', 'Help', 'help'], ['about', 'About', 'info']];
let root, els = {}, visible = false, draft = null, edited = false, saving = false;

export function init(el) {
  root = el;
  els.body = h('div.settings-body');
  els.scroll = h('div.scroll', { onscroll: spy }, els.body);
  els.toc = h('nav.toc', { aria: { label: 'Sections' } }, SECTIONS.map(([id, name, ic]) => h('button', { data: { to: id, testid: 'settings-' + id }, onclick: () => jump(id) }, icon(ic), name)));
  root.append(h('header.pane-head.wide', h('h1', 'Settings')), h('div.settings-split', els.toc, els.scroll));
  subscribe(['ui', 'settings'], () => { if (visible) draw(); });
  subscribe(['regions', 'state'], () => { if (visible) drawRegion(); });
}
export function show(p) { visible = true; draw(); if (p.section) jump(p.section); else spy(); }
export function hide() { visible = false; }
function jump(id) {
  const s = els.body.querySelector('#set-' + id);
  if (!s) return;
  els.scroll.scrollTop = s.offsetTop - els.body.offsetTop;
  mark(id);
}
function mark(id) { for (const b of els.toc.children) if (b.dataset.to === id) b.setAttribute('aria-current', 'true'); else b.removeAttribute('aria-current'); }
function spy() {
  let at = SECTIONS[0][0];
  const top = els.scroll.scrollTop + 60;
  for (const [id] of SECTIONS) { const s = els.body.querySelector('#set-' + id); if (s && s.offsetTop - els.body.offsetTop <= top) at = id; }
  if (els.scroll.scrollTop > 0 && els.scroll.scrollTop + els.scroll.clientHeight >= els.scroll.scrollHeight - 4) return;
  mark(at);
}

const sec = (id, title, ...kids) => h('section.set-sec', { id: 'set-' + id }, h('h2', title), h('div.set-card', kids));
const line = (title, hint, control) => h('div.set-row', h('span.row-text', h('span', title), hint && h('small', hint)), control);
const set = (k, v) => { S.ui[k] = v; saveUi(); };
async function opt(k, v) { const r = await setSetting(k, v); if (!r.ok) toast(r.text || 'This setting could not be saved.', { kind: 'error' }); }

function preview(id) {
  return h('span.theme-pic.tp-' + id, { aria: { hidden: 'true' } }, h('i.a'), h('i.b'), h('i.c'), h('i.d'));
}

function draw() {
  const u = S.ui, s = S.settings;
  redraw(els.body,
    sec('look', 'Look',
      radioNav(h('div.theme-grid', { role: 'radiogroup', aria: { label: 'Theme' } }, THEMES.map(t => h('button.theme-card', { role: 'radio', aria: { checked: String(u.theme === t.id) }, data: { themeId: t.id, testid: 'theme-' + t.id, fid: 'th' + t.id }, onclick: () => set('theme', t.id) }, preview(t.id), h('span', t.name))))),
      line('Text size', null, segmented([{ id: .9, name: 'Small' }, { id: 1, name: 'Normal' }, { id: 1.12, name: 'Large' }, { id: 1.25, name: 'Larger' }], u.textSize, v => set('textSize', v), { label: 'Text size', testid: 'text-size' })),
      toggle('Compact lists', u.compact, v => set('compact', v), { hint: 'Fit more on the screen', testid: 'set-compact' }),
      isDos() ? toggle('Scan lines', u.scanlines, v => set('scanlines', v), { hint: 'Like an old tube monitor', testid: 'set-scanlines' }) : null,
      line('Clock', null, segmented([{ id: false, name: '4:30 PM' }, { id: true, name: '16:30' }], s.clock24, v => opt('clock24', v), { label: 'Clock', testid: 'set-clock' }))),
    sec('alerts', 'Sounds and notices',
      toggle('Sounds', s.sound, v => { opt('sound', v); if (v) sound('sent'); }, { testid: 'set-sound' }),
      toggle('Sound for new messages', s.messageBeep, v => opt('messageBeep', v), { disabled: !s.sound, testid: 'set-beep' }),
      toggle('Flash in the taskbar', s.notify, v => opt('notify', v), { hint: 'When a message arrives and you are in another program', testid: 'set-flash' }),
      line('Show a notice for', 'A small box inside this window', segmented([{ id: 'all', name: 'All' }, { id: 'people', name: 'People' }, { id: 'off', name: 'Nothing' }], u.notify, v => set('notify', v), { label: 'Show a notice for', testid: 'set-notify' }))),
    sec('chats', 'Chats and data',
      toggle('Save chats on this PC', s.saveHistory, v => opt('saveHistory', v), { hint: 'When off, messages are gone after you close the app', testid: 'set-history' }),
      toggle('Set the radio clock when connecting', s.autoClock, v => opt('autoClock', v), { hint: 'Only when the clock of the radio is behind', testid: 'set-autoclock' }),
      line('Data folder', 'Chats and settings are in one folder next to the app. Copy it to keep a backup.', h('button.btn', { data: { testid: 'data-open', fid: 'data' }, onclick: () => run('data.open', {}) }, icon('folder'), 'Open')),
      line('Delete all chats', 'Only on this PC. Contacts on your radio stay.', h('button.btn.danger-text', { data: { testid: 'clear-all', fid: 'clear' }, onclick: clearAll }, icon('trash'), 'Delete…'))),
    sec('regions', 'Regions', els.region = h('div', { data: { testid: 'settings-regions-box' } }), els.known = h('div.region-box', { data: { testid: 'regions-known' } })),
    sec('keys', 'Keyboard',
      h('dl.keys', [['Ctrl K', 'Search people, channels, places and actions'], ['Ctrl 1 – 5', 'Chats, Map, Contacts, Radio, Settings'], ['Ctrl 6', 'Waves'], ['Ctrl F', 'Search on this page'], ['Enter', 'Send the message'], ['Shift Enter', 'New line in a message'], ['↑ ↓', 'Move in a list'], ['Esc', 'Close a panel or go back'], ['Arrows, + and −', 'Move and zoom the map, after clicking it'], ['F1', 'This list']]
        .map(([k, t]) => h('div', h('dt', k.split(' ').map(x => /^(–|and)$/.test(x) ? ' ' + x + ' ' : h('kbd', x.replace(',', '')))), h('dd', t))))),
    sec('help', 'Help',
      q('What is a mesh?', 'Your radio sends short messages over the air, without the internet or a phone network. Repeaters on hills and roofs pass them along.'),
      q('What is the difference between a channel and a person?', 'A channel is like a group chat: everyone who has it can read along. A message to a person is only for that person, and their radio confirms that it arrived.'),
      q('My message says “No answer”. What now?', 'The other radio did not confirm in time. It may be off or out of reach. Choose Try again under the message. If it keeps happening, open the contact, choose … and then Forget the route.'),
      q('Nobody appears in my contacts.', 'Open the Radio page. If there is a warning at the top, use the USA/Canada settings. Then announce yourself, and go outside or near a window.'),
      q('What does Trace do?', 'It sends one small packet along the route to a contact and back, and shows how strong the signal was at every step.'),
      q('The connection does not work.', 'Close the MeshCore app on your phone first. The radio talks to one device at a time. If Windows asks for a PIN, the radio shows it on its screen.')),
    sec('about', 'About',
      h('p.about', h('strong', 'MESHDOS ' + (S.version || '')), h('span', 'A friendly Windows app for MeshCore radios.')),
      h('p.about', h('strong', 'Private by design'), h('span', 'No account and no tracking. Only map pictures come from the internet, from tiles.openfreemap.org. Messages go over your radio only.')),
      h('div.credits', h('h3', 'Made with'), credit('MeshCore', 'The radio software', 'https://meshcore.co.uk'), credit('MapLibre GL JS', 'Draws the map', 'https://maplibre.org'), credit('OpenFreeMap and OpenMapTiles', 'Map pictures', 'https://openfreemap.org'), credit('OpenStreetMap contributors', 'Map data', 'https://www.openstreetmap.org/copyright'))));
  drawRegion(); drawKnown();
}
const q = (a, b) => h('details.qa', { data: { fid: a } }, h('summary', a), h('p', b));
const credit = (n, what, url) => h('div', h('strong', n), h('span', what), h('a', { href: url, title: 'Copy the web address' }, url.replace('https://', '').replace('www.', ''), icon('copy')));

async function clearAll() {
  if (!await confirm({ title: 'Delete all chats?', text: 'Every saved message on this PC is deleted. This cannot be undone.', note: 'If you want a backup, open the data folder first and copy it.', ok: 'Delete all chats', danger: true })) return;
  const r = await run('chat.clear', { all: true }, 'All chats are deleted.');
  if (r.ok) { S.msgs.clear(); S.ui.drafts = {}; forgetRepeats(); }
}

// ------------------------------------------------------------------ regions

const RULE = /^[a-z0-9-]{1,29}$/;
const SUGGEST = [['wny', 'Western New York'], ['us-ny', 'New York State'], ['onny', 'Ontario and New York']];
function regionWhy(v) {
  if (!v) return '';
  if (v.includes('#')) return 'Leave out the # sign. Type only the name, for example wny.';
  if (v.length > 29) return 'That is too long. Use 29 characters or fewer.';
  if (!RULE.test(v)) return 'Use only the letters a to z, numbers and hyphens. No spaces.';
  return '';
}
function drawRegion() {
  if (!els.region || !els.region.isConnected) return;
  const rg = S.regions, ready = isReady(), cur = rg.default || null;
  if (draft === null || !edited) draft = cur || '';
  const old = ready && (rg.supported === false || (rg.known && rg.defaultSupported === false));
  const why = regionWhy(draft);
  const input = h('input.field', { value: draft, spellcheck: false, autocomplete: 'off', maxLength: 40, placeholder: 'Everywhere', disabled: !ready || old, data: { testid: 'region-input', fid: 'region-input' }, aria: { label: 'Region name', describedby: 'rg-err' },
    oninput: e => { edited = true; draft = e.target.value.trim().toLowerCase(); if (e.target.value !== e.target.value.toLowerCase()) e.target.value = e.target.value.toLowerCase(); err.textContent = regionWhy(draft); },
    onkeydown: e => { if (e.key === 'Enter') { e.preventDefault(); saveRegion(); } } });
  const err = h('p.field-error', { id: 'rg-err', role: 'alert', data: { testid: 'region-error' } }, why);
  const fill = v => { edited = true; draft = v; input.value = v; err.textContent = ''; input.focus(); };
  const names = [...SUGGEST.map(x => x[0]), ...((S.ui.regionsRecent || []).filter(n => !SUGGEST.some(x => x[0] === n)).slice(0, 3))];
  els.region.replaceChildren(
    h('div.set-row', h('span.row-text', h('span', 'My default region'), h('small', 'The region of your radio right now')), h('strong', { data: { testid: 'region-default' } }, cur || (ready && !rg.known && !old ? 'Not read yet' : 'Everywhere'))),
    h('div.region-box',
      h('p.dim', 'Your radio uses this region for channels without their own region, for announcements to everyone, and for private messages and receipts when it knows no route yet. Only repeaters that carry the region pass those on, so people outside it may not hear back from you. It does not filter what you hear.'),
      old ? h('p.note.warn', icon('warn'), h('span', 'The software of your radio is too old for this. Version 1.15 or newer is needed.'))
        : [!ready && h('p.note', icon('info'), h('span', 'Connect your radio first. The region is saved on the radio.')),
          h('div.region-row', input, h('button.btn', { type: 'button', disabled: !ready, data: { testid: 'region-none', fid: 'region-none' }, onclick: () => fill('') }, 'Everywhere'),
            h('button.btn.primary', { type: 'button', disabled: !ready || saving, data: { testid: 'region-save', fid: 'region-save' }, onclick: saveRegion }, saving ? h('span.spinner') : null, 'Save to radio')),
          err,
          h('div.region-picks', { role: 'group', aria: { label: 'Suggestions' } }, names.map(n => h('button.btn.small', { type: 'button', disabled: !ready, data: { region: n, testid: 'region-pick', fid: 'rp-' + n }, onclick: () => fill(n) }, n))),
          h('p.dim', { 'aria-hidden': 'true' }, 'Letters a to z, numbers and hyphens, up to 29. Leave empty for everywhere.')]));
}
/** Names the app can recognize in what the radio hears. A packet carries only a code, so a name has to be known to be found. */
function drawKnown() {
  if (!els.known || !els.known.isConnected) return;
  const own = S.ui.regionsKnown || [];
  const err = h('p.field-error', { role: 'alert', data: { testid: 'known-error' } });
  const input = h('input.field', { spellcheck: false, autocomplete: 'off', maxLength: 40, placeholder: 'another region', aria: { label: 'Region to recognize' }, data: { testid: 'known-input', fid: 'known-input' }, onkeydown: e => { if (e.key === 'Enter') { e.preventDefault(); add(); } } });
  const save = list => { S.ui.regionsKnown = list; saveUi(); drawKnown(); };
  function add() {
    const v = input.value.trim().toLowerCase(), why = !v ? 'Type a region name.' : regionWhy(v) || (recognized().includes(v) ? 'This one is in the list.' : '');
    if (why) { err.textContent = why; return; }
    save([...own, v]); const f = els.known.querySelector('input'); if (f) f.focus();
  }
  els.known.replaceChildren(h('h3', 'Regions to recognize'),
    h('p.dim', 'A packet does not carry the name of its region, only a code made from it. MESHDOS can tag a message only when the name is in this list. New names count from the next message on.'),
    h('div.known-list', recognized().map(n => own.includes(n) ? h('button.chip', { title: 'Remove ' + n, aria: { label: 'Remove ' + n }, data: { testid: 'known-remove', region: n }, onclick: () => save(own.filter(x => x !== n)) }, n, icon('x')) : h('span.chip', { title: regionPlace(n) || 'You use this region' }, n))),
    h('div.region-row', input, h('button.btn', { data: { testid: 'known-add', fid: 'known-add' }, onclick: add }, 'Add')), err);
}
async function saveRegion() {
  if (saving || !isReady()) return;
  const v = (draft || '').trim().toLowerCase(), why = regionWhy(v);
  if (why) { const e = els.region.querySelector('[data-testid="region-error"]'); if (e) e.textContent = why; return; }
  const cur = S.regions.default || null;
  if (S.regions.known && (v || null) === cur) { toast('Your radio already uses this region.'); return; }
  if (!await confirm({
    title: 'Save the default region on your radio?', rows: [['Default region', cur || 'Everywhere', v || 'Everywhere']],
    note: v ? 'Announcements, channels without their own region, and private messages and receipts without a known route are then passed on only by repeaters that carry "' + v + '".' : 'Your messages go out everywhere again, passed on by every repeater.', ok: 'Save to radio' })) return;
  saving = true; drawRegion();
  const r = await run('region.default', { name: v || null }, v ? 'Default region saved: ' + v + '.' : 'Default region cleared. Your messages go everywhere.');
  saving = false;
  if (r.ok) {
    draft = null; edited = false;
    if (v) { S.ui.regionsRecent = [v, ...(S.ui.regionsRecent || []).filter(x => x !== v)].slice(0, 8); saveUi(); }
  }
  drawRegion();
}
