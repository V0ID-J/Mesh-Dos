// Channels and regions: the region (scope) dialog, joining and leaving a channel, and the name rules.
// Nothing here keeps a channel key: it lives in one field of the join dialog and is emptied when the dialog closes.
import { h, icon } from './dom.js';
import { S, saveUi, changed, isOffline, isReady } from './store.js';
import { call } from './bridge.js';
import { dialog, confirm, toast, run } from './ui.js';
import { byteLen } from './format.js';

/** Suggested by wnymeshcore.org/region-settings/channels */
export const SUGGEST_REGIONS = ['wny', 'us-ny', 'onny', 'northeast', 'na'];
export const SUGGEST_CHANNELS = [
  { name: 'wny', region: 'wny' }, { name: 'ny', region: 'us-ny' }, { name: 'onny', region: 'onny' }, { name: 'test', region: 'wny' },
];

// ------------------------------------------------------------------ name rules

/** Region names: lower case, no leading #, a-z 0-9 hyphen, 1 to 29 characters. */
export function normRegion(raw) {
  const s = String(raw || '').trim().toLowerCase().replace(/^#+/, '');
  if (!s) return { text: '', value: '', error: '' };
  if (/[^a-z0-9-]/.test(s)) return { text: s, value: '', error: 'Use only letters, digits and hyphens. No spaces or other signs.' };
  if (s.length > 29) return { text: s, value: '', error: 'That is too long. A region name has at most 29 characters (this one has ' + s.length + ').' };
  return { text: s, value: s, error: '' };
}

/** Hashtag channel names: lower case, letters, digits, hyphens, at most 31 bytes with the #. */
export function normChannel(raw) {
  const s = String(raw || '').trim().toLowerCase().replace(/^#+/, '');
  if (!s) return { text: '', value: '', error: '' };
  if (/[^a-z0-9-]/.test(s)) return { text: s, value: '', error: 'Use only letters, digits and hyphens. No spaces or other signs.' };
  if (byteLen('#' + s) > 31) return { text: s, value: '', error: 'That is too long. With the # a channel name has at most 31 characters.' };
  return { text: s, value: '#' + s, error: '' };
}

/** 32 hex digits, or base64 of 16 bytes. */
export function keyLooksRight(raw) {
  const s = String(raw || '').trim();
  if (/^[0-9a-fA-F]{32}$/.test(s)) return true;
  let b = s.replace(/-/g, '+').replace(/_/g, '/');
  if (b.length === 22) b += '==';
  if (b.length !== 24 || !/^[A-Za-z0-9+/]+={0,2}$/.test(b)) return false;
  try { return atob(b).length === 16; } catch { return false; }
}

export const isOwnKeyChannel = c => !!c && c.isChannel && c.title !== 'Public' && !/^#/.test(c.title);

// ------------------------------------------------------------------ what the owner sees

/** { text, chosen }: the region shown for a channel. */
export function scopeInfo(c) {
  const s = c && c.scope;
  if (s === '*') return { text: 'Everywhere', chosen: true, star: true };
  if (typeof s === 'string' && s) return { text: s, chosen: true };
  const d = S.regions && S.regions.default;
  if (!d && !isOffline() && S.regions && S.regions.supported && !S.regions.known) return { text: 'Radio default', chosen: false };
  return d ? { text: d, chosen: false, isDefault: true } : { text: 'Everywhere', chosen: false };
}

const tooOld = () => !isOffline() && !!S.regions && S.regions.supported === false;

function remember(name) {
  if (!name || name === '*') return;
  const r = S.ui.regionsRecent = (S.ui.regionsRecent || []).filter(x => x !== name);
  r.unshift(name);
  r.length = Math.min(r.length, 8);
  saveUi();
}

const options = () => {
  const out = [];
  for (const n of [...(S.ui.regionsRecent || []), ...SUGGEST_REGIONS]) if (!out.includes(n)) out.push(n);
  return out;
};

async function setScope(c, scope) {
  const r = await call('scope.set', { conv: c.id, scope });
  if (!r.ok) { toast(r.text || 'The region could not be saved. Please try again.', { kind: 'error' }); return false; }
  c.scope = scope;
  changed('conversations');
  return true;
}

// ------------------------------------------------------------------ region dialog

const EXPLAIN = 'Only repeaters that carry this region pass your messages on. It does not filter what you hear.';
const WARN = 'Check the spelling. With a wrong name hardly any repeater will pass your messages on.';

/** Resolves true when a region was saved. */
export function scopeDialog(c) {
  const old = c.scope === undefined ? null : c.scope;
  const blocked = tooOld();
  const def = S.regions && S.regions.default;
  return dialog({
    title: 'Region for ' + c.title, cls: 'chan-dialog', label: 'Region (scope)',
    build: done => {
      let sel = old, busy = false;
      const err = h('p.field-error', { role: 'alert', data: { testid: 'scope-error' } });
      const input = h('input.field', { type: 'text', autocomplete: 'off', spellcheck: false, autocapitalize: 'off', placeholder: 'another region, for example wny', aria: { label: 'Another region name' }, disabled: blocked, data: { testid: 'scope-input' },
        oninput: () => { sync(true); }, onkeydown: e => { if (e.key === 'Enter') { e.preventDefault(); save(); } } });
      const okBtn = h('button.btn.primary', { data: { testid: 'scope-ok' }, onclick: save }, 'Save');
      const sum = h('p.chan-sum', { role: 'status' });
      const mk = (label, v, testid, extra) => h('button.chip', { data: { testid, scope: extra === undefined ? v : extra }, disabled: blocked, onclick: () => { input.value = ''; sel = v; sync(false); } }, label);
      const everywhere = mk('Everywhere (*)', '*', 'scope-everywhere', '*');
      const mine = def ? mk('My default: ' + def, null, 'scope-default', '') : null;
      const picks = options().map(n => mk(n, n, 'scope-pick', n));
      const buttons = [everywhere, mine, ...picks].filter(Boolean);
      function current() {
        const n = normRegion(input.value);
        if (n.text) return { err: n.error, value: n.value };
        return { err: '', value: sel };
      }
      function sync(typing) {
        const n = normRegion(input.value);
        if (typing && input.value !== n.text && input.value.trim() !== '') { const at = input.selectionStart; input.value = n.text; try { input.setSelectionRange(at, at); } catch { /* ignore */ } }
        const cur = current();
        err.textContent = cur.err;
        input.classList.toggle('bad', !!cur.err);
        input.setAttribute('aria-invalid', String(!!cur.err));
        for (const b of buttons) {
          const v = b.dataset.testid === 'scope-default' ? null : b.dataset.scope;
          b.setAttribute('aria-pressed', String(!n.text && sel === v));
          b.classList.toggle('on', !n.text && sel === v);
        }
        sum.textContent = cur.err ? '' : cur.value === '*' ? 'Your messages here go over every repeater.' : cur.value === null ? (def ? 'Your radio’s default region applies: ' + def + '.' : 'No region is chosen: your messages go over every repeater.') : 'Your messages here go only over repeaters with the region ' + cur.value + '.';
        okBtn.disabled = blocked || busy || !!cur.err;
      }
      async function save() {
        const cur = current();
        if (blocked || busy || cur.err) return;
        busy = true; sync(false);
        const ok = await setScope(c, cur.value);
        busy = false;
        if (!ok) { sync(false); return; }
        if (cur.value && cur.value !== '*') remember(cur.value);
        toast(cur.value === '*' ? c.title + ': your messages go over every repeater.' : cur.value ? c.title + ': region ' + cur.value + '.' : c.title + ': back to your default.', { kind: 'ok' });
        done(true);
      }
      sync(false);
      return [
        h('div.dialog-body',
          blocked && h('p.inline-error', { data: { testid: 'scope-old' } }, icon('warn'), h('span', 'The software on your radio is too old for regions. Update its MeshCore firmware to 1.12 or newer.')),
          h('p', EXPLAIN),
          h('div.chip-row', { role: 'group', aria: { label: 'Choose a region' } }, buttons),
          h('label.labeled', 'Another region', input),
          err, sum,
          h('p.note', icon('warn'), h('span', WARN))),
        h('footer.dialog-foot', h('button.btn', { onclick: () => done(false), data: { testid: 'scope-cancel' } }, 'Cancel'), okBtn),
      ];
    },
  });
}

// ------------------------------------------------------------------ join a channel

const joined = name => S.convs.some(c => c.isChannel && c.available && c.title.toLowerCase() === name.toLowerCase());

/** Resolves with the conv id of the new channel, or null. */
export function joinDialog() {
  let keyField = null, keyName = null;
  return dialog({
    title: 'Join a channel', cls: 'chan-dialog.join',
    build: done => {
      let busy = false;
      const err = h('p.field-error', { role: 'alert', data: { testid: 'join-error' } });
      const input = h('input.field', { type: 'text', autocomplete: 'off', spellcheck: false, autocapitalize: 'off', placeholder: 'name', aria: { label: 'Channel name, the # is added for you' }, data: { testid: 'join-input', first: '' }, oninput: () => sync(true), onkeydown: e => { if (e.key === 'Enter') { e.preventDefault(); go(); } } });
      keyName = h('input.field', { type: 'text', autocomplete: 'off', spellcheck: false, placeholder: 'channel name', aria: { label: 'Name of the channel with its own key' }, data: { testid: 'join-key-name' }, oninput: () => sync(false) });
      keyField = h('input.field', { type: 'password', autocomplete: 'off', spellcheck: false, placeholder: '32 hex digits or base64', aria: { label: 'Channel key' }, data: { testid: 'join-key' }, oninput: () => sync(false), onkeydown: e => { if (e.key === 'Enter') { e.preventDefault(); go(); } } });
      const keyed = h('details.chan-keyed', { data: { testid: 'join-keyed' }, ontoggle: () => { if (!keyed.open) { keyField.value = ''; keyName.value = ''; } sync(false); } },
        h('summary', 'This channel has its own key'),
        h('div.chan-keyed-body',
          h('p.quiet', 'Use this for a private channel. You get the name and the key from the people who run it.'),
          h('label.labeled', 'Channel name', keyName), h('label.labeled', 'Key', keyField)));
      const scopeSel = h('select.field', { aria: { label: 'Region for this channel' }, disabled: tooOld(), data: { testid: 'join-scope' } });
      const def = S.regions && S.regions.default;
      const addOpt = (v, t) => scopeSel.append(h('option', { value: v }, t));
      addOpt('', def ? 'Not chosen (my default: ' + def + ')' : 'Not chosen');
      addOpt('*', 'Everywhere (*)');
      for (const n of options()) addOpt(n, n);
      const okBtn = h('button.btn.primary', { data: { testid: 'join-ok' }, onclick: go }, 'Join');
      const suggest = SUGGEST_CHANNELS.map(s => {
        const on = joined('#' + s.name);
        return h('button.pick-row.chan-row', { disabled: on, data: { testid: 'join-suggest', name: '#' + s.name }, onclick: () => pickSuggestion(s.name, s.region) },
          icon('hash'), h('span.pick-text', h('strong', '#' + s.name), h('small', on ? 'Already joined' : 'Region ' + s.region)));
      });
      if (!joined('Public')) suggest.push(h('button.pick-row.chan-row', { data: { testid: 'join-suggest', name: 'Public' }, onclick: () => { input.value = ''; keyed.open = false; scopeSel.value = ''; chosenPublic = true; sync(false); input.focus(); } },
        icon('chat'), h('span.pick-text', h('strong', 'Public'), h('small', 'The open channel most people write in'))));
      let chosenPublic = false;
      function pickSuggestion(name, region) {
        chosenPublic = false; keyed.open = false; input.value = name;
        if (![...scopeSel.options].some(o => o.value === region)) addOpt(region, region);
        if (!tooOld()) scopeSel.value = region;
        sync(true); input.focus();
      }
      function target() {
        if (keyed.open && (keyName.value.trim() || keyField.value.trim())) {
          const nm = keyName.value.trim();
          if (!nm) return { err: '', name: '' };
          if (byteLen(nm) > 31) return { err: 'That name is too long. A channel name has at most 31 bytes.', name: '' };
          if (/[\u0000-\u001f]/.test(nm)) return { err: 'The name has signs that cannot be used.', name: '' };
          if (joined(nm)) return { err: 'You have already joined ' + nm + '.', name: '' };
          const k = keyField.value.trim();
          if (!k) return { err: '', name: '' };
          if (!keyLooksRight(k)) return { err: 'The key must be 32 hex digits or the base64 text of 16 bytes.', name: '' };
          return { err: '', name: nm, key: true };
        }
        if (chosenPublic && !input.value.trim()) return { err: '', name: 'Public' };
        const n = normChannel(input.value);
        if (n.error) return { err: n.error, name: '' };
        if (n.value && joined(n.value)) return { err: 'You have already joined ' + n.value + '.', name: '' };
        return { err: '', name: n.value };
      }
      function sync(typing) {
        const n = normChannel(input.value);
        if (typing && n.text !== input.value && !n.error) input.value = n.text;
        else if (typing && input.value !== input.value.toLowerCase().replace(/^#+/, '')) input.value = input.value.toLowerCase().replace(/^#+/, '');
        if (typing && input.value) chosenPublic = false;
        const t = target();
        err.textContent = t.err || (isOffline() ? 'Connect your radio first.' : '');
        input.classList.toggle('bad', !!t.err && !keyed.open);
        okBtn.disabled = busy || !t.name || !isReady();
        okBtn.textContent = t.name ? 'Join ' + (t.name.length > 20 ? t.name.slice(0, 19) + '…' : t.name) : 'Join';
      }
      async function go() {
        const t = target();
        if (busy || !t.name || !isReady()) return;
        busy = true; sync(false);
        const args = t.key ? { name: t.name, key: keyField.value.trim() } : { name: t.name };
        const r = await call('channel.join', args);
        args.key = '';
        if (!r.ok) { busy = false; sync(false); err.textContent = r.text || 'The channel could not be joined. Please try again.'; return; }
        const conv = r.data && r.data.conv;
        const scope = scopeSel.value;
        keyField.value = ''; keyName.value = '';
        // also when nothing was chosen: a region from an earlier time in this channel must not come back unseen
        const s = conv ? await call('scope.set', { conv, scope: scope || null }) : { ok: true };
        if (s.ok && scope && scope !== '*') remember(scope);
        if (conv && S.ui.hidden && S.ui.hidden[conv]) { delete S.ui.hidden[conv]; saveUi(); changed('conversations'); }
        const older = S.convs.some(c => c.isChannel && !c.available && c.id !== conv && c.title === t.name);
        if (!s.ok) toast('Joined ' + t.name + ', but its region could not be saved. Choose it again in the menu of the channel.', { kind: 'error' });
        else toast('Joined ' + t.name + '.' + (scope && scope !== '*' ? ' Region: ' + scope + '.' : '') + (older ? ' Your older messages are in a separate chat with the same name.' : ''), { kind: 'ok' });
        done(conv || null);
      }
      sync(false);
      return [
        h('div.dialog-body',
          h('div.chan-suggest', { role: 'group', aria: { label: 'Suggested channels for Western New York' } },
            h('p.chan-source', 'Suggested by wnymeshcore.org'), suggest),
          h('label.labeled', 'Or type a channel name', h('div.hashfield', h('span.hash', { aria: { hidden: 'true' } }, '#'), input)),
          keyed,
          h('label.labeled', 'Region for this channel', scopeSel,
            h('small.quiet', tooOld() ? 'The software on your radio is too old for regions.' : 'Only repeaters with this region pass your messages on. It does not filter what you hear.')),
          err,
          h('p.note', { data: { testid: 'join-note' } }, icon('info'), h('span', 'This channel is stored on your radio. Hashtag channels are open to everyone who knows the name.'))),
        h('footer.dialog-foot', h('button.btn', { onclick: () => done(null), data: { testid: 'join-cancel' } }, 'Cancel'), okBtn),
      ];
    },
  }).then(v => { if (keyField) keyField.value = ''; if (keyName) keyName.value = ''; return v || null; });
}

// ------------------------------------------------------------------ leave

/** Asks, then takes the channel off the radio. Resolves true when it was left. */
export async function leaveChannel(c) {
  const own = isOwnKeyChannel(c), pub = c.title === 'Public';
  const ok = await confirm({
    title: 'Leave the channel ' + c.title + '?',
    text: 'The channel is taken off your radio. Messages saved on this PC stay, and you can still read them.',
    note: own ? 'This channel has its own key. The key is gone when you leave, and you need it to join again. If you only want less chatter, hide the chat instead.'
      : pub ? 'Most people write in Public. You can join it again at any time, but you will not hear them until you do.'
        : 'You can join it again at any time.',
    ok: 'Leave channel', danger: true,
  });
  if (!ok) return false;
  const r = await run('channel.leave', { conv: c.id }, 'You left ' + c.title + '.');
  return r.ok;
}
