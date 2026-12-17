// Toasts, dialogs, menus. Everything that floats goes through one stack so Esc always closes the top one.
import { h, icon, iconBtn, trapFocus, focusables, radioNav } from './dom.js';
import { call } from './bridge.js';
import { S } from './store.js';
import { isDos } from './theme.js';

const stack = [];
export const topLayer = () => stack[stack.length - 1] || null;
export function closeTop() { const t = topLayer(); if (!t) return false; t.close(); return true; }

function open(el, { modal, onclose, focus } = {}) {
  const back = document.activeElement;
  const layer = { el, modal, close };
  document.getElementById('layers').append(el);
  stack.push(layer);
  if (modal) document.getElementById('app').inert = true;
  let done = false;
  function close(result) {
    if (done) return;
    done = true;
    stack.splice(stack.indexOf(layer), 1);
    el.remove();
    if (!stack.some(l => l.modal)) document.getElementById('app').inert = false;
    if (back && back.isConnected && back !== document.body) back.focus({ preventScroll: true });
    if (onclose) onclose(result);
  }
  const f = focus || focusables(el)[0];
  if (f) f.focus({ preventScroll: true });
  return close;
}

// ------------------------------------------------------------------ toasts

const KIND_ICON = { ok: 'check', error: 'warn', info: 'info', message: 'chat' };
export function toast(text, { kind = 'info', title, action, onaction, ms, id } = {}) {
  const box = document.getElementById('toasts');
  if (id) for (const t of [...box.children]) if (t.dataset.id === id) t.remove();
  const t = h('div.toast.' + kind, { data: { id, testid: 'toast' }, role: kind === 'error' ? 'alert' : null },
    icon(KIND_ICON[kind] || 'info'),
    h('div.toast-text' + (action ? '.go' : ''), { onclick: action ? () => { gone(); onaction(); } : null }, title && h('strong', title), h('span', text)),
    action && h('button.btn.small', { onclick: () => { gone(); onaction(); } }, action),
    iconBtn('x', 'Close this notice', () => gone()));
  let timer = 0;
  const gone = () => { clearTimeout(timer); t.remove(); };
  const arm = () => { timer = setTimeout(gone, ms || (kind === 'error' ? 9000 : 4500)); };
  t.addEventListener('mouseenter', () => clearTimeout(timer));
  t.addEventListener('mouseleave', arm);
  box.append(t);
  while (box.children.length > 3) box.firstChild.remove();
  arm();
  return gone;
}

/** Runs a command and says how it went. */
export async function run(cmd, args, okText, opts = {}) {
  const r = await call(cmd, args);
  if (r.ok) { if (okText) toast(okText, { kind: 'ok' }); }
  else {
    toast(r.text || 'That did not work. Please try again.', { kind: 'error', ...opts });
    sound('error');
  }
  return r;
}

export function sound(name) {
  if (!S.settings.sound) return;
  if (name === 'message' && !S.settings.messageBeep) return;
  call('sound', isDos() ? { name, style: 'dos' } : { name });
}

export async function copy(text, what) {
  const r = await call('clipboard', { text });
  toast(r.ok ? (what || 'Text') + ' copied.' : r.text, { kind: r.ok ? 'ok' : 'error' });
}

// ------------------------------------------------------------------ dialogs

/** A dialog. build(close) returns the content. Resolves with what close() was given. */
export function dialog({ title, build, cls = '', label, width }) {
  return new Promise(resolve => {
    let close = () => {};
    const done = v => close(v);
    const box = h('div.dialog.' + (cls || 'plain'), { role: 'dialog', tabIndex: -1, aria: { modal: 'true', label: label || title }, data: { testid: 'dialog' } },
      title && h('header.dialog-head', h('h2', title), iconBtn('x', 'Close', () => done(undefined), { data: { testid: 'dialog-close' } })),
      build(done));
    if (width) box.style.width = width;
    const wrap = h('div.scrim', { onmousedown: e => { if (e.target === wrap) done(undefined); } }, box);
    trapFocus(box);
    close = open(wrap, { modal: true, onclose: resolve, focus: box.querySelector('[data-first]') || box.querySelector('input,.btn') || box });
  });
}

/** Asks before something is done. rows: [[label, from, to]]. Resolves true or false. */
export function confirm({ title, text, rows, note, ok = 'OK', cancel = 'Cancel', danger }) {
  return dialog({
    title, cls: 'confirm',
    build: done => [
      h('div.dialog-body',
        text && h('p', text),
        rows && h('table.change', h('tbody', rows.map(r => h('tr', h('th', { scope: 'row' }, r[0]), h('td', r[1]),
          r[2] !== undefined && h('td.arrow', { aria: { label: 'changes to' } }, icon('arrow-right')), r[2] !== undefined && h('td.to', r[2]))))),
        note && h('p.note', icon('info'), h('span', note))),
      h('footer.dialog-foot',
        h('button.btn', { onclick: () => done(false), data: { testid: 'confirm-cancel', first: danger ? '' : null } }, cancel),
        h('button.btn.' + (danger ? 'danger' : 'primary'), { onclick: () => done(true), data: { testid: 'confirm-ok', first: danger ? null : '' } }, ok)),
    ],
  }).then(v => v === true);
}

// ------------------------------------------------------------------ menus and popovers

export function popover(anchor, content, { align = 'end', cls = '', label, testid, ready, onclose } = {}) {
  if (anchor._pop) { anchor._pop(); return null; }
  const el = h('div.popover' + (cls ? '.' + cls : ''), { role: 'dialog', aria: { label }, data: { testid } }, content);
  let close = null;
  const outside = e => { if (!el.contains(e.target) && !anchor.contains(e.target)) close(); };
  if (ready) { document.getElementById('layers').append(el); ready(); }
  close = open(el, {
    onclose: () => {
      anchor._pop = null;
      anchor.setAttribute('aria-expanded', 'false');
      document.removeEventListener('mousedown', outside, true);
      window.removeEventListener('resize', place);
      grow.disconnect();
      if (onclose) onclose();
    },
  });
  anchor._pop = close;
  anchor.setAttribute('aria-expanded', 'true');
  function place() {
    const a = anchor.getBoundingClientRect(), b = el.getBoundingClientRect(), pad = 8;
    // in a narrow window the menu is a bar at the bottom: nothing may cover it
    const bar = innerWidth < 640 && document.querySelector('.nav-items'), bottom = bar ? bar.getBoundingClientRect().top : innerHeight;
    let x = align === 'left' ? a.left - b.width - 8 : align === 'start' ? a.left : a.right - b.width;
    let y = align === 'left' ? a.top : a.bottom + 4;
    if (align !== 'left' && y + b.height > bottom - pad && a.top - b.height - 4 > pad) y = a.top - b.height - 4;
    el.style.left = Math.max(pad, Math.min(x, innerWidth - b.width - pad)) + 'px';
    el.style.top = Math.max(pad, Math.min(y, bottom - b.height - pad)) + 'px';
  }
  place();
  document.addEventListener('mousedown', outside, true);
  window.addEventListener('resize', place);
  const grow = new ResizeObserver(place);
  grow.observe(el);
  return close;
}

/** items: { label, icon, run, danger, checked, disabled, hint } or '-' */
export function menu(anchor, items, opts = {}) {
  let close = null;
  const box = h('div.menu', { role: 'menu' }, items.map(it => it === '-' ? h('div.menu-line', { role: 'separator' }) :
    h('button.menu-item' + (it.danger ? '.danger' : ''), {
      role: it.checked === undefined ? 'menuitem' : 'menuitemradio', disabled: it.disabled, data: { testid: it.testid },
      aria: { checked: it.checked === undefined ? null : String(!!it.checked) },
      onclick: () => { if (close) close(); it.run(); },
    }, it.checked === undefined ? (it.icon ? icon(it.icon) : null) : icon('check', it.checked ? '' : 'off'),
      h('span', it.label, it.hint && h('small', it.hint)))));
  box.addEventListener('keydown', e => {
    const f = focusables(box), i = f.indexOf(document.activeElement);
    if (e.key === 'ArrowDown') { e.preventDefault(); f[(i + 1) % f.length].focus(); }
    if (e.key === 'ArrowUp') { e.preventDefault(); f[(i - 1 + f.length) % f.length].focus(); }
    if (e.key === 'Tab') { e.preventDefault(); if (close) close(); }
  });
  close = popover(anchor, box, { cls: 'has-menu', ...opts });
  return close;
}

// ------------------------------------------------------------------ small building blocks

export function toggle(label, value, onchange, { hint, testid, disabled } = {}) {
  const input = h('input.switch', { type: 'checkbox', role: 'switch', checked: !!value, disabled, data: { testid, fid: testid }, onchange: e => onchange(e.target.checked) });
  return h('label.row-toggle' + (disabled ? '.off' : ''), h('span.row-text', h('span', label), hint && h('small', hint)), input);
}

export function segmented(options, value, onpick, { label, testid } = {}) {
  return radioNav(h('div.segmented', { role: 'radiogroup', aria: { label }, data: { testid } }, options.map(o =>
    h('button', {
      role: 'radio', aria: { checked: String(o.id === value) }, data: { value: o.id, fid: (testid || 'seg') + o.id },
      onclick: e => {
        for (const b of e.currentTarget.parentNode.children) b.setAttribute('aria-checked', String(b === e.currentTarget));
        onpick(o.id);
      },
    }, o.icon && icon(o.icon), o.name))));
}

export function empty({ icon: ic, title, text, actions, testid }) {
  return h('div.empty', { data: { testid } }, ic && h('div.empty-icon', icon(ic)), h('h3', title), text && h('p', text), actions && h('div.empty-actions', actions));
}
export const spinner = () => h('span.spinner', { aria: { hidden: 'true' } });
