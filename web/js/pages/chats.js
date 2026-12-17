// Conversations on the left, one thread on the right, details on demand.
import { h, icon, iconBtn, keyed, arrowNav } from '../dom.js';
import { S, subscribe, thread, loadMessages, isReady, isOffline, saveUi, contact, onEvent, changed } from '../store.js';
import { call } from '../bridge.js';
import { run, toast, confirm, copy, menu, empty, spinner, sound, segmented, dialog, toggle } from '../ui.js';
import { clock, dayName, listTime, fullTime, trip, byteLen, hopsText, plural, hue, ago, typeName, distance, km } from '../format.js';
import { avatar, contactPanel, contactForConv, snrBadge, showOnMap, startTrace, fact } from '../parts.js';
import { go, openConnectPanel } from '../nav.js';
import { repeatsOf, forgetRepeats } from '../repeats.js';
import { buildReply, parseReply, buildMention, splitMentions, mentionsMe, buildLocation, parseLocation, buildCard, parseCard, previewText } from '../msgkit.js';
import { emojiPicker } from '../emoji.js';
import { scopeChip, scopeName, scopeWords, tally } from '../regions.js';
import { scopeDialog, joinDialog, leaveChannel, scopeInfo } from '../channels.js';

let root, els = {}, openId = '', query = '', filter = 'all', visible = false;
let peek = false;      // opened by the app, not by the owner: stays unread until it is touched
let details = null, detailsOn = false, shownMsg = null, atEnd = true, unseen = 0, firstUnread = null, drawnFor = '';
let replyTo = null;                        // { id, name, text } the message the answer is for
let findOn = false, findQ = '', hitI = 0, findJump = false, findLoading = false;
let mention = null;                        // { items, at, i } while the name list is open
let roomBusy = false, hiddenOpen = false;
const hiddenSet = () => S.ui.hidden || (S.ui.hidden = {});
const isHid = id => !!(S.ui.hidden && S.ui.hidden[id]);
let only = null;                           // { conv, scope }: show only messages that came with this region
const mentioned = new Set();               // chats with an unread message that names me (this session)
const muted = () => S.ui.muted || (S.ui.muted = {});
const myName = () => (S.self && S.self.name) || '';

export const isOpen = id => visible && openId === id;

export function init(el) {
  root = el;
  muted();
  els.search = h('input.search', { type: 'search', placeholder: 'Search chats', aria: { label: 'Search chats' }, data: { testid: 'chat-search' }, spellcheck: false, oninput: e => { query = e.target.value.trim().toLowerCase(); drawList(); } });
  els.list = h('div.conv-list', { data: { testid: 'conv-list' }, role: 'list' });
  els.none = h('div');
  els.side = h('div.list-pane',
    h('header.pane-head', h('h1', 'Chats'),
      iconBtn('check2', 'Mark all as read', markAllRead, { data: { testid: 'read-all' } }),
      iconBtn('edit', 'New message or join a channel', e => newMenu(e.currentTarget), { data: { testid: 'new-chat' }, aria: { haspopup: 'menu', expanded: 'false' } })),
    h('div.pane-tools', h('div.search-wrap', icon('search'), els.search),
      segmented([{ id: 'all', name: 'All' }, { id: 'unread', name: 'Unread' }, { id: 'people', name: 'People' }, { id: 'channels', name: 'Channels' }], 'all', v => { filter = v; drawList(); }, { label: 'Show', testid: 'chat-filter' })),
    h('div.scroll', els.list, els.hiddenRow = h('div.hidden-wrap'), els.none));
  arrowNav(els.list, '.conv');

  els.head = h('header.thread-head');
  els.roomBar = h('div.room-bar', { hidden: true, data: { testid: 'room-bar' } });
  els.findInput = h('input.find-input', { type: 'search', placeholder: 'Find in this chat', spellcheck: false, aria: { label: 'Find in this chat' }, data: { testid: 'find-input' }, oninput: onFindInput, onkeydown: onFindKey });
  els.findCount = h('span.find-count', { role: 'status', data: { testid: 'find-count' } });
  els.findBar = h('div.find-bar', { hidden: true, role: 'search', data: { testid: 'find-bar' } },
    icon('search'), els.findInput, els.findCount,
    iconBtn('arrow-down', 'Next match (Enter)', () => findStep(1), { class: 'turn-down', data: { testid: 'find-next' } }),
    iconBtn('arrow-down', 'Previous match (Shift+Enter)', () => findStep(-1), { class: 'turn-up', data: { testid: 'find-prev' } }),
    iconBtn('x', 'Close search (Esc)', closeFind, { data: { testid: 'find-close' } }));
  els.msgs = h('div.msgs', { data: { testid: 'messages' }, role: 'log', aria: { label: 'Messages', live: 'off' } });
  els.scroll = h('div.scroll.thread-scroll', { tabIndex: -1, onscroll }, els.older = h('div.older'), els.msgs);
  els.jump = h('button.jump', { hidden: true, data: { testid: 'jump-newest' }, onclick: () => toEnd(true) });
  els.input = h('textarea.composer-input', { rows: 1, maxLength: 2000, aria: { label: 'Message' }, data: { testid: 'composer' }, oninput: onType, onkeydown: onComposerKey, onclick: updateMention, onblur: () => setTimeout(() => { if (mention && !els.mentionList.contains(document.activeElement)) closeMention(); }, 150) });
  els.send = h('button.btn.primary.send', { data: { testid: 'send' }, title: 'Send (Enter)', aria: { label: 'Send' }, onclick: send }, icon('send'), h('span', 'Send'));
  els.left = h('div.bytes', { role: 'status', hidden: true, data: { testid: 'bytes-left' } });
  els.attach = iconBtn('plus', 'Add to message', e => openAttach(e.currentTarget), { class: 'tool', data: { testid: 'attach-btn' }, aria: { haspopup: 'menu', expanded: 'false' } });
  els.emojiBtn = iconBtn('smile', 'Add an emoji', e => emojiPicker(e.currentTarget, insertAtCursor), { class: 'tool', data: { testid: 'emoji-btn' }, aria: { haspopup: 'dialog', expanded: 'false' } });
  els.replyBar = h('div.reply-bar', { hidden: true, data: { testid: 'reply-bar' } });
  els.mentionList = h('div.mention-list', { hidden: true, role: 'listbox', aria: { label: 'People to mention' }, data: { testid: 'mention-list' } });
  els.box = h('div.composer-box', els.attach, els.emojiBtn, els.input, els.left, els.send);
  els.composer = h('div.composer');
  els.thread = h('div.thread-pane', { data: { testid: 'thread' } }, els.head, els.findBar, els.roomBar, els.only = h('div.only-bar', { hidden: true, role: 'status', data: { testid: 'only-bar' } }), h('div.thread-body', els.scroll, els.jump), els.composer);
  const touched = () => { if (peek) { peek = false; markRead(); } };
  els.thread.addEventListener('pointerdown', touched); els.thread.addEventListener('keydown', touched); els.thread.addEventListener('wheel', touched, { passive: true });
  els.blank = h('div.thread-pane.blank');
  els.details = h('aside.side-panel', { hidden: true, aria: { label: 'Details' }, data: { testid: 'chat-details' } });
  root.append(els.side, els.thread, els.blank, els.details);

  subscribe(['conversations', 'state', 'settings', 'clock', 'regions', 'ui'], () => { if (visible) { needMessages(); drawList(); drawHead(); drawComposer(); drawRoom(); refreshChannelDetails(); } });
  subscribe(['messages', 'settings', 'self'], () => { if (visible) drawMsgs(); });
  subscribe(['contacts'], () => { if (visible) { drawList(); drawHead(); drawRoom(); drawComposer(); } });
  onEvent('message', (conv, m) => {
    if (!m.outgoing && mentionsMe(m.text, myName())) mentioned.add(conv);
    if (conv !== openId || !visible) return;
    if (m.outgoing) atEnd = true; else if (!atEnd) unseen++;
    if (atEnd && document.hasFocus()) markRead();
  });
  addEventListener('focus', () => { if (visible && openId && atEnd) markRead(); });
  new ResizeObserver(() => { if (atEnd) els.scroll.scrollTop = els.scroll.scrollHeight; }).observe(els.scroll);
}

function needMessages() {
  if (!openId && !narrow() && S.convs.length && !isOffline()) openBest();
  const t = openId && S.convById.has(openId) ? thread(openId) : null;
  if (t && !t.loaded && !t.loading && !t.error) loadMessages(openId);
}

const narrow = () => root.clientWidth < 620;

export function show(p) {
  visible = true;
  if (p.conv) open(p.conv, p.msg);
  else if (!openId && !narrow()) {
    openBest();
  } else if (openId) markRead();
  needMessages();                     // they are forgotten when all chats are deleted or another radio connects
  if (details) details.refresh();
  drawAll();
}
function openBest() {
  const vis = S.convs.filter(x => !isHid(x.id)), last = S.convById.get(S.ui.lastConv), c = (last && !isHid(last.id) && last) || vis.find(x => x.unread) || vis[0];
  if (c) open(c.id, null, true);
}
export function hide() { visible = false; }
/** Ctrl+F: in an open chat it searches the chat, the next Ctrl+F searches the list of chats. */
export function find() {
  if (openId && !(findOn && document.activeElement === els.findInput)) { openFind(); return; }
  if (openId && narrow()) back();
  els.search.focus(); els.search.select();
}
export function resize() { if (visible) drawPanes(); }
export function escape() {
  if (mention) { closeMention(); return true; }
  if (findOn) { closeFind(); return true; }
  if (detailsOn) { closeDetails(); return true; }
  if (replyTo && document.activeElement === els.input) { setReply(null); return true; }
  if (document.activeElement === els.search && query) { els.search.value = ''; query = ''; drawList(); return true; }
  if (openId && narrow()) { back(); return true; }
  return false;
}

function drawAll() { drawPanes(); drawList(); drawHead(); drawFind(); drawRoom(); drawMsgs(); drawComposer(); }
function drawPanes() {
  root.classList.toggle('one', narrow());
  root.classList.toggle('has-open', !!openId);
  els.thread.hidden = !openId;
  els.blank.hidden = !!openId;
  if (!openId) {
    els.blank.replaceChildren(S.convs.length ? empty({ icon: 'chat', title: 'Pick a chat', text: 'Choose a conversation on the left, or start a new one.' }) : '');
  }
  els.details.hidden = !detailsOn;
}

// ------------------------------------------------------------------ the list

function rows() {
  const out = S.convs.filter(c => {
    const hid = isHid(c.id);
    if (hid && !query && !hiddenOpen) return false;
    if (hid && filter === 'unread' && c.id !== openId) return false;
    if (c.id === openId && filter === 'unread') return true;
    if (filter === 'unread' && !c.unread) return false;
    if (filter === 'people' && c.isChannel) return false;
    if (filter === 'channels' && !c.isChannel) return false;
    if (!query) return true;
    return c.title.toLowerCase().includes(query) || (c.last && previewText(c.last.text).toLowerCase().includes(query));
  });
  return out.sort((a, b) => (isHid(a.id) - isHid(b.id)) || (b.lastActivity || 0) - (a.lastActivity || 0) || a.title.localeCompare(b.title));
}

function newMenu(anchor) {
  menu(anchor, [
    { label: 'New message', icon: 'edit', testid: 'new-chat-person', run: () => go('contacts', { pick: true }) },
    { label: 'Join a channel…', icon: 'hash', testid: 'join-channel', disabled: !isReady(), hint: isReady() ? null : 'Connect your radio first', run: joinChannel },
  ], { testid: 'new-menu', align: 'start' });
}
async function joinChannel() {
  const conv = await joinDialog();
  if (!conv) return;
  for (let i = 0; i < 20 && !S.convById.has(conv); i++) await new Promise(r => setTimeout(r, 100));
  if (visible) open(conv);
}
function toggleHide(c) {
  const hs = hiddenSet(), now = !hs[c.id];
  if (now) hs[c.id] = true; else delete hs[c.id];
  saveUi();
  drawList(); drawHead();
  toast(now ? c.title + ' is hidden. Nothing was deleted. Find it under “Hidden chats” at the end of the list.' : c.title + ' is back in your list.', { kind: 'ok' });
}

/** An unread message in this chat names my radio. */
function hasMention(c) {
  if (!c.unread) { mentioned.delete(c.id); return false; }
  if (mentioned.has(c.id)) return true;
  const t = S.msgs.get(c.id);
  if (t && t.loaded) return t.list.filter(m => !m.outgoing).slice(-c.unread).some(m => mentionsMe(m.text, myName()));
  return !!c.last && !c.last.outgoing && mentionsMe(c.last.text, myName());
}

function drawList() {
  const list = rows();
  keyed(els.list, list, c => c.id, c => JSON.stringify([c.title, c.unread, c.available, c.last, c.id === openId, S.ui.drafts[c.id], S.settings.clock24, new Date().getDate(), !!muted()[c.id], hasMention(c), myName(), isHid(c.id), c.scope, c.isChannel && !c.scope && S.regions && S.regions.default]), c => {
    const d = c.id !== openId && S.ui.drafts[c.id];
    const l = c.last, quiet = !!muted()[c.id], hid = isHid(c.id), at = !hid && hasMention(c), sc = c.isChannel && c.scope ? c.scope : null;
    return h('button.conv' + (c.unread ? '.unread' : '') + (c.available ? '' : '.away') + (quiet ? '.muted' : '') + (hid ? '.is-hidden' : ''), {
      role: 'listitem', data: { conv: c.id, testid: 'conv', fid: 'conv' + c.id }, aria: { current: c.id === openId ? 'true' : null }, onclick: () => { open(c.id); if (isReady()) els.input.focus(); },
    }, avatar(personOf(c)),
    h('span.conv-text',
      h('span.conv-top', h('strong', c.title), sc && h('span.scope-mini', { title: sc === '*' ? 'Region: everywhere' : 'Region: ' + sc, data: { testid: 'scope-mini' } }, sc), hid && h('span.hid-mark', { title: 'Hidden chat' }, icon('hide'), h('span', 'Hidden')), quiet && h('span.quiet-mark', { title: 'Muted', aria: { label: 'Muted' } }, icon('mute')), h('time', l ? listTime(l.time) : '')),
      h('span.conv-sub', h('span.preview', d ? [h('em', 'Draft: '), d] : l ? [l.outgoing ? 'You: ' : c.isChannel && l.sender ? l.sender + ': ' : '', previewText(l.text)] : h('span.dim', c.isChannel ? 'Channel, no messages yet' : 'No messages yet')),
        at && h('span.at-mark', { title: 'Someone mentioned you', aria: { label: 'You were mentioned' }, data: { testid: 'at-mark' } }, '@'),
        c.unread && !hid ? h('span.badge' + (quiet ? '.calm' : ''), { aria: { label: c.unread + ' unread' + (quiet ? ', muted' : '') } }, c.unread > 99 ? '99+' : c.unread) : null)));
  });
  const nHid = S.convs.filter(c => isHid(c.id)).length;
  if (!nHid) hiddenOpen = false;
  const hk = nHid + ':' + hiddenOpen + ':' + !!query;
  if (els.hiddenRow._k !== hk) {
    els.hiddenRow._k = hk;
    els.hiddenRow.replaceChildren(nHid && !query ? h('button.hidden-row', { data: { testid: 'hidden-row' }, aria: { expanded: String(hiddenOpen) }, onclick: () => { hiddenOpen = !hiddenOpen; drawList(); } },
      icon('hide'), h('span', 'Hidden chats (' + nHid + ')'), h('small', hiddenOpen ? 'Close' : 'Show')) : '');
  }
  const allHid = nHid > 0 && S.convs.length === nHid && filter === 'all' && !query;
  let none = '';
  if (!list.length) {
    if (!S.convs.length) none = isOffline()
      ? empty({ icon: 'chat', title: 'No chats yet', text: 'Connect your radio to see your channels and people.', actions: h('button.btn.primary', { onclick: openConnectPanel }, 'Connect a radio'), testid: 'chats-empty' })
      : empty({ icon: 'chat', title: 'No chats yet', text: 'Pick a person in Contacts to send the first message.', actions: h('button.btn.primary', { onclick: () => go('contacts', { pick: true }) }, 'Open contacts'), testid: 'chats-empty' });
    else none = empty({ title: allHid ? 'All chats are hidden' : query ? 'Nothing found' : filter === 'unread' ? 'All read' : 'Nothing here', text: allHid ? 'Open “Hidden chats” below to see them.' : query ? 'No chat matches “' + query + '”.' : filter === 'unread' ? 'You are up to date.' : 'Choose All to see every chat.', testid: 'chats-none' });
  }
  if (els.none._k !== (none && none.textContent)) { els.none._k = none && none.textContent; els.none.replaceChildren(none); }
  const any = S.convs.some(c => c.unread && !isHid(c.id));
  els.side.querySelector('[data-testid=read-all]').disabled = !any;
}
const personOf = c => c.isChannel ? c : { ...(contactForConv(c) || {}), name: c.title, title: c.title };

async function markAllRead() {
  if (!S.convs.some(c => c.unread && !isHid(c.id))) return;
  const r = await call('chat.read', { all: true });
  if (!r.ok) { toast(r.text || 'The chats could not be marked as read.', { kind: 'error' }); return; }
  for (const c of S.convs) c.unread = 0;
  mentioned.clear();
  changed('conversations');
  drawList();
  toast('All chats are marked as read.', { kind: 'ok' });
}

// ------------------------------------------------------------------ opening a chat

export function open(id, msgId, quiet) {
  if (!id) return;
  if (id !== openId) {
    saveDraft();
    openId = id; drawnFor = ''; atEnd = true; unseen = 0; shownMsg = null;
    replyTo = null; closeMention(); if (findOn) { findOn = false; findQ = ''; els.findInput.value = ''; }
    if (detailsOn) { detailsOn = false; }
    const c = S.convById.get(id);
    firstUnread = c && c.unread ? { n: c.unread } : null;
    els.input.value = S.ui.drafts[id] || '';
    els.msgs.replaceChildren(); els.msgs._rows = null;
    S.ui.lastConv = id; saveUi();
    if (!thread(id).loaded) loadMessages(id);
  }
  if (msgId) { const m = thread(id).list.find(x => x.id === msgId); if (m) shownMsg = msgId; }
  peek = !!quiet;
  if (visible) { drawAll(); grow(); toEnd(); markRead(); }
}
function back() {
  saveDraft();
  const was = openId;
  openId = ''; detailsOn = false; replyTo = null; findOn = false; findQ = ''; closeMention(); drawAll();
  const row = els.list.querySelector('[data-conv="' + CSS.escape(was) + '"]');
  if (row) row.focus();
}
function markRead() {
  const c = S.convById.get(openId);
  if (c && c.unread && !peek) { call('chat.read', { conv: openId }); c.unread = 0; mentioned.delete(openId); }
}
function saveDraft() {
  if (!openId) return;
  const t = els.input.value;
  if ((S.ui.drafts[openId] || '') === t) return;
  if (t.trim()) S.ui.drafts[openId] = t; else delete S.ui.drafts[openId];
  saveUi();
}

// ------------------------------------------------------------------ head

const roomOf = p => p && p.type === 'room' && !p.missing ? (p.room || { open: false, saved: false }) : null;

function toggleMute(c) {
  const m = muted();
  if (m[c.id]) delete m[c.id]; else m[c.id] = true;
  saveUi();
  drawList(); drawHead();
  toast(m[c.id] ? c.title + ' is muted. You still see new messages, but nothing makes a sound.' : c.title + ' is not muted any more.', { kind: 'ok' });
}

function drawHead() {
  const c = S.convById.get(openId);
  if (!openId) return;
  const p = contactForConv(c);
  const k = JSON.stringify([c && [c.id, c.title, c.available], p && [p.lastSeen && ago(p.lastSeen), p.hops, p.hasPos, p.type, p.whyNoTrace, p.missing, p.room], detailsOn, S.state.state, !!muted()[openId], findOn, c && c.scope, S.regions && [S.regions.default, S.regions.known, S.regions.supported], isHid(openId), isReady()]);
  if (els.head._k === k) return;
  els.head._k = k;
  if (!c) { els.head.replaceChildren(h('button.iconbtn.back', { title: 'Back', aria: { label: 'Back' }, onclick: back }, icon('left')), h('div.thread-title', h('h2', 'Chat'))); return; }
  const sub = c.isChannel ? 'Channel. Everyone who has it can read along.'
    : p && !p.missing ? (p.type !== 'person' ? typeName[p.type] + ' · ' : '') + (p.lastSeen ? 'Heard ' + ago(p.lastSeen) : 'Not heard yet') + (p.hops >= 0 ? ' · ' + hopsText(p.hops) : '')
      : 'Not on this radio right now';
  const room = roomOf(p), quiet = !!muted()[c.id];
  els.head.replaceChildren(
    iconBtn('left', 'Back to all chats', back, { class: 'back', data: { testid: 'chat-back' } }),
    avatar(personOf(c)),
    h('div.thread-title', h('h2', { title: c.title }, c.title, quiet && h('span.quiet-mark', { title: 'Muted' }, icon('mute'))), h('p', sub, c.isChannel && scopeTag(c))),
    p && !p.missing && p.hasPos ? iconBtn('pin', 'Show on map', () => showOnMap(p.key), { class: 'wide-only' }) : '',
    c.isChannel ? iconBtn('filter', 'Show by region', e => pickOnly(e.currentTarget, c), { data: { testid: 'only-btn' } }) : '',
    iconBtn('search', 'Find in this chat (Ctrl+F)', () => openFind(), { data: { testid: 'find-btn' }, aria: { pressed: String(findOn) } }),
    iconBtn('info', detailsOn ? 'Hide details' : 'Show details', () => detailsOn ? closeDetails() : openDetails(null), { data: { testid: 'chat-details-btn' }, aria: { label: 'Details', pressed: String(detailsOn) } }),
    iconBtn('more', 'More', e => menu(e.currentTarget, [
      p && { label: 'Show on map', icon: 'pin', disabled: !p.hasPos, run: () => showOnMap(p.key) },
      p && { label: 'Trace the route', icon: 'route', disabled: !isReady() || !!p.whyNoTrace || p.missing, run: () => startTrace(p.key) },
      p && !p.missing && p.type === 'person' && { label: 'Share this contact', icon: 'card', testid: 'menu-share-card', disabled: !isReady(), run: () => shareThisContact(p) },
      c.isChannel && { label: 'Region (scope)…', icon: 'globe', testid: 'scope-menu', hint: scopeInfo(c).text, run: () => scopeDialog(c) },
      { label: quiet ? 'Turn sound on' : 'Mute this chat', icon: 'mute', testid: 'mute', hint: quiet ? 'Muted now' : 'No sound or notices for new messages', run: () => toggleMute(c) },
      room && room.open && { label: 'Log out of this room', icon: 'lock', testid: 'room-logout', run: () => roomLogout(p) },
      { label: isHid(c.id) ? 'Show this chat again' : 'Hide this chat', icon: 'hide', testid: 'hide-chat', hint: isHid(c.id) ? null : 'Out of the list, nothing deleted', run: () => toggleHide(c) },
      c.isChannel && { label: 'Leave this channel…', icon: 'unplug', danger: true, testid: 'leave-channel', disabled: !isReady() || !c.available, run: () => leaveChannel(c) },
      '-',
      { label: 'Delete this chat', icon: 'trash', danger: true, testid: 'chat-clear', run: () => clearChat(c) },
    ].filter(Boolean), { testid: 'chat-menu' }), { data: { testid: 'chat-more' } }));
}

function scopeTag(c) {
  const si = scopeInfo(c);
  return h('button.scope-tag' + (si.chosen ? '.chosen' : ''), { data: { testid: 'scope-tag' }, title: 'Region: ' + si.text + (si.chosen ? '' : si.isDefault ? ' (your default)' : '') + '. Click to change.', aria: { label: 'Region ' + si.text + '. Change' }, onclick: () => scopeDialog(c) },
    icon('globe'), h('span', si.text));
}

async function clearChat(c) {
  if (!await confirm({ title: 'Delete the chat “' + c.title + '”?', text: 'All its messages are deleted from this PC. This cannot be undone.', note: 'Other people keep their own copies.', ok: 'Delete chat', danger: true })) return;
  const r = await run('chat.clear', { conv: c.id }, 'Chat deleted.');
  if (r.ok) { forgetRepeats(c.id); S.msgs.delete(c.id); els.msgs._rows = null; els.msgs.replaceChildren(); if (c.id === openId) loadMessages(c.id); }
}

// ------------------------------------------------------------------ room servers

function drawRoom() {
  const c = S.convById.get(openId), p = contactForConv(c), room = roomOf(p);
  if (!room) { els.roomBar.hidden = true; els.roomBar._k = ''; return; }
  const k = JSON.stringify([room, roomBusy, p.key]);
  els.roomBar.hidden = false;
  if (els.roomBar._k === k) return;
  els.roomBar._k = k;
  els.roomBar.classList.toggle('on', !!room.open);
  els.roomBar.replaceChildren(...[
    roomBusy ? spinner() : icon(room.open ? 'check' : 'lock'),
    h('span.room-text', { title: room.open ? 'Rooms can end a login without saying so. If no new posts come in, log out and in again.' : null }, room.open ? 'Logged in' : 'Log in to read this board'),
    !room.open && room.saved && h('button.btn.small.primary', { data: { testid: 'room-login' }, disabled: roomBusy || !isReady(), onclick: () => roomLogin(p, true) }, 'Log in'),
    !room.open && !room.saved && h('button.btn.small.primary', { data: { testid: 'room-login' }, disabled: roomBusy || !isReady(), onclick: () => roomLogin(p, false) }, 'Log in…'),
    !room.open && room.saved && h('button.btn.small', { data: { testid: 'room-forget' }, disabled: roomBusy, onclick: () => roomForget(p) }, 'Forget password')].filter(Boolean));
}

function setRoom(p, patch) {
  const full = contact(p.key);
  if (full) { full.room = { ...(full.room || { open: false, saved: false }), ...patch }; changed('contacts'); }
}

async function roomLogin(p, saved) {
  if (roomBusy) return;
  if (saved) {
    roomBusy = true; drawRoom();
    const r = await call('room.login', { key: p.key, remember: false });
    roomBusy = false;
    if (r.ok) { setRoom(p, { open: true }); toast('Logged in to ' + p.name + '.', { kind: 'ok' }); }
    else toast(r.text || 'The log in did not work. Please try again.', { kind: 'error' });
    drawRoom();
    return;
  }
  const ok = await loginDialog(p);
  if (ok) { setRoom(p, { open: true, saved: ok.remember }); toast('Logged in to ' + p.name + '.', { kind: 'ok' }); }
  drawRoom();
}

/** The password lives only in the field of this dialog. The field is emptied when it closes. */
function loginDialog(p) {
  let pw = null;
  return dialog({
    title: 'Log in to ' + p.name, cls: 'room-login',
    build: done => {
      pw = h('input.room-pw', { id: 'room-pw', type: 'password', autocomplete: 'off', spellcheck: false, maxLength: 15, aria: { label: 'Password' }, data: { testid: 'room-password', first: '' }, onkeydown: e => { if (e.key === 'Enter') { e.preventDefault(); go(); } } });
      const remember = h('input', { type: 'checkbox', data: { testid: 'room-remember' } });
      const err = h('p.inline-error', { role: 'alert', hidden: true });
      const okBtn = h('button.btn.primary', { data: { testid: 'room-ok' }, onclick: go }, 'Log in');
      const cancel = h('button.btn', { onclick: () => { pw.value = ''; done(false); } }, 'Cancel');
      async function go() {
        if (okBtn.disabled) return;
        err.hidden = true;
        okBtn.disabled = true; cancel.disabled = true; pw.disabled = true;
        const label = okBtn.firstChild; okBtn.replaceChildren(spinner(), 'Logging in…');
        const keep = remember.checked;
        const r = await call('room.login', { key: p.key, password: pw.value, remember: keep });
        okBtn.disabled = false; cancel.disabled = false; pw.disabled = false;
        okBtn.replaceChildren(label);
        if (r.ok) { pw.value = ''; done({ remember: keep }); return; }
        err.hidden = false;
        err.replaceChildren(icon('warn'), h('span', plainLoginError(r.text)));
        pw.focus(); pw.select();
      }
      return [h('div.dialog-body',
        h('p', 'This room keeps its messages behind a password. Your radio logs in and the board shows its posts.'),
        h('div.room-field', h('label', { for: 'room-pw' }, 'Password'), pw),
        h('p.quiet', 'Open rooms accept an empty password, so you can leave this blank.'),
        h('label.check', remember, h('span', 'Remember on this PC'), h('small', 'Saved for your Windows user only.')),
        err),
      h('footer.dialog-foot', cancel, okBtn)];
    },
  }).then(v => { if (pw) pw.value = ''; return v || null; });
}
function plainLoginError(t) {
  t = String(t || '');
  if (/do not know the command/i.test(t)) return 'This version cannot log in to rooms yet.';
  if (/no answer|timeout|timed out/i.test(t)) return 'The room did not answer. Rooms stay silent when the password is wrong, or it may be out of range.';
  if (/password|denied|wrong|refus/i.test(t)) return 'The room did not accept that password.';
  return t || 'The log in did not work. Please try again.';
}
async function roomForget(p) {
  if (!await confirm({ title: 'Forget the password?', text: 'The saved password for ' + p.name + ' is deleted from this PC. You can type it again next time.', ok: 'Forget password' })) return;
  const r = await run('room.forget', { key: p.key }, 'Password forgotten.');
  if (r.ok) { setRoom(p, { saved: false }); drawRoom(); }
}
async function roomLogout(p) {
  const r = await run('room.logout', { key: p.key }, 'Logged out of ' + p.name + '.');
  if (r.ok) { setRoom(p, { open: false }); drawRoom(); drawComposer(); }
}

// ------------------------------------------------------------------ messages

const GAP = 5 * 60000;
function drawMsgs() {
  if (!openId) return;
  const t = thread(openId), c = S.convById.get(openId);
  const before = { top: els.scroll.scrollTop, height: els.scroll.scrollHeight, first: els.msgs.firstChild };
  els.older.replaceChildren(
    t.error ? h('div.inline-error', icon('warn'), h('div', h('p', t.error), h('button.btn.small', { onclick: () => loadMessages(openId, t.loaded) }, 'Try again')))
      : t.loading ? h('p.quiet', spinner(), t.loaded ? 'Loading older messages…' : 'Loading messages…')
        : t.more ? h('button.btn.small', { data: { testid: 'load-older' }, onclick: () => loadMessages(openId, true) }, 'Show older messages')
          : t.loaded && !t.list.length ? empty({ icon: c && c.isChannel ? 'hash' : 'chat', title: c && c.isChannel ? 'Quiet so far' : 'Say hello', text: c && c.isChannel ? 'Messages in ' + c.title + ' appear here. Anyone with this channel can read them.' : 'Messages you send to ' + (c ? c.title : 'this contact') + ' appear here.', testid: 'thread-empty' })
            : t.list.length ? h('p.quiet.begin', S.settings.saveHistory ? 'This is the beginning of the chat.' : 'Chats are not being saved on this PC.') : '');
  const items = [];
  let day = '', prev = null;
  // the count becomes a message once, so that the line stays where it is when more arrives
  if (firstUnread && firstUnread.n && t.loaded) { const x = t.list.filter(m => !m.outgoing).slice(-firstUnread.n)[0]; firstUnread = x ? { id: x.id } : null; }
  const mark = firstUnread && firstUnread.id !== undefined ? t.list.find(m => m.id === firstUnread.id) : null;
  const pickScope = only && only.conv === openId ? only : null;
  for (const m of t.list) {
    if (pickScope && !m.outgoing && (m.scope || null) !== pickScope.scope) continue;
    const d = dayName(m.time);
    if (d !== day) { items.push({ k: 'd' + d, day: d }); day = d; prev = null; }
    if (mark && m === mark) { items.push({ k: 'new', line: true }); prev = null; }
    const joined = prev && prev.outgoing === m.outgoing && prev.sender === m.sender && m.time - prev.time < GAP;
    items.push({ k: 'm' + m.id, m, joined });
    prev = m;
  }
  let lastOut = null;
  for (const m of t.list) if (m.outgoing) lastOut = m.id;
  const known = S.contacts.length, me = myName();
  keyed(els.msgs, items, i => i.k, i => i.m ? JSON.stringify([i.m, repeatsOf(openId, i.m), i.joined, shownMsg === i.m.id, lastOut === i.m.id, S.settings.clock24, isReady(), findQ, me, known]) : i.k,
    i => i.day ? h('div.day', h('span', i.day)) : i.line ? h('div.day.new', { data: { testid: 'unread-line' } }, h('span', 'New')) : bubble(i.m, i.joined, c, lastOut === i.m.id));
  if (drawnFor !== openId && t.loaded) { drawnFor = openId; toEnd(); }
  else if (atEnd) els.scroll.scrollTop = els.scroll.scrollHeight;
  else if (before.first && els.msgs.firstChild !== before.first && els.scroll.scrollHeight > before.height && before.top < 200) els.scroll.scrollTop = before.top + els.scroll.scrollHeight - before.height;
  drawOnly(t, c);
  drawJump();
  drawFind();
  if (detailsOn && shownMsg) drawMsgDetails();
}

/** The bar above the messages while only one region is shown. */
function drawOnly(t, c) {
  const on = only && only.conv === openId && c && c.isChannel;
  els.only.hidden = !on;
  if (!on) return;
  const all = t.list.filter(m => !m.outgoing), hit = all.filter(m => (m.scope || null) === only.scope).length;
  els.only.replaceChildren(icon('filter'), h('span', { data: { testid: 'only-text' } }, 'Only ', h('b', only.scope ? scopeName(only.scope) : 'region not known'), ': ' + hit + ' of ' + plural(all.length, 'received message') + (t.more ? ' loaded' : '') + '. Your own are always shown.'),
    h('button.btn.small', { data: { testid: 'only-off' }, onclick: () => { only = null; drawMsgs(); toEnd(); } }, 'Show all'));
}
function pickOnly(anchor, c) {
  const list = thread(c.id).list.filter(m => !m.outgoing), counts = tally(list);
  menu(anchor, [
    { label: 'All messages', checked: !(only && only.conv === c.id), hint: plural(list.length, 'message') + ' received', testid: 'only-all', run: () => { only = null; drawMsgs(); toEnd(); } },
    ...counts.map(([s, n]) => ({ label: s ? 'Only ' + scopeName(s) : 'Region not known', checked: !!only && only.conv === c.id && only.scope === s, hint: plural(n, 'message'), testid: 'only-' + (s === '*' ? 'none' : s === '?' ? 'unknown' : s || 'null'), run: () => { only = { conv: c.id, scope: s }; drawMsgs(); toEnd(); } })),
  ], { testid: 'only-menu', label: 'Show by region' });
}

function stateWords(m) {
  switch (m.state) {
    case 'queued': return 'Waiting to send';
    case 'sending': return m.attempt > 0 ? 'Trying again (' + (m.attempt + 1) + ')…' : 'Sending…';
    case 'sent': return 'Sent';
    case 'delivered': return m.tripMs > 0 ? 'Delivered in ' + trip(m.tripMs) : 'Delivered';
    case 'noack': return 'No answer';
    case 'failed': return 'Not sent';
    default: return '';
  }
}
const stateIcon = { queued: 'clock', sending: 'clock', sent: 'check', delivered: 'check2', noack: 'warn', failed: 'warn' };

const isRoomChat = c => { const p = c && contactForConv(c); return !!p && p.type === 'room'; };

function bubble(m, joined, c, last) {
  const bad = m.state === 'failed' || m.state === 'noack';
  const open = shownMsg === m.id;
  const board = c && (c.isChannel || isRoomChat(c));
  const named = board && !m.outgoing && !joined;
  const rep = repeatsOf(openId, m);
  const mine = !m.outgoing && mentionsMe(m.text, myName());
  const card = parseCard(m.text);
  const reply = card ? null : parseReply(m.text);
  const body = reply ? reply.body : m.text;
  const spot = card ? null : parseLocation(body);
  return h('div.msg' + (m.outgoing ? '.out' : '.in') + (joined ? '.joined' : '') + (bad ? '.bad' : '') + (open ? '.open' : '') + (mine ? '.mine' : ''), { data: { testid: 'msg', id: m.id, state: m.state } },
    named && h('span.sender.n' + hue(m.sender), m.sender || 'Someone'),
    mine && !joined && !named && null,
    h('div.msg-line',
      h('div.bubble', { tabIndex: 0, role: 'button', title: m.outgoing ? stateWords(m) + ', ' + fullTime(m.time) : fullTime(m.time), aria: { expanded: String(open) }, data: { fid: 'b' + m.id },
        onclick: () => { if (String(getSelection())) return; toggleMsg(m.id); },
        onkeydown: e => { if ((e.key === 'Enter' || e.key === ' ') && e.target === e.currentTarget) { e.preventDefault(); toggleMsg(m.id); } } },
      mine && h('span.mine-tag', { data: { testid: 'mine-tag' } }, 'Mentions you'),
      reply && quoteBlock(reply, m, c),
      card ? [card.rest && richText(card.rest), contactCard(card)] : [richText(body), spot && locationCard(spot)],
      h('span.meta', clock(m.time), m.outgoing && icon(stateIcon[m.state] || 'check'))),
      h('div.msg-tools',
        iconBtn('reply', 'Reply', () => setReply(m, c), { data: { testid: 'msg-reply' } }),
        card && !card.rest ? null : iconBtn('copy', 'Copy text', () => copy(m.text, 'Message')),
        iconBtn('info', 'Message details', () => openDetails(m.id)))),
    bad ? h('div.msg-state.bad', { data: { testid: 'msg-state' } }, h('span', stateWords(m) + '.' + (m.error ? ' ' + m.error : m.state === 'noack' ? ' It may still have arrived.' : '')),
      h('button.linkish', { data: { testid: 'retry', fid: 'r' + m.id }, disabled: !isReady(), onclick: () => { run('chat.retry', { conv: openId, id: m.id }); els.input.focus(); } }, 'Try again'))
      : m.outgoing && rep ? [repeatsLine(rep), rep === 'none' && sendAgain(m), open && h('div.msg-state', { data: { testid: 'msg-state' } }, stateWords(m) + '. Channels do not confirm who received it.')]
      : m.outgoing && (open || last) ? h('div.msg-state', { data: { testid: 'msg-state' } }, stateWords(m) + (m.state === 'sent' && c && c.isChannel ? '. Channels do not confirm who received it.' : ''))
        // how a received message got here, always under its bubble: "Direct" or "2 repeaters away"
        : !m.outgoing ? h('div.msg-state.msg-hops', { data: { testid: 'msg-hops' }, title: hopsKnown(m) ? 'How many repeaters passed this message on' : 'The radio gives no count for messages that come over a saved route' }, icon('route'), cameText(m), c && c.isChannel && m.scope && scopeChip(m.scope, 'msg-scope')) : null);
}
/** Under your own channel messages: how often a repeater was heard passing it on. */
function repeatsLine(r) {
  return h('div.msg-state.msg-hops', { data: { testid: 'msg-repeats' }, title: r === 'none' ? 'No repeater was heard passing it on. It may still have reached radios nearby.' : 'How often your radio heard a repeater pass on the channel packet that came right after you sent this. On a busy channel it can be somebody else’s.' },
    icon('route'), r === 'listening' ? 'Listening for repeats…' : r === 'none' ? 'No repeats heard' : 'Heard ' + plural(r.n, 'repeat'));
}
function sendAgain(m) {
  return h('div.msg-state.again',
    h('button.linkish', { data: { testid: 'send-again', fid: 'a' + m.id }, disabled: !isReady(), onclick: () => run('chat.retry', { conv: openId, id: m.id }, 'Sent again.') }, icon('refresh'), 'Send again'),
    h('span', 'Some people may get it twice.'));
}
// private messages over a saved route arrive without a count (path length 0xFF), so never call those "Direct"
const hopsKnown = m => m.hops != null && m.hops >= 0;
const cameText = m => hopsKnown(m) ? hopsText(m.hops) : 'Repeater count not reported';
function toggleMsg(id) {
  if (detailsOn) { openDetails(id); return; }
  shownMsg = shownMsg === id ? null : id; drawMsgs();
}

// ----- text, mentions, quotes, cards

/** Text with the find hits marked. Built from text nodes and <mark>, never from HTML. */
function marked(s) {
  if (!findQ || !s) return [s];
  const out = [], low = s.toLowerCase();
  let at = 0, i;
  while ((i = low.indexOf(findQ, at)) >= 0) {
    if (i > at) out.push(s.slice(at, i));
    out.push(h('mark.hit', s.slice(i, i + findQ.length)));
    at = i + findQ.length;
  }
  out.push(s.slice(at));
  return out;
}

function richText(text) {
  const out = [];
  for (const p of splitMentions(text)) {
    if (p.mention !== undefined) {
      const me = p.mention.toLowerCase() === myName().toLowerCase() && !!myName();
      out.push(h('span.mention' + (me ? '.me' : ''), { data: { testid: 'mention-chip' }, title: me ? 'This is you' : 'Mentioned in this message' }, '@', marked(p.mention)));
    } else out.push(linked(p.text));
  }
  return out;
}

/** Web addresses stay plain text. A small button copies them. */
function linked(text) {
  const out = [], re = /https?:\/\/[^\s<>"']+/gi;
  let at = 0, m;
  while ((m = re.exec(text))) {
    out.push(marked(text.slice(at, m.index)));
    const url = m[0].replace(/[.,;:!?)]+$/, '');
    out.push(h('span.url', marked(url)), h('button.url-copy', { title: 'Copy web address', aria: { label: 'Copy web address' }, onclick: e => { e.stopPropagation(); copy(url, 'Web address'); } }, icon('copy')));
    at = m.index + url.length;
  }
  out.push(marked(text.slice(at)));
  return out;
}

function quoteBlock(r, m, c) {
  const who = r.name === myName() && myName() ? 'You' : r.name;
  return h('button.quote', { data: { testid: 'quote' }, title: 'Go to the message', aria: { label: 'Reply to ' + who + ': ' + r.quote + '. Go to the message.' },
    onclick: e => { e.stopPropagation(); jumpToQuoted(r, m, c); } },
  h('strong', who), h('span', marked(r.quote)));
}
const norm = s => String(s || '').replace(/\s+/g, ' ').trim();
function jumpToQuoted(r, m, c) {
  const t = thread(openId), i = t.list.findIndex(x => x.id === m.id), want = norm(r.quote.replace(/…$/, ''));
  const me = myName();
  for (let j = i - 1; j >= 0; j--) {
    const x = t.list[j];
    const fromThem = r.name === me && me ? x.outgoing : !x.outgoing && (x.sender === r.name || (!c.isChannel && !x.sender && c.title === r.name));
    if (fromThem && norm(previewText(x.text)).startsWith(want)) { scrollToMsg(x.id); return; }
  }
  toast('That message is not loaded. Scroll up or search the chat to find it.');
}
function scrollToMsg(id) {
  const el = els.msgs.querySelector('[data-id="' + id + '"]');
  if (!el) return;
  atEnd = false;
  el.scrollIntoView({ block: 'center' });
  el.classList.add('flash');
  setTimeout(() => el.classList.remove('flash'), 1600);
  const b = el.querySelector('.bubble'); if (b) b.focus({ preventScroll: true });
  drawJump();
}

function locationCard(p) {
  const me = S.self && S.self.lat != null && S.self.lon != null && !(S.self.lat === 0 && S.self.lon === 0) ? { lat: S.self.lat, lon: S.self.lon } : null;
  return h('div.location-card', { data: { testid: 'location-card' } }, icon('pin'),
    h('div.card-text', h('strong', 'Location'), h('small', me ? (km(me, p) < .05 ? 'Same place as your radio' : distance(me, p) + ' from you') : 'Your own place is not known')),
    h('button.btn.small', { onclick: e => { e.stopPropagation(); go('map', { place: { lat: p.lat, lon: p.lon } }); } }, 'Show on map'));
}

const cardTypeName = { person: 'Person', repeater: 'Repeater', room: 'Room', sensor: 'Sensor' };
const haveContact = key => S.contacts.some(x => (x.keyFull || x.key || '').toUpperCase().startsWith(key.slice(0, 12)));
function contactCard(card, preview) {
  const have = haveContact(card.key);
  return h('div.contact-card', { data: { testid: 'contact-card' } }, avatar({ name: card.name, type: card.type }),
    h('div.card-text', h('strong', card.name), h('small', cardTypeName[card.type] + ' · id ' + card.key.slice(0, 4).toUpperCase() + '…')),
    preview ? null : have ? h('span.have', { title: 'This contact is on your radio' }, icon('check'), 'Already in your contacts')
      : h('button.btn.small', { data: { testid: 'card-add' }, disabled: !isReady(), onclick: e => { e.stopPropagation(); addCard(card); } }, 'Add to my radio'));
}
async function addCard(card) {
  if (!await confirm({ title: 'Add ' + card.name + ' to your radio?', text: 'This puts ' + cardTypeName[card.type].toLowerCase() + ' “' + card.name + '” on your radio. The name comes from the message and is not checked.', note: 'Only add people you know. Their id starts with ' + card.key.slice(0, 8) + '.', ok: 'Add to radio' })) return;
  const r = await run('contact.add', { key: card.key, name: card.name, type: card.type }, card.name + ' is on your radio now.');
  if (r.ok) drawMsgs();
}

function onscroll() {
  const s = els.scroll;
  const was = atEnd;
  atEnd = s.scrollHeight - s.scrollTop - s.clientHeight < 60;
  if (atEnd && !was) { unseen = 0; if (document.hasFocus()) markRead(); }
  if (atEnd !== was) drawJump();
  if (s.scrollTop < 80 && openId && thread(openId).loaded && thread(openId).more && !thread(openId).loading) loadMessages(openId, true);
}
function toEnd(smooth) {
  atEnd = true; unseen = 0;
  els.scroll.scrollTo({ top: els.scroll.scrollHeight, behavior: smooth ? 'smooth' : 'auto' });
  drawJump();
}
function drawJump() {
  els.jump.hidden = atEnd || !openId;
  els.jump.replaceChildren(icon('arrow-down'), unseen ? plural(unseen, 'new message') : 'Newest');
}

// ------------------------------------------------------------------ search in the open chat

function openFind() {
  if (!openId) return;
  findOn = true;
  if (narrow() && detailsOn) closeDetails();
  els.findBar.hidden = false;
  els.head._k = ''; drawHead();
  els.findInput.focus(); els.findInput.select();
  if (findQ) loadAllOlder();
  drawFind();
}
function closeFind() {
  if (!findOn) return;
  findOn = false; findQ = ''; els.findInput.value = '';
  els.findBar.hidden = true;
  els.head._k = ''; drawHead();
  drawMsgs();
  if (isReady()) els.input.focus();
}
function onFindInput() {
  findQ = els.findInput.value.trim().toLowerCase();
  hitI = Infinity; findJump = true;
  if (findQ) loadAllOlder();
  drawMsgs();
}
function onFindKey(e) {
  if (e.key === 'Enter') { e.preventDefault(); findStep(e.shiftKey ? -1 : 1); }
  else if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); closeFind(); }
}
function findStep(d) {
  const n = els.msgs.querySelectorAll('mark.hit').length;
  if (!n) return;
  hitI = ((Math.min(hitI, n - 1) + d) % n + n) % n; findJump = true;
  drawFind();
}
/** Loads the older messages until all of them are here, so every hit is found. */
async function loadAllOlder() {
  if (findLoading) return;
  const id = openId;
  findLoading = true; drawFind();
  try {
    while (findOn && openId === id) {
      const t = thread(id);
      if (!t.more && !t.loading) break;
      if (t.error) break;
      if (t.loading) { await new Promise(r => setTimeout(r, 40)); continue; }
      await loadMessages(id, true);
    }
  } finally { findLoading = false; drawFind(); }
}
function drawFind() {
  els.findBar.hidden = !findOn;
  if (!findOn) return;
  const marks = [...els.msgs.querySelectorAll('mark.hit')];
  if (hitI > marks.length - 1) hitI = Math.max(0, marks.length - 1);
  marks.forEach((x, i) => x.classList.toggle('cur', i === hitI));
  const t = openId ? thread(openId) : null;
  els.findCount.textContent = !findQ ? '' : marks.length ? (hitI + 1) + ' of ' + marks.length + (findLoading ? '…' : '') : findLoading ? 'Searching…' : t && t.error ? 'Could not load all' : 'No matches';
  els.findCount.classList.toggle('none', !!findQ && !marks.length && !findLoading);
  for (const b of els.findBar.querySelectorAll('.iconbtn[data-testid=find-next],.iconbtn[data-testid=find-prev]')) b.disabled = marks.length < 2;
  if (findJump && marks[hitI]) {
    findJump = false; atEnd = false;
    marks[hitI].scrollIntoView({ block: 'center' });
    drawJump();
  }
}

// ------------------------------------------------------------------ composer

function drawComposer() {
  const c = S.convById.get(openId);
  const p = contactForConv(c), room = roomOf(p);
  const locked = !!room && !room.open;
  const ok = isReady() && c && c.available && !locked;
  const k = [openId, ok, S.state.state, c && c.available, locked].join();
  if (els.composer._k !== k) {
    els.composer._k = k;
    if (ok) {
      els.composer.replaceChildren(els.mentionList, els.replyBar, els.box);
      els.input.placeholder = c.isChannel ? 'Message everyone in ' + c.title : room ? 'Write on ' + c.title : 'Message ' + c.title;
      grow();
    } else {
      els.composer.replaceChildren(h('div.composer-off', icon(locked && isReady() ? 'lock' : 'info'),
        h('span', locked && isReady() ? 'Log in to this room to write on its board.' : isOffline() ? 'Connect your radio to send messages.' : !c || c.available ? 'You can write as soon as the radio is ready…' : c.isChannel ? 'This channel is not on the connected radio, so you cannot write here.' : 'This contact is not on the connected radio, so you cannot write here.'),
        isOffline() && h('button.btn.small.primary', { onclick: openConnectPanel }, 'Connect')));
    }
  }
  drawReply();
  drawBytes();
}

// replying
function setReply(m, c) {
  if (!m) replyTo = null;
  else replyTo = { id: m.id, name: m.outgoing ? myName() : m.sender || (c && c.title) || '', text: previewText(m.text) };
  if (replyTo && !replyTo.name) { replyTo = null; toast('You need a name on your radio to quote a message.', { kind: 'error' }); return; }
  drawReply(); drawBytes();
  if (replyTo && isReady()) els.input.focus();
}
function drawReply() {
  els.replyBar.hidden = !replyTo;
  if (!replyTo) { els.replyBar.replaceChildren(); return; }
  els.replyBar.replaceChildren(icon('reply'),
    h('div.reply-text', h('strong', 'Reply to ' + (replyTo.name === myName() ? 'yourself' : replyTo.name)), h('span', replyTo.text.length > 80 ? replyTo.text.slice(0, 79) + '…' : replyTo.text)),
    iconBtn('x', 'Cancel reply', () => { setReply(null); els.input.focus(); }, { data: { testid: 'reply-cancel' } }));
}
const outgoing = () => {
  const text = els.input.value.trim();
  return replyTo && text ? buildReply(replyTo.name, replyTo.text, text) || text : text;
};

const maxBytes = () => { const c = S.convById.get(openId); return (c && c.maxBytes) || 140; };
function drawBytes() {
  const left = maxBytes() - byteLen(outgoing());
  els.left.hidden = left > 30;
  els.left.classList.toggle('over', left < 0);
  els.left.textContent = left < 0 ? plural(-left, 'letter') + ' too long' : plural(left, 'letter') + ' left';
  els.send.disabled = left < 0 || !els.input.value.trim();
}
function grow() {
  els.input.style.height = 'auto';
  els.input.style.height = Math.min(160, els.input.scrollHeight) + 'px';
}
let draftTimer = 0;
function onType() { drawBytes(); grow(); clearTimeout(draftTimer); draftTimer = setTimeout(saveDraft, 600); updateMention(); }

function insertAtCursor(s) {
  const i = els.input, a = i.selectionStart ?? i.value.length, b = i.selectionEnd ?? a;
  i.value = i.value.slice(0, a) + s + i.value.slice(b);
  i.selectionStart = i.selectionEnd = a + s.length;
  setTimeout(() => i.focus(), 0);
  onType();
}

// mentions
function mentionToken() {
  const i = els.input, pos = i.selectionStart;
  if (pos == null || i.selectionEnd !== pos) return null;
  const m = /(^|\s)@([^\s@\[\]]{0,24})$/.exec(i.value.slice(0, pos));
  return m ? { at: pos - m[2].length - 1, q: m[2].toLowerCase(), pos } : null;
}
function mentionCandidates(q) {
  const c = S.convById.get(openId), out = [], seen = new Set();
  const add = (name, sub) => {
    if (!name || seen.has(name.toLowerCase()) || name === myName()) return;
    if (q && !name.toLowerCase().includes(q)) return;
    seen.add(name.toLowerCase()); out.push({ name, sub });
  };
  if (c) { const list = thread(openId).list; for (let i = list.length - 1; i >= 0; i--) if (!list[i].outgoing) add(list[i].sender, 'Wrote here'); }
  for (const x of S.contacts) if (x.type === 'person' || x.type === 'room') add(x.name, 'Contact');
  out.sort((a, b) => (a.sub === 'Wrote here' ? 0 : 1) - (b.sub === 'Wrote here' ? 0 : 1) || (q ? +!a.name.toLowerCase().startsWith(q) - +!b.name.toLowerCase().startsWith(q) : 0));
  return out.slice(0, 8);
}
function updateMention() {
  const c = S.convById.get(openId), tok = c && els.input.isConnected ? mentionToken() : null;
  if (!tok || !c || !(c.isChannel || isRoomChat(c))) { closeMention(); return; }
  const items = mentionCandidates(tok.q);
  if (!items.length) { closeMention(); return; }
  mention = { items, tok, i: mention ? Math.min(mention.i, items.length - 1) : 0 };
  drawMention();
}
function drawMention() {
  els.mentionList.hidden = false;
  els.input.setAttribute('aria-expanded', 'true');
  els.mentionList.replaceChildren(...mention.items.map((x, n) => h('div.mention-item' + (n === mention.i ? '.on' : ''), {
    role: 'option', id: 'mention-' + n, aria: { selected: String(n === mention.i) }, data: { testid: 'mention' },
    onmousedown: e => { e.preventDefault(); pickMention(n); },
  }, avatar({ name: x.name }, 's'), h('span', x.name), h('small', x.sub))));
  els.input.setAttribute('aria-activedescendant', 'mention-' + mention.i);
  const on = els.mentionList.children[mention.i]; if (on) on.scrollIntoView({ block: 'nearest' });
}
function closeMention() {
  if (!mention && els.mentionList.hidden) return;
  mention = null;
  els.mentionList.hidden = true;
  els.mentionList.replaceChildren();
  els.input.removeAttribute('aria-expanded'); els.input.removeAttribute('aria-activedescendant');
}
function pickMention(n) {
  const x = mention && mention.items[n], tok = mention && mention.tok;
  if (!x) return;
  const i = els.input, tag = buildMention(x.name) + ' ';
  i.value = i.value.slice(0, tok.at) + tag + i.value.slice(tok.pos);
  i.selectionStart = i.selectionEnd = tok.at + tag.length;
  closeMention(); i.focus(); onType();
}

function onComposerKey(e) {
  if (mention) {
    if (e.key === 'ArrowDown' || e.key === 'ArrowUp') { e.preventDefault(); mention.i = (mention.i + (e.key === 'ArrowDown' ? 1 : -1) + mention.items.length) % mention.items.length; drawMention(); return; }
    if ((e.key === 'Enter' && !e.shiftKey) || e.key === 'Tab') { e.preventDefault(); pickMention(mention.i); return; }
    if (e.key === 'Escape') { e.preventDefault(); e.stopPropagation(); closeMention(); return; }
  }
  if (e.key === 'Escape' && replyTo) { e.preventDefault(); e.stopPropagation(); setReply(null); return; }
  if (e.key === 'Enter' && !e.shiftKey && !e.isComposing) { e.preventDefault(); send(); }
  else if (e.key === 'ArrowLeft' || e.key === 'ArrowRight' || e.key === 'Home' || e.key === 'End') setTimeout(updateMention, 0);
}

async function sendText(conv, text) {
  const r = await call('chat.send', { conv, text });
  if (!r.ok) { toast(r.text || 'The message could not be sent.', { kind: 'error' }); sound('error'); }
  else sound('sent');
  return r;
}

async function send() {
  const text = outgoing(), conv = openId;
  if (!els.input.value.trim() || !isReady()) return;
  if (byteLen(text) > maxBytes()) { toast('This message is too long for one packet. Shorten it or send it in two parts.', { kind: 'error' }); return; }
  clearTimeout(draftTimer);
  const typed = els.input.value, was = replyTo;
  els.input.value = ''; replyTo = null; closeMention(); saveDraft(); grow(); drawReply(); drawBytes();
  atEnd = true; firstUnread = null; shownMsg = null;
  const r = await call('chat.send', { conv, text });
  if (!r.ok) {
    toast(r.text || 'The message could not be sent.', { kind: 'error' }); sound('error');
    if (r.data && r.data.msg) return;             // it is in the chat, marked as not sent, with a Try again button
    if (conv === openId && !els.input.value) { els.input.value = typed; replyTo = was; onType(); drawReply(); } else S.ui.drafts[conv] = typed;
  } else sound('sent');
}

// ----- the + menu: location and contact cards

function openAttach(anchor) {
  menu(anchor, [
    { label: 'Share my location', icon: 'pin', testid: 'attach-location', run: shareLocation },
    { label: 'Share a contact', icon: 'card', testid: 'attach-card', run: shareContact },
  ], { align: 'start', testid: 'attach-menu', label: 'Add to message', onclose: () => { els.attach.setAttribute('aria-expanded', 'false'); setTimeout(() => { if (!document.activeElement || document.activeElement === document.body) els.attach.focus(); }, 0); } });
}

async function shareLocation() {
  const c = S.convById.get(openId), conv = openId;
  if (!c) return;
  const s = S.self, ok = s && typeof s.lat === 'number' && typeof s.lon === 'number' && !(s.lat === 0 && s.lon === 0);
  const text = ok ? buildLocation(s.lat, s.lon) : null;
  if (!text) {
    await confirm({ title: 'No location to share', text: 'Your radio does not know where it is. Set its location in Radio first (type it in or let it use this PC), then share it here.', ok: 'OK', cancel: 'Close' });
    return;
  }
  const who = c.isChannel ? 'Everyone who has the channel ' + c.title + ' can read it, and it shows where you are.' : 'Only ' + c.title + ' can read it. It shows where you are.';
  const yes = await confirm({ title: 'Share your location?', text: 'This message will be sent exactly as written:', rows: [['Message', text]], note: who + ' It cannot be taken back.', ok: 'Send location' });
  if (!yes || openId !== conv) return;
  atEnd = true;
  await sendText(conv, text);
}

/** A list to choose from (with search), then a preview and a Send button. */
function pickDialog({ title, items, build, searchLabel, sendLabel, intro }) {
  return dialog({
    title, cls: 'pick-card',
    build: done => {
      let chosen = null;
      const body = h('div.dialog-body');
      const foot = h('footer.dialog-foot');
      const listPage = () => {
        const q = h('input.search', { type: 'search', placeholder: searchLabel, spellcheck: false, aria: { label: searchLabel }, data: { first: '', testid: 'card-search' }, oninput: draw });
        const list = h('div.pick-list', { role: 'list', data: { testid: 'card-list' } });
        function draw() {
          const t = q.value.trim().toLowerCase();
          const shown = items.filter(x => !t || x.label.toLowerCase().includes(t)).slice(0, 60);
          list.replaceChildren(...(shown.length ? shown.map(x => h('button.pick-row', { role: 'listitem', data: { testid: 'card-pick' }, onclick: () => { chosen = x; previewPage(); } },
            avatar(x.avatar), h('span.pick-text', h('strong', x.label), h('small', x.sub)))) : [h('p.quiet', 'Nothing found.')]));
        }
        draw();
        arrowNav(list, '.pick-row');
        q.addEventListener('keydown', e => { if (e.key === 'ArrowDown') { e.preventDefault(); const f = list.querySelector('.pick-row'); if (f) f.focus(); } });
        body.replaceChildren(intro && h('p', intro), h('div.search-wrap', icon('search'), q), list);
        foot.replaceChildren(h('button.btn', { onclick: () => done(null) }, 'Cancel'));
        setTimeout(() => q.focus(), 0);
      };
      const previewPage = () => {
        const b = build(chosen);
        body.replaceChildren(h('p', b.say), b.card, b.warn && h('p.note', icon('info'), h('span', b.warn)));
        foot.replaceChildren(h('button.btn', { onclick: listPage }, 'Back'),
          h('button.btn.primary', { data: { testid: 'card-send' }, disabled: !b.text, onclick: () => done({ chosen, text: b.text }) }, sendLabel));
        const s = foot.querySelector('.primary'); if (s) s.focus();
      };
      listPage();
      return [body, foot];
    },
  });
}

const cardOf = x => ({ name: x.name, key: x.keyFull || x.key, type: ['person', 'repeater', 'room', 'sensor'].includes(x.type) ? x.type : 'person' });

async function shareContact() {
  const c = S.convById.get(openId), conv = openId;
  if (!c) return;
  const items = S.contacts.filter(x => (x.keyFull || x.key || '').length === 64 && x.type !== 'unknown')
    .map(x => ({ id: x.key, label: x.name, sub: typeName[x.type] || 'Contact', avatar: x, x }));
  if (!items.length) { toast('You have no contacts to share yet.'); return; }
  const res = await pickDialog({
    title: 'Share a contact', items, searchLabel: 'Search contacts', sendLabel: 'Send contact', intro: 'Choose the contact to send to ' + c.title + '.',
    build: it => cardPreview(it.x, c),
  });
  if (res && openId === conv) { atEnd = true; await sendText(conv, res.text); }
}
async function shareThisContact(p) {
  const full = contact(p.key) || p;
  const items = S.convs.filter(x => x.available && x.id !== openId)
    .map(x => ({ id: x.id, label: x.title, sub: x.isChannel ? 'Channel' : 'Person', avatar: personOf(x), conv: x }));
  const res = await pickDialog({
    title: 'Share ' + p.name, items, searchLabel: 'Search chats', sendLabel: 'Send contact', intro: 'Choose the chat to send ' + p.name + ' to.',
    build: it => cardPreview(full, it.conv),
  });
  if (res) { const r = await sendText(res.chosen.conv.id, res.text); if (r.ok) toast('Contact sent to ' + res.chosen.label + '.', { kind: 'ok' }); }
}
function cardPreview(x, to) {
  const card = cardOf(x), text = buildCard(card, (to && to.maxBytes) || 140);
  const prev = parseCard(text || '');
  return {
    text,
    say: 'This card goes to ' + to.title + '. It holds the name, the kind and the public key:',
    card: prev ? contactCard(prev, true) : h('p.inline-error', icon('warn'), h('span', 'This card does not fit in one message.')),
    warn: to.isChannel ? 'Everyone who has the channel ' + to.title + ' can read it and add this contact.' : 'Only ' + to.title + ' can read it.',
  };
}

// ------------------------------------------------------------------ details

function openDetails(msgId) { shownMsg = msgId; detailsOn = true; drawPanes(); drawDetails(); drawHead(); drawMsgs(); const b = els.details.querySelector('button'); if (b) b.focus({ preventScroll: true }); }
function closeDetails() { detailsOn = false; shownMsg = null; drawPanes(); drawHead(); drawMsgs(); els.input.focus(); }

function muteRow(c) {
  return h('section.panel-sec', h('h3', 'Sound'),
    toggle('Mute this chat', !!muted()[c.id], on => { if (on !== !!muted()[c.id]) toggleMute(c); }, { hint: 'No sound or notices for new messages. Mentions of you still come through.', testid: 'mute-details' }));
}

function refreshChannelDetails() {
  const c = S.convById.get(openId);
  if (!detailsOn || shownMsg || !c || !c.isChannel) return;
  const k = JSON.stringify([c.scope, S.regions, isHid(c.id)]);
  if (els.details._sk === k) return;
  els.details._sk = k;
  if (els.details.firstChild) drawDetails();
}

function regionRow(c) {
  const si = scopeInfo(c);
  return h('section.panel-sec', { data: { testid: 'scope-row' } }, h('h3', 'Region (scope)'),
    h('div.mini-row.scope-line', icon('globe'), h('span', si.text + (si.chosen ? '' : si.isDefault ? ' (your default)' : ' (no region chosen)')),
      h('button.btn.small', { data: { testid: 'scope-details' }, onclick: () => scopeDialog(c) }, 'Change…')),
    h('p.quiet', 'Only repeaters that carry this region pass your messages on. It does not filter what you hear.'),
    h('div.panel-actions', h('button.btn.small', { data: { testid: 'hide-details' }, onclick: () => toggleHide(c) }, icon('hide'), isHid(c.id) ? 'Show this chat again' : 'Hide this chat')));
}

function drawDetails() {
  const c = S.convById.get(openId), p = contactForConv(c);
  els.details.replaceChildren();
  details = null;
  if (shownMsg) { drawMsgDetails(); return; }
  if (p) {
    const box = h('div.panel-scroll');
    els.details.append(box);
    details = contactPanel(box, { where: 'chats', onclose: closeDetails });
    details.show(p.key, p);
    box.append(muteRow(c));
    return;
  }
  const names = new Map();
  for (const m of thread(openId).list) if (!m.outgoing && m.sender) names.set(m.sender, (names.get(m.sender) || 0) + 1);
  const people = [...names].sort((a, b) => b[1] - a[1]);
  els.details.append(h('div.panel-scroll',
    h('header.panel-head', avatar(c, 'l'), h('div.panel-title', h('h2', c.title), h('p', 'Channel')), iconBtn('x', 'Close', closeDetails, { data: { testid: 'panel-close' } })),
    h('p.note', icon('info'), h('span', 'A channel is like a group chat. Everyone whose radio has this channel can read it and write in it. Nobody confirms that a message arrived.')),
    muteRow(c),
    regionRow(c),
    h('section.panel-sec', { data: { testid: 'chatter-help' } }, h('h3', 'Too much chatter?'),
      h('p', 'A region does not filter what you hear. It only limits where your own messages go. To get quieter, mute or hide the busy channel, and join a local one, such as #wny.')),
    h('section.panel-sec', h('h3', 'People writing here'),
      people.length ? h('ul.plain', people.map(([n, k]) => {
        const who = S.contacts.find(x => x.name === n);
        return h('li.mini-row', avatar({ name: n }, 's'), who ? h('button.linkish', { onclick: () => go('contacts', { key: who.key }) }, n) : h('span', n), h('small', plural(k, 'message')));
      })) : h('p.quiet', 'Nobody yet.'))));
}

function drawMsgDetails() {
  const m = thread(openId).list.find(x => x.id === shownMsg), c = S.convById.get(openId);
  if (!m) return;
  const k = JSON.stringify([m, S.settings.clock24]);
  if (els.details._k === k && els.details.firstChild) return;
  els.details._k = k;
  const p = contactForConv(c) || (!m.outgoing && S.contacts.find(x => x.name === m.sender)) || null;
  const full = p && contact(p.key);
  els.details.replaceChildren(h('div.panel-scroll', { data: { testid: 'msg-details' } },
    h('header.panel-head', h('div.panel-title', h('h2', 'Message details'), h('p', m.outgoing ? 'Sent by you' : 'From ' + (m.sender || c.title))), iconBtn('x', 'Close', closeDetails, { data: { testid: 'panel-close' } })),
    h('blockquote', m.text),
    h('dl.facts',
      fact('Time', fullTime(m.time)),
      m.outgoing ? fact('Delivery', stateWords(m) + (m.error ? '. ' + m.error : '')) : null,
      m.outgoing && m.attempt > 0 ? fact('Tries', String(m.attempt + 1)) : null,
      !m.outgoing ? fact('Signal', snrBadge(m.snr), 'How clearly your radio heard the last step') : null,
      !m.outgoing ? fact('Came', cameText(m)) : null,
      !m.outgoing && c && c.isChannel ? fact('Region', [scopeName(m.scope), h('small', ' ' + scopeWords(m.scope))]) : null,
      fact('Length', plural(byteLen(m.text), 'byte'))),
    h('div.panel-actions', h('button.btn', { onclick: () => copy(m.text, 'Message') }, icon('copy'), 'Copy text'),
      full && full.hasPos ? h('button.btn', { onclick: () => showOnMap(full.key) }, icon('pin'), 'Map') : '',
      full ? h('button.btn', { onclick: () => go('contacts', { key: full.key }) }, icon('person'), 'Contact') : ''),
    !m.outgoing && !full && c.isChannel ? h('p.note', icon('info'), h('span', 'Names in channels are typed by the sender and are not checked. ' + (m.sender || 'This sender') + ' is not in your contacts.')) : ''));
}
