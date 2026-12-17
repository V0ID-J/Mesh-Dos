// Start-up, the frame around the pages, keyboard shortcuts.
import { initBridge, call } from './bridge.js';
import { S, boot, subscribe, unreadTotal, isOffline, isReady, onEvent, saveUi } from './store.js';
import { h, icon, iconBtn } from './dom.js';
import { applyTheme, onSystemChange } from './theme.js';
import { toast, sound, closeTop, topLayer } from './ui.js';
import { openConnect } from './connect.js';
import { openPalette } from './palette.js';
import { batteryIcon } from './parts.js';
import { setNavigator } from './nav.js';
import { previewText, mentionsMe as mentions } from './msgkit.js';
import './repeats.js';
import * as start from './pages/start.js';
import * as chats from './pages/chats.js';
import * as map from './pages/mapview.js';
import * as contacts from './pages/contacts.js';
import * as radio from './pages/radio.js';
import * as waves from './pages/waves.js';
import * as settings from './pages/settings.js';

const PAGES = [
  { id: 'chats', name: 'Chats', icon: 'chat', mod: chats },
  { id: 'map', name: 'Map', icon: 'map', mod: map },
  { id: 'contacts', name: 'Contacts', icon: 'people', mod: contacts },
  { id: 'radio', name: 'Radio', icon: 'radio', mod: radio },
  { id: 'waves', name: 'Waves', icon: 'waves', mod: waves, key: 6 },       // Settings keeps Ctrl+5
  { id: 'settings', name: 'Settings', icon: 'settings', mod: settings, key: 5 },
];
PAGES.forEach((p, i) => { p.key = p.key || i + 1; });
let page = null, started = false;
const els = {};

// ------------------------------------------------------------------ frame

function build() {
  const navItem = p => h('button.nav-item', {
    data: { page: p.id, testid: 'nav-' + p.id }, title: p.name + ' (Ctrl+' + p.key + ')', onclick: () => go(p.id),
  }, icon(p.icon), h('span.nav-word', p.name), p.id === 'chats' && h('span.badge', { hidden: true, data: { testid: 'unread-total' } }));

  els.chip = h('button.chip-conn', { data: { testid: 'conn-chip' }, onclick: () => openConnect(els.chip) });
  els.demo = h('div.demo-tag', { hidden: true, data: { testid: 'demo-label' }, title: 'This is a pretend radio. Nothing is sent over the air.' }, 'DEMO');
  els.shell = h('div.shell', { data: { testid: 'shell' } },
    h('aside.nav', { aria: { label: 'Main' } },
      h('div.nav-top', els.chip, els.demo,
        h('button.nav-search', { data: { testid: 'open-search' }, title: 'Search everything (Ctrl+K)', aria: { label: 'Search everything' }, onclick: () => openPalette() },
          icon('search'), h('span.nav-word', 'Search'), h('kbd', 'Ctrl K'))),
      els.nav = h('nav.nav-items', { aria: { label: 'Pages' } }, PAGES.map(navItem)),
      h('div.nav-foot', els.shrink = iconBtn('sidebar', 'Shrink the menu', toggleNav, { data: { testid: 'nav-shrink' } }))),
    els.main = h('main.main', { id: 'main', tabIndex: -1 }, els.banner = h('div.banner-slot'),
      h('div.pages', PAGES.map(p => (p.el = h('section.page.page-' + p.id, { hidden: true, aria: { label: p.name }, data: { testid: 'page-' + p.id } }))))));
  els.start = h('div.start', { data: { testid: 'start' } });
  document.getElementById('app').append(els.start, els.shell);
  start.init(els.start, { enter });
}

function navMode() { return S.ui.nav === 'auto' ? (innerWidth < 980 ? 'icons' : 'wide') : S.ui.nav; }
function toggleNav() { S.ui.nav = navMode() === 'wide' ? 'icons' : 'wide'; saveUi(); layout(); }
function layout() {
  const m = navMode();
  els.shell.dataset.nav = m;
  const label = m === 'wide' ? 'Shrink the menu' : 'Show the menu words';
  els.shrink.title = label; els.shrink.setAttribute('aria-label', label);
  if (page && page.mod.resize) page.mod.resize();
}

function drawChip() {
  const st = S.state, b = S.battery;
  const full = st.state === 'Ready' && b && b.percent != null;
  let title, sub;
  if (st.state === 'Ready') { title = (S.self && S.self.name) || st.linkName || 'Radio'; sub = 'Connected'; }
  else if (st.state === 'Syncing') { title = (S.self && S.self.name) || st.linkName || 'Radio'; sub = 'Getting messages…'; }
  else if (st.state === 'Connecting') { title = 'Connecting…'; sub = st.linkName || 'Please wait'; }
  else { title = 'Not connected'; sub = 'Click to connect'; }
  els.chip.className = 'chip-conn ' + st.state.toLowerCase();
  els.chip.replaceChildren(h('span.dot'), h('span.chip-text', h('strong', title), h('small', sub)));
  if (full) els.chip.append(h('span.chip-bat', batteryIcon(b.percent), h('small', b.percent + '%')));
  const say = title + ', ' + sub + (full ? ', battery ' + b.percent + ' percent' : '') + (st.demo ? ', demo' : '');
  els.chip.setAttribute('aria-label', say); els.chip.title = say;
  // pretend people and chats stay on screen after the demo ends, so the label stays too
  const demo = st.demo || S.dataDemo;
  els.demo.hidden = !demo;
  els.demo.title = st.demo ? 'This is a pretend radio. Nothing is sent over the air.' : 'These pretend people and chats are left over from the demo.';
}

function drawBadge() {
  const n = unreadTotal(), el = els.nav.querySelector('.badge');
  el.hidden = !n; el.textContent = n > 99 ? '99+' : n;
  el.setAttribute('aria-label', n + ' unread');
  document.title = (n ? '(' + n + ') ' : '') + 'MESHDOS' + (S.state.demo || S.dataDemo ? ' (demo)' : '');
}

let bannerKey = '';
function drawBanner() {
  let kind = '', text = '', btn = null;
  if (isOffline()) {
    kind = 'warn'; text = (lostText || 'No radio is connected. You can read saved chats, but not send.') + (S.state.historyProblem ? ' ' + S.state.historyProblem : '');
    btn = h('button.btn.small.primary', { data: { testid: 'banner-connect' }, onclick: () => openConnect(els.chip) }, 'Connect');
  } else if (S.state.state === 'Connecting') { kind = 'busy'; text = S.state.status || 'Connecting…'; }
  else if (S.state.historyProblem) { kind = 'warn'; text = S.state.historyProblem; }
  const k = kind + text;
  if (k === bannerKey) return;
  bannerKey = k;
  els.banner.replaceChildren(kind ? h('div.banner.' + kind, { role: 'status', data: { testid: 'banner' } },
    kind === 'busy' ? h('span.spinner') : icon('warn'), h('span', text), btn) : '');
}

// ------------------------------------------------------------------ moving between pages

export function go(id, params) {
  if (!started) begin();
  const p = PAGES.find(x => x.id === id);
  if (!p) return;
  if (page !== p) {
    if (page) { page.el.hidden = true; if (page.mod.hide) page.mod.hide(); }
    page = p;
    p.el.hidden = false;
    els.shell.dataset.page = id;
    els.main.setAttribute('aria-label', p.name);      // said by a screen reader when the page gets focus
    for (const b of els.nav.children) {
      if (b.dataset.page === id) b.setAttribute('aria-current', 'page'); else b.removeAttribute('aria-current');
    }
  }
  if (!p.ready) { p.ready = true; p.mod.init(p.el); }
  p.mod.show(params || {});
}

function begin() {
  started = true;
  els.start.hidden = true;
  els.shell.hidden = false;
  drawChip(); drawBadge(); drawBanner(); layout();
}
function enter(params) { if (!started) { begin(); go('chats', params); } }

// ------------------------------------------------------------------ keyboard

const blocked = () => topLayer() && topLayer().modal;
function keys(e) {
  const k = e.key;
  if ((e.ctrlKey || e.metaKey) && !e.altKey && !e.shiftKey) {
    if (k.toLowerCase() === 'k') { e.preventDefault(); if (started && !blocked()) openPalette(); return; }
    if (k >= '1' && k <= '6' && started && !blocked()) {
      e.preventDefault();
      while (closeTop());
      const p = PAGES.find(x => x.key === +k);
      go(p.id);
      // focus on a control of the page that was just hidden counts as lost
      const a = document.activeElement;
      if (!(a && p.el.contains(a) && a.getClientRects().length)) els.main.focus({ preventScroll: true });
      return;
    }
    if (k.toLowerCase() === 'f') {
      e.preventDefault();
      if (!started || topLayer()) return;
      if (page.mod.find) page.mod.find(); else openPalette();
      return;
    }
  }
  if (k === 'F1' && started && !topLayer()) { e.preventDefault(); go('settings', { section: 'keys' }); return; }
  if (k === 'Escape' || (k === 'ArrowLeft' && e.altKey)) {
    if (e.defaultPrevented) return;
    if (closeTop()) { e.preventDefault(); return; }
    if (started && page && page.mod.escape && page.mod.escape()) e.preventDefault();
  }
}

// ------------------------------------------------------------------ what the radio tells us

let lostText = '', askedToLeave = false;

function onState(now, before) {
  if (now === 'Connecting') lostText = '';
  if ((now === 'Ready' || now === 'Syncing') && !started) enter();
  if (now === 'Ready') {
    sound('connect');
    if (!S.state.demo) toast('Connected to ' + ((S.self && S.self.name) || S.state.linkName || 'your radio') + '.', { kind: 'ok', id: 'conn' });
  }
  if (now === 'Offline' && before !== 'Offline') {
    sound('disconnect');
    if (!askedToLeave && started) {
      lostText = (S.state.status || 'The connection to the radio was lost.').trim();
      drawBanner();
      if (before === 'Connecting') toast(lostText, { kind: 'error', title: 'Could not connect', id: 'conn' }); // a lost connection has the banner
    }
    askedToLeave = false;
  }
}

let lastSound = 0;
const mentionsMe = t => !!S.self && mentions(t, S.self.name);
function onMessage(conv, msg) {
  if (msg.outgoing || !isReady()) return;          // not for the pile that comes in while connecting
  const c = S.convById.get(conv);
  const open = page && page.id === 'chats' && chats.isOpen(conv);
  if (open && document.hasFocus()) return;
  if (S.ui.hidden[conv]) return;
  if (S.ui.muted[conv] && !mentionsMe(msg.text)) return;
  if (Date.now() - lastSound > 1000) { lastSound = Date.now(); sound('message'); }     // a room can send many posts at once
  const n = S.ui.notify;
  if (open || n === 'off' || (n === 'people' && c && c.isChannel)) return;
  const title = c ? (c.isChannel && msg.sender ? msg.sender + ' in ' + c.title : c.title) : msg.sender || 'New message';
  toast(previewText(msg.text), { kind: 'message', title, id: 'msg', action: 'Open', onaction: () => go('chats', { conv }) });
}

// ------------------------------------------------------------------ go

async function main() {
  build();
  els.shell.hidden = true;
  setNavigator({ go, openConnect: () => openConnect(els.chip), leaving: () => { askedToLeave = true; } });
  onEvent('state', onState);
  onEvent('message', onMessage);
  await initBridge();
  const r = await boot();
  applyTheme();
  document.documentElement.classList.add('booted');
  const themed = () => { applyTheme(); for (const p of PAGES) if (p.ready && p.mod.themed) p.mod.themed(); };
  onSystemChange(themed);
  let lastTheme = '';
  const themeKey = () => [S.ui.theme, S.ui.textSize, S.ui.compact, S.ui.scanlines].join();
  lastTheme = themeKey();
  subscribe(['ui'], () => { if (themeKey() !== lastTheme) { lastTheme = themeKey(); themed(); } });
  subscribe(['state', 'self', 'battery', 'contacts'], drawChip);
  subscribe(['state'], drawBanner);
  subscribe(['conversations', 'state', 'contacts'], drawBadge);
  addEventListener('resize', layout);
  document.addEventListener('keydown', keys);
  // links (map credits) must not leave the app: the address is copied instead
  document.addEventListener('click', e => {
    const a = e.target.closest && e.target.closest('a[href]');
    if (!a) return;
    e.preventDefault();
    call('clipboard', { text: a.href }).then(x => toast((x.ok ? 'Web address copied. Paste it into your browser: ' : '') + a.href));
  }, true);
  drawChip();
  if (!r.ok) start.failed(r.text);
  else if (!started) start.show();
  document.documentElement.dataset.ready = '1';
}
main();
