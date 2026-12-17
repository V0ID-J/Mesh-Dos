// msgkit.js - MeshCore message text helpers (mentions, reply quotes,
// location pairs, contact cards). Pure functions, no imports, no DOM.
// Every export is guarded: bad input yields a safe fallback, never a throw.

const CARD_PREFIX = 'meshcore://contact/add?';
const CARD_TYPE_CODE = { person: 1, repeater: 2, room: 3, sensor: 4 };
const CODE_TYPE = new Map([['1', 'person'], ['2', 'repeater'], ['3', 'room'], ['4', 'sensor']]);
const HEX64_RE = /^[0-9a-fA-F]{64}$/;
const REPLY_RE = /^@\[([^\]\n]{1,40})\] ?>([^\n]{0,60})\n([\s\S]+)$/;
const MENTION_SRC = '@\\[([^\\]\\n]{1,40})\\]';
const LOCATION_SRC = '(?<![\\d.])(-?\\d{1,3}\\.\\d{3,})\\s*,\\s*(-?\\d{1,3}\\.\\d{3,})(?!\\d)';
const CONTROL_RE = /[\u0000-\u001F\u007F-\u009F]/g;
const LONE_SURROGATE_RE = /(?<![\uD800-\uDBFF])[\uDC00-\uDFFF]|[\uD800-\uDBFF](?![\uDC00-\uDFFF])/g;
const NEWLINE_RE = /\r\n|\r|\n/g;

function guard(fallback, fn) {
  return function (...args) {
    try {
      return fn(...args);
    } catch (e) {
      return fallback;
    }
  };
}

// Non-string input becomes ''.
function str(x) {
  return typeof x === 'string' ? x : '';
}

// Replace lone UTF-16 surrogates so encodeURIComponent and UTF-8 counts stay sane.
function fixSurrogates(s) {
  return s.replace(LONE_SURROGATE_RE, '�');
}

// Newlines become single spaces; result is trimmed.
function flatten(s) {
  return fixSurrogates(s).replace(NEWLINE_RE, ' ').trim();
}

// First `max` code points whose UTF-16 length also stays within `max`,
// so the result never splits an emoji and still fits a UTF-16 regex count.
function cutUnits(s, max) {
  let out = '';
  let units = 0;
  let count = 0;
  for (const ch of s) {
    if (count >= max || units + ch.length > max) break;
    out += ch;
    units += ch.length;
    count += 1;
  }
  return out;
}

// Mention/reply name: strip ']' and newlines, trim, cut to 40.
function cleanName(name) {
  const stripped = fixSurrogates(str(name))
    .replace(/[\]\r\n]/g, '')
    .replace(CONTROL_RE, '');
  return cutUnits(stripped.trim(), 40).trim();
}

// Contact-card name: strip control characters and trim (no length cut here).
function cleanCardName(name) {
  return fixSurrogates(str(name)).replace(CONTROL_RE, '').trim();
}

function validCoords(lat, lon) {
  return (
    typeof lat === 'number' && typeof lon === 'number' &&
    Number.isFinite(lat) && Number.isFinite(lon) &&
    lat >= -90 && lat <= 90 && lon >= -180 && lon <= 180 &&
    !(lat === 0 && lon === 0)
  );
}

function byteLenImpl(s) {
  const t = str(s);
  let n = 0;
  for (let i = 0; i < t.length; i++) {
    const c = t.charCodeAt(i);
    if (c < 0x80) {
      n += 1;
    } else if (c < 0x800) {
      n += 2;
    } else if (c >= 0xd800 && c <= 0xdbff && i + 1 < t.length) {
      const d = t.charCodeAt(i + 1);
      if (d >= 0xdc00 && d <= 0xdfff) {
        n += 4;
        i++;
      } else {
        n += 3;
      }
    } else {
      n += 3;
    }
  }
  return n;
}

function quoteSnippetImpl(text) {
  const t = flatten(str(text));
  const cps = Array.from(t);
  if (cps.length <= 24) return t;
  return cps.slice(0, 23).join('') + '…';
}

function buildReplyImpl(name, quoted, answer) {
  return '@[' + cleanName(name) + '] >' + quoteSnippetImpl(quoted) + '\n' + str(answer);
}

function parseReplyImpl(text) {
  const m = REPLY_RE.exec(str(text));
  if (!m) return null;
  return { name: m[1], quote: m[2].replace(/\s+$/, ''), body: m[3] };
}

function buildMentionImpl(name) {
  return '@[' + cleanName(name) + ']';
}

function splitMentionsImpl(text) {
  const t = str(text);
  const re = new RegExp(MENTION_SRC, 'g');
  const parts = [];
  let last = 0;
  let m;
  while ((m = re.exec(t)) !== null) {
    if (m.index > last) parts.push({ text: t.slice(last, m.index) });
    parts.push({ mention: m[1] });
    last = m.index + m[0].length;
  }
  if (last < t.length) parts.push({ text: t.slice(last) });
  return parts;
}

function mentionsMeImpl(text, myName) {
  const me = str(myName).trim().toLowerCase();
  if (!me) return false;
  return splitMentionsImpl(text).some(
    (p) => p.mention !== undefined && p.mention.trim().toLowerCase() === me
  );
}

function buildLocationImpl(lat, lon) {
  if (!validCoords(lat, lon)) return null;
  return 'My location: ' + lat.toFixed(5) + ', ' + lon.toFixed(5);
}

function parseLocationImpl(text) {
  const re = new RegExp(LOCATION_SRC, 'g');
  const t = str(text);
  let m;
  while ((m = re.exec(t)) !== null) {
    const lat = Number(m[1]);
    const lon = Number(m[2]);
    if (validCoords(lat, lon)) return { lat, lon };
  }
  return null;
}

function cardTypeCode(type) {
  switch (type) {
    case 'repeater': return 2;
    case 'room': return 3;
    case 'sensor': return 4;
    case 'person':
    default: return 1;
  }
}

function cardText(name, key, code) {
  const enc = encodeURIComponent(name).replace(/%20/g, '+');
  return CARD_PREFIX + 'name=' + enc + '&public_key=' + key + '&type=' + code;
}

function buildCardImpl(card, maxBytes) {
  const c = card && typeof card === 'object' ? card : {};
  const key = str(c.key);
  if (!HEX64_RE.test(key)) return null;
  const code = cardTypeCode(c.type);
  const limit = typeof maxBytes === 'number' && !Number.isNaN(maxBytes) ? maxBytes : Infinity;
  const cps = Array.from(cleanCardName(c.name));
  for (;;) {
    const text = cardText(cps.join(''), key, code);
    if (byteLenImpl(text) <= limit) return text;
    if (cps.length === 0) return null;
    cps.pop();
  }
}

function decodeParam(v) {
  const plus = v.replace(/\+/g, ' ');
  try {
    return decodeURIComponent(plus);
  } catch (e) {
    return plus;
  }
}

function parseCardImpl(text) {
  const all = str(text), m = /meshcore:\/\/contact\/add\?(\S+)/.exec(all);
  if (!m) return null;
  const params = new Map();
  for (const part of m[1].split('&')) {
    const eq = part.indexOf('=');
    if (eq < 0) continue;
    const k = part.slice(0, eq);
    if (!params.has(k)) params.set(k, decodeParam(part.slice(eq + 1)));
  }
  const key = params.get('public_key') || '';
  if (!HEX64_RE.test(key)) return null;
  const type = CODE_TYPE.get(params.get('type'));
  if (!type) return null;
  const name = Array.from(cleanCardName(params.get('name') || '')).slice(0, 32).join('').trim();
  // rest = what the sender wrote around the card. It must always be shown, never hidden behind the card.
  return { name: name || 'Unnamed', key: key.toUpperCase(), type, rest: (all.slice(0, m.index) + all.slice(m.index + m[0].length)).trim() };
}

function previewTextImpl(text) {
  const t = str(text);
  const reply = parseReplyImpl(t);
  if (reply) return flatten(reply.body);
  const card = parseCardImpl(t);
  if (card) return (card.rest ? flatten(card.rest) + ' ' : '') + 'Contact: ' + card.name;
  if (parseLocationImpl(t)) return 'Location';
  return flatten(t);
}

export const byteLen = guard(0, byteLenImpl);
export const quoteSnippet = guard('', quoteSnippetImpl);
export const buildReply = guard(null, buildReplyImpl);
export const parseReply = guard(null, parseReplyImpl);
export const buildMention = guard(null, buildMentionImpl);
export const splitMentions = guard([], splitMentionsImpl);
export const mentionsMe = guard(false, mentionsMeImpl);
export const buildLocation = guard(null, buildLocationImpl);
export const parseLocation = guard(null, parseLocationImpl);
export const buildCard = guard(null, buildCardImpl);
export const parseCard = guard(null, parseCardImpl);
export const previewText = guard('', previewTextImpl);
