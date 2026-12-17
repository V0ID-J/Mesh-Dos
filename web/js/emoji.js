// Emoji picker: a search field, the recently used emoji and six groups, shown in one popover.
// Only emoji from Unicode 12 or older, no skin tones. Text goes through h() like everywhere else.
import { h } from './dom.js';
import { popover } from './ui.js';
import { S, saveUi } from './store.js';

// Each w holds lowercase words a person might type to find the emoji.
export const GROUPS = [
  {
    id: 'smileys', name: 'Smileys', items: [
      { c: '😀', w: 'smile happy grin face' },
      { c: '😃', w: 'smile happy big eyes' },
      { c: '😄', w: 'smile happy laugh joy' },
      { c: '😁', w: 'grin beaming teeth' },
      { c: '😆', w: 'laugh squint lol' },
      { c: '😅', w: 'sweat smile relief' },
      { c: '🤣', w: 'rofl laugh rolling floor' },
      { c: '😂', w: 'laugh tears joy lol' },
      { c: '🙂', w: 'smile slight calm' },
      { c: '🙃', w: 'upside down silly' },
      { c: '😉', w: 'wink flirt joke' },
      { c: '😊', w: 'blush smile warm' },
      { c: '😇', w: 'angel halo good' },
      { c: '🥰', w: 'love hearts adore' },
      { c: '😍', w: 'heart eyes love' },
      { c: '🤩', w: 'star struck wow' },
      { c: '😘', w: 'kiss blow love' },
      { c: '😋', w: 'yum tasty tongue' },
      { c: '😜', w: 'wink tongue joke' },
      { c: '🤪', w: 'zany crazy silly' },
      { c: '🤔', w: 'thinking hmm wonder' },
      { c: '🤨', w: 'raised eyebrow doubt' },
      { c: '😐', w: 'neutral meh plain' },
      { c: '😴', w: 'sleep zzz tired' },
      { c: '🤯', w: 'mind blown wow shock' },
      { c: '😎', w: 'cool sunglasses nice' },
      { c: '😢', w: 'cry sad tear' },
      { c: '😭', w: 'sob cry loud' },
      { c: '😡', w: 'angry mad rage' },
      { c: '😱', w: 'scream shock fear' },
      { c: '🥳', w: 'party celebrate birthday' },
    ],
  },
  {
    id: 'hands', name: 'Hands and people', items: [
      { c: '👍', w: 'thumbs up yes ok good like' },
      { c: '👎', w: 'thumbs down no bad dislike' },
      { c: '👌', w: 'ok hand fine perfect' },
      { c: '✌️', w: 'peace victory two' },
      { c: '🤞', w: 'fingers crossed luck hope' },
      { c: '🙏', w: 'pray thanks please hope' },
      { c: '👏', w: 'clap applause bravo' },
      { c: '🙌', w: 'raised hands celebrate hooray' },
      { c: '👋', w: 'wave hello hi bye' },
      { c: '🤝', w: 'handshake deal agree' },
      { c: '💪', w: 'strong muscle flex' },
      { c: '👀', w: 'eyes look see watch' },
      { c: '🧠', w: 'brain smart think' },
      { c: '👂', w: 'ear listen hear' },
      { c: '✋', w: 'hand stop high five' },
      { c: '☝️', w: 'point up one wait' },
      { c: '👉', w: 'point right this next' },
      { c: '🙋', w: 'raised hand question me' },
      { c: '🏃', w: 'run runner fast exercise' },
    ],
  },
  {
    id: 'hearts', name: 'Hearts and symbols', items: [
      { c: '❤️', w: 'red heart love' },
      { c: '🧡', w: 'orange heart warm' },
      { c: '💛', w: 'yellow heart friend' },
      { c: '💚', w: 'green heart nature' },
      { c: '💙', w: 'blue heart calm' },
      { c: '💜', w: 'purple heart kind' },
      { c: '💔', w: 'broken heart sad' },
      { c: '💕', w: 'two hearts love' },
      { c: '✨', w: 'sparkles shine magic' },
      { c: '⭐', w: 'star favorite gold' },
      { c: '✅', w: 'check mark done yes' },
      { c: '❌', w: 'cross no wrong' },
      { c: '⚠️', w: 'warning caution alert' },
      { c: '❓', w: 'question what why' },
      { c: '💯', w: 'hundred perfect score' },
      { c: '♻️', w: 'recycle reuse green' },
    ],
  },
  {
    id: 'nature', name: 'Nature and weather', items: [
      { c: '🌞', w: 'sun face bright' },
      { c: '☀️', w: 'sun weather warm' },
      { c: '⛅', w: 'partly cloudy sun' },
      { c: '☁️', w: 'cloud overcast weather' },
      { c: '🌧️', w: 'rain rainy cloud' },
      { c: '⛈️', w: 'storm thunder lightning' },
      { c: '⚡', w: 'lightning bolt zap electric' },
      { c: '❄️', w: 'snow snowflake cold winter' },
      { c: '☃️', w: 'snowman snow winter' },
      { c: '🌫️', w: 'fog mist haze' },
      { c: '🌈', w: 'rainbow colors sky' },
      { c: '☔', w: 'umbrella rain wet' },
      { c: '🌊', w: 'wave ocean sea water' },
      { c: '⛰️', w: 'mountain hill peak' },
      { c: '🌲', w: 'evergreen tree pine forest' },
      { c: '🌳', w: 'tree deciduous leaves' },
      { c: '🌸', w: 'cherry blossom spring flower' },
      { c: '🌍', w: 'earth globe world' },
    ],
  },
  {
    id: 'travel', name: 'Travel and things', items: [
      { c: '🚗', w: 'car auto drive' },
      { c: '🚚', w: 'truck delivery van' },
      { c: '🚲', w: 'bicycle bike ride' },
      { c: '🚆', w: 'train rail' },
      { c: '✈️', w: 'airplane plane flight' },
      { c: '⛵', w: 'sailboat boat sail' },
      { c: '⛺', w: 'tent camp camping' },
      { c: '🏠', w: 'house home' },
      { c: '🔥', w: 'fire flame hot' },
      { c: '🔋', w: 'battery power charge' },
      { c: '🔌', w: 'plug power electric' },
      { c: '📡', w: 'satellite antenna dish signal' },
      { c: '📻', w: 'radio music news' },
      { c: '🧭', w: 'compass direction navigate' },
      { c: '📍', w: 'map pin location place' },
      { c: '🗺️', w: 'map world travel' },
      { c: '🔦', w: 'flashlight torch light' },
      { c: '☕', w: 'coffee tea cup hot' },
      { c: '🔧', w: 'wrench tool fix' },
      { c: '📱', w: 'phone mobile cell' },
      { c: '💻', w: 'laptop computer' },
      { c: '🏁', w: 'checkered flag finish race' },
      { c: '🚩', w: 'flag red marker' },
      { c: '💡', w: 'light bulb idea' },
      { c: '⏰', w: 'alarm clock time' },
    ],
  },
  {
    id: 'food', name: 'Food and fun', items: [
      { c: '🍎', w: 'apple fruit red' },
      { c: '🍌', w: 'banana fruit' },
      { c: '🍓', w: 'strawberry fruit berry' },
      { c: '🍔', w: 'burger hamburger lunch' },
      { c: '🍕', w: 'pizza slice' },
      { c: '🌮', w: 'taco mexican food' },
      { c: '🍰', w: 'cake dessert slice birthday' },
      { c: '🍩', w: 'donut doughnut sweet' },
      { c: '🍺', w: 'beer drink cheers' },
      { c: '🎉', w: 'party popper celebrate' },
      { c: '🎁', w: 'gift present' },
      { c: '⚽', w: 'soccer ball sport football' },
      { c: '🏀', w: 'basketball sport ball' },
      { c: '🎲', w: 'dice game chance' },
      { c: '🎵', w: 'music note song' },
      { c: '🎮', w: 'game controller video play' },
      { c: '🎯', w: 'target bullseye aim goal' },
      { c: '🏆', w: 'trophy win award first' },
      { c: '📚', w: 'books read study' },
    ],
  },
];

// Search index: every item with its words, group name included so "hearts" finds the hearts group.
const INDEX = [];
const BY_CHAR = new Map();
for (const g of GROUPS) {
  const groupWords = g.name.toLowerCase().split(/\s+/);
  for (const it of g.items) {
    INDEX.push({ item: it, words: [...it.w.toLowerCase().split(/\s+/), ...groupWords] });
    if (!BY_CHAR.has(it.c)) BY_CHAR.set(it.c, it);
  }
}

/** Items whose words start with every space-separated term of q. Empty query gives []. */
export function searchEmoji(q) {
  const terms = String(q || '').toLowerCase().split(/\s+/).filter(Boolean);
  if (!terms.length) return [];
  return INDEX.filter(e => terms.every(t => e.words.some(w => w.startsWith(t)))).map(e => e.item);
}

/** The recently used emoji, newest first (a copy). */
export function recentEmoji() {
  return [...(S.ui.emoji || [])];
}

// Index of the button to move to from index i, one row up (dir -1) or down (dir 1).
// Returns i when there is no row that way, or -1 for "above the top row".
function rowMove(all, i, dir) {
  const cur = all[i];
  let row = null;
  for (const b of all) {
    const t = b.offsetTop - cur.offsetTop;
    if (t === 0 || Math.sign(t) !== dir) continue;
    if (row === null || Math.abs(t) < Math.abs(row - cur.offsetTop)) row = b.offsetTop;
  }
  if (row === null) return dir > 0 ? i : -1;
  let best = i, dist = Infinity;
  all.forEach((b, j) => {
    if (b.offsetTop !== row) return;
    const d = Math.abs(b.offsetLeft - cur.offsetLeft);
    if (d < dist) { dist = d; best = j; }
  });
  return best;
}

/**
 * Opens the emoji popover at anchor. onPick(char) runs for each choice; the popover closes
 * after a pick unless Shift was held. Clicking the anchor again closes it (popover() does that).
 */
export function emojiPicker(anchor, onPick, { onclose } = {}) {
  let close = null;

  const search = h('input.emoji-search', {
    type: 'search',
    placeholder: 'Search emoji',
    aria: { label: 'Search emoji' },
    oninput: () => render(),
    onkeydown: e => {
      if (e.key !== 'ArrowDown') return;
      const first = grid.querySelector('.emoji-item');
      if (first) { e.preventDefault(); first.focus(); }
    },
  });
  const grid = h('div.emoji-grid', { onkeydown: gridKey });
  const panel = h('div.emoji-panel', search, grid);

  const button = it => {
    const words = it.w.split(' ');
    return h('button.emoji-item', {
      title: words[0],
      aria: { label: words.slice(0, 2).join(' ') },
      data: { testid: 'emoji' },
      onclick: e => pick(it.c, e.shiftKey),
    }, it.c);
  };

  function render() {
    const q = search.value.trim();
    grid.replaceChildren();
    if (q) {
      const found = searchEmoji(q);
      if (found.length) grid.append(...found.map(button));
      else grid.append(h('p.quiet', 'No emoji found.'));
      return;
    }
    const recent = recentEmoji().slice(0, 16);
    if (recent.length) {
      grid.append(h('h3.emoji-group', 'Recent'), ...recent.map(c => button(BY_CHAR.get(c) || { c, w: c })));
    }
    for (const g of GROUPS) grid.append(h('h3.emoji-group', g.name), ...g.items.map(button));
  }

  function gridKey(e) {
    const cur = e.target;
    if (!cur.classList || !cur.classList.contains('emoji-item')) return;
    if (e.ctrlKey || e.metaKey || e.altKey) return;
    const all = [...grid.querySelectorAll('.emoji-item')];
    const i = all.indexOf(cur);
    if (i < 0) return;
    if (e.key.length === 1 && e.key !== ' ') {
      // typing starts a search
      e.preventDefault();
      search.value += e.key;
      search.focus();
      render();
      return;
    }
    let n = null;
    if (e.key === 'ArrowRight') n = Math.min(all.length - 1, i + 1);
    else if (e.key === 'ArrowLeft') n = Math.max(0, i - 1);
    else if (e.key === 'ArrowDown') n = rowMove(all, i, 1);
    else if (e.key === 'ArrowUp') n = rowMove(all, i, -1);
    else if (e.key === 'Home') n = 0;
    else if (e.key === 'End') n = all.length - 1;
    if (n === null) return;
    e.preventDefault();
    if (n < 0) { search.focus(); return; }
    all[n].focus();
  }

  function pick(c, keep) {
    S.ui.emoji = [c, ...(S.ui.emoji || []).filter(x => x !== c)].slice(0, 16);
    saveUi();
    onPick(c);
    if (keep) {
      // the recent list changed: draw it again and stay on the same emoji
      render();
      const again = [...grid.querySelectorAll('.emoji-item')].find(b => b.textContent === c);
      if (again) again.focus();
      return;
    }
    if (close) close();
  }

  render();
  close = popover(anchor, panel, { align: 'start', cls: 'emoji-pop', label: 'Emoji', testid: 'emoji-panel', onclose });
  return close;
}
