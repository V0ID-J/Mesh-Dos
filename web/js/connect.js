// Choosing a radio: used on the start screen and in the panel behind the connection chip.
import { h, icon, keyed } from './dom.js';
import { S, subscribe, changed, onEvent } from './store.js';
import { call } from './bridge.js';
import { popover, run, spinner } from './ui.js';
import { bars, rssiLevel, rssiWord, batteryIcon } from './parts.js';
import { leaving } from './nav.js';

let scanning = false, target = '', drawList = null;

async function startScan() {
  S.scan.clear(); S.scanError = ''; scanning = true; changed('scan');
  const r = await call('scan.start', {});
  if (!r.ok) { scanning = false; S.scanError = r.text || 'The search for radios did not work.'; changed('scan'); }
}
export function stopScan() { if (scanning) { scanning = false; call('scan.stop', {}); } }

export async function connectTo(d) {
  stopScan(); target = d.name || '';
  const { lastDeviceId, lastDeviceName } = S.settings;
  Object.assign(S.settings, { lastDeviceId: d.address, lastDeviceName: d.name || '' });      // the app remembers it too
  const r = await run('connect', { address: d.address, name: d.name || '' });
  if (!r.ok) Object.assign(S.settings, { lastDeviceId, lastDeviceName });
}
export function connectDemo() { stopScan(); target = ''; run('connect.demo', {}); }

subscribe(['scan'], () => { if (drawList) drawList(); });

/** Fills box with the radios that are found and starts searching. */
export function radioList(box) {
  const last = { address: S.settings.lastDeviceId, name: S.settings.lastDeviceName };
  const list = h('div.radio-list', { data: { testid: 'radio-list' } });
  const status = h('div.radio-status', { role: 'status' });
  const problem = h('div');
  const empty = h('p.quiet', { data: { testid: 'scan-empty' } }, 'Radios show up here as they are found. This takes a few seconds.');
  box.replaceChildren(
    last.address ? h('section.last-radio',
      h('h3', 'Your radio'),
      h('button.radio-row.last', { data: { testid: 'connect-last', first: '' }, onclick: () => connectTo(last) },
        h('span.avatar.thing.m', icon('radio')), h('span.grow', h('strong', last.name || 'Last radio'), h('small', 'Used last time')), h('span.btn.primary.small', 'Connect'))) : '',
    h('section', h('div.row-between', h('h3', last.address ? 'Other radios nearby' : 'Radios nearby'), status), problem, list),
    h('p.note', icon('info'), h('span', 'The first time, Windows asks for a PIN. The radio shows it on its screen.')),
    h('details.help', h('summary', 'My radio is not in the list'),
      h('ul', h('li', 'Switch the radio on and keep it within a few steps of this PC.'),
        h('li', 'Close the MeshCore app on your phone, or turn off Bluetooth there. The radio talks to one device at a time.'),
        h('li', 'Check that Bluetooth is on: Windows Settings, then Bluetooth & devices.'))));
  drawList = () => {
    if (!box.isConnected) { drawList = null; return; }
    const err = !S.ble ? 'Bluetooth is off or missing on this PC. Turn it on in Windows Settings, under Bluetooth & devices. Then search again.' : S.scanError;
    problem.replaceChildren(err ? h('div.inline-error', { data: { testid: 'scan-error' } }, icon('warn'),
      h('div', h('p', err), h('button.btn.small', { onclick: () => { S.ble = true; startScan(); }, data: { testid: 'scan-again' } }, icon('refresh'), 'Search again'))) : '');
    const items = [...S.scan.values()].filter(d => d.address !== last.address)
      .sort((a, b) => (b.meshcore ? 1 : 0) - (a.meshcore ? 1 : 0) || (a.name || '~').localeCompare(b.name || '~'));
    status.replaceChildren(...(scanning && !err ? [spinner(), 'Searching…'] : []));
    empty.remove();
    keyed(list, items, d => d.address, d => [d.name, d.paired, rssiLevel(d.rssi), d.meshcore].join('|'), d =>
      h('button.radio-row', { data: { testid: 'radio-row', address: d.address }, onclick: () => connectTo(d) },
        h('span.avatar.thing.m', icon('radio')),
        h('span.grow', h('strong', d.name || 'Radio without a name'), h('small', !d.meshcore ? 'May not be a MeshCore radio' : d.paired ? 'Paired with this PC' : 'New to this PC')),
        bars(rssiLevel(d.rssi), rssiWord(d.rssi)), icon('right', 'dim')));
    if (!items.length && !err) list.append(empty);
  };
  if (S.ble) startScan();
  drawList();
}

export function progressView() {
  const st = S.state;
  return h('div.connecting', { data: { testid: 'connecting' } }, h('span.spinner.big'),
    h('h2', st.demo ? 'Starting the demo' : 'Connecting to ' + (st.linkName || target || 'your radio')),
    h('p', { role: 'status' }, !st.status || /^connecting to/i.test(st.status) ? 'One moment…' : st.status),
    !st.demo && h('p.note', icon('info'), h('span', 'If Windows asks for a PIN, type the number shown on the screen of the radio.')),
    h('button.btn', { data: { testid: 'connect-cancel' }, onclick: () => { leaving(); run('disconnect', {}); } }, 'Cancel'));
}

// ------------------------------------------------------------------ the panel behind the chip

let panel = null;
export function openConnect(anchor) {
  if (panel) { panel.close(); return; }
  const box = h('div.connect-panel', { data: { testid: 'connect-panel' } });
  let mode = '';
  function draw() {
    const st = S.state.state;
    const was = mode;
    mode = st === 'Offline' ? 'pick' : st === 'Connecting' ? 'busy' : 'on';
    if (mode === 'pick') {
      if (was === 'pick') return;
      const inner = h('div');
      box.replaceChildren(h('h2', 'Connect a radio'));
      if (was === 'busy' && S.state.status && S.state.status !== 'Disconnected.') box.append(h('div.inline-error', { role: 'alert' }, icon('warn'), h('div', h('p', S.state.status))));
      box.append(inner, h('button.btn.wide', { data: { testid: 'connect-demo' }, onclick: connectDemo }, icon('play'), 'Try the demo instead'));
      radioList(inner);
    } else if (mode === 'busy') box.replaceChildren(progressView());
    else if (was === 'busy') close();
    else {
      const b = S.battery, s = S.self, d = S.device;
      box.replaceChildren(
        h('div.conn-head', h('span.avatar.thing.l', icon('radio')), h('div', h('h2', (s && s.name) || S.state.linkName), h('p', S.state.demo ? 'A pretend radio for trying things out' : d && d.model ? d.model : 'Connected over Bluetooth'))),
        h('dl.facts',
          h('div', h('dt', 'State'), h('dd', S.state.status || 'Connected')),
          b && b.percent != null && h('div', h('dt', 'Battery'), h('dd', batteryIcon(b.percent), ' ' + b.percent + '%' + (b.percent <= 20 ? ', charge it soon' : '')))),
        S.state.demo ? h('p.note', icon('info'), h('span', 'Nothing is sent over the air in the demo. Disconnect to use your own radio.')) : '',
        h('button.btn.wide', { data: { testid: 'disconnect' }, onclick: () => { leaving(); close(); run('disconnect', {}, 'Disconnected.'); } }, icon('unplug'), 'Disconnect'));
    }
  }
  // the content must be there before the popover is placed
  let closePop = null;
  function close() { if (closePop) closePop(); }
  panel = { draw, close };
  closePop = popover(anchor, box, { align: 'start', label: 'Connection', testid: 'connect-popover', ready: draw, onclose: () => { panel = null; stopScan(); } });
}
onEvent('state', () => { if (panel) panel.draw(); });
subscribe(['state', 'self', 'battery', 'device'], () => { if (panel) panel.draw(); });
