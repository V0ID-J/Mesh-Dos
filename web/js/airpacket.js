// Reads one overheard radio packet (the 0x88 frame). Pure functions, nothing here throws on any input.
// Frame: [0x88][snr x4][rssi][header][4 transport bytes when route 0 or 3][path_len][path][payload]

/** Kinds of packets: plain words, a letter (so color is never the only clue) and a color slot (--p0 .. --p7). */
export const KINDS = {
  0: { name: 'Request', letter: 'Q', slot: 5, text: 'A request for information from one radio to another.' },
  1: { name: 'Answer', letter: 'R', slot: 5, text: 'The answer to a request.' },
  2: { name: 'Private message', letter: 'M', slot: 0, text: 'A private text message between two radios.' },
  3: { name: 'Receipt', letter: 'K', slot: 2, text: 'A small receipt that says a message arrived.' },
  4: { name: 'Announcement', letter: 'A', slot: 4, text: 'A radio announcing itself. These are public.' },
  5: { name: 'Channel message', letter: 'C', slot: 1, text: 'A message to everyone who shares a channel.' },
  6: { name: 'Channel data', letter: 'D', slot: 1, text: 'Data for a channel, not a text message.' },
  7: { name: 'Anonymous request', letter: 'X', slot: 6, text: 'A request from a radio that does not say who it is.' },
  8: { name: 'Route note', letter: 'P', slot: 3, text: 'A radio telling another which way leads to it.' },
  9: { name: 'Trace', letter: 'T', slot: 7, text: 'A test that measures the signal along a route.' },
  10: { name: 'Several parts', letter: 'S', slot: 6, text: 'One piece of a larger packet.' },
  11: { name: 'Control', letter: 'L', slot: 3, text: 'A control packet between radios.' },
  15: { name: 'Raw data', letter: 'W', slot: 6, text: 'Data for a special program.' },
};
export const kindOf = type => KINDS[type] || { name: 'Unknown type ' + type, letter: '?', slot: 6, text: 'A kind of packet this app does not know.' };
export const ROUTES = ['Flood with region', 'Flood', 'Direct', 'Direct with region'];
const ROUTE_TEXT = [
  'sent to everyone, limited to a region (a repeater passes it on)',
  'sent to everyone (each repeater passes it on)',
  'sent along a fixed way of repeaters',
  'sent along a fixed way of repeaters, limited to a region',
];

const hx = n => (n < 0 ? '••' : n.toString(16).toUpperCase().padStart(2, '0'));
export const hex2 = hx;

/** "88 16 AA" or "8816aa", also with ?? for hidden bytes, to an array of numbers (-1 = hidden). */
export function bytesOf(hex) {
  const s = String(hex || '').replace(/\s+/g, '');
  const out = [];
  for (let i = 0; i + 1 < s.length; i += 2) {
    const p = s.substr(i, 2);
    out.push(/^[0-9a-fA-F]{2}$/.test(p) ? parseInt(p, 16) : -1);
  }
  return out;
}

const s8 = n => (n > 127 ? n - 256 : n);
const le = (b, i, n) => { let v = 0; for (let k = n - 1; k >= 0; k--) v = v * 256 + Math.max(0, b[i + k]); return v; };

/**
 * Returns { ok, why, bytes, snr, rssi, route, type, version, transport, hashSize, count, pathStart, pathEnd, payloadStart, frameLen, fields }.
 * fields: [{ id, label, from, to, note }] with byte positions in the whole 0x88 frame (to is exclusive).
 */
export function parseFrame(hex) {
  const r = { ok: false, why: '', bytes: [], snr: null, rssi: null, route: -1, type: -1, version: 0, transport: null, hashSize: 1, count: 0, pathStart: 0, pathEnd: 0, payloadStart: 0, frameLen: 0, fields: [] };
  try {
    const b = r.bytes = bytesOf(hex);
    if (b.length < 5 || b[0] !== 0x88) { r.why = 'This is not an overheard radio packet.'; return r; }
    r.snr = b[1] < 0 ? null : s8(b[1]) / 4;
    r.rssi = b[2] < 0 ? null : s8(b[2]);
    r.frameLen = b.length - 3;
    const F = (id, label, from, to, note) => r.fields.push({ id, label, from, to: Math.min(to, b.length), note: note || '' });
    F('log', 'Log marker', 0, 1, 'Added by your radio, not sent over the air');
    F('snr', 'Signal over noise (SNR)', 1, 2, 'Measured by your radio');
    F('rssi', 'Signal strength (RSSI)', 2, 3, 'Measured by your radio');
    const hd = b[3];
    if (hd < 0) { r.why = 'The header byte is hidden.'; return r; }
    r.route = hd & 3; r.type = (hd >> 2) & 15; r.version = hd >> 6;
    F('header', 'Header', 3, 4, ROUTES[r.route] + ', ' + kindOf(r.type).name + ', version ' + r.version);
    let i = 4;
    if (r.route === 0 || r.route === 3) {
      if (b.length < i + 4) { r.why = 'The packet is cut short (region code).'; return r; }
      r.transport = b.slice(i, i + 4);
      F('region', 'Region code', i, i + 4, 'Four bytes that name the region');
      i += 4;
    }
    if (i >= b.length || b[i] < 0) { r.why = 'The packet is cut short (path length).'; return r; }
    const pl = b[i];
    r.count = pl & 63; r.hashSize = (pl >> 6) + 1;
    F('pathlen', 'Path length', i, i + 1, r.count + (r.count === 1 ? ' stop' : ' stops') + ', ' + r.hashSize + (r.hashSize === 1 ? ' byte' : ' bytes') + ' each');
    i++;
    if (r.hashSize > 3 || r.count * r.hashSize > 64) { r.why = 'The path length does not make sense.'; return r; }
    r.pathStart = i; r.pathEnd = i + r.count * r.hashSize;
    if (r.pathEnd > b.length) { r.why = 'The packet is cut short (path).'; r.pathEnd = b.length; F('path', 'Path', r.pathStart, b.length); return r; }
    if (r.count) F('path', 'Path', r.pathStart, r.pathEnd, r.type === 9 ? 'Signal values, not names' : 'The repeaters on the way');
    r.payloadStart = r.pathEnd;
    F('payload', 'Payload', r.payloadStart, b.length, b.length - r.payloadStart + (b.length - r.payloadStart === 1 ? ' byte' : ' bytes'));
    r.ok = true;
    return r;
  } catch (e) {
    r.ok = false; r.why = 'This packet could not be read.';
    return r;
  }
}

/** Path ids as upper-case hex strings, in the order they are carried. For TRACE the path holds SNR values instead. */
export function pathIds(p) {
  const out = [];
  if (!p.ok) return out;
  for (let k = 0; k < p.count; k++) {
    const part = p.bytes.slice(p.pathStart + k * p.hashSize, p.pathStart + (k + 1) * p.hashSize);
    out.push(part.some(v => v < 0) ? null : part.map(hx).join(''));
  }
  return out;
}

/** Matches an id to repeaters in the contact list: { name, how: 'sure' | 'probably' | 'unknown', names }. */
export function nameStop(id, contacts) {
  if (!id) return { name: 'Hidden', how: 'unknown', names: [] };
  const hit = [];
  for (const c of contacts || []) {
    if (!c || c.type !== 'repeater' || typeof c.key !== 'string' && typeof c.keyFull !== 'string') continue;
    const k = String(c.keyFull || c.key).toUpperCase();
    if (k.startsWith(id)) hit.push(c.name || id);
  }
  if (hit.length === 1) return { name: hit[0], how: 'sure', names: hit };
  if (hit.length > 1) return { name: 'probably ' + hit[0], how: 'probably', names: hit };
  return { name: 'unknown repeater ' + id, how: 'unknown', names: [] };
}

const ADV_KINDS = { 1: 'Person', 2: 'Repeater', 3: 'Room', 4: 'Sensor' };
const clean = s => s.replace(/[\u0000-\u001f\u007f]/g, '').slice(0, 64);

/** Adverts are public. Returns { fields, info } for the parts of the payload, or null when it is too short. */
export function decodeAdvert(p) {
  try {
    const b = p.bytes, s = p.payloadStart;
    if (!p.ok || b.length - s < 32 + 4 + 64 + 1) return null;
    const info = [], fields = [];
    const F = (id, label, from, to, note) => fields.push({ id, label, from, to, note: note || '' });
    F('key', 'Public key', s, s + 32, 'Who is announcing');
    info.push(['Public key', b.slice(s, s + 32).map(hx).join('').replace(/(.{8})/g, '$1 ').trim()]);
    const t = le(b, s + 32, 4);
    F('time', 'Time', s + 32, s + 36, 'Seconds since 1970');
    if (t > 1e9 && t < 4e9) info.push(['Time on their clock', new Date(t * 1000).toLocaleString('en-US')]);
    F('sig', 'Signature', s + 36, s + 100, 'Proves who sent it. Bytes only.');
    const fl = b[s + 100];
    let i = s + 101;
    if (fl >= 0) {
      F('flags', 'Kind and extras', s + 100, i, ADV_KINDS[fl & 15] || 'Unknown kind');
      info.push(['Kind', ADV_KINDS[fl & 15] || 'Unknown']);
      if (fl & 0x10 && b.length >= i + 8) {
        const lat = le(b, i, 4), lon = le(b, i + 4, 4);
        const sl = v => (v > 2147483647 ? v - 4294967296 : v) / 1e6;
        F('where', 'Location', i, i + 8, 'Latitude and longitude');
        info.push(['Location', sl(lat).toFixed(4) + ', ' + sl(lon).toFixed(4)]);
        i += 8;
      }
      if (fl & 0x20) i += 2;
      if (fl & 0x40) i += 2;
      if (fl & 0x80 && i < b.length) {
        let nm = ''; try { nm = new TextDecoder('utf-8').decode(new Uint8Array(b.slice(i).map(v => Math.max(0, v)))); } catch (e) { nm = ''; }
        F('name', 'Name', i, b.length, 'The name they chose');
        info.push(['Name', clean(nm)]);
      }
    }
    return { fields: fields.filter(f => f.from < b.length), info };
  } catch (e) { return null; }
}

/** TRACE payload: tag(4) auth code(4) flags(1) ids. The auth code is shown as hidden when not zero. */
export function decodeTrace(p) {
  try {
    const b = p.bytes, s = p.payloadStart;
    if (!p.ok || b.length - s < 9) return null;
    const auth = b.slice(s + 4, s + 8), secret = auth.some(v => v !== 0);
    const size = 1 << (b[s + 8] & 3);
    const fields = [
      { id: 'tag', label: 'Trace number', from: s, to: s + 4, note: 'Matches the answer to the question' },
      { id: 'auth', label: 'Auth code', from: s + 4, to: s + 8, note: secret ? 'Hidden' : 'Zero' },
      { id: 'tflags', label: 'Flags', from: s + 8, to: s + 9, note: size + (size === 1 ? ' byte' : ' bytes') + ' per id' },
    ];
    if (b.length > s + 9) fields.push({ id: 'ids', label: 'Stops to visit', from: s + 9, to: b.length, note: 'Ids of the repeaters' });
    return { fields, secret };
  } catch (e) { return null; }
}

/** Signal values in the path of a TRACE packet: dB, one signed byte per stop (a quarter dB each). */
export function traceSnrs(p) {
  const out = [];
  if (!p.ok) return out;
  for (let k = p.pathStart; k < p.pathEnd; k++) out.push(p.bytes[k] < 0 ? null : s8(p.bytes[k]) / 4);
  return out;
}

/** Time on air in seconds, standard Semtech formula: CRC on, explicit header, 16 preamble symbols. null when the settings are not known. */
export function airtime(bytes, sf, bwHz, cr) {
  sf = +sf; bwHz = +bwHz; cr = +cr; bytes = +bytes;
  if (!(sf >= 5 && sf <= 12) || !(bwHz > 0) || !(cr >= 5 && cr <= 8) || !(bytes >= 0)) return null;
  const tSym = Math.pow(2, sf) / bwHz;
  const de = tSym >= 0.016 ? 1 : 0;
  const preamble = (16 + 4.25) * tSym;
  const n = Math.ceil((8 * bytes - 4 * sf + 28 + 16) / (4 * (sf - 2 * de))) * cr;
  return preamble + (8 + Math.max(n, 0)) * tSym;
}
