// The radio in plain words, and the packet monitor for the curious.
import { h, icon, keyed, redraw } from '../dom.js';
import { S, subscribe, isReady, isOffline, changed, radioClock } from '../store.js';
import { call } from '../bridge.js';
import { run, confirm, dialog, empty, segmented, toggle, toast } from '../ui.js';
import { pickLocation, hasLoc } from '../locpick.js';
import { PLACES } from '../places.js';
import { km as kmBetween, mhz, khz, count, plural, duration, clock, ago, signed, byteLen, gradeWord, grade } from '../format.js';
import { batteryIcon, fact } from '../parts.js';
import { openConnectPanel, leaving } from '../nav.js';

const PRESET = { freqKHz: 910525, bwHz: 62500, sf: 7, cr: 5 };
const FACTORY = 869618;
const BAD_NAME = /[[\]\\:,?*]/;

let root, els = {}, visible = false, tab = 'radio', timer = 0, working = '', paused = null, find_ = '', way = 'all', open = new Set();

export function init(el) {
  root = el;
  els.tabs = h('div');
  els.cards = h('div.cards', { data: { testid: 'radio-cards' } });
  els.scroll = h('div.scroll', els.cards);
  els.packets = h('div.packets', { hidden: true, data: { testid: 'packets' } });
  root.append(h('header.pane-head.wide', h('h1', 'Radio'), els.tabs), els.scroll, els.packets);
  buildPackets();
  subscribe(['state', 'self', 'device', 'battery', 'stats', 'settings', 'clock', 'radioui'], () => { if (visible && tab === 'radio') draw(); });
  subscribe(['packets', 'state'], () => { if (visible && tab === 'packets') drawPackets(); });
}
export function show(p) {
  visible = true;
  if (p.tab) tab = p.tab;
  els.tabs.replaceChildren(segmented([{ id: 'radio', name: 'Overview', icon: 'radio' }, { id: 'packets', name: 'Packets', icon: 'list' }], tab, v => { tab = v; sw(); }, { label: 'Radio page', testid: 'radio-tab' }));
  sw();
  clearInterval(timer);
  timer = setInterval(() => { if (isReady() && tab === 'radio' && !document.hidden) call('stats.refresh'); }, 30000);
  if (isReady()) call('stats.refresh');
  if (p.do === 'advert') advert(false);
  if (p.do === 'name') rename();
}
export function hide() { visible = false; clearInterval(timer); }
export function find() { tab = 'packets'; show({}); els.find.focus(); }
function sw() { els.scroll.hidden = tab !== 'radio'; els.packets.hidden = tab !== 'packets'; if (tab === 'radio') draw(); else drawPackets(); }

// ------------------------------------------------------------------ doing things

// one change at a time: a second click while the first is on its way does nothing
async function act(name, cmd, args, okText) {
  if (working) return { ok: false };
  working = name; changed('radioui');
  try { return await run(cmd, args, okText); }
  finally { working = ''; changed('radioui'); }
}
const btn = (name, label, onclick, o = {}) => h('button.btn' + (o.kind ? '.' + o.kind : ''), { disabled: !isReady() || !!working || o.disabled, title: o.title, data: { testid: o.testid || name, fid: name }, onclick }, working === name ? h('span.spinner') : o.icon && icon(o.icon), label);

async function advert(flood) {
  if (!isReady()) { toast('Connect your radio first.', { kind: 'error' }); return; }
  if (!await confirm(flood
    ? { title: 'Announce to the whole mesh?', text: 'Repeaters pass your name along to everyone they reach.', note: 'This uses airtime that everyone shares. Once in a while is enough.', ok: 'Announce to everyone' }
    : { title: 'Announce to radios nearby?', text: 'Radios that can hear you directly will see your name and, if you share it, your location.', ok: 'Announce nearby' })) return;
  act(flood ? 'advert-flood' : 'advert-near', 'advert', { flood }, flood ? 'Announced to the whole mesh.' : 'Announced to radios nearby.');
}

async function setRadio(v, custom) {
  const s = S.self;
  if (v.freqKHz === s.freqKHz && v.bwHz === s.bwHz && v.sf === s.sf && v.cr === s.cr) { toast('Your radio already uses these settings.'); return; }
  if (!await confirm({
    title: custom ? 'Use these radio settings?' : 'Switch to USA/Canada?',
    rows: [['Frequency', mhz(s.freqKHz) + ' MHz', mhz(v.freqKHz) + ' MHz'], ['Bandwidth', khz(s.bwHz) + ' kHz', khz(v.bwHz) + ' kHz'], ['Spreading factor', 'SF' + s.sf, 'SF' + v.sf], ['Coding rate', '4/' + s.cr, '4/' + v.cr]],
    note: custom ? 'Only radios with exactly the same settings can hear you. Use values that are legal where you are.' : 'Only radios with exactly the same settings can hear each other. Most people in the USA and Canada use these.',
    ok: 'Change settings',
  })) return;
  const before = S.stats ? S.stats.recv || 0 : 0;
  const r = await act(custom ? 'radio-custom' : 'radio-preset', 'radio.set', v, 'Radio settings changed.');
  if (r && r.ok) recvBase = before;               // what was heard on the old frequency does not count
}
let recvBase = 0;

function customRadio() {
  const s = S.self;
  dialog({
    title: 'Custom radio settings', build: done => {
      const f = h('input.field', { value: mhz(s.freqKHz), inputMode: 'decimal', data: { testid: 'radio-freq' }, aria: { describedby: 'rf-err' } });
      const sel = (list, v, id) => h('select.field', { data: { testid: id } }, list.map(([x, t]) => h('option', { value: x, selected: +x === v }, t)));
      const bw = sel([...new Set([7800, 10400, 15600, 20800, 31250, 41700, 62500, 125000, 250000, 500000, s.bwHz])].sort((a, b) => a - b).map(b => [b, khz(b) + ' kHz']), s.bwHz, 'radio-bw');
      const sf = sel([5, 6, 7, 8, 9, 10, 11, 12].map(n => [n, 'SF' + n + (n === 5 ? ', fastest' : n === 7 ? ', recommended' : n === 12 ? ', slowest, longest reach' : '')]), s.sf, 'radio-sf');
      const cr = sel([5, 6, 7, 8].map(n => [n, '4/' + n + (n === 5 ? ', recommended' : n === 8 ? ', most protection' : '')]), s.cr, 'radio-cr');
      const err = h('p.field-error', { id: 'rf-err', role: 'alert' });
      const ok = () => {
        const v = parseFloat(f.value.replace(',', '.').replace(/mhz/i, ''));
        if (!(v >= 150 && v <= 2500)) { err.textContent = 'Type a frequency between 150 and 2500 MHz, for example 910.525.'; f.focus(); return; }
        done({ freqKHz: Math.round(v * 1000), bwHz: +bw.value, sf: +sf.value, cr: +cr.value });
      };
      return h('form', { onsubmit: e => { e.preventDefault(); ok(); } }, h('div.dialog-body',
        h('p.note.warn', icon('warn'), h('span', 'For experts. With the wrong values you will not hear anyone.')),
        h('label.labeled', 'Frequency in MHz', f), err, h('label.labeled', 'Bandwidth', bw), h('label.labeled', 'Spreading factor', sf), h('label.labeled', 'Coding rate', cr)),
      h('footer.dialog-foot', h('button.btn', { onclick: () => done() }, 'Cancel'), h('button.btn.primary', { type: 'submit', data: { testid: 'radio-custom-ok' } }, 'Continue')));
    },
  }).then(v => { if (v) setRadio(v, true); });
}

function power() {
  const s = S.self, max = s.maxTxPower || 22;
  dialog({
    title: 'Transmit power', build: done => {
      const out = h('output.big-num');
      const say = v => { out.textContent = v + ' dBm, about ' + mw(v); };
      const r = h('input.slider', { type: 'range', min: 2, max, step: 1, value: Math.max(2, s.txPower), aria: { label: 'Transmit power in dBm' }, data: { testid: 'power-slider' }, oninput: e => say(e.target.value) });
      say(r.value);
      return [h('div.dialog-body', out, r, h('div.row-between.dim', h('small', 'Less reach, longer battery'), h('small', 'More reach')),
        h('p.note', icon('info'), h('span', 'Your radio allows up to ' + max + ' dBm. Keep it legal where you are.'))),
      h('footer.dialog-foot', h('button.btn', { onclick: () => done() }, 'Cancel'), h('button.btn.primary', { data: { testid: 'power-ok' }, onclick: () => done(+r.value) }, 'Continue'))];
    },
  }).then(async v => {
    if (v === undefined || !isReady()) return;
    if (v === s.txPower) { toast('The power is the same as before.'); return; }
    if (await confirm({ title: 'Change the transmit power?', rows: [['Power', s.txPower + ' dBm', v + ' dBm']], ok: 'Change power' })) act('power', 'radio.power', { dbm: v }, 'Transmit power changed.');
  });
}
function mw(dbm) { const v = Math.pow(10, dbm / 10); return (v < 10 ? v.toFixed(1) : Math.round(v)) + ' mW'; }

function rename() {
  if (!isReady() || !S.self) { toast('Connect your radio first.', { kind: 'error' }); return; }
  const old = S.self.name;
  dialog({
    title: 'Name of your radio', build: done => {
      const f = h('input.field', { value: old, spellcheck: false, data: { testid: 'name-input', first: '' }, aria: { label: 'Name' } });
      const err = h('p.field-error', { role: 'alert' });
      const ok = () => {
        const n = f.value.trim();
        const why = !n ? 'Type a name.' : BAD_NAME.test(n) ? 'These signs are not possible in a name: [ ] \\ : , ? *' : byteLen(n) > 31 ? 'That is too long. Use 31 letters or fewer.' : '';
        if (why) { err.textContent = why; f.focus(); return; }
        done(n);
      };
      return h('form', { onsubmit: e => { e.preventDefault(); ok(); } }, h('div.dialog-body', h('label.labeled', 'Other people see this name', f), err),
        h('footer.dialog-foot', h('button.btn', { onclick: () => done() }, 'Cancel'), h('button.btn.primary', { type: 'submit', data: { testid: 'name-ok' } }, 'Continue')));
    },
  }).then(async n => {
    if (!n) return;
    if (n === old) { toast('The name is the same as before.'); return; }
    if (await confirm({ title: 'Rename your radio?', rows: [['Name', old, n]], note: 'Other people see the new name after you announce yourself.', ok: 'Rename' })) act('rename', 'device.name', { name: n }, 'Your radio is now called ' + n + '.');
  });
}

async function beeper(on) {
  if (await confirm({ title: 'Turn the beeper ' + (on ? 'on' : 'off') + '?', text: on ? 'Your radio beeps when a message arrives.' : 'Your radio stays silent when a message arrives.', ok: on ? 'Turn on' : 'Turn off' })) await act('beeper', 'device.beeper', { on }, 'The beeper is ' + (on ? 'on' : 'off') + '.');
  draw(true);
}
// ------------------------------------------------------------------ my location

const fmtLoc = p => hasLoc(p) ? p.lat.toFixed(5) + ', ' + p.lon.toFixed(5) : 'None';
function nearPlace(p) {
  let best = null, bd = 40;
  for (const c of PLACES) { const d = kmBetween(p, { lat: c[2], lon: c[3] }); if (d < bd) { bd = d; best = c; } }
  return best ? (bd < 4 ? 'In ' : 'Near ') + best[0] + ', ' + best[1] : '';
}
async function editLoc() {
  if (!isReady() || !S.self) { toast('Connect your radio first.', { kind: 'error' }); return; }
  const old = S.self, p = await pickLocation(hasLoc(old) ? old : null);
  if (!p) return;
  if (hasLoc(old) && Math.abs(old.lat - p.lat) < 1e-5 && Math.abs(old.lon - p.lon) < 1e-5) { toast('This is the place your radio already has.'); return; }
  const sharing = S.self && S.self.shareLoc === true;
  if (!await confirm({
    title: 'Save this location on your radio?',
    rows: [['Latitude', hasLoc(old) ? old.lat.toFixed(5) : 'None', p.lat.toFixed(5)], ['Longitude', hasLoc(old) ? old.lon.toFixed(5) : 'None', p.lon.toFixed(5)]],
    note: sharing ? 'Others see the new place after your next announcement.' : 'Sharing is off, so nobody else will see this place. You can turn sharing on in the My location card.',
    ok: 'Save location',
  })) return;
  act('loc-edit', 'loc.set', { lat: p.lat, lon: p.lon }, sharing ? 'Location saved. Others see it after your next announcement.' : 'Location saved on your radio. Nobody else sees it, because sharing is off.');
}
async function clearLoc() {
  const old = S.self;
  if (!hasLoc(old)) return;
  if (!await confirm({ title: 'Remove the location of your radio?', rows: [['Latitude', old.lat.toFixed(5), 'None'], ['Longitude', old.lon.toFixed(5), 'None']], note: 'Others stop seeing your place after your next announcement.', ok: 'Remove location', danger: true })) return;
  act('loc-clear', 'loc.clear', {}, 'The location is removed from your radio.');
}
async function shareLoc(on) {
  if (await confirm({
    title: on ? 'Share your location?' : 'Stop sharing your location?',
    rows: [['Share my location', on ? 'Off' : 'On', on ? 'On' : 'Off']],
    note: on ? 'When you announce yourself, everyone who hears it sees your place on their map, also people you do not know.' : 'Your next announcements leave out your place. Others may still have the old one.',
    ok: on ? 'Share' : 'Stop sharing',
  })) await act('loc-share', 'loc.share', { on }, on ? 'Your location is shared when you announce.' : 'Your location is no longer shared.');
  draw(true);
}
function locationCard(s, d) {
  const has = hasLoc(s), near = has ? nearPlace(s) : '';
  return card('pin', 'My location', [
    has ? [h('p.loc-line', { data: { testid: 'loc-now' } }, h('span.loc-big', fmtLoc(s))), near && h('p.dim.loc-line', near)] : h('p.dim.loc-line', { data: { testid: 'loc-now' } }, 'No location set'),
    d && d.gps === true ? h('p.status-line.warn', icon('info'), 'The GPS of your radio is on. It will replace this place as soon as it knows where it is.') : null,
    toggle('Share my location when I announce', s.shareLoc === true, v => shareLoc(v), { hint: 'Others then see it on their maps, also people you do not know.', testid: 'loc-share', disabled: !isReady() || !!working })],
  { foot: [btn('loc-edit', 'Set my location…', editLoc, { icon: 'pin' }), has && btn('loc-clear', 'Clear', clearLoc)], testid: 'card-location' });
}

async function setClock() {
  if (await confirm({ title: 'Set the clock of your radio?', rows: [['Time', radioClock() ? clock(radioClock(), true) : 'Not known', clock(Date.now(), true)]], note: 'The right time keeps messages in the right order.', ok: 'Set clock' })) act('clock', 'device.clock', {}, 'The clock is set.');
}
async function reboot() {
  if (!await confirm({ title: 'Restart the radio?', text: 'The connection ends and the radio is back in about ten seconds. Nothing is deleted.', ok: 'Restart', danger: true })) return;
  act('reboot', 'device.reboot', {}, 'The radio is restarting. Connect again in a moment.');
}

// ------------------------------------------------------------------ cards

function card(ic, title, body, { foot, cls, testid } = {}) {
  return h('section.card' + (cls ? '.' + cls : ''), { data: { testid } }, h('header', icon(ic), h('h2', title)), h('div.card-body', body), foot && h('footer', foot));
}
const big = (v, unit) => h('p.big', v, unit && h('small', unit));

function draw(force) {
  void force;
  const s = S.self, st = S.stats, b = S.battery, d = S.device;
  if (isOffline()) {
    redraw(els.cards, empty({ icon: 'radio', title: 'No radio connected', text: 'Connect your radio to see its battery, signal and settings.', actions: h('button.btn.primary', { data: { testid: 'radio-connect' }, onclick: openConnectPanel }, icon('bluetooth'), 'Connect a radio'), testid: 'radio-empty' }));
    els.cards.classList.add('is-empty');
    return;
  }
  els.cards.classList.remove('is-empty');
  if (!s) { redraw(els.cards, empty({ title: 'Reading your radio…', text: S.state.status })); return; }
  const same = s.freqKHz === PRESET.freqKHz && s.bwHz === PRESET.bwHz && s.sf === PRESET.sf && s.cr === PRESET.cr;
  const factory = Math.abs(s.freqKHz - FACTORY) < 5;
  const at = radioClock(), drift = at ? Math.abs(at - Date.now() / 1000) : null;
  redraw(els.cards,
    !same && h('section.notice.' + (factory ? 'bad' : 'warn'), { data: { testid: 'preset-warning' } }, icon('warn'),
      h('div', h('h2', factory ? 'Your radio is on the wrong frequency' : 'Your radio uses its own settings'),
        h('p', factory ? 'It is still on the factory frequency, ' + mhz(s.freqKHz) + ' MHz, which is not used in North America. Switch to the USA/Canada settings.' : 'Most radios in the USA and Canada use ' + mhz(PRESET.freqKHz) + ' MHz. Yours is on ' + mhz(s.freqKHz) + ' MHz, SF' + s.sf + ', so it may not hear them.')),
      btn('radio-preset', 'Use USA/Canada', () => setRadio(PRESET), { kind: 'primary' })),
    h('div.card-grid',
      card('announce', 'Announce yourself', [h('p', 'Others see your radio after you announce it. Do this when you are new here or after you moved.')],
        { foot: [btn('advert-near', 'Announce nearby', () => advert(false), { kind: 'primary' }), btn('advert-flood', 'Announce to everyone', () => advert(true))], testid: 'card-advert' }),
      card('signal', 'Signal and traffic', st && st.hasRadio ? health(st, factory) : h('p.dim', 'Waiting for the first reading…'), { foot: [h('small.dim', st && st.updated ? 'Read ' + ago(st.updated) : ''), btn('stats', 'Refresh', () => act('stats', 'stats.refresh', {}), { kind: 'quiet-btn', icon: 'refresh' })], testid: 'card-signal' }),
      card('radio', 'Radio settings', [
        h('p.status-line.' + (same ? 'good' : 'warn'), icon(same ? 'check' : 'warn'), same ? 'USA/Canada (Recommended)' : 'Custom settings'),
        h('dl.facts', fact('Frequency', mhz(s.freqKHz) + ' MHz'), fact('Bandwidth', khz(s.bwHz) + ' kHz'), fact('Spreading factor', 'SF' + s.sf, 'Higher is slower but reaches farther'), fact('Coding rate', '4/' + s.cr, 'Extra data that repairs errors'))],
      { foot: [!same && btn('radio-preset2', 'Use USA/Canada', () => setRadio(PRESET)), btn('radio-custom', 'Custom…', customRadio)], testid: 'card-radio' }),
      card('person', 'Name', [big(s.name), h('p.dim', 'This is what other people see.')], { foot: btn('rename', 'Rename…', rename, { icon: 'edit' }), testid: 'card-name' }),
      locationCard(s, d),
      card('power', 'Transmit power', [big(s.txPower, ' dBm'), h('p.dim', 'About ' + mw(s.txPower) + '. ' + (s.txPower >= (s.maxTxPower || 22) ? 'This is the most your radio can do.' : 'Your radio can do up to ' + s.maxTxPower + ' dBm.'))], { foot: btn('power', 'Change…', power), testid: 'card-power' }),
      card('chip', 'Battery and storage', [b && b.percent != null ? h('div.battery-line', batteryIcon(b.percent), big(b.percent, '%'), h('span.dim', (b.mv / 1000).toFixed(2) + ' V')) : h('p.dim', 'Not known yet'),
        b && b.percent <= 20 ? h('p.status-line.warn', icon('warn'), 'Charge it soon.') : null,
        b && b.totalKb ? h('p.dim', count(b.usedKb) + ' of ' + count(b.totalKb) + ' KB used on the radio') : null], { testid: 'card-battery' }),
      card('bell', 'Beeper', typeof S.state.beeper === 'boolean'
        ? toggle('Beep on the radio when a message arrives', S.state.beeper, v => beeper(v), { testid: 'beeper', disabled: !isReady() || !!working })
        : h('p.dim', 'This radio has no beeper that can be changed from here.'), { testid: 'card-beeper' }),
      card('clock', 'Clock', [big(at ? clock(at) : '–'), h('p' + (drift > 120 ? '.status-line.warn' : '.dim'), drift === null ? 'Not read yet' : drift > 120 ? [icon('warn'), 'Differs from this PC by ' + duration(drift) + '.'] : 'Same as this PC')], { foot: btn('clock', 'Set to PC time', setClock), testid: 'card-clock' }),
      card('info', 'About this radio', h('dl.facts', fact('Model', (d && d.model) || 'Not known'), fact('Firmware', d ? (d.version || '') + (d.buildDate ? ', ' + d.buildDate : '') : 'Not known'),
        st && st.hasCore && fact('Running for', duration(st.uptimeSecs)), d && d.maxContacts ? fact('Room for', plural(d.maxContacts, 'contact') + ', ' + plural(d.maxChannels, 'channel')) : null),
      { foot: [btn('reboot', 'Restart…', reboot, { icon: 'power' }), h('button.btn', { data: { testid: 'radio-disconnect', fid: 'disc' }, onclick: () => { leaving(); run('disconnect', {}, 'Disconnected.'); } }, icon('unplug'), 'Disconnect')], testid: 'card-about' })));
}

function health(st, wrongFreq) {
  if ((st.recv || 0) < recvBase) recvBase = 0;     // the radio restarted and counts from zero again
  const heard = (st.recv || 0) > recvBase && !wrongFreq;
  const g = heard ? grade(st.lastSnr) : null;
  const noisy = st.noiseFloor > -95;
  const total = (st.recv || 0) + (st.recvErrors || 0), bad = total ? st.recvErrors / total : 0;
  // the wrong frequency comes first: a green check below the red warning would contradict it
  const status = wrongFreq ? h('p.status-line.warn', icon('warn'), 'Wrong frequency. You cannot hear the North American mesh.')
    : h('p.status-line.' + (!heard ? 'warn' : g === 'weak' ? 'warn' : 'good'), icon(!heard ? 'warn' : 'check'), !heard ? 'Nothing heard yet. Try a spot near a window.' : 'You can hear the mesh');
  return [
    status,
    h('dl.facts',
      !wrongFreq && fact('Last signal', heard ? h('span.grade.' + g, h('i'), gradeWord[g], h('small', signed(st.lastSnr) + ' dB, ' + st.lastRssi + ' dBm')) : 'None'),
      fact('Background noise', [noisy ? 'High' : 'Low', h('small', ' ' + st.noiseFloor + ' dBm')], 'Lower is better. Electronics nearby raise it.'),
      st.hasPackets && fact('Heard', [plural(st.recv, 'packet'), bad > .2 ? h('small', ', ' + Math.round(bad * 100) + '% damaged') : null]),
      st.hasPackets && fact('Sent', plural(st.sent, 'packet')),
      st.uptimeSecs ? fact('On the air', (100 * st.txAirSecs / st.uptimeSecs).toFixed(1) + '% of the time', 'Keep this low, the air is shared') : null)];
}

// ------------------------------------------------------------------ packets

function buildPackets() {
  els.find = h('input.search', { type: 'search', placeholder: 'Filter packets', aria: { label: 'Filter packets' }, data: { testid: 'packet-search' }, oninput: e => { find_ = e.target.value.trim().toLowerCase(); drawPackets(); } });
  els.pause = h('button.btn.small', { data: { testid: 'packet-pause' }, onclick: () => { paused = paused ? null : [...S.packets]; drawPackets(); } });
  els.rows = h('div.packet-rows', { role: 'list', data: { testid: 'packet-list' } });
  els.pscroll = h('div.scroll', els.rows, els.pnone = h('div'));
  els.packets.append(h('p.pane-intro', 'Everything your radio and this app say to each other, newest first. Secrets are hidden.'),
    h('div.pane-tools.across', h('div.search-wrap', icon('search'), els.find),
      segmented([{ id: 'all', name: 'All' }, { id: 'rx', name: 'From radio' }, { id: 'tx', name: 'To radio' }], 'all', v => { way = v; drawPackets(); }, { label: 'Direction', testid: 'packet-way' }),
      els.pause, h('button.btn.small', { data: { testid: 'packet-clear' }, onclick: async () => { const r = await run('packets.clear', {}); if (r.ok) { S.packets = []; paused = paused && []; drawPackets(); } } }, icon('trash'), 'Clear')), els.pscroll);
}
function drawPackets() {
  els.pause.replaceChildren(icon(paused ? 'play' : 'pause'), paused ? 'Continue' : 'Pause');
  const src = paused || S.packets, list = [];
  for (let i = src.length - 1; i >= 0 && list.length < 250; i--) {
    const p = src[i];
    if ((way === 'rx' && p.tx) || (way === 'tx' && !p.tx)) continue;
    if (find_ && !((p.name + ' ' + p.summary + ' ' + p.hex).toLowerCase().includes(find_))) continue;
    list.push(p);
  }
  keyed(els.rows, list, p => p.seq, p => (open.has(p.seq) ? 'o' : '') + S.settings.clock24, p => {
    const on = open.has(p.seq);
    return h('div.packet' + (p.tx ? '.tx' : '.rx'), { role: 'listitem' },
      h('button.packet-row', { aria: { expanded: String(on) }, data: { fid: 'p' + p.seq }, onclick: () => { if (on) open.delete(p.seq); else open.add(p.seq); drawPackets(); } },
        h('time', clock(p.time, true)), h('span.dir', { title: p.tx ? 'To the radio' : 'From the radio' }, icon('arrow-right'), p.tx ? 'To' : 'From'), h('strong', p.name), h('span.sum', p.summary)),
      on && h('pre.hex', { tabIndex: 0 }, p.redacted ? 'Some bytes are hidden because they are secret.\n\n' : '', hexDump(p.hex)));
  });
  const none = list.length ? '' : S.packets.length ? empty({ title: 'No packet matches', text: 'Change the filter to see more.' }) : empty({ icon: 'list', title: 'Nothing yet', text: isOffline() ? 'Packets show up here once a radio is connected.' : 'Packets show up here as they happen.' });
  if (els.pnone._k !== (none && none.textContent)) { els.pnone._k = none && none.textContent; els.pnone.replaceChildren(none); }
}
function hexDump(hex) {
  const b = (hex || '').replace(/[^0-9a-fA-F?*x.]/g, '').match(/.{1,2}/g) || [], out = [];
  for (let i = 0; i < b.length; i += 16) {
    const r = b.slice(i, i + 16);
    out.push(i.toString(16).padStart(4, '0') + '  ' + r.join(' ').padEnd(48) + ' ' + r.map(x => { const n = parseInt(x, 16); return n >= 32 && n < 127 ? String.fromCharCode(n) : '.'; }).join(''));
  }
  return out.join('\n');
}
