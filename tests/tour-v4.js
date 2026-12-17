// What version 4 added, in demo mode: regions, joining, leaving and hiding channels, my location. Same rules as tour.js.
//   .\tests\tour.ps1 -Script tests\tour-v4.js -Out out\v4-pics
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

const conv = title => S.convs.find(c => c.title === title);
const menuItem = async id => { await tap('chat-more'); await appears(T('chat-menu')); await tap(id); };

async function scope(p) {
  await openConv('g:0:Public');
  ok('scope: everywhere at first', /everywhere/i.test(text(T('scope-tag'))), text(T('scope-tag')));
  await menuItem('scope-menu'); await appears(T('scope-input')); await pic(p + '-scope-dialog');
  await put(T('scope-input'), 'w ny!'); await wait(150);
  ok('scope: a wrong name is refused', text(T('scope-error')).length > 5, text(T('scope-error'))); await pic(p + '-scope-wrong');
  await put(T('scope-input'), 'WNY'); await wait(150); await tap('scope-ok');
  await until(() => conv('Public').scope === 'wny', 6000, 'the region of Public'); await wait(300);
  ok('scope: the tag shows it', /wny/.test(text(T('scope-tag'))), text(T('scope-tag')));
  await put(T('composer'), 'Hello Western New York'); await key('Enter');
  const mine = t => $$('.msg.out').find(m => m.innerText.includes(t));
  await until(() => mine('Hello Western') && mine('Hello Western').dataset.state === 'sent', 10000, 'the message to leave');
  await until(() => /Heard \d/.test(mine('Hello Western').innerText), 12000, 'repeats from repeaters with that region');
  ok('scope: repeaters with the region passed it on', true); await pic(p + '-scope-sent');
}
async function join(p) {
  await page(1); await tap('new-chat'); await appears(T('join-channel')); await pic(p + '-new-menu'); await tap('join-channel');
  await appears(T('join-input')); await pic(p + '-join-dialog');
  await click(T('join-suggest') + '[data-name="#wny"]'); await wait(200); await pic(p + '-join-wny'); await tap('join-ok');
  await until(() => conv('#wny') && conv('#wny').available, 10000, 'the channel #wny'); await until(() => conv('#wny').scope === 'wny', 6000, 'its region');
  await until(() => /#wny/.test(text('.thread-title h2')), 6000, 'the chat to open'); await wait(400);
  ok('join: Public is still there', conv('Public').available); await pic(p + '-joined-wny');
  await put(T('composer'), 'Hi from the south side'); await key('Enter'); await until(() => $$('.msg.out').some(m => /south side/.test(m.innerText) && m.dataset.state === 'sent'), 10000, 'the message');
}
async function keyed() {
  await tap('new-chat'); await tap('join-channel'); await appears(T('join-input')); await tap('join-keyed');
  await put(T('join-key-name'), 'Club'); await put(T('join-key'), '0f1e2d3c4b5a69788796a5b4c3d2e1f0'); await tap('join-ok');
  await until(() => conv('Club'), 10000, 'the channel with a key'); await wait(300);
  ok('join: the key is nowhere in the page', !document.body.innerHTML.includes('0f1e2d3c') && !JSON.stringify(S.ui).includes('0f1e2d3c') && !$$('input').some(i => i.value.includes('0f1e2d3c')));
}
async function leave(p) {
  await openConv(conv('Club').id); await menuItem('leave-channel'); await appears(T('dialog')); await pic(p + '-leave-keyed'); await tap('confirm-ok');
  await until(() => !conv('Club') || !conv('Club').available, 8000, 'the channel to be gone');
  await openConv(conv('#wny').id); await menuItem('leave-channel'); await appears(T('dialog')); await pic(p + '-leave'); await tap('confirm-cancel'); await leaves(T('dialog'));
  ok('leave: cancel keeps it', conv('#wny').available);
  // leave it for real and come back: the messages are still there
  const id = conv('#wny').id; await openConv(id); await menuItem('leave-channel'); await appears(T('dialog')); await tap('confirm-ok'); await until(() => !conv('#wny').available, 8000, 'to have left #wny'); await wait(300);
  ok('leave: the messages can still be read', /south side/.test(text(T('messages')))); await pic(p + '-left');
  await tap('new-chat'); await tap('join-channel'); await appears(T('join-input')); await put(T('join-input'), 'wny'); await wait(150); ok('join: no region is chosen by itself', $(T('join-scope')).value === ''); await tap('join-ok');
  await until(() => conv('#wny').available, 8000, 'to be back in #wny'); await wait(400);
  ok('join: back in the same chat, an old region does not sneak back', conv('#wny').id === id && !conv('#wny').scope && /south side/.test(text(T('messages'))));
}
async function hide(p) {
  const id = conv('#hikers').id; await openConv(id); await menuItem('hide-chat'); await wait(400);
  ok('hide: gone from the list', !$(T('conv') + '[data-conv="' + id + '"]') && has(T('hidden-row'))); await pic(p + '-hidden');
  await tap('hidden-row'); await appears(T('conv') + '[data-conv="' + id + '"]'); await pic(p + '-hidden-open');
  await click(T('conv') + '[data-conv="' + id + '"]'); await wait(300); await menuItem('hide-chat'); await wait(400); ok('hide: back again', !S.ui.hidden[id]);
}
async function location(p) {
  await page(4); await appears(T('card-location')); $(T('card-location')).scrollIntoView({ block: 'center' }); await wait(200); await pic(p + '-location-card');
  await tap('loc-edit'); await appears(T('loc-map')); await wait(1800);
  await put(T('loc-search'), 'buffalo'); await appears(T('loc-place')); await key('Enter'); await wait(1800); await pic(p + '-location-map');
  await put(T('loc-lat'), '99'); await wait(150); ok('location: 99 is refused', text(T('loc-error')).length > 5); 
  await put(T('loc-lat'), '42.8864, -78.8784'); await wait(900); ok('location: both numbers in one go', $(T('loc-lon')).value === '-78.8784', $(T('loc-lon')).value);
  await tap('loc-fuzzy'); await wait(300); ok('location: rounded', $(T('loc-lat')).value === '42.89', $(T('loc-lat')).value);
  await tap('loc-ok'); await appears(T('confirm-ok')); await pic(p + '-location-confirm'); await tap('confirm-ok');
  await until(() => S.self && Math.abs(S.self.lat - 42.89) < 1e-6, 8000, 'the new place'); await wait(400); await pic(p + '-location-set');
  const was = S.self.shareLoc; await tap('loc-share'); await appears(T('confirm-ok')); await tap('confirm-ok'); await until(() => S.self.shareLoc === !was, 8000, 'the switch');
  ok('location: sharing can be changed', true);
  await tap('loc-clear'); await appears(T('confirm-ok')); await tap('confirm-ok'); await until(() => !S.self.lat, 8000, 'no location'); ok('location: cleared', true);
}
async function region(p) {
  await page(5); await tap('settings-regions'); await wait(200);
  await click(T('region-pick') + '[data-region=us-ny]'); await pic(p + '-default-region'); await tap('region-save'); await appears(T('confirm-ok')); await pic(p + '-default-confirm'); await tap('confirm-ok');
  await until(() => S.regions.default === 'us-ny', 8000, 'the default region');
  await openConv('g:1:#weather'); ok('region: channels without a choice show the default', /us-ny/.test(text(T('scope-tag'))), text(T('scope-tag'))); await pic(p + '-default-tag');
  await page(5); await tap('settings-regions'); await tap('region-none'); await tap('region-save'); await appears(T('confirm-ok')); await tap('confirm-ok'); await until(() => !S.regions.default, 8000, 'everywhere again');
}

async function seeScopes(p) {
  await openConv('g:0:Public');
  const have = () => new Set($$(T('msg-scope')).map(e => e.dataset.scope));
  await until(() => have().size >= 2 && have().has('*'), 150000, 'messages with and without a region in Public');
  const n = $$('.msg.in').length; await pic(p + '-scopes-in-chat');
  ok('scopes: the tag explains itself', /Sent with/.test($(T('msg-scope') + ':not(.none)').title || ''), $(T('msg-scope')).title);
  await tap('only-btn'); await appears(T('only-menu')); await pic(p + '-scopes-menu');
  const one = [...have()].find(s => s !== '*' && s !== '?') || '*';
  await tap('only-' + (one === '*' ? 'none' : one)); await appears(T('only-bar')); await wait(300);
  ok('scopes: only ' + one, $$('.msg.in').length < n && $$('.msg.in ' + T('msg-scope')).every(e => e.dataset.scope === one) && $$('.msg.in').length === $$('.msg.in ' + T('msg-scope')).length, text(T('only-bar')));
  await pic(p + '-scopes-only'); await tap('only-off'); await wait(200); ok('scopes: all again', $$('.msg.in').length >= n && gone(T('only-bar')));
  await click('.msg.in .bubble'); await hover('.msg.in .bubble'); await click('.msg.in .msg-tools button:last-child'); await appears(T('msg-details')); ok('scopes: the details name the region', /Region/.test(text(T('msg-details')))); await pic(p + '-scopes-details'); await key('Escape');
  await page(6); await appears(T('wave-scopes')); $(T('wave-scopes')).scrollIntoView({ block: 'center' }); await wait(400);
  ok('scopes: Waves counts them', $$(T('wave-scope')).length >= 2 && /%/.test(text(T('wave-scopes'))), text(T('wave-scopes'))); await pic(p + '-scopes-heard');
  await page(5); await tap('settings-regions'); await wait(200); await put(T('known-input'), 'secret-valley'); await tap('known-add'); await wait(300);
  ok('scopes: a name can be added', S.ui.regionsKnown.includes('secret-valley') && has(T('known-remove') + '[data-region=secret-valley]')); $(T('regions-known')).scrollIntoView({ block: 'center' }); await wait(200); await pic(p + '-regions-known');
  await put(T('known-input'), 'no good!'); await tap('known-add'); ok('scopes: a wrong name is refused', text(T('known-error')).length > 5);
}

const part = async (name, fn) => { try { await fn(); await log('part done: ' + name); } catch (e) { faults.push(name + ': ' + (e.message || e)); await log('FAULT ' + name + ': ' + (e.stack || e)); await shot('zz-' + name.replace(/\W+/g, '-')); for (let i = 0; i < 5 && (has('.dialog') || has('.popover')); i++) { await key('Escape'); await wait(200); } } };
await until(() => document.documentElement.dataset.ready === '1', 15000);
await tap('start-demo'); await until(() => $('.chip-conn.ready'), 40000, 'the demo'); await theme('light'); await wait(1500);
await part('scope', () => scope('light')); await part('join', () => join('light')); await part('keyed', keyed); await part('leave', () => leave('light')); await part('hide', () => hide('light'));
await part('location', () => location('light')); await part('region', () => region('light')); await part('see scopes', () => seeScopes('light'));
await theme('dos-blue'); await part('dos', async () => { await openConv(conv('#wny').id); await tap('scope-tag'); await appears(T('scope-input')); await pic('dosblue-scope'); await key('Escape'); await page(4); $(T('card-location')).scrollIntoView({ block: 'center' }); await pic('dosblue-location'); await openConv('g:0:Public'); await pic('dosblue-scopes-in-chat'); await page(6); $(T('wave-scopes')).scrollIntoView({ block: 'center' }); await wait(300); await pic('dosblue-scopes-heard'); });
await size(480, 800); await theme('light');
await part('narrow', async () => { await openConv('g:0:Public'); await pic('narrow-scopes-in-chat'); await tap('chat-back'); await openConv(conv('#wny').id); await pic('narrow-chat'); await tap('scope-tag'); await appears(T('scope-input')); await pic('narrow-scope'); await key('Escape'); await wait(200); await tap('chat-back'); await tap('new-chat'); await tap('join-channel'); await appears(T('join-input')); await pic('narrow-join'); await key('Escape'); });
const rep = await report();
for (const e of rep.errors) faults.push('page error: ' + e);
await log('commands answered with a problem: ' + JSON.stringify(rep.problems));
if (faults.length) throw new Error(faults.length + ' fault(s):\n  ' + faults.join('\n  '));
await log('TOUR OK');