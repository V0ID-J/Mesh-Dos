// Regions, joining, leaving, hiding. Run: .\tests\try.ps1 -Name channels -Script tests\try-channels.js -App ..\mesh-app-v3\out\app
const T = id => '[data-testid="' + id + '"]';
const $ = s => document.querySelector(s), $$ = s => [...document.querySelectorAll(s)];
const seen = e => !!e && e.getClientRects().length > 0 && getComputedStyle(e).visibility !== 'hidden';
const has = s => seen($(s));
const faults = [];
const ok = (what, good, more) => { if (!good) { faults.push(what); log('FAULT ' + what + (more ? ': ' + String(more).slice(0, 300) : '')); } else log('ok ' + what); };
const appears = (s, ms) => until(() => has(s), ms || 5000, s);
const gone = (s, ms) => until(() => !has(s), ms || 5000, s + ' to go');
const put = (sel, t) => type(sel, t, { replace: true });
const tap = async id => { const e = $(T(id)); if (!e) throw new Error('missing ' + id); e.click(); await wait(100); };
const setVal = async (sel, v) => { const e = $(sel); e.focus(); e.value = v; e.dispatchEvent(new Event('input', { bubbles: true })); await wait(60); };
const openConv = async re => { const c = $$(T('conv')).find(x => re.test(x.innerText)); if (!c) throw new Error('no chat ' + re); c.click(); await wait(250); };
const theme = async id => {
  const N = { light: 'Light', dark: 'Dark', 'dos-blue': 'DOS blue', 'dos-green': 'DOS green', 'dos-amber': 'DOS amber' };
  await key('Ctrl+K'); await appears(T('palette-input')); await put(T('palette-input'), 'Theme: ' + N[id]); await key('Enter');
  await until(() => document.documentElement.dataset.theme === id, 4000, 'theme'); await wait(150);
};

await until(() => document.documentElement.dataset.ready === '1', 15000);
await click(T('start-demo'));
await until(() => document.querySelector('.chip-conn.ready'), 40000);
await key('Ctrl+1'); await wait(500);

const St = await import('./js/store.js'), Br = await import('./js/bridge.js'), CH = await import('./js/channels.js');
const S = St.S;

// ---- name rules
ok('region lower-cases and drops #', CH.normRegion('#WNY').value === 'wny');
ok('region rejects space', !!CH.normRegion('a b').error && !CH.normRegion('a b').value);
ok('region 29 ok, 30 too long', !CH.normRegion('a'.repeat(29)).error && !!CH.normRegion('a'.repeat(30)).error);
ok('channel adds #', CH.normChannel('Test-1').value === '#test-1');
ok('channel 31 bytes with #', !CH.normChannel('a'.repeat(30)).error && !!CH.normChannel('a'.repeat(31)).error);
ok('key hex', CH.keyLooksRight('9cd8fcf22a47333b591d96a2b848b73f') && !CH.keyLooksRight('9cd8fcf22a47333b591d96a2b848b73'));
ok('key base64', CH.keyLooksRight('nNj8/yJHMztZHZaiuEi3Pw==') && !CH.keyLooksRight('abc'));

// ---- stand-in for commands the app may not know yet (scope.set, channel.join, channel.leave)
const probe = await Br.call('scope.set', { conv: 'none', scope: null });
const standIn = /do not know the command/i.test(probe.text);
log('STAND-IN ' + standIn);
const wv = window.chrome.webview, origPost = wv.postMessage.bind(wv);
const seenCmds = [];
if (standIn) {
  const reply = m => setTimeout(() => wv.dispatchEvent(new MessageEvent('message', { data: m })), 20);
  const push = () => reply({ ev: 'conversations', data: S.convs.map(c => ({ ...c })) });
  wv.postMessage = m => {
    const o = typeof m === 'string' ? JSON.parse(m) : m;
    if (o.cmd === 'scope.set') { seenCmds.push(o); const c = S.convs.find(x => x.id === o.args.conv); if (c) { c.scope = o.args.scope; push(); } reply({ id: o.id, ok: !!c, text: c ? '' : 'No such chat.', data: null }); return; }
    if (o.cmd === 'channel.join') { seenCmds.push({ cmd: o.cmd, name: o.args.name, hasKey: !!o.args.key }); const id = 'g:9:' + o.args.name; S.convs.push({ id, title: o.args.name, isChannel: true, channelIndex: 9, key: null, unread: 0, available: true, last: null, lastActivity: 0, maxBytes: 140, scope: null }); push(); reply({ id: o.id, ok: true, text: '', data: { conv: id } }); return; }
    if (o.cmd === 'channel.leave') { seenCmds.push(o); const c = S.convs.find(x => x.id === o.args.conv); if (c) { c.available = false; push(); } reply({ id: o.id, ok: true, text: '', data: null }); return; }
    return origPost(m);
  };
  reply({ ev: 'regions', data: { supported: true, known: true, default: null, defaultSupported: true } });
}
await wait(300);
const SCOPE0 = S.convs.filter(c => c.isChannel).map(c => c.title + '=' + c.scope).join(' ');
log('CHANNELS ' + SCOPE0);

// ---- region tag and dialog
await openConv(/Public/);
await appears(T('scope-tag'));
ok('tag says Everywhere with no choice', /Everywhere/.test($(T('scope-tag')).innerText), $(T('scope-tag')).innerText);
await tap('scope-tag'); await appears(T('scope-dialog') + ', .chan-dialog');
const dlgSel = '.chan-dialog';
ok('dialog has everywhere + picks', has(T('scope-everywhere')) && $$(T('scope-pick')).length >= 5 && !has(T('scope-default')));
await shot('scope-dialog');
await setVal(T('scope-input'), '#WNY ');
ok('input lower-cased, # dropped', $(T('scope-input')).value === 'wny', $(T('scope-input')).value);
await setVal(T('scope-input'), 'bad name');
ok('error shown for a space', /letters, digits/.test($(T('scope-error')).innerText) && $(T('scope-ok')).disabled, $(T('scope-error')).innerText);
await shot('scope-dialog-error');
await setVal(T('scope-input'), 'x'.repeat(30));
ok('error for 30 chars', /29/.test($(T('scope-error')).innerText) && $(T('scope-ok')).disabled);
await setVal(T('scope-input'), '');
$$(T('scope-pick')).find(b => b.dataset.scope === 'wny').click(); await wait(80);
ok('pick marks pressed', $$(T('scope-pick')).find(b => b.dataset.scope === 'wny').getAttribute('aria-pressed') === 'true');
await tap('scope-ok'); await gone(dlgSel);
await until(() => /wny/.test($(T('scope-tag')).innerText), 3000, 'tag wny');
ok('tag shows wny', /wny/.test($(T('scope-tag')).innerText));
ok('recent has wny', S.ui.regionsRecent[0] === 'wny', JSON.stringify(S.ui.regionsRecent));
ok('mini region in list', $$(T('conv')).some(x => /Public/.test(x.innerText) && /wny/.test(x.querySelector('.scope-mini') ? x.querySelector('.scope-mini').innerText : '')));
await shot('tag-and-list');
// menu path, default shown, too old
S.regions = { supported: true, known: true, default: 'us-ny', defaultSupported: true }; St.changed('regions'); await wait(200);
await tap('chat-more'); await tap('scope-menu'); await appears(dlgSel);
ok('default button names the default', has(T('scope-default')) && /us-ny/.test($(T('scope-default')).innerText));
await key('Escape'); await gone(dlgSel);
S.regions = { supported: false, known: true, default: null, defaultSupported: false }; St.changed('regions'); await wait(200);
await tap('scope-tag'); await appears(dlgSel);
ok('too old message', /too old for regions/.test($(dlgSel).innerText) && /1\.12/.test($(dlgSel).innerText) && $(T('scope-ok')).disabled && $(T('scope-input')).disabled);
await shot('scope-too-old');
await key('Escape'); await gone(dlgSel);
S.regions = { supported: true, known: true, default: null, defaultSupported: true }; St.changed('regions'); await wait(150);

// ---- pencil menu and join
await tap('new-chat'); await appears(T('join-channel'));
ok('menu has both items', has(T('new-chat-person')) && has(T('join-channel')));
await shot('new-menu');
await tap('join-channel'); await appears(T('join-dialog') + ', .join');
ok('suggestions and note', $$(T('join-suggest')).length >= 4 && /stored on your radio/.test($('.join').innerText) && /wnymeshcore\.org/.test($('.join').innerText));
ok('join disabled while empty', $(T('join-ok')).disabled);
await shot('join-dialog');
await setVal(T('join-input'), '#Wny Chat');
ok('join error for space', /letters, digits/.test($(T('join-error')).innerText) && $(T('join-ok')).disabled);
await setVal(T('join-input'), 'a'.repeat(31));
ok('join error too long', /31/.test($(T('join-error')).innerText));
$$(T('join-suggest')).find(b => b.dataset.name === '#ny').click(); await wait(100);
ok('suggestion fills name and region', $(T('join-input')).value === 'ny' && $(T('join-scope')).value === 'us-ny', $(T('join-input')).value + ' ' + $(T('join-scope')).value);
$(T('join-keyed')).open = true; await wait(100);
ok('key field is a password field', $(T('join-key')).type === 'password' && $(T('join-key')).autocomplete === 'off');
await setVal(T('join-key-name'), 'Secret Club'); await setVal(T('join-key'), 'nonsense');
ok('bad key refused', /32 hex/.test($(T('join-error')).innerText) && $(T('join-ok')).disabled);
await setVal(T('join-key'), '9cd8fcf22a47333b591d96a2b848b73f');
ok('good key enables join', !$(T('join-ok')).disabled);
await shot('join-keyed');
$(T('join-keyed')).open = false; await wait(100);
ok('key emptied when foldout closes', $(T('join-key')).value === '');
await tap('join-ok'); await gone('.join', 6000);
await until(() => S.convById.has('g:9:#ny') || S.convs.some(c => c.title === '#ny'), 4000, 'new channel');
await wait(500);
ok('joined chat opened', /#ny/.test($('.thread-title').innerText), $('.thread-title') && $('.thread-title').innerText);
ok('region saved for it', (S.convs.find(c => c.title === '#ny') || {}).scope === 'us-ny');
ok('key never in S or log', !JSON.stringify(S.ui).includes('9cd8fcf2'));
await shot('joined');

// ---- keyed join keeps the key out of everything
await tap('new-chat'); await tap('join-channel'); await appears('.join');
$(T('join-keyed')).open = true; await wait(80);
await setVal(T('join-key-name'), 'Meshcore716'); await setVal(T('join-key'), '9cd8fcf22a47333b591d96a2b848b73f');
await tap('join-ok'); await gone('.join', 6000); await wait(400);
ok('keyed channel joined', S.convs.some(c => c.title === 'Meshcore716'));
ok('key not in page state', !JSON.stringify(S.convs).includes('9cd8fcf2') && !JSON.stringify(S.ui).includes('9cd8fcf2') && !$('#toasts').innerText.includes('9cd8'));

// ---- leave
await tap('chat-more'); await tap('leave-channel'); await appears(T('confirm-ok'));
ok('own key warning', /key is gone/.test($('.confirm').innerText) && /hide the chat instead/.test($('.confirm').innerText) && /stay/.test($('.confirm').innerText), $('.confirm').innerText);
await shot('leave-keyed');
await tap('confirm-cancel'); await wait(200);
await openConv(/#ny/);
await tap('chat-more'); await tap('leave-channel'); await appears(T('confirm-ok'));
ok('plain leave text', /taken off your radio/.test($('.confirm').innerText) && !/key is gone/.test($('.confirm').innerText));
await tap('confirm-ok'); await wait(400);
ok('leave command sent', !standIn || seenCmds.some(c => c.cmd === 'channel.leave'));

// ---- hide
await openConv(/Public/);
await tap('chat-more'); await tap('hide-chat'); await wait(300);
ok('hidden chat leaves the list', !$$(T('conv')).some(x => /Public/.test(x.innerText)));
ok('hidden row counts', has(T('hidden-row')) && /Hidden chats \(1\)/.test($(T('hidden-row')).innerText), has(T('hidden-row')) && $(T('hidden-row')).innerText);
await shot('hidden-closed');
await tap('hidden-row'); await wait(200);
ok('hidden group shows it, marked', $$(T('conv')).some(x => /Public/.test(x.innerText) && /Hidden/.test(x.innerText)));
await shot('hidden-open');
await tap('hidden-row'); await wait(200);
ok('group closes', !$$(T('conv')).some(x => /Public/.test(x.innerText)));
await put(T('chat-search'), 'public'); await wait(200);
ok('search finds hidden, marked', $$(T('conv')).some(x => /Public/.test(x.innerText) && /Hidden/.test(x.innerText)));
await put(T('chat-search'), ''); await wait(200);
S.ui.lastConv = (S.convs.find(c => c.title === 'Public') || {}).id;
await tap('hidden-row'); await openConv(/Public/);
await tap('chat-more'); ok('menu offers show again', /Show this chat again/.test($(T('hide-chat')).innerText)); await tap('hide-chat'); await wait(300);
ok('shown again', $$(T('conv')).some(x => /Public/.test(x.innerText)) && !has(T('hidden-row')));
ok('unread total ignores hidden', St.unreadTotal() === S.convs.filter(c => !(S.ui.hidden || {})[c.id]).reduce((n, c) => n + c.unread, 0));

// ---- details
await openConv(/Public/);
await tap('chat-details-btn'); await appears(T('chatter-help'));
ok('details: region row and help', has(T('scope-row')) && /does not filter what you hear/.test($(T('chatter-help')).innerText));
await shot('details');
await tap('scope-details'); await appears('.chan-dialog'); await key('Escape'); await gone('.chan-dialog');

// ---- keyboard and themes and narrow
await key('Escape'); await wait(200);
for (const t of ['dark', 'dos-green']) { await theme(t); await tap('new-chat'); await tap('join-channel'); await appears('.join'); await shot('join-' + t); await key('Escape'); await gone('.join'); }
await theme('light');
await size(480, 800); await wait(500);
await tap('new-chat'); await tap('join-channel'); await appears('.join'); await shot('join-narrow'); await key('Escape'); await gone('.join');
await openConv(/Public/); await wait(300); await shot('thread-narrow');
await tap('scope-tag'); await appears('.chan-dialog'); await shot('scope-narrow'); await key('Escape'); await gone('.chan-dialog');
await size(1280, 800); await wait(300);

if (standIn) wv.postMessage = origPost;
log(faults.length ? 'FAULTS ' + faults.length + ': ' + faults.join(' | ') : 'ALL OK');
