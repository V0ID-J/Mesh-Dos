// Waves page in demo mode. Run: .\tests\try.ps1 -Name waves -Script tests\try-waves.js
const T = id => '[data-testid="' + id + '"]';
const $ = s => document.querySelector(s), $$ = s => [...document.querySelectorAll(s)];
const faults = [];
const ok = (what, good, more) => { if (!good) { faults.push(what); log('FAULT ' + what + (more ? ': ' + more : '')); } };
const THEME = { light: 'Light', dark: 'Dark', 'dos-blue': 'DOS blue', 'dos-green': 'DOS green', 'dos-amber': 'DOS amber' };
async function theme(id) {
  await key('Ctrl+K'); await until(() => $(T('palette-input')), 4000);
  await type(T('palette-input'), 'Theme: ' + THEME[id], { replace: true });
  await key('Enter');
  await until(() => document.documentElement.dataset.theme === id, 4000, 'theme ' + id);
  await wait(250);
}
await until(() => document.documentElement.dataset.ready === '1', 15000);
await click(T('start-demo'));
await until(() => document.querySelector('.chip-conn.ready'), 40000);
await key('Ctrl+6'); await wait(500);
await until(() => $$(T('wave-packet')).length >= 4, 60000, 'packets on the Waves page');
ok('honest line', $(T('wave-honest')).innerText.includes('cannot be shown'));
for (const id of ['wave-chart', 'wave-snr', 'wave-range', 'wave-pause', 'wave-timeline', 'wave-legend', 'wave-list', 'wave-air', 'wave-detail', 'wave-chirp']) ok('has ' + id, !!$(T(id)));
ok('chirp text', $('.page-waves').innerText.includes('A drawing of how LoRa signals look with your settings, not a recording'));
await wait(1500);
const first = $$(T('wave-packet'))[0];
await click(T('wave-packet'));
await until(() => $(T('wave-hex')), 3000, 'hex');
ok('fields', $$(T('wave-field')).length >= 4);
log('detail: ' + $(T('wave-detail')).innerText.replace(/\n+/g, ' | ').slice(0, 500));
$(T('wave-field')).scrollIntoView(); $(T('wave-field')).focus(); await wait(300);
ok('highlight', !!$('.wave-hex .by.on'));

// try an advert and a trace if present
const kinds = $$(T('wave-packet')).map(b => b.querySelector('strong').textContent);
log('kinds: ' + [...new Set(kinds)].join(', '));
const adv = $$(T('wave-packet')).find(b => /Announcement/.test(b.textContent));
if (adv) { adv.click(); await wait(300); ok('advert decode', /Public key/.test($(T('wave-detail')).innerText) && /Name/.test($(T('wave-detail')).innerText), $(T('wave-detail')).innerText.slice(0, 300)); }
const tr = $$(T('wave-packet')).find(b => /Trace/.test(b.textContent));
if (tr) { tr.click(); await wait(300); ok('trace note', /signal values/.test($(T('wave-detail')).innerText)); }
const enc = $$(T('wave-packet')).find(b => /message|Receipt|Channel/i.test(b.textContent));
if (enc) { enc.click(); await wait(300); ok('encrypted note', /encrypted/.test($(T('wave-detail')).innerText)); }
await click(T('wave-timeline')); await key('ArrowLeft'); await wait(200);
await click(T('wave-range') + ' [data-value="2"]'); await wait(300);
await click(T('wave-pause')); await wait(200); await click(T('wave-pause'));
await click(T('wave-range') + ' [data-value="10"]');
for (const t of ['light', 'dark', 'dos-blue', 'dos-green']) {
  await theme(t); await wait(1500);
  $(T('wave-timeline')).scrollIntoView(); await shot('waves-' + t + '-top');
  $(T('wave-detail')).scrollIntoView(); await shot('waves-' + t + '-detail');
  $(T('wave-chirp')).scrollIntoView(); await wait(7000); await shot('waves-' + t + '-chirp');
  $('.page-waves .scroll').scrollTop = 0;
}
await theme('light');
await size(480, 800); await wait(500);
$('.page-waves .scroll').scrollTop = 0; await shot('waves-narrow-top');
$(T('wave-detail')).scrollIntoView(); await shot('waves-narrow-detail');
$(T('wave-chirp')).scrollIntoView(); await shot('waves-narrow-chirp');
ok('no sideways scroll', document.documentElement.scrollWidth <= innerWidth + 1);
await size(1280, 800);
const r = await report();
log('errors ' + JSON.stringify(r.errors) + ' problems ' + JSON.stringify(r.problems));
ok('no page errors', !r.errors || !r.errors.length);
log(faults.length ? 'FAULTS ' + faults.length : 'ALL OK');
await done(faults.length ? 1 : 0);
