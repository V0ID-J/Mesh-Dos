// Numbers and times in plain words.
import { S } from './store.js';

export const ms = t => !t ? 0 : t > 1e11 ? t : t * 1000;
export const nowSec = () => Date.now() / 1000;

export function clock(t, secs) {
  const d = new Date(ms(t));
  return d.toLocaleTimeString('en-US', {
    hour: S.settings.clock24 ? '2-digit' : 'numeric', minute: '2-digit', second: secs ? '2-digit' : undefined,
    hourCycle: S.settings.clock24 ? 'h23' : 'h12',
  });
}

function dayDiff(t) {
  const a = new Date(); a.setHours(0, 0, 0, 0);
  const b = new Date(ms(t)); b.setHours(0, 0, 0, 0);
  return Math.round((a - b) / 864e5);
}
const year = t => new Date(ms(t)).getFullYear() === new Date().getFullYear() ? undefined : 'numeric';

export function dayName(t) {
  const d = dayDiff(t);
  if (d === 0) return 'Today';
  if (d === 1) return 'Yesterday';
  const dt = new Date(ms(t));
  if (d > 1 && d < 7) return dt.toLocaleDateString('en-US', { weekday: 'long' });
  return dt.toLocaleDateString('en-US', { weekday: 'long', month: 'long', day: 'numeric', year: year(t) });
}

/** Short time for lists: 4:12 PM, Yesterday, Mon, Nov 3 */
export function listTime(t) {
  if (!t) return '';
  const d = dayDiff(t);
  if (d <= 0) return clock(t);
  if (d === 1) return 'Yesterday';
  const dt = new Date(ms(t));
  if (d < 7) return dt.toLocaleDateString('en-US', { weekday: 'short' });
  return dt.toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: year(t) });
}

export const fullTime = t => dayName(t) + ' at ' + clock(t);

export function ago(t) {
  if (!t) return 'never';
  const s = nowSec() - ms(t) / 1000;
  if (s < 60) return 'just now';
  if (s < 3600) return Math.floor(s / 60) + ' min ago';
  if (s < 86400) return Math.floor(s / 3600) + ' h ago';
  const d = Math.floor(s / 86400);
  if (d === 1) return 'yesterday';
  if (d < 45) return d + ' days ago';
  const dt = new Date(ms(t));
  return dt.toLocaleDateString('en-US', { month: 'short', day: 'numeric', year: year(t) });
}

export function duration(secs) {
  if (secs < 60) return Math.round(secs) + ' s';
  if (secs < 3600) return Math.floor(secs / 60) + ' min';
  if (secs < 86400) return Math.floor(secs / 3600) + ' h ' + Math.floor(secs % 3600 / 60) + ' min';
  const d = Math.floor(secs / 86400);
  return d + (d === 1 ? ' day ' : ' days ') + Math.floor(secs % 86400 / 3600) + ' h';
}

export const trip = t => t < 950 ? (t / 1000).toFixed(1) + ' s' : (t < 9950 ? (t / 1000).toFixed(1).replace(/\.0$/, '') : Math.round(t / 1000)) + ' s';
export const count = n => (n || 0).toLocaleString('en-US');
export const plural = (n, one, many) => count(n) + ' ' + (n === 1 ? one : many || one + 's');
export const mhz = k => (k / 1000).toFixed(3);
export const khz = b => String(+(b / 1000).toFixed(3));
export const signed = (v, d = 1) => (v > 0 ? '+' : '') + (+v).toFixed(d);
export const byteLen = s => new TextEncoder().encode(s).length;

/** The weakest signal a LoRa radio can still read: -7.5 dB at SF7, 2.5 dB lower for each step up. */
export function grade(snr) {
  if (snr === null || snr === undefined || Number.isNaN(snr)) return null;
  const floor = -7.5 - 2.5 * (((S.self && S.self.sf) || 7) - 7);
  const m = snr - floor;
  return m >= 10 ? 'strong' : m >= 4 ? 'fair' : 'weak';      // the same steps as in the app (ViewKit.Grade)
}
export const gradeWord = { strong: 'Strong', fair: 'Fair', weak: 'Weak' };

export function hopsText(n) {
  if (n === null || n === undefined || n < 0) return 'Not known yet';
  if (n === 0) return 'Direct';
  return plural(n, 'repeater') + ' away';
}

export function km(a, b) {
  const r = Math.PI / 180, dLat = (b.lat - a.lat) * r, dLon = (b.lon - a.lon) * r;
  const x = Math.sin(dLat / 2) ** 2 + Math.cos(a.lat * r) * Math.cos(b.lat * r) * Math.sin(dLon / 2) ** 2;
  return 12742 * Math.asin(Math.min(1, Math.sqrt(x)));
}
export function distance(a, b) {
  const k = km(a, b), mi = k * 0.621371;
  const f = v => v < 10 ? v.toFixed(1) : count(Math.round(v));
  return f(mi) + ' mi (' + f(k) + ' km)';
}
export const coords = p => p.lat.toFixed(4) + ', ' + p.lon.toFixed(4);

export const typeName = { person: 'Person', repeater: 'Repeater', room: 'Room', sensor: 'Sensor', unknown: 'Unknown' };
export const typeIcon = { person: 'person', repeater: 'repeater', room: 'room', sensor: 'sensor', unknown: 'unknown' };
export const shortId = key => (key || '').slice(0, 2).toUpperCase();
export function initials(name) {
  const w = (name || '').replace(/[^\p{L}\p{N}\s]/gu, ' ').trim().split(/\s+/).filter(Boolean);
  if (!w.length) return '?';
  const a = [...w[0]][0], b = w.length > 1 ? [...w[1]][0] : '';
  return (a + b).toUpperCase();
}
export function hue(s) {
  let x = 0;
  for (const c of s || '') x = (x * 31 + c.codePointAt(0)) >>> 0;
  return x % 8;
}
