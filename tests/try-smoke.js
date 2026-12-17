// Shortest possible check: demo, every page once.
const T = id => '[data-testid="' + id + '"]';
await until(() => document.documentElement.dataset.ready === '1', 15000);
await click(T('start-demo'));
await until(() => document.querySelector('.chip-conn.ready'), 40000);
for (const k of [1, 2, 3, 4, 5, 6]) { await key('Ctrl+' + k); await wait(400); await log(k + ' ' + document.querySelector('.nav-item[aria-current]').dataset.page); }
await key('Ctrl+2'); await click(T('map-mode') + ' [data-value=reach]'); await wait(1500); await shot('reach');
await key('Ctrl+6'); await wait(500); await shot('waves');