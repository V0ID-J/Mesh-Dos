// A walk through the whole app in demo mode. Run it from PowerShell (never from Git Bash, which breaks the /OPTIONS):
//   .\tests\tour.ps1
// No window appears. Pictures and uitest.log go to out\tour. Exit code 0 = everything worked, 1 = a step failed,
// 2 = took too long, 5 = the steps worked but the page reported errors. Needs about four minutes and the internet for map pictures.
// The helpers (click, type, key, until, shot, size, hover, clickAt, report) come from src/app/UiTest.cs.

const T = (id, page) => (page ? '.page-' + page + ' ' : '') + '[data-testid="' + id + '"]';
const $ = s => document.querySelector(s), $$ = s => [...document.querySelectorAll(s)];
const seen = e => !!e && e.getClientRects().length > 0 && getComputedStyle(e).visibility !== 'hidden';
const has = s => seen($(s)), gone = s => !seen($(s));
const text = s => ($(s) ? $(s).innerText : '');
const faults = [];
const ok = (what, good, more) => { if (!good) { faults.push(what + (more ? ': ' + String(more).replace(/\n/g, ' / ').slice(0, 400) : '')); log('FAULT ' + faults[faults.length - 1]); } };
const tap = async (id, page) => { await click(T(id, page)); };
const appears = (s, ms) => until(() => has(s), ms || 6000, s + ' to appear');
const leaves = (s, ms) => until(() => gone(s), ms || 6000, s + ' to go away');
const clearToasts = async () => { for (const b of $$('#toasts .toast .iconbtn')) b.click(); await wait(30); };
const toast = async (re, ms) => { await until(() => re.test(text('#toasts')), ms || 8000, 'a notice like ' + re); await clearToasts(); };
const confirmIt = async () => { await appears(T('confirm-ok')); await tap('confirm-ok'); };
const page = async n => { await key('Ctrl+' + n); await wait(150); };
const put = (sel, t) => type(sel, t, { replace: true });

/** Looks for things that stick out, are cut off or have no name. */
function layout(name) {
  const W = innerWidth, bad = [];
  const label = e => (e.dataset.testid || e.className || e.tagName) + ' "' + (e.innerText || e.getAttribute('aria-label') || '').slice(0, 30).replace(/\n/g, ' ') + '"';
  if (document.documentElement.scrollWidth > W + 1) bad.push('the page is wider than the window');
  for (const e of $$('#app *, #layers *')) {
    if (e.closest('.maplibregl-map') || e.closest('svg') || !seen(e)) continue;
    if (e.matches('button,input,select,textarea')) {
      const r = e.getBoundingClientRect();
      if (r.width && (r.right > W + 1 || r.left < -1)) bad.push('outside: ' + label(e));
      if (!(e.innerText || '').trim() && !e.getAttribute('aria-label') && !e.closest('label') && !e.title) bad.push('no name: ' + label(e));
      if (e.matches('button') && e.scrollWidth > e.clientWidth + 2 && getComputedStyle(e).display !== 'inline') bad.push('text too wide: ' + label(e));
    }
    if (e.matches('.scroll,.panel-scroll,.popover,.dialog-body,.palette-list') && e.scrollWidth > e.clientWidth + 1) bad.push('scrolls sideways: ' + label(e));
  }
  const h = $$('#app [hidden], #layers [hidden]').find(e => getComputedStyle(e).display !== 'none');
  if (h) bad.push('something hidden is shown: ' + label(h));
  for (const b of [...new Set(bad)].slice(0, 8)) ok('layout ' + name, false, b);
}
const pic = async name => { layout(name); await shot(name); };

const THEME = { light: 'Light', dark: 'Dark', 'dos-blue': 'DOS blue', 'dos-green': 'DOS green', 'dos-amber': 'DOS amber' };
async function theme(id) {
  await key('Ctrl+K');
  await appears(T('palette-input'));
  await put(T('palette-input'), 'Theme: ' + THEME[id]);
  await key('Enter');
  await until(() => document.documentElement.dataset.theme === id, 4000, 'the theme ' + id);
  await wait(150);
}

// ------------------------------------------------------------------ start and connect

async function start() {
  await until(() => document.documentElement.dataset.ready === '1', 15000, 'the page to be ready');
  await appears(T('start-connect'));
  await pic('light-01-start');
  await tap('start-connect');
  await until(() => $$(T('radio-row')).length >= 3, 8000, 'three radios');
  ok('a radio that is no MeshCore radio comes last', /Headphones/.test($$(T('radio-row')).pop().innerText));
  await pic('light-02-find-radio');
  // the test radio never connects: this is the error screen
  await click(T('radio-row') + '[data-address="112233445566"]');
  await appears(T('start-error'));
  ok('the error says why', /test mode/i.test(text(T('start-error'))), text(T('start-error')));
  ok('the radio is remembered', has(T('start-last')));
  await pic('light-03-connect-failed');
  await clearToasts();
  await tap('start-demo');
  await until(() => $('.chip-conn.ready'), 40000, 'the demo to be ready');
  await until(() => $$(T('conv')).length >= 4, 10000, 'chats');
  ok('DEMO label', has(T('demo-label')));
  ok('the chip shows the battery', /%/.test(text(T('conn-chip'))), text(T('conn-chip')));
}

// ------------------------------------------------------------------ chats

const conv = name => $$(T('conv')).find(e => e.querySelector('strong').innerText.includes(name));       // by its title, not by the preview line
async function openConv(name) {
  const isOpen = () => text('.thread-title h2').includes(name) && has('.thread-pane');
  // a new message can move the rows just when the mouse button goes down, so a miss is tried again
  for (let i = 0; i < 4 && !isOpen(); i++) {
    if (!has(T('conv'))) await tap('chat-back');
    const c = await until(() => conv(name), 8000, 'the chat ' + name);
    await click(T('conv') + '[data-conv="' + c.dataset.conv + '"]');
    await wait(150);
  }
  await until(isOpen, 3000, 'the chat ' + name + ' to open');
}
async function chats() {
  await page(1);
  await openConv('Dana');
  await until(() => $$(T('msg')).length > 0, 5000, 'messages');
  await pic('light-10-chat-person');
  await put(T('composer'), 'Hello from the tour');
  await key('Enter');
  await until(() => $$(T('msg')).some(m => /Hello from the tour/.test(m.innerText)), 4000, 'the sent message');
  await until(() => $$(T('msg') + '[data-state="delivered"]').some(m => /Hello from the tour/.test(m.innerText)), 45000, 'the delivery');
  ok('delivery in words', $$(T('msg-state')).some(e => /Delivered/.test(e.innerText)), $$(T('msg-state')).map(e => e.innerText).join('|'));
  // details of a message and of the person
  await click('.msg[data-state="received"] .bubble');
  await hover('.msg[data-state="received"] .bubble');
  await click('.msg[data-state="received"] .msg-tools button:last-child');
  await appears(T('msg-details'));
  ok('message details have a signal', /Signal/i.test(text(T('msg-details'))), text(T('msg-details')));
  await pic('light-11-message-details');
  await key('Escape');
  await leaves(T('msg-details'));
  await tap('chat-details-btn');
  await appears(T('chat-details') + ' ' + T('act-map'));
  ok('the contact panel has a route', /saved route/i.test(text(T('chat-details'))), text(T('chat-details')));
  await pic('light-12-person-details');
  await tap('chat-details-btn');
  // too long
  await put(T('composer'), 'This message is much too long for one packet. '.repeat(5));
  ok('too long is said', /too long/.test(text(T('bytes-left'))), text(T('bytes-left')));
  ok('too long cannot be sent', $(T('send')).disabled);
  await pic('light-13-too-long');
  await put(T('composer'), 'A draft that stays');
  await wait(700);
  await openConv('Public');
  await until(() => $$(T('msg')).length > 0, 5000, 'channel messages');
  ok('the draft is kept in the list', /Draft:/.test(conv('Dana').innerText), conv('Dana').innerText);
  await put(T('composer'), 'Good evening from the tour. https://example.org/mesh');
  await tap('send');
  await until(() => $$('.msg.out').some(m => /Good evening/.test(m.innerText) && m.dataset.state === 'sent'), 15000, 'the channel message to be sent');
  await click('.msg.out .url-copy');
  await toast(/address copied/i);
  ok('copied the right text', (await report()).clipboard === 'https://example.org/mesh');
  await tap('chat-details-btn');
  await appears(T('chat-details') + ' .panel-title');
  await pic('light-14-channel-details');
  await key('Escape');
  await tap('chat-more');
  await appears(T('chat-menu'));
  await pic('light-15-chat-menu');
  await tap('chat-clear');
  await appears(T('dialog'));
  await pic('light-16-delete-chat');
  await tap('confirm-cancel');
  await leaves(T('dialog'));
  // filters and search
  for (const v of ['unread', 'people', 'channels', 'all']) { await click(T('chat-filter') + ' [data-value=' + v + ']'); if (v === 'channels') ok('only channels', $$(T('conv')).every(c => /#|Public/.test(c.innerText))); }
  await put(T('chat-search'), 'zzz');
  await appears(T('chats-none'));
  await key('Escape');
  await until(() => $$(T('conv')).length >= 4, 3000, 'all chats again');
  // delete a chat for real (demo chats are never written to disk)
  await openConv('#testing');
  await tap('chat-more'); await tap('chat-clear'); await confirmIt();
  await toast(/Chat deleted/);
  await appears(T('thread-empty'));
  // the new button leads to the list of people
  await tap('new-chat'); await tap('new-chat-person');
  await until(() => /who do you want/i.test(text('.page-contacts h1')), 3000, 'the person picker');
  await pic('light-17-new-message');
  await click(T('contact'));
  await appears(T('page-chats'));
  await openConv('Dana');
  ok('the draft comes back', $(T('composer')).value === 'A draft that stays', $(T('composer')).value);
  await put(T('composer'), ' ');
  await key('Backspace');
  // somebody who never answers
  await person('Nick');
  await tap('act-message', 'contacts');
  await appears(T('composer'));
  await put(T('composer'), 'Are you there?');
  await key('Enter');
  await page(3); await key('Escape'); await noSearch();
}
async function noAnswer() {
  await page(1);
  await openConv('Nick');
  await until(() => has('.msg[data-state="noack"]'), 90000, 'No answer');
  ok('no answer offers Try again', /No answer/.test(text('.msg[data-state="noack"]')) && has(T('retry')), text('.msg[data-state="noack"]'));
  await pic('light-18-no-answer');
  await tap('retry');
  await until(() => gone('.msg[data-state="noack"]'), 5000, 'sending again');
  ok('the cursor is back in the message box', document.activeElement === $(T('composer')));
}

// ------------------------------------------------------------------ contacts

const person = async name => {
  await page(3);
  await put(T('contact-search'), name);
  await until(() => $$(T('contact')).length >= 1 && $$(T('contact')).every(c => c.innerText.toLowerCase().includes(name.toLowerCase())), 4000, 'the contact ' + name);
  await click(T('contact'));
  await until(() => text(T('contact-panel') + ' .panel-title h2').toLowerCase().includes(name.toLowerCase()), 3000, 'the panel of ' + name);
};
const noSearch = async () => { const s = $(T('contact-search')); s.value = ''; s.dispatchEvent(new Event('input')); await wait(50); };
async function contacts() {
  await page(3);
  ok('people come first', /^people/i.test(text(T('contact-list'))), text(T('contact-list')).slice(0, 20));
  await pic('light-20-contacts');
  for (const v of ['person', 'repeater', 'room', 'sensor', 'all']) { await click(T('contact-filter') + ' [data-value=' + v + ']'); ok('filter ' + v, $$(T('contact')).length > 0); }
  await tap('contact-sort'); await appears(T('sort-menu'));
  await pic('light-21-sort');
  await click(T('sort-menu') + ' button:nth-child(3)'); await wait(100);
  ok('sorted by distance', /Distance/.test(text(T('contact-sort'))) && /Dubuque|Peoria|Omaha|KC/.test(text(T('contact'))), text(T('contact')));
  await tap('contact-sort'); await click(T('sort-menu') + ' button:first-child');
  await put(T('contact-search'), 'nobody at all'); await appears(T('contacts-none')); await noSearch();
  await person('Tallgrass');
  ok('the panel is complete', /last heard/i.test(text(T('contact-panel'))) && /short id/i.test(text(T('contact-panel'))), text(T('contact-panel')));
  await pic('light-22-contact');
  const id = $(T('contact') + '[aria-current]').dataset.key;
  await tap('copy-id', 'contacts'); await toast(/Id copied/);
  const clip = (await report()).clipboard;
  ok('the full id is copied', clip.startsWith(id) && clip.length === 64, clip);
  await put(T('contact-search'), id.slice(0, 6).toLowerCase());
  ok('search by id', $$(T('contact')).length === 1, $$(T('contact')).length + ' hits');
  await noSearch();
  await tap('act-more', 'contacts'); await appears(T('contact-menu'));
  await pic('light-23-contact-menu');
  await tap('menu-reset-route'); await appears(T('dialog'));
  await pic('light-24-forget-route');
  await tap('confirm-cancel');
  await tap('contacts-refresh'); await toast(/up to date/, 15000);
  // really forget a route and remove a contact (of the demo radio)
  await person('Sue');
  await tap('act-more', 'contacts'); await tap('menu-reset-route'); await confirmIt(); await toast(/Route forgotten/);
  await until(() => /Not known yet/.test(text(T('contact-panel'))), 5000, 'the route to be unknown');
  await appears(T('why-no-trace', 'contacts'));
  await person('Lakeshore');
  await tap('act-more', 'contacts'); await tap('menu-remove'); await appears(T('dialog'));
  await pic('light-25-remove-contact');
  await tap('confirm-ok'); await toast(/Contact removed/);
  await until(() => !$$(T('contact')).some(c => /Lakeshore/.test(c.innerText)), 5000, 'the contact to be gone');
  await key('Escape'); await noSearch();
}

// ------------------------------------------------------------------ map

const tiles = async () => { await leaves('.page-map .map-loading', 20000); await wait(900); };
async function map() {
  await page(2);
  await tiles();
  ok('the map is there', !$('.page-map.broken'), text('.map-loading'));
  ok('map pictures loaded', gone(T('map-offline')), text(T('map-offline')));
  ok('count', /on the map/.test(text(T('map-count'))), text(T('map-count')));
  await wait(1500);
  await pic('light-30-map');
  await tap('zoom-in'); await wait(500); await tap('zoom-out'); await wait(500);
  await tap('map-legend'); await appears(T('legend')); await pic('light-31-legend'); await key('Escape'); await leaves(T('legend'));
  // filters
  await tap('map-filter'); await appears(T('filter-panel'));
  await pic('light-32-filter');
  await tap('type-person');
  await until(() => / of /.test(text(T('map-count'))), 3000, 'fewer markers');
  await click(T('map-within') + ' [data-value="24"]');
  await tap('filter-reset');
  await until(() => / on the map/.test(text(T('map-count'))), 3000, 'all markers');
  // layers and overlays
  await tap('map-layers'); await appears(T('layers-panel'));
  await tap('ov-rings'); await wait(300);
  await pic('light-33-layers');
  for (const s of ['bright', 'positron', 'dark', 'fiord', 'plain', 'liberty', 'auto']) { await click(T('map-style') + '[data-style=' + s + ']'); await wait(s === 'plain' ? 200 : 900); if (s !== 'auto') await shot('light-34-style-' + s); }
  for (const o of ['ov-names', 'ov-routes', 'ov-live']) { await tap(o); await wait(60); await tap(o); }
  await key('Escape'); await leaves(T('layers-panel'));
  await tap('map-locate'); await wait(1500);
  await pic('light-35-rings');
  await tap('map-layers'); await tap('ov-rings'); await key('Escape');
  // my own marker is in the middle now
  const box = $(T('map-canvas')).getBoundingClientRect(), mid = [box.left + box.width / 2, box.top + box.height / 2];
  await clickAt(...mid);
  ok('a click on my radio opens the connection', has(T('connect-popover')));
  if (has(T('connect-popover'))) await key('Escape');
  // search: a person, a place
  await put(T('map-search'), 'dana'); await appears(T('map-result')); await shot('light-36-map-search'); await key('Enter');
  await appears(T('map-panel')); await wait(1300);
  ok('the map panel shows the person', /Dana/.test(text(T('map-panel'))));
  await pic('light-37-map-person');
  await key('Escape'); await leaves(T('map-panel')); await wait(200);
  await put(T('map-search'), 'chicago'); await appears(T('map-place')); await tap('map-place'); await wait(2000);
  await shot('light-38-map-place');
  await tap('map-fit'); await wait(1200);
  // look for a marker with the mouse, as a person would: the pointer becomes a hand over it
  const canvas = $('.maplibregl-canvas');
  let hit = false;
  for (let y = box.top + 130; y < box.bottom - 90 && !hit; y += 18) for (let x = box.left + 60; x < box.right - 130 && !hit; x += 18) {
    canvas.dispatchEvent(new MouseEvent('mousemove', { clientX: x, clientY: y, bubbles: true }));
    if (canvas.style.cursor !== 'pointer') continue;
    await clickAt(x, y); await wait(350); hit = has(T('map-panel'));
  }
  ok('a click on a marker opens its panel', hit);
  if (hit) await key('Escape');
  // coverage: only the page before it, nothing is loaded from the website
  await tap('map-layers'); await tap('open-coverage'); await appears(T('coverage'));
  ok('coverage loads nothing by itself', !$('iframe'));
  await put(T('coverage-region'), 'x1'); await tap('coverage-show');
  ok('a wrong code is refused', /three letters/.test(text('.coverage-head')) && !$('iframe'), text('.coverage-head'));
  await pic('light-39-coverage');
  await tap('coverage-close'); await leaves(T('coverage'));
}
const card = () => $('.page-map ' + T('trace-card'));
async function trace(name, picName) {
  await person(name);
  await until(() => !$(T('act-trace', 'contacts')).disabled, 12000, 'Trace to be possible');
  await tap('act-trace', 'contacts');
  await appears('.page-map ' + T('trace-card'));
  if (picName) { await wait(500); await shot(picName + '-waiting'); }
  await until(() => card() && /done|noanswer|failed/.test(card().dataset.state), 60000, 'the trace to end');
  return card().dataset.state;
}
async function traces() {
  let st = '';
  for (let i = 0; i < 3 && st !== 'done'; i++) st = await trace('Hilltop Repeater', i ? '' : 'light-40-trace');
  ok('a trace finished', st === 'done', st);
  await wait(1200);
  const c = card().innerText;
  ok('the trace has numbers for every step', (c.match(/\bout\b/g) || []).length >= 1 && !/undefined|NaN/.test(c), c);
  await pic('light-41-trace-done');
}

// ------------------------------------------------------------------ radio

async function radio() {
  await page(4);
  await appears(T('card-signal') + ' .facts', 15000);
  ok('no factory warning in the demo', gone(T('preset-warning')));
  ok('the beeper can be changed', has(T('beeper')), text(T('card-beeper')));
  ok('no raw values', !/undefined|null|NaN|\[object/.test(text(T('radio-cards'))), text(T('radio-cards')));
  await pic('light-50-radio');
  await tap('advert-near'); await appears(T('dialog')); await pic('light-51-announce'); await tap('confirm-ok'); await toast(/Announced to radios nearby/, 15000);
  await tap('advert-flood'); await confirmIt(); await toast(/whole mesh/, 15000);
  await tap('stats'); await wait(600);
  // the beeper: cancelling puts the switch back
  const on = $(T('beeper')).checked;
  await tap('beeper'); await appears(T('dialog')); await tap('confirm-cancel');
  await until(() => $(T('beeper')).checked === on, 3000, 'the beeper switch to go back');
  await tap('beeper'); await confirmIt(); await toast(/beeper is/i, 15000);
  await until(() => $(T('beeper')).checked === !on, 5000, 'the beeper to change');
  // name
  await tap('rename'); await appears(T('name-input'));
  await put(T('name-input'), 'bad:name'); await tap('name-ok'); ok('a bad name is refused', /not possible/.test(text('.field-error')), text('.field-error'));
  await pic('light-52-rename');
  await put(T('name-input'), 'Tour Radio'); await tap('name-ok');
  await appears(T('confirm-ok')); await pic('light-53-rename-confirm'); await tap('confirm-ok'); await toast(/now called Tour Radio/, 15000);
  await until(() => /Tour Radio/.test(text(T('conn-chip'))), 5000, 'the new name in the chip');
  // power
  await tap('power'); await appears(T('power-slider'));
  await pic('light-54-power');
  $(T('power-slider')).focus(); await key('ArrowLeft'); await key('ArrowLeft'); await tap('power-ok');
  await confirmIt(); await toast(/power changed/i, 15000);
  await until(() => /18\s*dBm/.test(text(T('card-power'))), 5000, 'the new power');
  // clock
  ok('the clock differs a little at the most', !/Differs/.test(text(T('card-clock'))), text(T('card-clock')));
  await tap('clock'); await confirmIt(); await toast(/clock/i, 15000);
  // radio values: wrong, the factory frequency, back to the preset
  await tap('radio-custom'); await appears(T('radio-freq'));
  await put(T('radio-freq'), '12'); await tap('radio-custom-ok'); ok('a wrong frequency is refused', /150/.test(text('.field-error')));
  await pic('light-55-custom-radio');
  await put(T('radio-freq'), '869.618'); await tap('radio-custom-ok'); await appears(T('confirm-ok'));
  await pic('light-56-radio-confirm'); await tap('confirm-ok'); await toast(/settings changed/i, 15000);
  await appears(T('preset-warning')); ok('factory frequency warning', /wrong frequency/.test(text(T('preset-warning'))));
  await pic('light-57-factory-warning');
  await tap('radio-preset'); await confirmIt(); await toast(/settings changed/i, 15000); await leaves(T('preset-warning'));
  await tap('conn-chip'); await appears(T('connect-panel')); ok('the connection box knows the new name', /Connected to Tour Radio/.test(text(T('connect-panel'))), text(T('connect-panel'))); await key('Escape');
  // packets
  await click(T('radio-tab') + ' [data-value=packets]');
  await until(() => $$('.packet').length > 5, 5000, 'packets');
  ok('packets in words', !/undefined|null/.test(text(T('packet-list')).slice(0, 2000)));
  await click('.packet-row'); await appears('.hex');
  await pic('light-58-packets');
  await tap('packet-pause'); ok('paused', /Continue/.test(text(T('packet-pause')))); await tap('packet-pause');
  await click(T('packet-way') + ' [data-value=tx]'); ok('only sent', $$('.packet').length > 0 && $$('.packet').every(p => p.classList.contains('tx')));
  await click(T('packet-way') + ' [data-value=all]');
  await put(T('packet-search'), 'zzzz'); await until(() => !$$('.packet').length, 2000, 'no packets');
  await key('Ctrl+A'); await key('Backspace'); await wait(50);
  $(T('packet-search')).value = ''; $(T('packet-search')).dispatchEvent(new Event('input'));
  await tap('packet-clear'); await until(() => $$('.packet').length < 20, 3000, 'an empty list');
  await click(T('radio-tab') + ' [data-value=radio]');
}

// ------------------------------------------------------------------ settings, search, keyboard

async function settings() {
  await page(5);
  await pic('light-60-settings');
  for (const s of ['alerts', 'chats', 'keys', 'help', 'about']) { await tap('settings-' + s); await wait(60); await pic('light-61-settings-' + s); }
  ok('the version is shown', /MESHDOS \d/.test(text('#set-about')), text('#set-about').slice(0, 40));
  await click('#set-about .credits a'); await toast(/address copied/i);
  await tap('settings-help'); await click('#set-help summary'); ok('help opens', has('#set-help details[open] p'));
  await tap('settings-chats');
  await tap('data-open'); await wait(200);
  await tap('clear-all'); await appears(T('dialog')); await pic('light-62-clear-all'); await key('Escape'); await leaves(T('dialog'));
  for (const s of ['set-autoclock', 'set-autoclock', 'set-history', 'set-history']) { await tap(s); await wait(80); }
  await tap('settings-alerts');
  for (const s of ['set-sound', 'set-sound', 'set-beep', 'set-beep', 'set-flash', 'set-flash']) { await tap(s); await wait(80); }
  ok('switches are back on', ['set-sound', 'set-beep', 'set-flash', 'set-history', 'set-autoclock'].every(s => $(T(s)).checked));
  await click(T('set-notify') + ' [data-value=off]');
  await tap('settings-look');
  await click(T('set-clock') + ' [data-value=true]'); await wait(150);
  ok('24 hours', $(T('set-clock') + ' [data-value=true]').getAttribute('aria-checked') === 'true');
  await click(T('set-clock') + ' [data-value=false]');
  await tap('set-compact'); await click(T('text-size') + ' [data-value="1.25"]'); await wait(200);
  await pic('light-63-large-text');
  await page(1); await pic('light-64-large-chats'); await page(3); await pic('light-65-large-compact-contacts'); await page(4); await pic('light-66-large-radio');
  await page(5); await tap('settings-look'); await click(T('text-size') + ' [data-value="1"]'); await tap('set-compact'); await wait(150);
}
async function search() {
  await key('Ctrl+K'); await appears(T('palette-input')); await pic('light-70-search');
  await put(T('palette-input'), 'fargo'); await wait(100);
  ok('finds a person and a city', /Zoë/.test(text(T('palette-list'))) && /North Dakota/.test(text(T('palette-list'))), text(T('palette-list')));
  await pic('light-71-search-hits'); await key('Escape'); await leaves(T('palette-input'));
  await key('F1'); await wait(150); ok('F1 shows the keys', has(T('page-settings')) && $(T('settings-keys')).getAttribute('aria-current') === 'true');
  await page(1); await key('Ctrl+F'); await wait(100); await key('Ctrl+F'); await wait(100); ok('Ctrl+F goes to the search', document.activeElement === $(T('chat-search')));
  await tap('nav-shrink'); await wait(150); ok('the menu shrinks', $('.shell').dataset.nav === 'icons'); await pic('light-72-small-menu'); await tap('nav-shrink');
  for (const p of ['chats', 'map', 'contacts', 'radio', 'waves', 'settings']) { await tap('nav-' + p); ok('menu ' + p, has(T('page-' + p)) && $(T('nav-' + p)).getAttribute('aria-current') === 'page'); }
  await tap('conn-chip'); await appears(T('disconnect')); await pic('light-73-connection'); await key('Escape');
}

// ------------------------------------------------------------------ the same pages in other looks

const settingsTop = async () => { await page(5); $('.page-settings .scroll').scrollTop = 0; await wait(80); };
async function pages(prefix) {
  await page(1); await openConv('Public'); await wait(150); await pic(prefix + '-1-chats');
  await tap('chat-details-btn'); await wait(100); await pic(prefix + '-1-details'); await key('Escape');
  await page(2); await tiles(); await pic(prefix + '-2-map');
  await tap('map-layers'); await appears(T('layers-panel')); await pic(prefix + '-2-layers'); await key('Escape');
  await put(T('map-search'), 'hilltop'); await appears(T('map-result')); await key('Enter'); await wait(1300); await pic(prefix + '-2-route'); await key('Escape');
  await page(3); await pic(prefix + '-3-contacts');
  await person('Dana'); await pic(prefix + '-3-contact'); await key('Escape'); await noSearch();
  await page(4); await wait(350); await pic(prefix + '-4-radio');
  await tap('rename'); await appears(T('name-input')); await pic(prefix + '-4-dialog'); await key('Escape');
  await click(T('radio-tab') + ' [data-value=packets]'); await wait(100); await click('.packet-row'); await pic(prefix + '-4-packets'); await click(T('radio-tab') + ' [data-value=radio]');
  await settingsTop(); await pic(prefix + '-5-settings');
  await key('Ctrl+K'); await appears(T('palette-input')); await pic(prefix + '-6-search'); await key('Escape');
}
async function narrow(prefix) {
  await page(1);
  if (has(T('chat-back'))) await tap('chat-back');
  await wait(100); await pic(prefix + '-1-list');
  await openConv('Dana'); await wait(100); await pic(prefix + '-1-chat');
  await tap('chat-details-btn'); await wait(100); await pic(prefix + '-1-details'); await key('Escape');
  await tap('chat-back'); ok('back to the list', has(T('conv-list')));
  await page(2); await tiles(); await pic(prefix + '-2-map');
  await put(T('map-search'), 'hilltop'); await appears(T('map-result')); await key('Enter'); await wait(1300); await pic(prefix + '-2-map-panel'); await key('Escape');
  await page(3); await pic(prefix + '-3-contacts');
  await person('Dana'); await pic(prefix + '-3-contact'); await key('Escape'); await noSearch();
  await page(4); await wait(350); await pic(prefix + '-4-radio');
  await click(T('radio-tab') + ' [data-value=packets]'); await wait(100); await pic(prefix + '-4-packets'); await click(T('radio-tab') + ' [data-value=radio]');
  await settingsTop(); await pic(prefix + '-5-settings');
  await key('Ctrl+K'); await appears(T('palette-input')); await pic(prefix + '-6-search'); await key('Escape');
  await tap('conn-chip'); await appears(T('connect-panel')); await pic(prefix + '-7-connection'); await key('Escape');
}

// ------------------------------------------------------------------ the end: restart, offline, connect again

async function end() {
  await page(4);
  await tap('reboot'); await appears(T('dialog')); await pic('light-80-restart'); await tap('confirm-ok');
  await until(() => $('.chip-conn.offline'), 30000, 'the connection to end');
  await appears(T('banner'));
  ok('the banner says what happened', /restart/i.test(text(T('banner'))), text(T('banner')));
  await clearToasts();
  await appears(T('radio-empty')); await pic('light-81-radio-offline');
  await page(1); await pic('light-82-chats-offline');
  await page(2); await wait(300); await pic('light-83-map-offline');
  await page(3); await pic('light-84-contacts-offline');
  await tap('banner-connect'); await appears(T('connect-panel'));
  await until(() => $$(T('radio-row')).length >= 2, 6000, 'radios nearby'); await pic('light-85-connect-again');
  await tap('connect-demo');
  await until(() => $('.chip-conn.ready'), 40000, 'the demo again');
  await leaves(T('connect-popover')); await leaves(T('banner'));
  await page(1); await openConv('Public'); await until(() => $$(T('msg')).length > 0, 8000, 'messages after connecting again');
  await page(4); await click(T('radio-tab') + ' [data-value=packets]'); await until(() => $$('.packet').length > 3, 5000, 'packets of the new connection'); await click(T('radio-tab') + ' [data-value=radio]');
  // clear everything, then leave on purpose
  await page(5); await tap('clear-all'); await confirmIt(); await toast(/All chats are deleted/);
  await tap('conn-chip'); await tap('disconnect'); await until(() => $('.chip-conn.offline'), 5000, 'to be disconnected');
  await page(1); await wait(400); await pic('light-86-empty'); ok('an empty chat says so', has(T('thread-empty')));
}

// ------------------------------------------------------------------ run

const t0 = Date.now(), secs = () => Math.round((Date.now() - t0) / 1000) + ' s';
const part = async (name, fn) => { await log('--- ' + name); await fn(); await log(name + ' done after ' + secs()); };
try {
  await part('start', start);
  await theme('light');
  await part('chats', chats);
  await part('contacts', contacts);
  await part('map', map);
  await part('traces', traces);
  await part('radio', radio);
  await part('settings', settings);
  await part('search and keys', search);
  await part('no answer', noAnswer);
  await theme('dark'); await part('dark', () => pages('dark'));
  await theme('dos-blue'); await part('DOS blue', () => pages('dosblue'));
  await theme('dos-green'); await page(1); await wait(100); await pic('dosgreen-1-chats'); await page(2); await tiles(); await pic('dosgreen-2-map');
  await theme('dos-amber'); await page(3); await wait(100); await pic('dosamber-3-contacts'); await page(4); await wait(200); await pic('dosamber-4-radio');
  await size(480, 800);
  await theme('dos-blue'); await page(1); await wait(150); await pic('narrow-dosblue-1-chats'); await page(4); await wait(150); await pic('narrow-dosblue-4-radio');
  await theme('light'); await part('narrow', () => narrow('narrow'));
  await size(1000, 700); await page(1); await openConv('Public'); await pic('mid-1-chats'); await page(3); await pic('mid-3-contacts'); await page(4); await pic('mid-4-radio');
  await size(1280, 800);
  await part('end', end);
} catch (e) {
  await shot('zz-where-it-stopped');
  faults.push('stopped after ' + secs() + ': ' + (e.stack || e));
}

const rep = await report();
await log('commands answered with a problem: ' + JSON.stringify(rep.problems));
for (const e of rep.errors) faults.push('page error: ' + e);
if (faults.length) throw new Error(faults.length + ' fault(s):\n  ' + faults.join('\n  '));
await log('TOUR OK, ' + secs());
