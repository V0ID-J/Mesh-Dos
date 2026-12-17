// Themes: System, Light, Dark and the three DOS looks.
import { call } from './bridge.js';
import { S } from './store.js';

export const THEMES = [
  { id: 'system', name: 'System' }, { id: 'light', name: 'Light' }, { id: 'dark', name: 'Dark' },
  { id: 'dos-blue', name: 'DOS blue' }, { id: 'dos-green', name: 'DOS green' }, { id: 'dos-amber', name: 'DOS amber' },
];
const mq = matchMedia('(prefers-color-scheme: dark)');
let told = '';

export function current() {
  const t = THEMES.some(x => x.id === S.ui.theme) ? S.ui.theme : 'system';
  return t === 'system' ? (mq.matches ? 'dark' : 'light') : t;
}
export const isDos = () => current().startsWith('dos');
export const isDark = () => current() !== 'light';
export const css = name => getComputedStyle(document.documentElement).getPropertyValue(name).trim();

export function applyTheme() {
  const t = current(), r = document.documentElement;
  r.dataset.theme = t;
  r.classList.toggle('dos', t.startsWith('dos'));
  r.classList.toggle('compact', !!S.ui.compact);
  r.classList.toggle('scan', t.startsWith('dos') && !!S.ui.scanlines);
  r.style.setProperty('--scale', Math.min(1.5, Math.max(0.85, +S.ui.textSize || 1)));
  const msg = { dark: t !== 'light', caption: css('--caption'), text: css('--caption-text') };
  const key = JSON.stringify(msg);
  if (key !== told) { told = key; call('win.theme', msg); }
}
export function onSystemChange(fn) { mq.addEventListener('change', fn); }
