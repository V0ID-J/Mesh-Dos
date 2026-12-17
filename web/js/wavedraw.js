// Canvas drawing for the Waves page: the signal chart, the SNR chart (same time axis) and the packet timeline.
import { kindOf } from './airpacket.js';

const L = 46, R = 10;     // left and right space, the same for both charts so the time axes line up

/** Makes the canvas sharp on high-dpi screens and returns { ctx, w, h } in CSS pixels, or null when it is not visible. */
export function fit(cv) {
  const w = cv.clientWidth, h = cv.clientHeight;
  if (!w || !h) return null;
  const dpr = Math.max(1, window.devicePixelRatio || 1);
  const pw = Math.round(w * dpr), ph = Math.round(h * dpr);
  if (cv.width !== pw || cv.height !== ph) { cv.width = pw; cv.height = ph; }
  const ctx = cv.getContext('2d');
  ctx.setTransform(dpr, 0, 0, dpr, 0, 0);
  return { ctx, w, h };
}

export function readColors(css) {
  const c = { bg: css('--surface'), text: css('--text'), text2: css('--text-2'), text3: css('--text-3'), line: css('--line'), line2: css('--line-2'), accent: css('--accent'), good: css('--good'), warn: css('--warn'), bad: css('--bad'), font: css('--font') || 'sans-serif', p: [] };
  for (let i = 0; i < 8; i++) c.p.push(css('--p' + i) || c.accent);
  return c;
}
export const kindColor = (c, type) => c.p[kindOf(type).slot % 8];
const fontOf = (c, px, bold) => (bold ? '600 ' : '') + px + 'px ' + c.font;

export function ageLabel(secs) {
  secs = Math.max(0, Math.round(secs));
  if (secs === 0) return 'now';
  if (secs < 90) return secs + ' s ago';
  return Math.round(secs / 60) + ' min ago';
}

function plot(ctx, w, h, c, o) {
  const top = 8, bottom = o.xLabels ? 22 : 8, pw = w - L - R, ph = h - top - bottom;
  const y = v => top + (1 - (v - o.lo) / (o.hi - o.lo)) * ph;
  const x = t => L + (t - o.t0) / (o.t1 - o.t0) * pw;
  ctx.clearRect(0, 0, w, h);
  ctx.fillStyle = c.bg; ctx.fillRect(0, 0, w, h);
  ctx.font = fontOf(c, 11); ctx.textBaseline = 'middle'; ctx.textAlign = 'right';
  for (let v = o.lo; v <= o.hi + 0.01; v += o.step) {
    ctx.strokeStyle = c.line; ctx.lineWidth = 1; ctx.setLineDash([]);
    ctx.beginPath(); ctx.moveTo(L, Math.round(y(v)) + .5); ctx.lineTo(w - R, Math.round(y(v)) + .5); ctx.stroke();
    ctx.fillStyle = c.text3; ctx.fillText(String(v), L - 6, y(v));
  }
  if (o.xLabels) {
    ctx.textBaseline = 'top'; ctx.textAlign = 'center';
    const span = o.t1 - o.t0;
    for (let k = 0; k <= 4; k++) {
      const t = o.t0 + span * k / 4;
      ctx.strokeStyle = c.line; ctx.beginPath(); ctx.moveTo(Math.round(x(t)) + .5, top + ph); ctx.lineTo(Math.round(x(t)) + .5, top + ph + 4); ctx.stroke();
      ctx.fillStyle = c.text3;
      ctx.textAlign = k === 0 ? 'left' : k === 4 ? 'right' : 'center';
      ctx.fillText(ageLabel(o.t1 - t), x(t) + (k === 0 ? -4 : k === 4 ? 4 : 0), top + ph + 6);
    }
  }
  ctx.save(); ctx.beginPath(); ctx.rect(L, top, pw, ph); ctx.clip();
  return { x, y, top, ph, pw, end: () => ctx.restore() };
}

function dot(ctx, c, px, py, p, sel) {
  ctx.beginPath(); ctx.arc(px, py, sel ? 6 : 4, 0, 6.2832);
  ctx.fillStyle = kindColor(c, p.type); ctx.fill();
  ctx.lineWidth = sel ? 2.5 : 1.25; ctx.strokeStyle = sel ? c.text : c.bg; ctx.stroke();
}

function title(ctx, c, text, w) {
  ctx.font = fontOf(c, 11); ctx.fillStyle = c.text2; ctx.textAlign = 'left'; ctx.textBaseline = 'top';
  ctx.fillText(text, L + 6, 12, w - L - R - 12);
}

/** Signal strength of each heard packet (dots, never joined) and the noise floor (one line). d: { pts, noise, t0, t1, sel, hoverT } */
export function drawSignal(cv, d, c) {
  const f = fit(cv); if (!f) return null;
  const { ctx, w, h } = f;
  let lo = -120, hi = -60;
  for (const p of d.pts) { lo = Math.min(lo, p.rssi - 5); hi = Math.max(hi, p.rssi + 5); }
  for (const n of d.noise) { lo = Math.min(lo, n.v - 5); hi = Math.max(hi, n.v + 5); }
  lo = Math.max(-150, Math.floor(lo / 10) * 10); hi = Math.min(0, Math.ceil(hi / 10) * 10);
  const g = plot(ctx, w, h, c, { lo, hi, step: hi - lo > 60 ? 20 : 10, t0: d.t0, t1: d.t1, xLabels: false });
  // noise line, only between readings (a gap longer than three minutes breaks the line)
  if (d.noise.length) {
    ctx.strokeStyle = c.text2; ctx.lineWidth = 2; ctx.setLineDash([6, 3]); ctx.beginPath();
    let prev = null;
    for (const n of d.noise) {
      const px = g.x(n.t), py = g.y(n.v);
      if (prev && n.t - prev.t < 180) ctx.lineTo(px, py); else ctx.moveTo(px, py);
      prev = n;
    }
    const last = d.noise[d.noise.length - 1];
    if (d.t1 - last.t < 180) ctx.lineTo(g.x(d.t1), g.y(last.v));
    ctx.stroke(); ctx.setLineDash([]);
  }
  for (const p of d.pts) if (p.seq !== d.sel) dot(ctx, c, g.x(p.t), g.y(p.rssi), p, false);
  for (const p of d.pts) if (p.seq === d.sel) dot(ctx, c, g.x(p.t), g.y(p.rssi), p, true);
  if (d.hoverT) { ctx.strokeStyle = c.text3; ctx.lineWidth = 1; ctx.setLineDash([2, 3]); ctx.beginPath(); ctx.moveTo(Math.round(g.x(d.hoverT)) + .5, g.top); ctx.lineTo(Math.round(g.x(d.hoverT)) + .5, g.top + g.ph); ctx.stroke(); ctx.setLineDash([]); }
  g.end();
  title(ctx, c, 'Signal strength, dBm. Higher is stronger.', w);
  if (d.noise.length) {
    const last = d.noise[d.noise.length - 1], yy = g.y(last.v);
    ctx.font = fontOf(c, 11, true); ctx.fillStyle = c.text; ctx.textAlign = 'left'; ctx.textBaseline = yy > h - 30 ? 'bottom' : 'top';
    ctx.fillText('Noise floor ' + last.v + ' dBm', L + 6, yy + (yy > h - 30 ? -4 : 4));
  }
  return { x: g.x, y: g.y, lo, hi };
}

/** SNR: how far a packet stands out of the noise. Same time axis as the signal chart. */
export function drawSnr(cv, d, c, floor) {
  const f = fit(cv); if (!f) return null;
  const { ctx, w, h } = f;
  let lo = -10, hi = 10;
  for (const p of d.pts) { lo = Math.min(lo, p.snr - 2); hi = Math.max(hi, p.snr + 2); }
  lo = Math.floor(lo / 5) * 5; hi = Math.ceil(hi / 5) * 5;
  const g = plot(ctx, w, h, c, { lo, hi, step: 5, t0: d.t0, t1: d.t1, xLabels: true });
  if (floor >= lo && floor <= hi) {
    ctx.strokeStyle = c.warn; ctx.lineWidth = 1.5; ctx.setLineDash([2, 3]); ctx.beginPath(); ctx.moveTo(L, g.y(floor)); ctx.lineTo(w - R, g.y(floor)); ctx.stroke(); ctx.setLineDash([]);
  }
  ctx.strokeStyle = c.line2; ctx.lineWidth = 1; ctx.beginPath(); ctx.moveTo(L, Math.round(g.y(0)) + .5); ctx.lineTo(w - R, Math.round(g.y(0)) + .5); ctx.stroke();
  for (const p of d.pts) if (p.seq !== d.sel) dot(ctx, c, g.x(p.t), g.y(p.snr), p, false);
  for (const p of d.pts) if (p.seq === d.sel) dot(ctx, c, g.x(p.t), g.y(p.snr), p, true);
  if (d.hoverT) { ctx.strokeStyle = c.text3; ctx.lineWidth = 1; ctx.setLineDash([2, 3]); ctx.beginPath(); ctx.moveTo(Math.round(g.x(d.hoverT)) + .5, g.top); ctx.lineTo(Math.round(g.x(d.hoverT)) + .5, g.top + g.ph); ctx.stroke(); ctx.setLineDash([]); }
  g.end();
  title(ctx, c, 'SNR, dB: distance between signal and noise. Higher is cleaner.', w);
  if (floor >= lo && floor <= hi) {
    ctx.font = fontOf(c, 11); ctx.fillStyle = c.warn; ctx.textAlign = 'right'; ctx.textBaseline = 'bottom';
    ctx.fillText('weakest readable', w - R - 4, g.y(floor) - 2);
  }
  return { x: g.x, y: g.y, lo, hi };
}

export const SLOT = 16;
/** One bar per packet: height = how far the signal stands above the noise, color and letter = kind. Returns the packets that fit. */
export function drawTimeline(cv, d, c) {
  const f = fit(cv); if (!f) return { shown: [], x0: 0 };
  const { ctx, w, h } = f;
  const n = Math.max(1, Math.floor((w - L - R) / SLOT));
  const shown = d.list.slice(-n);
  const top = 22, bottom = 18, ph = h - top - bottom;
  let max = 30; for (const p of shown) max = Math.max(max, p.gap);
  max = Math.ceil(max / 10) * 10;
  const y = v => top + (1 - v / max) * ph;
  ctx.clearRect(0, 0, w, h); ctx.fillStyle = c.bg; ctx.fillRect(0, 0, w, h);
  ctx.font = fontOf(c, 11); ctx.textBaseline = 'middle'; ctx.textAlign = 'right';
  for (let v = 0; v <= max; v += max > 40 ? 20 : 10) {
    ctx.strokeStyle = c.line; ctx.lineWidth = 1; ctx.beginPath(); ctx.moveTo(L, Math.round(y(v)) + .5); ctx.lineTo(w - R, Math.round(y(v)) + .5); ctx.stroke();
    ctx.fillStyle = c.text3; ctx.fillText(String(v), L - 6, y(v));
  }
  ctx.fillStyle = c.text2; ctx.textAlign = 'left'; ctx.textBaseline = 'top';
  ctx.fillText('Height: dB above the noise. Each bar is one packet, oldest on the left.', L + 6, 4, w - L - R - 12);
  const x0 = w - R - shown.length * SLOT;
  shown.forEach((p, i) => {
    const bx = x0 + i * SLOT + 2, bw = SLOT - 4, k = kindOf(p.type), sel = p.seq === d.sel;
    const bh = Math.max(3, y(0) - y(Math.max(0, p.gap)));
    ctx.fillStyle = kindColor(c, p.type);
    ctx.fillRect(bx, y(0) - bh, bw, bh);
    if (sel) { ctx.strokeStyle = c.text; ctx.lineWidth = 2; ctx.strokeRect(bx - 1, y(0) - bh - 1, bw + 2, bh + 2); }
    ctx.font = fontOf(c, 11, true); ctx.fillStyle = sel ? c.text : c.text2; ctx.textAlign = 'center'; ctx.textBaseline = 'top';
    ctx.fillText(k.letter, bx + bw / 2, h - bottom + 3);
  });
  return { shown, x0 };
}
