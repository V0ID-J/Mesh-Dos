// wavechirp.js - LoRa chirp plan (pure data) and canvas drawing.
// Time is in symbols inside the plan; f is a 0..1 fraction of the bandwidth.
const DEF_SF = 7;
const DEF_BW = 62500;
function clampSf(sf) {
  const v = Math.round(Number(sf));
  if (!isFinite(v)) return DEF_SF;
  return Math.min(12, Math.max(5, v));
}
function clampBw(bw) {
  const v = Number(bw);
  if (!isFinite(v) || v <= 0) return DEF_BW;
  return Math.max(1000, v);
}
export function symbolMs(sf, bwHz) {
  return Math.pow(2, clampSf(sf)) / clampBw(bwHz) * 1000;
}
// Line pieces [t0, f0, t1, f1] of one full-bandwidth up-chirp starting at f0 at time t.
// If it reaches the top it wraps to 0 and continues up to f0.
function upPieces(t, f0) {
  if (f0 <= 0) return [[t, 0, t + 1, 1]];
  return [[t, f0, t + (1 - f0), 1], [t + (1 - f0), 0, t + 1, f0]];
}
export function chirpPlan(sf, bwHz, nData = 6, seed = 7) {
  const s = clampSf(sf);
  const steps = Math.pow(2, s);
  let n = Math.round(Number(nData));
  if (!isFinite(n)) n = 6;
  n = Math.min(200, Math.max(0, n));
  let rs = (Math.round(Number(seed)) >>> 0) || 1;
  const rnd = () => {
    rs = (Math.imul(rs, 1664525) + 1013904223) >>> 0;
    return rs / 4294967296;
  };
  const items = [];
  let t = 0;
  const pushItem = (kind, len, f0, f1, pieces) => {
    items.push({ kind, t0: t, t1: t + len, f0, f1, pieces });
    t += len;
  };
  for (let i = 0; i < 8; i++) pushItem('pre', 1, 0, 1, upPieces(t, 0));
  for (let i = 0; i < 2; i++) pushItem('sync', 1, 0.125, 0.125, upPieces(t, 0.125));
  for (let i = 0; i < 2; i++) pushItem('down', 1, 1, 0, [[t, 1, t + 1, 0]]);
  pushItem('down', 0.25, 1, 0.75, [[t, 1, t + 0.25, 0.75]]);
  for (let i = 0; i < n; i++) {
    const fs = Math.floor(rnd() * steps) / steps;
    pushItem('data', 1, fs, fs, upPieces(t, fs));
  }
  return { symMs: symbolMs(s, bwHz), totalSyms: t, items };
}
const SECTION_NAMES = { pre: 'Preamble', sync: 'Sync', down: 'Start', data: 'Data' };
export function drawChirp(ctx, w, h, o) {
  o = o || {};
  const bw = clampBw(o.bwHz);
  const plan = chirpPlan(o.sf, bw);
  const symMs = plan.symMs;
  const totalSyms = plan.totalSyms;
  const totalMs = totalSyms * symMs;
  const res = { symMs, totalMs };
  if (!ctx || typeof ctx.fillRect !== 'function') return res;
  const cs = o.colors || {};
  const col = {
    bg: cs.bg || '#ffffff', line: cs.line || '#222222', dim: cs.dim || '#888888',
    text: cs.text || '#222222', accent: cs.accent || '#c2410c'
  };
  const W = Math.max(0, Number(w) || 0);
  const H = Math.max(0, Number(h) || 0);
  const small = W < 420;
  const L = small ? 38 : 46, B = small ? 30 : 34, T = small ? 16 : 18, R = 28;
  const font = small ? '11px sans-serif' : (o.font || '12px sans-serif');
  const px0 = L, px1 = W - R, py0 = T, py1 = H - B;
  const pw = px1 - px0, ph = py1 - py0;
  const X = (t) => px0 + (t / totalSyms) * pw;
  const Y = (f) => py1 - f * ph;
  ctx.save();
  ctx.globalAlpha = 1;
  ctx.setLineDash([]);
  ctx.fillStyle = col.bg;
  ctx.fillRect(0, 0, W, H);
  ctx.font = font;
  if (pw >= 20 && ph >= 20) {
    // Axes
    ctx.strokeStyle = col.dim;
    ctx.lineWidth = 1;
    ctx.beginPath();
    ctx.moveTo(px0, py0); ctx.lineTo(px0, py1); ctx.lineTo(px1, py1);
    ctx.stroke();
    ctx.fillStyle = col.text;
    ctx.textAlign = 'right';
    ctx.textBaseline = 'middle';
    ctx.fillText('high', px0 - 6, py0);
    ctx.fillText('low', px0 - 6, py1);
    ctx.save();
    ctx.translate(12, (py0 + py1) / 2);
    ctx.rotate(-Math.PI / 2);
    ctx.textAlign = 'center';
    ctx.fillText('Frequency', 0, 0);
    ctx.restore();
    // Time ticks in ms
    const raw = totalMs / 5;
    const mag = Math.pow(10, Math.floor(Math.log10(raw)));
    const r = raw / mag;
    const step = mag * (r <= 1 ? 1 : r <= 2 ? 2 : r <= 5 ? 5 : 10);
    const dec = step < 0.1 ? 2 : step < 1 ? 1 : 0;
    ctx.textAlign = 'center';
    ctx.textBaseline = 'top';
    for (let k = 0; k * step <= totalMs + 1e-9 && k < 50; k++) {
      const v = k * step;
      const x = X(v / symMs);
      ctx.beginPath(); ctx.moveTo(x, py1); ctx.lineTo(x, py1 + 3); ctx.stroke();
      ctx.fillText(v.toFixed(dec), x, py1 + 4);
    }
    ctx.textBaseline = 'bottom';
    ctx.fillText('Time (ms)', px0 + pw / 2, H - 2);
    // Bandwidth bracket on the right edge
    const bx = px1 + 5;
    ctx.beginPath();
    ctx.moveTo(bx - 2, py0); ctx.lineTo(bx, py0); ctx.lineTo(bx, py1); ctx.lineTo(bx - 2, py1);
    ctx.stroke();
    ctx.save();
    ctx.translate(px1 + 13, (py0 + py1) / 2);
    ctx.rotate(-Math.PI / 2);
    ctx.textAlign = 'center';
    ctx.fillStyle = col.text;
    ctx.fillText(String(Math.round(bw / 100) / 10) + ' kHz wide', 0, 0);
    ctx.restore();
    // Section labels above the plot, skipped when they do not fit
    const rng = {};
    for (const it of plan.items) {
      const q = rng[it.kind] || (rng[it.kind] = [it.t0, it.t1]);
      q[0] = Math.min(q[0], it.t0);
      q[1] = Math.max(q[1], it.t1);
    }
    ctx.fillStyle = col.text;
    ctx.textAlign = 'center';
    ctx.textBaseline = 'bottom';
    for (const k in SECTION_NAMES) {
      const q = rng[k];
      if (!q) continue;
      const x0 = X(q[0]), x1 = X(q[1]);
      if (ctx.measureText(SECTION_NAMES[k]).width + 6 > x1 - x0) continue;
      ctx.fillText(SECTION_NAMES[k], (x0 + x1) / 2, py0 - 3);
    }
    // Chirps: solid lines for preamble and sync, accent for start and data,
    // dashed connector wherever a symbol wraps from top to bottom
    const drawItems = () => {
      for (const it of plan.items) {
        const hot = it.kind === 'down' || it.kind === 'data';
        ctx.strokeStyle = hot ? col.accent : col.line;
        ctx.lineWidth = 2; ctx.setLineDash([]);
        let prev = null;
        for (const p of it.pieces) {
          if (prev && prev[3] !== p[1]) {
            ctx.save();
            ctx.setLineDash([3, 3]);
            ctx.strokeStyle = col.dim;
            ctx.lineWidth = 1;
            ctx.beginPath();
            ctx.moveTo(X(p[0]), Y(prev[3])); ctx.lineTo(X(p[0]), Y(p[1]));
            ctx.stroke();
            ctx.restore();
          }
          ctx.beginPath();
          ctx.moveTo(X(p[0]), Y(p[1])); ctx.lineTo(X(p[2]), Y(p[3]));
          ctx.stroke();
          prev = p;
        }
      }
    };
    const sw = (typeof o.sweep === 'number' && isFinite(o.sweep))
      ? Math.min(1, Math.max(0, o.sweep)) : null;
    if (sw === null) {
      drawItems();
    } else {
      const sx = px0 + sw * pw;
      ctx.save();
      ctx.beginPath(); ctx.rect(px0 - 4, py0 - 4, sx - px0 + 4, ph + 8); ctx.clip();
      drawItems();
      ctx.restore();
      ctx.save();
      ctx.beginPath(); ctx.rect(sx, py0 - 4, px1 - sx + 4, ph + 8); ctx.clip();
      ctx.globalAlpha = 0.25;
      drawItems();
      ctx.restore();
      ctx.strokeStyle = col.accent; ctx.lineWidth = 1.5;
      ctx.beginPath(); ctx.moveTo(sx, py0 - 4); ctx.lineTo(sx, py1); ctx.stroke();
    }
    // Symbol duration note, in the row of the time axis title
    const info = "One symbol takes " + (symMs < 1 ? symMs.toFixed(2) : symMs.toFixed(1)) + " ms";
    ctx.textAlign = "right"; ctx.textBaseline = "bottom"; ctx.fillStyle = col.text;
    ctx.fillText(info, px1, H - 2);
  }
  ctx.restore();
  return res;
}
