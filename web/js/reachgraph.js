// Reach graph: which heard/route/trace links exist, how far they reach,
// and the best chain between two nodes. Pure logic, no DOM, no imports.

const R_KM = 6371;
const MI_PER_KM = 0.621371;
const MAX_HOPS = 12;

export const MAX_MI = 250;

export function kmOf(mi) {
  return mi / MI_PER_KM;
}

// Great-circle (haversine) distance in miles between {lat,lon} points.
export function miles(p, q) {
  const rad = d => (d * Math.PI) / 180;
  const dLat = rad(q.lat - p.lat);
  const dLon = rad(q.lon - p.lon);
  const h = Math.sin(dLat / 2) ** 2 +
    Math.cos(rad(p.lat)) * Math.cos(rad(q.lat)) * Math.sin(dLon / 2) ** 2;
  const km = 2 * R_KM * Math.asin(Math.min(1, Math.sqrt(h)));
  return km * MI_PER_KM;
}

// Distance in miles as a short string: one decimal under 10, else whole.
export function fmtMi(mi) {
  if (mi === null || mi === undefined || !Number.isFinite(mi)) return '?';
  if (mi < 10) return (Math.round(mi * 10) / 10).toFixed(1);
  return String(Math.round(mi));
}

function hasPos(p) {
  return !!p && typeof p.lat === 'number' && typeof p.lon === 'number' &&
    Number.isFinite(p.lat) && Number.isFinite(p.lon);
}

function isForwarder(node) {
  return !!node && node.type === 'repeater';
}

export function buildGraph({
  links = [],
  get = () => null,
  selfKey = '',
  selfPos = null,
  selfName = '',
  now = Date.now() / 1000,
  within = 0,
  repeatersOnly = false,
} = {}) {
  const nodes = new Map();
  const edges = [];
  const adj = new Map();
  let timeHidden = 0;
  let unknownTimeHidden = 0;
  let repeaterHidden = 0;

  const nodeOf = key => {
    if (nodes.has(key)) return nodes.get(key);
    let info;
    if (selfKey && key === selfKey) {
      info = {
        key,
        name: selfName || 'Your radio',
        type: 'self',
        pos: hasPos(selfPos) ? { lat: selfPos.lat, lon: selfPos.lon } : null,
        self: true,
      };
    } else {
      const got = get(key);
      if (got) {
        info = {
          key,
          name: got.name,
          type: got.type,
          pos: got.hasPos && hasPos(got) ? { lat: got.lat, lon: got.lon } : null,
          self: false,
        };
      } else {
        info = { key, name: 'Unknown ' + key.slice(0, 4), type: 'unknown', pos: null, self: false };
      }
    }
    return info;
  };

  for (const link of links) {
    if (!link || link.a === link.b) continue;

    if (within > 0) {
      if (link.last === null || link.last === undefined) {
        unknownTimeHidden++;
        continue;
      }
      if (now - link.last > within * 3600) {
        timeHidden++;
        continue;
      }
    }

    const na = nodeOf(link.a);
    const nb = nodeOf(link.b);

    if (repeatersOnly) {
      const ok = (n) => n.type === 'repeater' || n.type === 'self';
      if (!ok(na) || !ok(nb)) {
        repeaterHidden++;
        continue;
      }
    }

    if (!nodes.has(na.key)) nodes.set(na.key, na);
    if (!nodes.has(nb.key)) nodes.set(nb.key, nb);

    const mi = na.pos && nb.pos ? miles(na.pos, nb.pos) : null;
    const edge = {
      a: link.a,
      b: link.b,
      link,
      mi,
      guess: !!link.guess || (mi !== null && mi > MAX_MI),
    };
    edges.push(edge);
    if (!adj.has(link.a)) adj.set(link.a, []);
    if (!adj.has(link.b)) adj.set(link.b, []);
    adj.get(link.a).push(edge);
    adj.get(link.b).push(edge);
  }

  if (selfKey && !nodes.has(selfKey)) nodes.set(selfKey, nodeOf(selfKey));

  return {
    nodes,
    edges,
    adj,
    hidden: timeHidden + unknownTimeHidden,
    timeHidden,
    unknownTimeHidden,
    repeaterHidden,
  };
}

// For each located repeater (and the own radio), how far its links reach.
export function radii(graph) {
  const out = new Map();

  for (const node of graph.nodes.values()) {
    if (!(node.type === 'repeater' || node.type === 'self') || node.pos === null) continue;

    const byOther = new Map();
    let certainMi = 0;
    let certainFar = null;
    let certainFound = false;
    let guessMi = null;
    let guessFar = null;

    for (const edge of graph.adj.get(node.key) || []) {
      const other = edge.a === node.key ? edge.b : edge.a;

      const prev = byOther.get(other);
      if (!prev || (prev.edge.guess && !edge.guess)) {
        byOther.set(other, { key: other, mi: edge.mi, edge });
      }

      if (edge.mi === null) continue;
      if (!edge.guess) {
        if (!certainFound || edge.mi > certainMi) {
          certainMi = edge.mi;
          certainFar = other;
        }
        certainFound = true;
      } else if (edge.mi <= MAX_MI) {
        if (guessMi === null || edge.mi > guessMi) {
          guessMi = edge.mi;
          guessFar = other;
        }
      }
    }

    let mi = 0;
    let certain = false;
    let farKey = null;
    if (certainFound) {
      mi = certainMi;
      certain = true;
      farKey = certainFar;
    } else if (guessMi !== null) {
      mi = guessMi;
      farKey = guessFar;
    }

    const reached = [...byOther.values()].sort((x, y) => {
      if (x.mi === null && y.mi === null) return 0;
      if (x.mi === null) return 1;
      if (y.mi === null) return -1;
      return x.mi - y.mi;
    });

    out.set(node.key, {
      key: node.key,
      mi,
      certain,
      farKey,
      guessMi,
      reached,
      unlocatedCount: reached.filter(r => r.mi === null).length,
    });
  }

  return out;
}

// Fewest hops first, then fewest guessed edges, then shortest total miles.
// Intermediate stops must be repeaters; the two ends may be any node.
export function findChain(graph, fromKey, toKey) {
  if (!graph.nodes.has(fromKey) || !graph.nodes.has(toKey)) return null;

  if (fromKey === toKey) {
    return { stops: [fromKey], edges: [], hops: 0, mi: 0, guesses: 0, unknownLegs: 0 };
  }

  // layers[k] maps node -> best state for walks of exactly k hops.
  const layers = [new Map([[fromKey, { g: 0, m: 0, prev: null, edge: null }]])];

  for (let k = 1; k <= MAX_HOPS; k++) {
    const next = new Map();
    for (const [u, st] of layers[k - 1]) {
      for (const edge of graph.adj.get(u) || []) {
        const v = edge.a === u ? edge.b : edge.a;
        if (v === fromKey) continue;
        const vNode = graph.nodes.get(v);
        if (!vNode) continue;
        if (v !== toKey && !isForwarder(vNode)) continue;

        const g = st.g + (edge.guess ? 1 : 0);
        const m = st.m + (edge.mi === null ? 0 : edge.mi);
        const cur = next.get(v);
        if (!cur || g < cur.g || (g === cur.g && m < cur.m)) {
          next.set(v, { g, m, prev: u, edge });
        }
      }
    }

    layers.push(next);

    if (next.has(toKey)) {
      const stops = [];
      const edges = [];
      let cur = toKey;
      let layer = k;
      while (cur !== null) {
        const st = layers[layer].get(cur);
        stops.unshift(cur);
        if (st.edge) edges.unshift(st.edge);
        cur = st.prev;
        layer--;
      }

      let mi = 0;
      let guesses = 0;
      let unknownLegs = 0;
      for (const e of edges) {
        if (e.mi === null) unknownLegs++;
        else mi += e.mi;
        if (e.guess) guesses++;
      }
      return { stops, edges, hops: edges.length, mi, guesses, unknownLegs };
    }

    if (next.size === 0) break;
  }

  return null;
}

// The located repeater reachable from fromKey that lies closest to toKey.
export function nearestReached(graph, toKey, fromKey) {
  const to = graph.nodes.get(toKey);
  if (!to || !hasPos(to.pos)) return null;

  // everything that can be reached over repeaters, found in one walk
  const seen = new Set([fromKey]), queue = [fromKey];
  for (let i = 0; i < queue.length; i++) {
    for (const edge of graph.adj.get(queue[i]) || []) {
      const v = edge.a === queue[i] ? edge.b : edge.a;
      if (!seen.has(v) && isForwarder(graph.nodes.get(v))) { seen.add(v); queue.push(v); }
    }
  }
  let best = null;
  for (const node of graph.nodes.values()) {
    if (node.key === toKey || node.type !== 'repeater' || !hasPos(node.pos)) continue;
    if (!seen.has(node.key)) continue;
    const mi = miles(node.pos, to.pos);
    if (!best || mi < best.mi) best = { key: node.key, name: node.name, mi };
  }
  return best;
}
