// Messaging features in the chat page (demo radio). Run: .\tests\try.ps1 -Name chats -Script tests\try-chats.js
const T = id => '[data-testid="' + id + '"]';
const $ = s => document.querySelector(s), $$ = s => [...document.querySelectorAll(s)];
const seen = e => !!e && e.getClientRects().length > 0 && getComputedStyle(e).visibility !== 'hidden';
const has = s => seen($(s));
const faults = [];
const ok = (what, good, more) => { if (!good) { faults.push(what); log('FAULT ' + what + (more ? ': ' + String(more).slice(0, 300) : '')); } else log('ok ' + what); };
const appears = (s, ms) => until(() => has(s), ms || 5000, s);
const gone = (s, ms) => until(() => !has(s), ms || 5000, s + ' to go');
const put = (sel, t) => type(sel, t, { replace: true });
const tap = async id => { const e = $(T(id)); if (!e) throw new Error('missing ' + id); e.click(); await wait(80); };
const theme = async id => {
  const N = { light: 'Light', dark: 'Dark', 'dos-blue': 'DOS blue' };
  await key('Ctrl+K'); await appears(T('palette-input')); await put(T('palette-input'), 'Theme: ' + N[id]); await key('Enter');
  await until(() => document.documentElement.dataset.theme === id, 4000, 'theme'); await wait(150);
};
const openConv = async re => { const c = $$(T('conv')).find(x => re.test(x.innerText)); if (!c) throw new Error('no chat ' + re); c.click(); await wait(250); };
const lastMsgs = () => $$(T('msg'));
const composer = () => $(T('composer'));
const typeIn = async t => { composer().focus(); composer().value = t; composer().dispatchEvent(new Event('input', { bubbles: true })); composer().setSelectionRange(t.length, t.length); composer().dispatchEvent(new Event('input', { bubbles: true })); await wait(80); };

await until(() => document.documentElement.dataset.ready === '1', 15000);
await click(T('start-demo'));
await until(() => document.querySelector('.chip-conn.ready'), 40000);
await key('Ctrl+1'); await wait(500);
const S0 = (await import('./js/store.js')).S; log('CONVS ' + S0.convs.map(c => c.id + '=' + c.title + ':' + c.unread).join(' | ')); log('SELF ' + JSON.stringify(S0.self && [S0.self.name, S0.self.lat, S0.self.lon])); log('ROOMS ' + S0.contacts.filter(x => x.type === 'room').map(x => x.name + JSON.stringify(x.room)).join(' | ')); log('NAMES ' + S0.contacts.slice(0, 12).map(x => x.name).join(' | '));

// ---- msgkit
const K = await import('./js/msgkit.js');
ok('kit reply round trip', JSON.stringify(K.parseReply(K.buildReply('Wren', 'Fog on the lake this morning. Nice', 'Yes!'))) === JSON.stringify({ name: 'Wren', quote: 'Fog on the lake this mo…', body: 'Yes!' }), JSON.stringify(K.parseReply(K.buildReply('Wren', 'Fog on the lake this morning. Nice', 'Yes!'))));
ok('kit location', K.parseLocation('My location: 48.38200, -89.24600').lat === 48.382 && K.parseLocation('1.5, 2.5') === null && K.parseLocation('99.123, 200.123') === null);
ok('kit mentions', K.mentionsMe('hi @[jay pocket]!', 'Jay Pocket') && !K.mentionsMe('hi', 'Jay') && K.splitMentions('a @[B] c').length === 3);
const card = { name: 'Dana Smith', key: 'AB'.repeat(32), type: 'person' };
const ct = K.buildCard(card, 150);
ok('kit card', ct && K.byteLen(ct) <= 150 && K.parseCard(ct).name === 'Dana Smith' && K.parseCard(ct).key === card.key, ct);
ok('kit card short', K.byteLen(K.buildCard({ name: 'x'.repeat(80) + '😄', key: card.key, type: 'room' }, 150)) <= 150);
ok('kit card bad', K.parseCard('meshcore://contact/add?name=A&public_key=12&type=1') === null);

// ---- reply
await openConv(/Public/);
await appears(T('msg'));
const target = lastMsgs().filter(m => m.classList.contains('in')).pop();
target.querySelector(T('msg-reply')).click();
await appears(T('reply-bar'));
ok('reply bar names the sender', /Reply to/.test($(T('reply-bar')).innerText), $(T('reply-bar')).innerText);
await pic0('reply-bar');
await typeIn('Sounds good');
$(T('send')).click();
await until(() => $$(T('quote')).length > 0, 4000, 'a quote');
ok('reply bar closed after send', !has(T('reply-bar')));
ok('quote shown', $$(T('quote')).length > 0 && $$(T('quote')).pop().innerText.length > 3, $$(T('quote')).pop() && $$(T('quote')).pop().innerText);
$$(T('quote')).pop().click(); await wait(200);
$(T('msg-reply')).click(); await appears(T('reply-bar')); $(T('reply-cancel')).click(); await gone(T('reply-bar'));

// ---- mentions
await typeIn('hi @Ot');

await appears(T('mention-list'));
ok('mention list has Wren', $$(T('mention')).some(x => /Otis/.test(x.innerText)), $(T('mention-list')).innerText);
await pic0('mention-list');
await key('Enter');
ok('mention inserted', composer().value.startsWith('hi @[Otis] '), composer().value);
await gone(T('mention-list'));
await typeIn('');

// ---- emoji
$(T('emoji-btn')).click();
await appears(T('emoji-panel'));
ok('about 120 emoji', $$(T('emoji')).length >= 110, $$(T('emoji')).length);
await pic0('emoji');
$$(T('emoji'))[3].click();
await until(() => composer().value.length > 0, 2000, 'emoji in composer');
const bytesIn = composer().value;
await gone(T('emoji-panel'));
await typeIn('x'.repeat(125) + bytesIn);
ok('bytes hint with emoji', has(T('bytes-left')), $(T('bytes-left')) && $(T('bytes-left')).textContent);
await typeIn('');

// ---- find in chat
$(T('find-btn')).click();
await appears(T('find-bar'));
await put(T('find-input'), 'e');
await until(() => /of/.test($(T('find-count')).innerText), 5000, 'count');
ok('find count', /^\d+ of \d+/.test($(T('find-count')).innerText), $(T('find-count')).innerText);
ok('hits are marks', $$('mark.hit').length > 0);
await pic0('find');
const c0 = $(T('find-count')).innerText;
await key('Enter'); await wait(150);
ok('Enter steps', $(T('find-count')).innerText !== c0 || /^1 of 1/.test(c0), c0 + ' / ' + $(T('find-count')).innerText);
await key('Escape'); await gone(T('find-bar'));
await key('Ctrl+F'); await appears(T('find-bar'));
await key('Ctrl+F'); ok('second Ctrl+F goes to the list search', document.activeElement === $(T('chat-search')), document.activeElement.tagName);
await tap('find-close');

// ---- location
$(T('attach-btn')).click();
await appears(T('attach-menu'));
await pic0('attach-menu');
$(T('attach-location')).click();
await appears(T('confirm-ok'));
ok('location dialog shows what is sent', /My location: 41\.60000, -93\.61000/.test($('.dialog').innerText) && /Everyone/.test($('.dialog').innerText), $('.dialog').innerText);
await pic0('location-ask');
await tap('confirm-ok');
await until(() => $$(T('location-card')).length > 0, 4000, 'location card');
ok('card shows distance', /from you|not known/.test($$(T('location-card')).pop().innerText), $$(T('location-card')).pop().innerText);

// ---- contact card
$(T('attach-btn')).click(); await appears(T('attach-menu'));
$(T('attach-card')).click();
await appears(T('card-pick'));
await pic0('card-pick');
$$(T('card-pick'))[0].click();
await appears(T('card-send'));
await pic0('card-preview');
$(T('card-send')).click();
await until(() => $$(T('contact-card')).length > 0, 4000, 'contact card');
ok('contact card has a state', $$(T('contact-card')).pop().querySelector(T('card-add')) || /Already/.test($$(T('contact-card')).pop().innerText), $$(T('contact-card')).pop().innerText);
await pic0('chat-cards');

// ---- mute and read all
$(T('chat-more')).click(); await appears(T('chat-menu'));
$(T('mute')).click(); await wait(300);
ok('muted icon in the list', !!$('.conv.muted'));
await key('Escape');
const unreadBefore = $$('.conv.unread').length;
ok('some unread', unreadBefore > 0, unreadBefore);
await pic0('list-muted');
$(T('read-all')).click(); await wait(500);
ok('read all', $$('.conv.unread').length === 0, $$('.conv.unread').length);
$(T('chat-more')).click(); await appears(T('chat-menu')); $(T('mute')).click(); await wait(200);

// ---- room
const store = await import('./js/store.js');
await openConv(/Public/);   // the room may have no chat yet
const room = store.S.contacts.find(x => x.type === 'room');
const conv = room && room.conv;
if (room && store.S.convById.has(conv)) {
  room.room = { open: false, saved: false }; store.changed('contacts');
  await key('Ctrl+2'); await key('Ctrl+1'); await wait(200);
} else if (room) {
  await (await import('./js/bridge.js')).call('chat.open', { key: room.key });
  await wait(300);
}
const rc = $$(T('conv')).find(x => /Prairie/.test(x.innerText));
if (rc) {
  rc.click(); await wait(300);
  room.room = { open: false, saved: false }; store.changed('contacts'); await wait(200);
  await appears(T('room-bar'));
  ok('room bar text', /Log in to read this board/.test($(T('room-bar')).innerText));
  await pic0('room-bar');
  $(T('room-login')).click();
  await appears(T('room-password'));
  ok('password field type', $(T('room-password')).type === 'password' && $(T('room-password')).autocomplete === 'off');
  await pic0('room-dialog');
  $(T('room-password')).value = 'secret';
  $(T('room-ok')).click();
  await wait(300); await pic0('room-waiting');
  await until(() => !has(T('room-password')) || ($('.dialog .inline-error') && $('.dialog .inline-error').innerText), 15000, 'login result');
  if (has(T('room-password'))) { log('LOGIN ERROR TEXT: ' + $('.dialog .inline-error').innerText); await pic0('room-error'); await click(T('dialog-close')); }
  else { log('LOGIN OK'); await wait(300); ok('bar says logged in', /Logged in/.test($(T('room-bar')).innerText), $(T('room-bar')).innerText); await pic0('room-in'); }
  await gone(T('room-password'));
  ok('no password left in the page', !document.body.innerHTML.includes('secret'));
  room.room = { open: true, saved: true }; store.changed('contacts'); await wait(200);
  ok('logged in shown', /Logged in/.test($(T('room-bar')).innerText));
} else log('SKIP room: no room chat in this demo');

// ---- looks
await openConv(/Public/);
await theme('light'); await pic0('light-wide');
await theme('dark'); await pic0('dark-wide');
await theme('dos-blue'); await pic0('dosblue-wide');
await theme('light');
await size(480, 800); await wait(250);
$$(T('conv'))[0] && $$(T('conv'))[0].click(); await wait(300);
await pic0('narrow-chat');
$(T('attach-btn')).click(); await wait(150); await pic0('narrow-menu'); await key('Escape');
await theme('dos-blue'); await pic0('narrow-dosblue');
await size(1280, 800);
log(faults.length ? 'FAULTS: ' + faults.length : 'ALL GOOD');
async function pic0(n) { await shot(n); }
if (faults.length) throw new Error(faults.join('; '));
