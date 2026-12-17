// The first screen: connect a radio or try the demo.
import { h, icon } from '../dom.js';
import { S, subscribe, isOffline, onEvent } from '../store.js';
import { radioList, progressView, connectDemo, connectTo, stopScan } from '../connect.js';

let root, api, view = '', error = '';

export function init(el, a) {
  root = el; api = a;
  const now = () => { if (!root.hidden && view) follow(); };
  onEvent('state', now);              // every step at once: connecting can fail before the next redraw
  subscribe(['state'], now);
  root.replaceChildren(h('div.start-load', h('span.spinner.big'), h('p', 'Starting…')));
}

export function failed(text) {
  root.replaceChildren(h('div.start-box', h('div.inline-error', icon('warn'), h('div', h('p', text || 'The app did not start correctly. Close it and open it again.')))));
}

export function show() { view = ''; if (isOffline()) home(); else follow(); }

function follow() {
  const st = S.state.state;
  if (st === 'Connecting') { draw('busy', progressView()); return; }
  if (st === 'Offline' && view === 'busy') {
    error = S.state.status && S.state.status !== 'Disconnected.' ? S.state.status : '';
    home();
  }
}

function frame(...kids) {
  return h('div.start-box', h('div.brand', { aria: { label: 'MESHDOS' } }, mark(), h('span', 'MESHDOS')), kids);
}
function mark() { return h('span.mark', { aria: { hidden: 'true' } }, h('i'), h('i'), h('i')); }

function draw(name, ...kids) {
  view = name;
  root.dataset.view = name;
  root.replaceChildren(frame(...kids));
  const f = root.querySelector('[data-first]');
  if (f) f.focus({ preventScroll: true });
}

function home() {
  const last = S.settings.lastDeviceId ? { address: S.settings.lastDeviceId, name: S.settings.lastDeviceName } : null;
  const chats = S.convs.length > 0;
  const err = error; error = '';
  draw('home',
    h('h1', last ? 'Welcome back' : 'Messages without the internet'),
    h('p.lead', last ? 'Connect to your radio to send and receive messages.' : 'Connect your MeshCore radio over Bluetooth to chat, see who is out there, and follow your messages on the map.'),
    err && h('div.inline-error', { role: 'alert', data: { testid: 'start-error' } }, icon('warn'), h('div', h('p', err), !/\.\s/.test(err.trim()) && h('p.dim', 'Check that the radio is on and close to this PC, and that the phone app is closed. Then try again.'))),
    h('div.start-actions',
      last && h('button.choice.primary', { data: { testid: 'start-last', first: '' }, onclick: () => connectTo(last) },
        icon('bluetooth'), h('span', h('strong', 'Connect to ' + (last.name || 'my radio')), h('small', 'The radio you used last time')), icon('right')),
      h('button.choice' + (last ? '' : '.primary'), { data: { testid: 'start-connect', first: last ? null : '' }, onclick: find },
        icon(last ? 'search' : 'bluetooth'), h('span', h('strong', last ? 'Find another radio' : 'Connect my radio'), h('small', last ? 'Search nearby' : 'Switch it on and keep it close')), icon('right')),
      h('button.choice', { data: { testid: 'start-demo' }, onclick: connectDemo },
        icon('play'), h('span', h('strong', 'Try the demo'), h('small', 'A pretend radio. Nothing is sent.')), icon('right'))),
    chats && h('button.linkish.center', { data: { testid: 'start-offline' }, onclick: () => api.enter() }, 'Read saved chats without a radio'));
}

function find() {
  const box = h('div');
  draw('find',
    h('div.back-row', h('button.btn.small', { data: { testid: 'start-back' }, onclick: () => { stopScan(); home(); } }, icon('left'), 'Back')),
    h('h1', 'Choose your radio'), box);
  radioList(box);
}
