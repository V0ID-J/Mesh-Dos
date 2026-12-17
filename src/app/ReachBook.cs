// The link book: which two radios were seen next to each other (heard on the air, saved in a route, measured by a trace).
// Only keys are stored, never names or positions. Lives in <data folder>\reach.json; a null folder means memory only.
using System;
using System.Collections.Generic;
using System.IO;

namespace MeshDos
{
    public sealed class ReachLink
    {
        public string A, B;                 // 12 hex keys, upper case, A < B (ordinal)
        public uint First, Last;            // unix seconds, 0 = not known
        public int Times;
        public double? Snr, Best;           // last measured dB, best measured dB
        public int Src;                     // bits: 1 heard, 2 route, 4 trace
        public bool Guess;                  // true until seen once with both ends certain

        public ReachLink Copy() { return (ReachLink)MemberwiseClone(); }
    }

    public sealed class ReachBook
    {
        public const int MaxLinks = 4000;
        const int MaxFingerprints = 2000;
        const long MaxFileBytes = 4 * 1024 * 1024;
        const double MaxSnr = 100;
        const long SaveEveryMs = 60000;

        sealed class RouteMemo { public string[] Keys; public bool[] Guess; public int Count; }

        readonly object gate = new object();
        readonly string dir;
        readonly string path;
        readonly Dictionary<string, ReachLink> links = new Dictionary<string, ReachLink>(StringComparer.Ordinal);
        readonly HashSet<ReachLink> changed = new HashSet<ReachLink>();
        readonly HashSet<string> seenPrints = new HashSet<string>(StringComparer.Ordinal);
        readonly Queue<string> printOrder = new Queue<string>();
        readonly Dictionary<string, Dictionary<string, RouteMemo>> routes = new Dictionary<string, Dictionary<string, RouteMemo>>(StringComparer.Ordinal);
        bool dirty;
        bool hasTried;
        long lastTryMs;

        public ReachBook(string dir)
        {
            this.dir = string.IsNullOrEmpty(dir) ? null : dir;
            path = this.dir == null ? null : Path.Combine(this.dir, "reach.json");
            if (path != null) Load();
        }

        // ------------------------------------------------------------------ observing

        public void ObserveHeard(IList<RouteStop> stops, string fingerprint, double snr, uint now)
        {
            if (stops == null || stops.Count < 2) return;
            bool snrOk = !double.IsNaN(snr) && !double.IsInfinity(snr) && Math.Abs(snr) <= MaxSnr;
            lock (gate)
            {
                int last = stops.Count - 2;
                for (int i = 0; i <= last; i++)
                {
                    RouteStop s = stops[i], t = stops[i + 1];
                    if (!Joinable(s, t)) continue;
                    ReachLink l = Get(s, t);
                    if (fingerprint != null && !FirstTime(fingerprint, l)) continue;
                    Seen(l, 1, now, i == last && snrOk ? (double?)snr : null, s.Guess || t.Guess);
                }
            }
        }

        public void ObserveRoute(string radioKey, string contactKey, IList<RouteStop> route, uint now)
        {
            if (radioKey == null || contactKey == null) return;
            int n = route == null ? 0 : route.Count;
            lock (gate)
            {
                Dictionary<string, RouteMemo> per;
                if (!routes.TryGetValue(radioKey, out per))
                {
                    if (routes.Count > 64) routes.Clear();
                    per = new Dictionary<string, RouteMemo>(StringComparer.Ordinal);
                    routes[radioKey] = per;
                }
                RouteMemo m;
                bool firstSight = !per.TryGetValue(contactKey, out m);
                if (!firstSight && Same(m, route, n)) return;
                if (firstSight) { if (per.Count > 20000) per.Clear(); m = new RouteMemo(); per[contactKey] = m; }
                Remember(m, route, n);
                for (int i = 0; i + 1 < n; i++)
                {
                    RouteStop s = route[i], t = route[i + 1];
                    if (!Joinable(s, t)) continue;
                    ReachLink l = Get(s, t);
                    bool ch = false;
                    if ((l.Src & 2) == 0) { l.Src |= 2; ch = true; }
                    if (!firstSight)
                    {
                        if (l.Last != now) { l.Last = now; ch = true; }
                        if (l.First == 0) { l.First = now; ch = true; }
                    }
                    if (l.Guess && !(s.Guess || t.Guess)) { l.Guess = false; ch = true; }
                    if (ch) Touched(l);
                }
            }
        }

        public void ObserveTrace(IList<RouteStop> stops, IList<TraceLink> tl, uint now)
        {
            if (stops == null || stops.Count < 2) return;
            lock (gate)
            {
                for (int i = 0; i + 1 < stops.Count; i++)
                {
                    RouteStop s = stops[i], t = stops[i + 1];
                    if (!Joinable(s, t)) continue;
                    double? snr = null;
                    if (tl != null && i < tl.Count && tl[i] != null)
                    {
                        double? o = Good(tl[i].Out), b = Good(tl[i].Back);
                        if (o.HasValue && b.HasValue) snr = Math.Min(o.Value, b.Value);
                        else snr = o.HasValue ? o : b;
                    }
                    Seen(Get(s, t), 4, now, snr, s.Guess || t.Guess);
                }
            }
        }

        // ------------------------------------------------------------------ reading

        public List<ReachLink> TakeChanges()
        {
            lock (gate)
            {
                var r = new List<ReachLink>(changed.Count);
                foreach (ReachLink l in changed) r.Add(l.Copy());
                changed.Clear();
                return r;
            }
        }

        public List<ReachLink> All()
        {
            lock (gate)
            {
                var r = new List<ReachLink>(links.Count);
                foreach (ReachLink l in links.Values) r.Add(l.Copy());
                return r;
            }
        }

        public void Clear()
        {
            lock (gate)
            {
                links.Clear();
                changed.Clear();
                seenPrints.Clear();
                printOrder.Clear();
                // routes stays: a route that did not change is not news, or everything would be back at once
                dirty = true;
                SaveNow();
            }
        }

        // ------------------------------------------------------------------ saving

        public void Tick(long nowMs)
        {
            lock (gate)
            {
                if (!dirty || path == null) return;
                if (hasTried && nowMs - lastTryMs < SaveEveryMs) return;
                hasTried = true;
                lastTryMs = nowMs;
                SaveNow();
            }
        }

        public void Save()
        {
            lock (gate) { if (dirty) SaveNow(); }
        }

        void SaveNow()
        {
            if (path == null) { dirty = false; return; }
            try
            {
                var list = new List<object>(links.Count);
                foreach (ReachLink l in links.Values)
                {
                    list.Add(Json.O("a", l.A, "b", l.B, "f", (double)l.First, "l", (double)l.Last, "t", (double)l.Times,
                        "s", l.Snr, "bs", l.Best, "src", (double)l.Src, "g", l.Guess));
                }
                string text = Json.Write(Json.O("v", 1.0, "links", list));
                Directory.CreateDirectory(dir);
                if (FileUtil.WriteAtomic(path, text)) dirty = false;
            }
            catch (Exception) { }
        }

        // ------------------------------------------------------------------ internals

        static bool Joinable(RouteStop s, RouteStop t)
        {
            return s != null && t != null && IsKey(s.Key) && IsKey(t.Key) && !string.Equals(s.Key, t.Key, StringComparison.Ordinal);
        }

        static double? Good(double? v)
        {
            if (!v.HasValue || double.IsNaN(v.Value) || double.IsInfinity(v.Value) || Math.Abs(v.Value) > MaxSnr) return null;
            return v;
        }

        static bool IsKey(string k)
        {
            if (k == null || k.Length != 12) return false;
            for (int i = 0; i < 12; i++)
            {
                char c = k[i];
                if (!((c >= '0' && c <= '9') || (c >= 'A' && c <= 'F'))) return false;
            }
            return true;
        }

        ReachLink Get(RouteStop s, RouteStop t)
        {
            bool swap = string.CompareOrdinal(s.Key, t.Key) > 0;
            string a = swap ? t.Key : s.Key, b = swap ? s.Key : t.Key;
            string k = a + "-" + b;
            ReachLink l;
            if (links.TryGetValue(k, out l)) return l;
            l = new ReachLink { A = a, B = b, Guess = s.Guess || t.Guess };
            links[k] = l;
            Touched(l);
            if (links.Count > MaxLinks) Evict(l);
            return l;
        }

        void Touched(ReachLink l) { changed.Add(l); dirty = true; }

        void Evict(ReachLink keep)
        {
            while (links.Count > MaxLinks)
            {
                string worst = null;
                uint worstLast = 0;
                foreach (KeyValuePair<string, ReachLink> kv in links)
                {
                    if (kv.Value == keep) continue;
                    uint t = kv.Value.Last;
                    if (worst == null || t < worstLast) { worst = kv.Key; worstLast = t; if (t == 0) break; }
                }
                changed.Remove(links[worst]);
                links.Remove(worst);
                dirty = true;
            }
        }

        bool FirstTime(string fp, ReachLink l)
        {
            string k = fp + "|" + l.A + l.B;
            if (!seenPrints.Add(k)) return false;
            printOrder.Enqueue(k);
            while (printOrder.Count > MaxFingerprints) seenPrints.Remove(printOrder.Dequeue());
            return true;
        }

        void Seen(ReachLink l, int src, uint now, double? snr, bool guess)
        {
            l.Src |= src;
            if (l.First == 0 || now < l.First) l.First = now;
            if (now > l.Last) l.Last = now;
            if (l.Times < int.MaxValue - 1) l.Times++;
            if (snr.HasValue)
            {
                l.Snr = snr;
                if (!l.Best.HasValue || snr.Value > l.Best.Value) l.Best = snr;
            }
            if (!guess) l.Guess = false;
            Touched(l);
        }

        static bool Same(RouteMemo m, IList<RouteStop> r, int n)
        {
            if (m.Count != n) return false;
            for (int i = 0; i < n; i++)
            {
                RouteStop s = r[i];
                string k = s == null ? null : s.Key;
                bool g = s != null && s.Guess;
                if (!string.Equals(m.Keys[i], k, StringComparison.Ordinal) || m.Guess[i] != g) return false;
            }
            return true;
        }

        static void Remember(RouteMemo m, IList<RouteStop> r, int n)
        {
            if (m.Keys == null || m.Keys.Length < n) { m.Keys = new string[n]; m.Guess = new bool[n]; }
            m.Count = n;
            for (int i = 0; i < n; i++)
            {
                RouteStop s = r[i];
                m.Keys[i] = s == null ? null : s.Key;
                m.Guess[i] = s != null && s.Guess;
            }
        }

        // ------------------------------------------------------------------ loading

        void Load()
        {
            try
            {
                if (!File.Exists(path)) return;
                string text = FileUtil.ReadText(path, MaxFileBytes);
                object root;
                var o = text != null && Json.TryParse(text, out root) ? root as Dictionary<string, object> : null;
                object arr = null;
                bool ok = o != null && o.TryGetValue("links", out arr) && arr is List<object>
                    && o.ContainsKey("v") && o["v"] is double && (double)o["v"] == 1.0;
                if (!ok)
                {
                    try
                    {
                        string bad = Path.Combine(dir, "reach.damaged.json");
                        if (!File.Exists(bad)) File.Copy(path, bad, false);
                    }
                    catch (Exception) { }
                    return;
                }
                uint limit = Util.UnixNow() + 2 * 86400u;
                foreach (object e in (List<object>)arr)
                {
                    if (links.Count >= MaxLinks) break;
                    ReachLink l = Entry(e as Dictionary<string, object>, limit);
                    if (l != null) links[l.A + "-" + l.B] = l;
                }
            }
            catch (Exception) { links.Clear(); }
        }

        static ReachLink Entry(Dictionary<string, object> d, uint limit)
        {
            if (d == null) return null;
            var a = new Args(d);
            string ka = a.Str("a", null), kb = a.Str("b", null);
            if (!IsKey(ka) || !IsKey(kb) || string.CompareOrdinal(ka, kb) >= 0) return null;
            long? f = a.Int("f"), l = a.Int("l"), t = a.Int("t"), src = a.Int("src");
            if (!f.HasValue || !l.HasValue || !t.HasValue || !src.HasValue) return null;
            if (f < 0 || l < 0 || f > limit || l > limit || t < 0 || t > 1000000000L || src < 1 || src > 7) return null;
            if (d.ContainsKey("s") && d["s"] != null && Good(a.Num("s")) == null) return null;
            if (d.ContainsKey("bs") && d["bs"] != null && Good(a.Num("bs")) == null) return null;
            if (f > 0 && l > 0 && l < f) f = l;
            return new ReachLink
            {
                A = ka, B = kb, First = (uint)f.Value, Last = (uint)l.Value, Times = (int)t.Value,
                Snr = Good(a.Num("s")), Best = Good(a.Num("bs")), Src = (int)src.Value,
                Guess = a.Bool("g") ?? true
            };
        }
    }
}
