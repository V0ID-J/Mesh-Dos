// Self-check for web/js/reachgraph.js. Run: node tests/check-reachgraph.mjs
import assert from 'node:assert';
import {
  miles, kmOf, MAX_MI, buildGraph, radii, findChain, nearestReached, fmtMi,
} from '../web/js/reachgraph.js';

const NOW = 1800000000;

// Twelve-hex keys.
const K = {
  S: 'a0a0a0a0a0a0',   // own radio
  R1: '110000000001',  // repeater, 0.05 deg north of self (~3.5 mi)
  R2: '220000000002',  // repeater, 0.30 deg north of self (~20.7 mi)
  R3: '330000000003',  // repeater, 4.1 deg north of self (~283 mi)
  R4: '440000000004',  // repeater, 2.6 deg north of self (~180 mi)
  R5: '550000000005',  // repeater, 0.6 deg north of self
  R6: '660000000006',  // repeater, isolated island member
  R7: '770000000007',  // repeater, unlinked to self, close to P1
  Z: '990000000009',   // repeater, island far away
  U: '0e0e0e0e0e0e',   // repeater without a position
  P1: 'b0b0b0b0b0b0',  // person with position
  ROOM: 'ccc000000001',// room with position
  UNK: 'dddd00000001', // not in the directory
};

const SELF_POS = { lat: 44.9, lon: -93.2 };

const DB = {
  [K.R1]: { name: 'Ridge', type: 'repeater', lat: 44.95, lon: -93.2, hasPos: true },
  [K.R2]: { name: 'Hill', type: 'repeater', lat: 45.2, lon: -93.2, hasPos: true },
  [K.R3]: { name: 'North', type: 'repeater', lat: 49.0, lon: -93.2, hasPos: true },
  [K.R4]: { name: 'Far', type: 'repeater', lat: 47.5, lon: -93.2, hasPos: true },
  [K.R5]: { name: 'Mid', type: 'repeater', lat: 45.5, lon: -93.2, hasPos: true },
  [K.R6]: { name: 'Island A', type: 'repeater', lat: 45.0, lon: -94.0, hasPos: true },
  [K.R7]: { name: 'Close', type: 'repeater', lat: 44.9, lon: -92.3, hasPos: true },
  [K.Z]: { name: 'Island B', type: 'repeater', lat: 40.0, lon: -100.0, hasPos: true },
  [K.U]: { name: 'Lost', type: 'repeater', lat: 0, lon: 0, hasPos: false },
  [K.P1]: { name: 'Pat', type: 'person', lat: 44.9, lon: -92.2, hasPos: true },
  [K.ROOM]: { name: 'Lab', type: 'room', lat: 44.9, lon: -93.1, hasPos: true },
};

const get = key => DB[key] ?? null;

function L(a, b, extra = {}) {
  return {
    a, b, first: NOW, last: NOW, times: 1, snr: null, best: null,
    src: ['heard'], guess: false, ...extra,
  };
}

function G(links, extra = {}) {
  return buildGraph({
    links, get, selfKey: K.S, selfPos: SELF_POS, selfName: 'Me',
    now: NOW, within: 0, repeatersOnly: false, ...extra,
  });
}

function near(x, y, tol = 1e-6) {
  assert.ok(Math.abs(x - y) <= tol, `expected ${x} to be within ${tol} of ${y}`);
}

function edgeBetween(graph, x, y) {
  return graph.edges.find(e => (e.a === x && e.b === y) || (e.a === y && e.b === x));
}

const tests = [];
const test = (name, fn) => tests.push({ name, fn });

test('constants and distance helpers', () => {
  assert.equal(MAX_MI, 250);
  near(kmOf(0.621371), 1, 1e-12);
  assert.equal(miles(SELF_POS, SELF_POS), 0);
  const oneDegLat = miles({ lat: 0, lon: 0 }, { lat: 1, lon: 0 });
  assert.ok(oneDegLat > 69.0 && oneDegLat < 69.2, `1 deg latitude gave ${oneDegLat}`);
  const s1 = miles(SELF_POS, DB[K.R1]);
  assert.ok(s1 > 3.4 && s1 < 3.5, `self to R1 gave ${s1}`);
});

test('fmtMi: one decimal under 10, whole number otherwise', () => {
  assert.equal(fmtMi(4.24), '4.2');
  assert.equal(fmtMi(12.6), '13');
});

test('buildGraph: self, unknown nodes, self-loops skipped', () => {
  const g = G([L(K.S, K.R1), L(K.R1, K.UNK), L(K.R1, K.R1)]);
  assert.equal(g.edges.length, 2);
  assert.equal(g.nodes.size, 3);
  const self = g.nodes.get(K.S);
  assert.equal(self.name, 'Me');
  assert.equal(self.type, 'self');
  assert.equal(self.self, true);
  near(self.pos.lat, SELF_POS.lat);
  const unk = g.nodes.get(K.UNK);
  assert.equal(unk.name, 'Unknown dddd');
  assert.equal(unk.type, 'unknown');
  assert.equal(unk.pos, null);
  const selfNoName = G([], { selfName: '' });
  assert.equal(selfNoName.nodes.get(K.S).name, 'Your radio');
  near(edgeBetween(g, K.S, K.R1).mi, miles(SELF_POS, DB[K.R1]), 1e-9);
  assert.equal(edgeBetween(g, K.R1, K.UNK).mi, null);
});

test('radius from certain links only', () => {
  const g = G([L(K.S, K.R1), L(K.R1, K.R2)]);
  const r = radii(g);
  const r1 = r.get(K.R1);
  assert.ok(r1, 'R1 has a radius');
  assert.equal(r1.certain, true);
  assert.equal(r1.farKey, K.R2);
  near(r1.mi, miles(DB[K.R1], DB[K.R2]), 1e-9);
  assert.equal(r1.guessMi, null);
  assert.equal(r1.unlocatedCount, 0);
  assert.deepEqual(r1.reached.map(x => x.key), [K.S, K.R2]);
  assert.ok(r.has(K.S), 'own radio gets a radius when located');
  assert.ok(!r.has(K.P1), 'people get no radius');
});

test('radius is dashed (certain false) when only guessed links exist', () => {
  const g = G([L(K.S, K.R2, { guess: true })]);
  const r2 = radii(g).get(K.R2);
  assert.equal(r2.certain, false);
  assert.equal(r2.farKey, K.S);
  near(r2.mi, miles(SELF_POS, DB[K.R2]), 1e-9);
  near(r2.guessMi, r2.mi, 1e-9);
});

test('link over 250 miles is treated as a guess', () => {
  const g = G([L(K.S, K.R3)]);
  const e = edgeBetween(g, K.S, K.R3);
  assert.ok(e.mi > 250, `mi ${e.mi}`);
  assert.equal(e.guess, true);
  const r3 = radii(g).get(K.R3);
  assert.equal(r3.certain, false);
  assert.equal(r3.guessMi, null, 'over-250 guess is not used for the dashed circle');
  assert.equal(r3.mi, 0);
});

test('within filter drops null-time links and counts them', () => {
  const A = L(K.S, K.R1, { last: NOW - 3600 });
  const B = L(K.R1, K.R2, { last: NOW - 48 * 3600 });
  const C = L(K.R2, K.R6, { last: null });
  const D = L(K.R2, K.R5, { last: NOW - 24 * 3600 });
  const all = G([A, B, C, D]);
  assert.equal(all.edges.length, 4);
  assert.equal(all.timeHidden, 0);
  assert.equal(all.unknownTimeHidden, 0);

  const day = G([A, B, C, D], { now: NOW, within: 24 });
  assert.equal(day.edges.length, 2, 'A and D kept (D sits exactly on the boundary)');
  assert.equal(day.timeHidden, 1);
  assert.equal(day.unknownTimeHidden, 1);
  assert.equal(day.hidden, 2);
  assert.equal(day.nodes.has(K.R6), false);
});

test('repeatersOnly drops people, rooms, unknowns', () => {
  const g = G([
    L(K.S, K.R1),
    L(K.R1, K.P1),
    L(K.R1, K.R2),
    L(K.P1, K.ROOM),
    L(K.UNK, K.R2),
    L(K.S, K.ROOM),
  ], { repeatersOnly: true });
  assert.equal(g.edges.length, 2);
  assert.equal(g.nodes.has(K.P1), false);
  assert.equal(g.nodes.has(K.ROOM), false);
  assert.equal(g.nodes.has(K.UNK), false);
  assert.equal(g.nodes.has(K.R2), true);
});

test('fewest hops wins over shorter total distance', () => {
  // Direct 1-hop link (~180 mi) vs 2-hop route through an unlocated repeater (0 mi).
  const g = G([L(K.S, K.R4), L(K.S, K.U), L(K.U, K.R4)]);
  const c = findChain(g, K.S, K.R4);
  assert.deepEqual(c.stops, [K.S, K.R4]);
  assert.equal(c.hops, 1);
  near(c.mi, miles(SELF_POS, DB[K.R4]), 1e-9);
  assert.equal(c.guesses, 0);
  assert.equal(c.unknownLegs, 0);
});

test('tie on hops: fewer guessed edges wins, then shorter miles', () => {
  // Guess tie-break: via R1 (certain) beats via R2 (one guessed leg).
  const byGuess = G([
    L(K.S, K.R1), L(K.R1, K.R4),
    L(K.S, K.R2, { guess: true }), L(K.R2, K.R4),
  ]);
  const c1 = findChain(byGuess, K.S, K.R4);
  assert.deepEqual(c1.stops, [K.S, K.R1, K.R4]);
  assert.equal(c1.hops, 2);
  assert.equal(c1.guesses, 0);

  // Miles tie-break: both certain; via unlocated U is 0 mi, via R1 is ~180 mi.
  const byMiles = G([
    L(K.S, K.R1), L(K.R1, K.R4),
    L(K.S, K.U), L(K.U, K.R4),
  ]);
  const c2 = findChain(byMiles, K.S, K.R4);
  assert.deepEqual(c2.stops, [K.S, K.U, K.R4]);
  assert.equal(c2.hops, 2);
  assert.equal(c2.guesses, 0);
  assert.equal(c2.unknownLegs, 2);
  assert.equal(c2.mi, 0);
});

test('a person is never a middle stop but is allowed as an end', () => {
  const g = G([L(K.S, K.P1), L(K.P1, K.R4)]);
  assert.equal(findChain(g, K.S, K.R4), null, 'P1 must not forward');
  const toPerson = findChain(g, K.S, K.P1);
  assert.deepEqual(toPerson.stops, [K.S, K.P1]);
  assert.equal(toPerson.hops, 1);
  const fromPerson = findChain(g, K.P1, K.R4);
  assert.deepEqual(fromPerson.stops, [K.P1, K.R4]);
  assert.equal(fromPerson.hops, 1);
});

test('cycles do not loop and produce simple chains', () => {
  const g = G([
    L(K.S, K.R1), L(K.R1, K.R2), L(K.R2, K.S), L(K.R2, K.R5),
    L(K.R6, K.Z),
  ]);
  const c = findChain(g, K.S, K.R5);
  assert.deepEqual(c.stops, [K.S, K.R2, K.R5]);
  assert.equal(new Set(c.stops).size, c.stops.length);
  assert.equal(findChain(g, K.S, K.Z), null, 'island is unreachable, search ends');
  assert.equal(findChain(g, K.S, K.R6), null);
});

test('from equals to gives a zero-hop chain', () => {
  const g = G([]);
  const c = findChain(g, K.S, K.S);
  assert.deepEqual(c.stops, [K.S]);
  assert.deepEqual(c.edges, []);
  assert.equal(c.hops, 0);
});

test('no chain or unknown endpoint gives null', () => {
  const g = G([L(K.S, K.R1), L(K.R6, K.Z)]);
  assert.equal(findChain(g, K.S, K.Z), null, 'disconnected');
  assert.equal(findChain(g, K.S, K.R4), null, 'key not in graph');
  assert.equal(findChain(g, K.R4, K.S), null, 'from not in graph');
});

test('nearestReached picks the closest reachable repeater to the target', () => {
  // R7 sits closest to P1 but is not reachable from self.
  const g = G([
    L(K.S, K.R1), L(K.S, K.R2), L(K.S, K.P1), L(K.R6, K.R7),
    L(K.S, K.UNK),
  ]);
  const n = nearestReached(g, K.P1, K.S);
  assert.equal(n.key, K.R1);
  assert.equal(n.name, 'Ridge');
  near(n.mi, miles(DB[K.R1], DB[K.P1]), 1e-9);

  assert.equal(nearestReached(g, K.UNK, K.S), null, 'target without a position');
  assert.equal(nearestReached(g, K.P1, K.ROOM), null, 'origin not in graph');
});

test('radius reached has one entry per other node, preferring certain', () => {
  const g = G([L(K.R1, K.S, { guess: true }), L(K.S, K.R1)]);
  const r1 = radii(g).get(K.R1);
  assert.equal(r1.reached.length, 1);
  assert.equal(r1.reached[0].edge.guess, false);
  assert.equal(r1.certain, true);
});

test('radius lists unlocated nodes last and counts them', () => {
  const g = G([L(K.S, K.R1), L(K.R1, K.U), L(K.R1, K.P1)]);
  const r1 = radii(g).get(K.R1);
  assert.deepEqual(r1.reached.map(x => x.key), [K.S, K.P1, K.U]);
  assert.equal(r1.reached[2].mi, null);
  assert.equal(r1.unlocatedCount, 1);
  assert.equal(r1.reached.filter(x => x.mi === null).length, 1);
  assert.equal(radii(g).has(K.P1), false);
});

let failed = 0;
for (const t of tests) {
  try {
    t.fn();
    console.log('ok   ' + t.name);
  } catch (err) {
    failed++;
    console.log('FAIL ' + t.name + '\n     ' + err.message);
  }
}
console.log(failed ? `${failed} of ${tests.length} failed` : `all ${tests.length} checks passed`);
if (failed) process.exitCode = 1;
