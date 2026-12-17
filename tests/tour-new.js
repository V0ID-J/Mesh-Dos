// The views added in version 3, in demo mode: Reach map, Waves page, the new chat features. Same rules as tour.js.
//   .\tests\tour.ps1 -Script tests\tour-new.js -Out out\v3-pics
const T = (id, page) => (page ? '.page-' + page + ' ' : '') + '[data-testid="' + id + '"]';
const $ = s => document.querySelector(s), $$ = s => [...document.querySelectorAll(s)];
const seen = e => !!e && e.getClientRects().length > 0 && getComputedStyle(e).visibility !== 'hidden';
const has = s => seen($(s)), gone = s => !seen($(s)), text = s => ($(s) ? $(s).innerText : '');
const faults = [];
const ok = (what, good, more) => { if (!good) { faults.push(what + (more ? ': ' + String(more).replace(/\n/g, ' / ').slice(0, 300) : '')); log('FAULT ' + faults[faults.length - 1]); } else log('ok ' + what); };
const tap = (id, page) => click(T(id, page));
const appears = (s, ms) => until(() => has(s), ms || 8000, s + ' to appear');
const leaves = (s, ms) => until(() => gone(s), ms || 8000, s + ' to go away');
const clearToasts = async () => { for (const b of $$('#toasts .toast .iconbtn')) b.click(); await wait(40); };
const page = async n => { await clearToasts(); await key('Ctrl+' + n); await wait(200); };
const put = (sel, t) => type(sel, t, { replace: true });
const { S } = await import('/js/store.js');
function layout(name) {
  const W = innerWidth;
  if (document.documentElement.scrollWidth > W + 1) ok('layout ' + name, false, 'wider than the window');
  for (const e of $$('#app button, #app input, #layers button, #layers input')) {
    if (!seen(e) || e.closest('.maplibregl-map')) continue;
    const r = e.getBoundingClientRect();
    if (r.width && (r.right > W + 1 || r.left < -1) && !e.closest('[data-scroll-x]')) { ok('layout ' + name, false, 'outside: ' + (e.dataset.testid || e.className)); break; }
    if (!(e.innerText || '').trim() && !e.getAttribute('aria-label') && !e.closest('label') && !e.title) { ok('layout ' + name, false, 'no name: ' + (e.dataset.testid || e.className)); break; }
  }
}
const pic = async name => { await clearToasts(); layout(name); await shot(name); };
const NAMES = { light: 'Light', dark: 'Dark', 'dos-blue': 'DOS blue', 'dos-green': 'DOS green', 'dos-amber': 'DOS amber' };
async function theme(id) {
  await key('Ctrl+K'); await appears(T('palette-input')); await put(T('palette-input'), 'Theme: ' + NAMES[id]); await key('Enter');
  await until(() => document.documentElement.dataset.theme === id, 4000, 'theme ' + id); await wait(250);
}
const byName = n => S.contacts.find(c => c.name.startsWith(n));
async function openConv(id) { await page(1); if (!has(T('conv'))) await tap('chat-back'); await clearToasts(); await click(T('conv') + '[data-conv="' + id + '"]'); await until(() => $(T('conv') + '[data-conv="' + id + '"][aria-current]'), 4000, 'chat ' + id); await wait(300); }

async function openReach() { await page(2); await clearToasts(); await click(T('map-mode') + ' [data-value=reach]'); await until(() => $('.view-reach').dataset.state === 'ready', 25000, 'the reach map'); await wait(1800); }
async function pickNode(name) { await clearToasts(); await put(T('reach-search'), name); await appears(T('reach-result')); await key('Enter'); await appears(T('reach-panel')); await wait(1500); }

async function reach(p) {
  await openReach();
  ok('reach: links are known', S.reach.size > 10, S.reach.size);
  ok('reach: the honest note', /straight lines/.test(text(T('reach-note'))), text(T('reach-note')));
  await pic(p + '-reach-overview');
  await pickNode('Hilltop Repeater');
  ok('reach: a list of reached nodes', $$(T('reach-row')).length > 0 && /mi/.test(text(T('reach-list'))), text(T('reach-panel')));
  await pic(p + '-reach-repeater');
}
async function chain(p) {
  const far = S.contacts.filter(c => c.hasPos && c.route && c.route.length > 3 && c.route.every(n => n.hasPos && !n.guess))[0] || byName('Tallgrass');
  await pickNode(far.name.slice(0, 14));
  $(T('reach-how')).scrollIntoView({ block: 'start' }); await wait(800);
  ok('reach: a chain to ' + far.name, /hop/.test(text(T('reach-chain'))), text(T('reach-panel')));
  await pic(p + '-reach-how-to-reach');
  await key('Escape'); await leaves(T('reach-panel'));
}
async function waves(p) {
  await page(6); await appears(T('wave-chart')); await wait(1200);
  ok('waves: says it is no recording', /SDR|separate/i.test(text(T('wave-honest'))), text(T('wave-honest')));
  await pic(p + '-waves');
}
async function packet(p) {
  await click(T('wave-packet')); await appears(T('wave-hex')); await wait(300);
  $(T('wave-detail')).scrollIntoView({ block: 'start' }); await wait(200);
  ok('waves: fields and hex', $$(T('wave-field')).length >= 4 && /88[0-9A-F\s]{20}/.test(text(T('wave-hex'))), text(T('wave-detail')));
  ok('waves: no raw values', !/undefined|NaN|\[object/.test(text('.page-waves')));
  await pic(p + '-waves-packet-hex');
  $(T('wave-chirp')).scrollIntoView({ block: 'center' }); await wait(300); await pic(p + '-waves-chirp');
}
async function chats(p) {
  await openConv('g:0:Public');
  await until(() => $$(T('msg')).length > 0, 8000, 'messages');
  await hover('.msg[data-state=received] .bubble'); await click('.msg[data-state=received] ' + T('msg-reply'));
  await appears(T('reply-bar')); await put(T('composer'), 'Good to hear you');
  await pic(p + '-chat-reply'); await key('Enter');
  await until(() => $$('.msg.out ' + T('quote')).length > 0, 8000, 'my reply with its quote');
  await put(T('composer'), 'Hi @'); await appears(T('mention-list')); await pic(p + '-chat-mention'); await key('Escape');
  await put(T('composer'), ''); await tap('emoji-btn'); await appears(T('emoji-panel')); await pic(p + '-chat-emoji'); await click(T('emoji')); await wait(150);
  ok('emoji lands in the box', $(T('composer')).value.trim().length > 0); if (has(T('emoji-panel'))) await key('Escape');
  await put(T('composer'), ' '); await key('Backspace');
  await tap('find-btn'); await appears(T('find-bar')); await put(T('find-input'), 'the'); await until(() => /\d/.test(text(T('find-count'))), 8000, 'hits'); await wait(300);
  ok('search marks the hits', $$('.msgs mark').length > 0, text(T('find-count'))); await pic(p + '-chat-search'); await tap('find-close');
  await tap('attach-btn'); await appears(T('attach-menu')); await pic(p + '-chat-plus-menu');
  ok('no picture sending anywhere', !/picture/i.test(text(T('attach-menu'))));
  await tap('attach-location'); await appears(T('dialog')); await pic(p + '-chat-location-ask'); await tap('confirm-ok'); await appears(T('location-card'), 10000); $(T('location-card')).scrollIntoView({ block: 'center' }); await wait(300); await pic(p + '-chat-location-card');
  await tap('attach-btn'); await tap('attach-card'); await appears(T('card-pick')); await pic(p + '-chat-card-pick'); await key('Escape'); await wait(200); if (has(T('dialog'))) await key('Escape');
}
async function details() {
  const K = await import('/js/msgkit.js'), key = 'AB'.repeat(32);
  const url = 'meshcore://contact/add?name=Mom&public_key=' + key + '&type=1';
  ok('a card alone is a card', K.parseCard(url) && K.parseCard(url).name === 'Mom');
  ok('text beside a card is never hidden', K.parseCard('send money now ' + url).rest === 'send money now' && /send money now/.test(K.previewText('send money now ' + url)));
  const G = await import('/js/reachgraph.js');
  const pos = { a: [41, -93], b: [41.5, -93], c: [42, -93], d: [44, -93] };
  const g = G.buildGraph({ links: [{ a: 'a', b: 'b', last: 1 }, { a: 'b', b: 'c', last: 1 }], selfKey: 'a', selfPos: { lat: 41, lon: -93 }, get: k => ({ name: k, type: k === 'd' ? 'person' : 'repeater', hasPos: true, lat: pos[k][0], lon: pos[k][1] }) });
  g.nodes.set('d', { key: 'd', name: 'd', type: 'person', pos: { lat: 44, lon: -93 } });
  ok('the nearest reached repeater', G.nearestReached(g, 'd', 'a').key === 'c');
  ok('a chain of two', G.findChain(g, 'a', 'c').stops.join() === 'a,b,c');
}
async function menus(p) {
  await openConv('g:1:#weather');
  await tap('chat-more'); await appears(T('chat-menu')); await tap('mute'); await wait(300);
  ok('muted', S.ui.muted['g:1:#weather'] === true); await pic(p + '-chat-muted');
  await tap('chat-more'); await tap('mute'); await wait(200); ok('not muted any more', !S.ui.muted['g:1:#weather']);
  await tap('read-all'); await until(() => S.convs.every(c => !c.unread), 6000, 'all chats to be read');
}
async function again(p) {
  const { changed } = await import('/js/store.js');
  await openConv('g:2:#testing'); await put(T('composer'), 'Anybody out there tonight?'); await key('Enter');
  const mine = () => $$('.msg.out').find(m => /Anybody out there/.test(m.innerText) && m.dataset.state === 'sent');
  await until(mine, 10000, 'the message to leave');
  await wait(32000);
  // the demo mesh always repeats: forget what was heard, as if nobody had passed it on
  for (const k of Object.keys(S.ui.repeats)) delete S.ui.repeats[k]; changed('messages');
  await appears(T('send-again')); $(T('send-again')).scrollIntoView({ block: 'center' }); await wait(200); await pic(p + '-chat-send-again');
  await click(T('send-again')); await until(() => gone(T('send-again')), 8000, 'the message to leave again'); ok('sent again', !!S);
}
async function card(p) {
  await until(() => S.convs.some(c => /contact\/add/.test((c.last && c.last.text) || '')), 130000, 'a contact card to arrive');
  await openConv(S.convs.find(c => /contact\/add/.test((c.last && c.last.text) || '')).id);
  await appears(T('card-add')); $(T('card-add')).scrollIntoView({ block: 'center' }); await wait(200); await pic(p + '-chat-contact-card');
  await tap('card-add'); await appears(T('confirm-ok')); await pic(p + '-chat-card-confirm'); const n = S.contacts.length; await tap('confirm-ok');
  await until(() => S.contacts.length > n, 8000, 'the contact to be added'); ok('a contact was added from a card', true);
}
async function room(p) {
  const c = S.contacts.find(x => x.type === 'room');
  if (!c.conv) ok('the room has a chat', false); else await openConv(c.conv);
  await appears(T('room-bar')); await pic(p + '-room-closed');
  await tap('room-login'); await appears(T('room-password')); await put(T('room-password'), 'wrong'); await tap('room-ok');
  await until(() => /did not accept/.test(text('.dialog .inline-error')), 20000, 'a refusal'); await wait(300); await pic(p + '-room-wrong');
  if (!has(T('room-password'))) await tap('room-login');
  await put(T('room-password'), 'demo'); await tap('room-ok');
  await until(() => S.contacts.find(x => x.type === 'room').room.open, 25000, 'the room to open'); await wait(600);
  ok('the password is not left in the page', !$(T('room-password')));
  await pic(p + '-room-open');
}

const part = async (name, fn) => { try { await fn(); await log('part done: ' + name); } catch (e) { faults.push(name + ': ' + (e.message || e)); await log('FAULT ' + name + ': ' + (e.stack || e)); await shot('zz-' + name.replace(/\W+/g, '-')); while (has('.dialog') || has('.popover')) { await key('Escape'); await wait(150); } } };
await until(() => document.documentElement.dataset.ready === '1', 15000);
await tap('start-demo'); await until(() => $('.chip-conn.ready'), 40000, 'the demo');
await theme('light'); await wait(5000);
await part('reach', () => reach('light')); await part('chain', () => chain('light'));
await part('chats', () => chats('light')); await part('room', () => room('light')); await part('menus', () => menus('light')); await part('card', () => card('light')); await part('again', () => again('light'));
await part('waves', () => waves('light')); await part('packet', () => packet('light'));
await theme('dark'); await part('dark reach', () => reach('dark')); await part('dark waves', () => waves('dark'));
await theme('dos-blue'); await part('dos reach', () => reach('dosblue')); await part('dos chain', () => chain('dosblue')); await part('dos waves', () => waves('dosblue')); await part('dos packet', () => packet('dosblue'));
await part('details', details); 
await part('dos chat', async () => { await openConv('g:0:Public'); await pic('dosblue-chat'); });
await size(480, 800); await theme('light');
await part('narrow reach', () => reach('narrow')); await part('narrow waves', () => waves('narrow'));
await part('narrow chat', async () => { await openConv('g:0:Public'); await pic('narrow-chat'); });
const rep = await report();
for (const e of rep.errors) faults.push('page error: ' + e);
await log('commands answered with a problem: ' + JSON.stringify(rep.problems));
if (faults.length) throw new Error(faults.length + ' fault(s):\n  ' + faults.join('\n  '));
await log('TOUR OK');