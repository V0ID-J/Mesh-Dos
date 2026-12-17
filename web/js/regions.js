// Regions (scopes) in words. A scope is "*" (sent without a region), a name, "?" (a region that is not in the list) or null (not known).
import { h, icon } from './dom.js';
import { S } from './store.js';

/** Published by wnymeshcore.org/region-settings and /region-settings/gta. Keep in step with RegionKit.Published. */
export const KNOWN = [
  ['wny', 'Western New York'], ['us-ny', 'New York State'], ['onny', 'Ontario and New York'], ['northeast', 'Northeast US'], ['east', 'Eastern US'], ['us', 'United States'],
  ['na', 'North America'], ['can', 'Canada'], ['on', 'Ontario'], ['yyz', 'Toronto area'],
];
const WHERE = new Map(KNOWN);
export const regionPlace = n => WHERE.get(n) || '';
export const scopeName = s => s === '*' ? 'No region' : s === '?' ? 'Unknown region' : s || 'Not known';
/** The full sentence, for tooltips and details. */
export function scopeWords(s) {
  if (s === '*') return 'Sent without a region (unscoped), so every repeater that allows it passes it on.';
  if (s === '?') return 'Sent with a region that is not in your list. You can add names in Settings, Regions.';
  if (s) return 'Sent with the region ' + s + (regionPlace(s) ? ' (' + regionPlace(s) + ')' : '') + '. Only repeaters that carry it pass it on.';
  return 'Not known. The raw packet was not overheard, or the channel has its own key.';
}
export const scopeClass = s => s === '*' ? '.none' : s === '?' ? '.unknown' : '';
export const scopeChip = (s, testid) => h('span.scope-chip' + scopeClass(s), { data: { testid, scope: s }, title: scopeWords(s) }, icon('globe'), scopeName(s));
/** Every name the app looks for in overheard packets. */
export function recognized() {
  const out = KNOWN.map(x => x[0]);
  for (const n of [...(S.ui.regionsKnown || []), ...(S.ui.regionsRecent || []), ...S.convs.map(c => c.scope), S.regions && S.regions.default]) if (n && n !== '*' && !out.includes(n)) out.push(n);
  return out;
}
/** How often each scope occurs, most frequent first: [[scope, count]]. null counts as "not known". */
export function tally(list) {
  const n = new Map();
  for (const x of list) { const k = x.scope || null; n.set(k, (n.get(k) || 0) + 1); }
  return [...n].sort((a, b) => b[1] - a[1]);
}