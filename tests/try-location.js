// My location card, the picker and the Regions settings. Run: .\tests\try.ps1 -Name location -Script tests\try-location.js -App ..\mesh-app-v3\out\app
// Commands loc.* and region.default may not exist in the app yet: a stand-in answers them here and says so in the log.
const T = id => '[data-testid="' + id + '"]';
const $ = s => document.querySelector(s), $$ = s => [...document.querySelectorAll(s)];
const bad = [];
const ok = (w, g, m) => { if (!g) { bad.push(w); log('FAULT ' + w + (m ? ': ' + String(m).slice(0, 300) : '')); } };
await until(() => document.documentElement.dataset.ready === '1', 15000);
await click(T('start-demo'));
await until(() => document.querySelector('.chip-conn.ready'), 40000);
const { S } = await import('/js/store.js');
const { go } = await import('/js/nav.js');
const wv = window.chrome && window.chrome.webview;
const calls = [];
const ev = (e, d) => wv.dispatchEvent(new MessageEvent('message', { data: { ev: e, data: d } }));
if (wv) {
  const real = wv.postMessage.bind(wv);
  const reply = (id, ok, text, data) => wv.dispatchEvent(new MessageEvent('message', { data: { id, ok, text, data } }));
  try {
    wv.postMessage = m => {
      if (/^(loc\.|region\.)/.test(m.cmd)) {
        calls.push(m.cmd + ' ' + JSON.stringify(m.args)); log('stand-in ' + m.cmd + ' ' + JSON.stringify(m.args));
        const me = () => ({ ...S.self });
        if (m.cmd === 'loc.set') ev('self', { ...me(), lat: m.args.lat, lon: m.args.lon });
        if (m.cmd === 'loc.clear') ev('self', { ...me(), lat: 0, lon: 0 });
        if (m.cmd === 'loc.share') ev('self', { ...me(), shareLoc: m.args.on });
        if (m.cmd === 'region.default') ev('regions', { supported: true, known: true, default: m.args.name, defaultSupported: true });
        reply(m.id, true, '', null);
      } else real(m);
    };
    log('stand-in installed');
  } catch (e) { log('no stand-in: ' + e.message); }
  ev('self', { ...S.self, lat: 0, lon: 0, shareLoc: false });
  ev('regions', { supported: true, known: true, default: null, defaultSupported: true });
  ev('device', { ...S.device, gps: true });
}
await wait(300);
await key('Ctrl+4'); await wait(600);
const card = () => $(T('card-location'));
ok('card', !!card());
ok('no location text', /No location set/.test(card().innerText), card() && card().innerText);
ok('gps text', /GPS of your radio is on/.test(card().innerText));
ok('no clear', !$(T('loc-clear')));
await shot('loc-1-card-empty');
// open the editor
await click(T('loc-edit'));
await until(() => $(T('loc-map')), 3000, 'dialog');
await wait(2500);
await shot('loc-2-picker-start');
const lat = T('loc-lat'), lon = T('loc-lon');
ok('start without pin', $(lat).value === '', $(lat).value);
await type(lat, '42.8864, -78.8784', { replace: true }); await wait(900);
ok('pair split', $(lat).value === '42.8864' && $(lon).value === '-78.8784', $(lat).value + ' | ' + $(lon).value);
ok('pin drawn', !!$('.lp-pin'));
await shot('loc-3-picker-pin');
await type(lat, '95', { replace: true }); await wait(100);
ok('range error', /between -90 and 90/.test($(T('loc-error')).innerText), $(T('loc-error')).innerText);
await type(lat, '0', { replace: true }); await type(lon, '0', { replace: true }); await wait(100);
ok('zero refused', /0, 0/.test($(T('loc-error')).innerText), $(T('loc-error')).innerText);
await type(lat, '42.8864 N', { replace: true }); await type(lon, '78.8784 W', { replace: true }); await wait(300);
ok('letters', $(lon).value === '78.8784 W' && !$(T('loc-error')).innerText, $(T('loc-error')).innerText);
await type(lat, '42.88641234', { replace: true }); await wait(100);
await click(T('loc-fuzzy')); await wait(300);
ok('fuzzy rounds', $(lat).value === '42.89' && $(lon).value === '-78.88', $(lat).value + ' ' + $(lon).value);
// search
await type(T('loc-search'), 'roch', { replace: true }); await wait(200);
ok('search results', $$(T('loc-place')).length > 0);
await shot('loc-4-search');
await click(T('loc-place')); await wait(800);
ok('city picked', Math.abs(parseFloat($(lat).value) - 43.157) < .01, $(lat).value);
await click(T('loc-middle')); await wait(300);
ok('middle sets', $(lat).value !== '');
await shot('loc-5-middle');
await click(T('loc-ok'));
await until(() => $(T('confirm-ok')), 3000, 'confirm');
log($('.dialog.confirm').innerText.replace(/\n+/g, ' | '));
ok('confirm says nobody sees', /nobody else will see/.test($('.dialog.confirm').innerText));
await shot('loc-6-confirm');
await click(T('confirm-ok')); await wait(700);
ok('set call', calls.some(c => c.startsWith('loc.set')), calls.join(' ; '));
ok('card shows place', /\d+\.\d{5}/.test(card().innerText), card().innerText);
ok('clear exists', !!$(T('loc-clear')));
await shot('loc-7-card-set');
// share
await click(T('loc-share')); await until(() => $(T('confirm-ok')), 3000, 'share confirm'); await click(T('confirm-ok')); await wait(500);
ok('share call', calls.some(c => c.startsWith('loc.share {"on":true')), calls.join(' ; '));
// last known
S.ui.lastLoc = { lat: 40.1, lon: -75.2 };
await click(T('loc-edit')); await wait(1200);
ok('last known button', !!$(T('loc-last')));
await click(T('loc-last')); await wait(300);
ok('last used', $(lat).value === '40.1', $(lat).value);
await key('Escape'); await wait(300);
ok('closed', !$('.locpick'));
// clear
await click(T('loc-clear')); await until(() => $(T('confirm-ok')), 3000, 'clear confirm'); await click(T('confirm-ok')); await wait(500);
ok('clear call', calls.some(c => c.startsWith('loc.clear')), calls.join(' ; '));
// themes and narrow of the picker
for (const th of ['dark', 'dos-green', 'dos-blue', 'dos-amber', 'light']) {
  document.documentElement.dataset.theme = th; await wait(200);
  if (th === 'dark' || th === 'dos-green') { await click(T('loc-edit')); await wait(1800); await shot('loc-8-picker-' + th); await key('Escape'); await wait(300); }
}
await size(480, 800); await wait(500);
await shot('loc-9-card-narrow');
await click(T('loc-edit')); await wait(1800); await shot('loc-10-picker-narrow');
await key('Escape'); await wait(300);
await size(1280, 800);
// regions
go('settings', { section: 'regions' }); await wait(700);
ok('regions section', !!$(T('settings-regions')) && !!$('#set-regions'));
ok('default shown', /Everywhere/.test($(T('region-default')).innerText));
await shot('loc-11-regions');
await click(T('region-pick') + '[data-region="wny"]'); await wait(100);
ok('pick fills', $(T('region-input')).value === 'wny');
await type(T('region-input'), '#Bad Name', { replace: true }); await wait(100);
ok('hash error', /# sign/.test($(T('region-error')).innerText), $(T('region-error')).innerText);
await type(T('region-input'), 'Us-NY', { replace: true }); await wait(100);
ok('lowercase', $(T('region-input')).value === 'us-ny' && !$(T('region-error')).innerText, $(T('region-input')).value);
await shot('loc-12-regions-typed');
await click(T('region-save')); await until(() => $(T('confirm-ok')), 3000, 'region confirm');
log($('.dialog.confirm').innerText.replace(/\n+/g, ' | '));
await click(T('confirm-ok')); await wait(600);
ok('region call', calls.some(c => c === 'region.default {"name":"us-ny"}'), calls.join(' ; '));
ok('default updated', $(T('region-default')).innerText === 'us-ny', $(T('region-default')).innerText);
await click(T('region-none')); await click(T('region-save')); await until(() => $(T('confirm-ok')), 3000); await click(T('confirm-ok')); await wait(500);
ok('region null', calls.some(c => c === 'region.default {"name":null}'), calls.join(' ; '));
// too old
if (wv) { ev('regions', { supported: true, known: false, default: null, defaultSupported: false }); await wait(300); ok('too old', /1\.15/.test($('#set-regions').innerText)); await shot('loc-13-regions-old'); }
for (const th of ['dark', 'dos-amber']) { document.documentElement.dataset.theme = th; await wait(200); await shot('loc-14-regions-' + th); }
document.documentElement.dataset.theme = 'light';
await size(480, 800); await wait(400); go('settings', { section: 'regions' }); await wait(500); await shot('loc-15-regions-narrow'); await size(1280, 800);
log('calls: ' + calls.join(' ; '));
if (bad.length) throw new Error(bad.join('; '));
