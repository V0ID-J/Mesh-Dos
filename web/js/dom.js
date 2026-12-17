// Small DOM helpers. Text always goes through textContent, never innerHTML: names and messages come from the radio.

const SVG = 'http://www.w3.org/2000/svg';

/** h('button.btn.primary#id', { onclick, title, data: {..}, aria: {..} }, child, 'text', [more]) */
export function h(spec, props, ...kids) {
  const m = /^([a-z0-9-]+)?(#[\w-]+)?((?:\.[\w-]+)*)(#[\w-]+)?$/i.exec(spec);
  const el = document.createElement(m[1] || 'div');
  const id = m[2] || m[4];
  if (id) el.id = id.slice(1);
  if (m[3]) el.className = m[3].slice(1).replace(/\./g, ' ');
  if (el.tagName === 'BUTTON') el.type = 'button';
  if (props !== undefined && props !== null && (typeof props !== 'object' || props instanceof Node || Array.isArray(props))) {
    kids.unshift(props); props = null;
  }
  for (const k in props || {}) {
    const v = props[k];
    if (v === undefined || v === null || v === false) continue;
    if (k.startsWith('on')) el.addEventListener(k.slice(2), v);
    else if (k === 'data') for (const d in v) { if (v[d] !== undefined && v[d] !== null) el.dataset[d] = v[d]; }
    else if (k === 'aria') for (const a in v) { if (v[a] !== undefined && v[a] !== null) el.setAttribute('aria-' + a, v[a]); }
    else if (k === 'vars') for (const s in v) el.style.setProperty('--' + s, v[s]);
    else if (k === 'class') el.className = (el.className + ' ' + v).trim();
    else if (k in el && k !== 'role' && k !== 'list' && k !== 'for') el[k] = v;
    else el.setAttribute(k, v === true ? '' : v);
  }
  add(el, kids);
  return el;
}

function add(el, kids) {
  for (const k of kids) {
    if (k === null || k === undefined || k === false || k === true) continue;
    if (Array.isArray(k)) add(el, k);
    else el.append(k instanceof Node ? k : String(k));
  }
}

export function icon(name, cls) {
  const s = document.createElementNS(SVG, 'svg');
  s.setAttribute('class', 'ic' + (cls ? ' ' + cls : ''));
  s.setAttribute('viewBox', '0 0 20 20');
  s.setAttribute('aria-hidden', 'true');
  const u = document.createElementNS(SVG, 'use');
  u.setAttribute('href', '#i-' + name);
  s.append(u);
  return s;
}

export function svg(tag, attrs, ...kids) {
  const s = document.createElementNS(SVG, tag);
  for (const k in attrs) s.setAttribute(k, attrs[k]);
  for (const k of kids) if (k) s.append(k);
  return s;
}

export function iconBtn(name, label, onclick, props = {}) {
  return h('button.iconbtn', { title: label, aria: { label }, onclick, ...props }, icon(name));
}

/**
 * Keeps a list of elements in step with a list of items without rebuilding what did not change, so focus,
 * scroll position and hover survive. sig(item) says when a row must be drawn again.
 */
export function keyed(box, items, key, sig, build) {
  const old = box._rows || new Map();
  const now = new Map();
  let at = box.firstChild;
  const active = document.activeElement;
  let refocus = null;
  for (const it of items) {
    const k = String(key(it));
    const s = sig(it);
    let row = old.get(k);
    if (!row || row.sig !== s) {
      const el = build(it);
      if (row) {
        if (row.el === active) refocus = el;
        else if (active && active.dataset && active.dataset.fid && row.el.contains(active)) refocus = el.querySelector('[data-fid="' + CSS.escape(active.dataset.fid) + '"]');
        if (at === row.el) at = row.el.nextSibling;
        row.el.remove();
      }
      row = { el, sig: s };
    }
    old.delete(k);
    now.set(k, row);
    if (row.el === at) at = at.nextSibling;
    else box.insertBefore(row.el, at);
  }
  for (const r of old.values()) r.el.remove();
  box._rows = now;
  if (refocus) refocus.focus({ preventScroll: true });
}

/** Replaces the content of a box but keeps its scroll position and the focused control (by data-fid). */
export function redraw(box, ...kids) {
  const top = box.scrollTop;
  const a = document.activeElement;
  const fid = a && box.contains(a) ? a.dataset.fid : null;
  const open = new Set([...box.querySelectorAll('details[open][data-fid]')].map(d => d.dataset.fid));
  box.replaceChildren();
  add(box, kids);
  for (const d of box.querySelectorAll('details[data-fid]')) if (open.has(d.dataset.fid)) d.open = true;
  box.scrollTop = top;
  if (fid) {
    const el = box.querySelector('[data-fid="' + CSS.escape(fid) + '"]');
    if (el) el.focus({ preventScroll: true });
  }
}

/** Arrow keys, Home and End move between the rows of a list. */
export function arrowNav(box, selector) {
  box.addEventListener('keydown', e => {
    if (!['ArrowDown', 'ArrowUp', 'Home', 'End'].includes(e.key) || e.ctrlKey || e.altKey || e.metaKey) return;
    const rows = [...box.querySelectorAll(selector)];
    if (!rows.length) return;
    const i = rows.indexOf(document.activeElement.closest(selector));
    if (i < 0) return;
    let n = i;
    if (e.key === 'ArrowDown') n = Math.min(rows.length - 1, i + 1);
    if (e.key === 'ArrowUp') n = Math.max(0, i - 1);
    if (e.key === 'Home') n = 0;
    if (e.key === 'End') n = rows.length - 1;
    e.preventDefault();
    rows[n].focus();
    rows[n].scrollIntoView({ block: 'nearest' });
  });
}

const FOCUSABLE = 'button:not([disabled]),input:not([disabled]),select:not([disabled]),textarea:not([disabled]),a[href],summary,[tabindex]:not([tabindex="-1"])';
export function focusables(box) {
  return [...box.querySelectorAll(FOCUSABLE)].filter(e => e.offsetParent !== null || e.getClientRects().length);
}
export function trapFocus(box) {
  box.addEventListener('keydown', e => {
    if (e.key !== 'Tab') return;
    const f = focusables(box);
    if (!f.length) { e.preventDefault(); return; }
    const first = f[0], last = f[f.length - 1];
    if (e.shiftKey && (document.activeElement === first || document.activeElement === box)) { e.preventDefault(); last.focus(); }
    else if (!e.shiftKey && document.activeElement === last) { e.preventDefault(); first.focus(); }
  });
}

export const reducedMotion = () => matchMedia('(prefers-reduced-motion: reduce)').matches;

/** A group of role=radio buttons: one Tab stop (the checked one), arrow keys move and pick, Home and End jump to the ends. */
export function radioNav(box) {
  const opts = () => [...box.querySelectorAll('[role=radio]')].filter(b => !b.disabled);
  const sync = () => {
    const o = opts(), on = o.find(b => b.getAttribute('aria-checked') === 'true') || o[0];
    for (const b of o) b.tabIndex = b === on ? 0 : -1;
  };
  box.addEventListener('keydown', e => {
    if (e.ctrlKey || e.altKey || e.metaKey) return;
    const o = opts(), i = o.indexOf(document.activeElement);
    if (i < 0) return;
    let n = -1;
    if (e.key === 'ArrowRight' || e.key === 'ArrowDown') n = (i + 1) % o.length;
    else if (e.key === 'ArrowLeft' || e.key === 'ArrowUp') n = (i - 1 + o.length) % o.length;
    else if (e.key === 'Home') n = 0;
    else if (e.key === 'End') n = o.length - 1;
    if (n < 0) return;
    e.preventDefault();
    o[n].focus();
    o[n].click();
  });
  box.addEventListener('click', () => setTimeout(sync, 0));
  sync();
  return box;
}
