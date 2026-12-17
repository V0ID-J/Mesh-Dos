// The bridge between the web page and the radio session. It is the one place that knows the message contract of DESIGN.md.
// It does not know about WebView2 or windows: everything it needs from the outside is in IBridgeHost, so the self-test
// can run it headless with a fake host.
//
// Page to app:  {id, cmd, args}   App answers once:  {id, ok, text, data}      App to page:  {ev, data}
// Choices where the contract left room (the page can rely on them):
//   * Times: unix seconds, except message times (msg.time, conversations[].last.time, trace.startedMs) which are unix milliseconds.
//   * chat.open answers data {conv}; chat.messages answers data {conv, messages (oldest first), more}; chat.send and chat.retry answer data {msg}.
//   * ui.set MERGES the given keys into ui.json (a null value removes a key) and answers the whole ui object.
//   * settings.set takes any of sound, messageBeep, notify, autoClock, saveHistory, clock24 (true/false) and answers the settings object.
//   * Addresses of radios are 12 hex digits, upper case. Key prefixes are 12 hex digits (contact "key"), full keys 64 (keyFull, self keyHex).
//   * Unknown values are null. beeper in the state event is true, false or null (unknown or not supported).
//   * contacts have the extra field firstSeen (unix seconds; 0 = known before this PC started watching; null = unknown).
//   * trace has target (the name) and targetKey. The page plays all sounds through the command "sound"; the app only flashes the taskbar.
//   * device.clockUtc is sent again only when the clock drifts by more than 2 s; the page counts on from there.
//   * reach: links between two nodes that were really seen (ReachBook). The demo has its own book that is never written to disk.
//   * msg and packets have the field scope: "*" = sent without a region, a name, "?" = a region that is not in the list, null = not known.
//     For a message it is given only when a raw packet with exactly the same bytes was overheard (Session.ProveScope). Nothing is decrypted.
//   * contacts have the extra field room (rooms only): {open: logged in now, saved: the password is remembered}. Passwords never go to the page.
//   * Events are only sent after the page said hello; hello makes the bridge send everything once more.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.Text;

namespace MeshDos
{
    public interface IBridgeHost
    {
        void Send(string json);                         // to the page
        void Post(Action a);                            // run on the UI thread, later
        bool Focused { get; }                           // the window is in front
        void Flash();                                   // taskbar flash
        void WinTheme(bool dark, string caption, string text);
        void OpenFolder(string path);
        void SetClipboard(string text);
        void WindowsSound(string name);
        void SetTitle(string title);
        void Log(string line);                          // never chat text
    }

    public sealed class Bridge
    {
        const int FlushMs = 125;                        // at most 8 state updates per second
        const int MaxPacketsPerEvent = 200;
        const int MaxHeardPerFlush = 100;
        const int MaxClipboard = 20000;
        static readonly DateTime Epoch = new DateTime(1970, 1, 1, 0, 0, 0, DateTimeKind.Utc);

        readonly IBridgeHost host;
        readonly ISession session;
        readonly Store store;
        readonly Settings settings;
        readonly ILinkFactory links;
        readonly UiStore ui;
        readonly ISound dosSound;
        readonly Func<long> nowMs;
        readonly FirstSeenBook book;
        readonly bool persistBook;
        readonly ReachBook reachReal, reachDemo;
        readonly RoomVault vaultReal, vaultDemo;
        readonly ScopeBook scopeBook;                   // regions of received messages; the demo never gets in
        ReachBook reach;
        bool reachAll;                                  // the page needs the whole book, not only what is new

        bool pageReady;
        bool dirty;
        long lastFlush = long.MinValue / 2;
        long lastTraceEnd = long.MinValue / 2;
        string lastTraceState = "";
        readonly Dictionary<string, string> sig = new Dictionary<string, string>();
        long lastPacketSeq;
        long lastHeardTotal;
        string lastTitle;
        long sentSkew = long.MinValue / 2;              // clock of the radio against this PC, as the page knows it
        bool bookDirty;

        IScanner scanner;
        readonly Dictionary<ulong, long> scanSeen = new Dictionary<ulong, long>();
        bool closed;

        public int Commands;                            // answered commands, for the self-test
        public int EventsSent;

        public Bridge(IBridgeHost host, ISession session, Store store, Settings settings, ILinkFactory links, UiStore ui, ISound dosSound, Func<long> nowMs)
        {
            this.host = host; this.session = session; this.store = store; this.settings = settings; this.links = links;
            this.ui = ui ?? new UiStore(null);
            this.dosSound = dosSound;
            Stopwatch sw = Stopwatch.StartNew();
            this.nowMs = nowMs ?? delegate { return sw.ElapsedMilliseconds; };
            book = this.ui.LoadBook();
            persistBook = store != null && store.Dir != null;
            string dataDir = persistBook ? store.Dir : null;
            reachReal = new ReachBook(dataDir); reachDemo = new ReachBook(null);
            vaultReal = new RoomVault(dataDir); vaultDemo = new RoomVault(null);
            reach = reachReal;
            scopeBook = new ScopeBook(dataDir);
            session.KnownRegions = KnownRegions;
            session.Changed += delegate { dirty = true; };
            // a new connection state goes out at once: a connection that fails right away would otherwise never show "Connecting"
            session.StateChanged += delegate { dirty = true; if (pageReady) Part("state", StateData()); };
            session.ScopeOf = delegate(Conversation c) { return c == null || !c.IsChannel ? null : Scopes.ContainsKey(c.Title) ? Scopes[c.Title] : null; };
            session.StateChanged += delegate(SessionState s) { if (s == SessionState.Ready) session.ReadExtras(); };
            session.MessageReceived += OnReceived;
            session.MessageUpdated += OnUpdated;
        }

        /// <summary>Only the page of the app itself may give commands. Frames from other sites never do.</summary>
        public static bool OriginOk(string source)
        {
            return source != null && source.StartsWith("https://app.local/", StringComparison.OrdinalIgnoreCase);
        }

        // ------------------------------------------------------------------ small helpers

        public static long UnixMs(DateTime t)
        {
            DateTime u = t.Kind == DateTimeKind.Utc ? t : t.ToUniversalTime();
            return (long)(u - Epoch).TotalMilliseconds;
        }

        static object Sec(uint unix) { return unix == 0 ? null : (object)unix; }
        static object Nul(string s) { return string.IsNullOrEmpty(s) ? null : s; }
        static object Deg(int e6, bool pos) { return pos ? (object)(e6 / 1e6) : null; }
        static object D(double v) { return double.IsNaN(v) || double.IsInfinity(v) ? null : (object)v; }

        static string StateName(MsgState s)
        {
            switch (s)
            {
                case MsgState.Received: return "received";
                case MsgState.Queued: return "queued";
                case MsgState.Sending: return "sending";
                case MsgState.Sent: return "sent";
                case MsgState.Delivered: return "delivered";
                case MsgState.NoAck: return "noack";
            }
            return "failed";
        }

        static string TraceName(TraceState s)
        {
            switch (s)
            {
                case TraceState.Sending: return "sending";
                case TraceState.Waiting: return "waiting";
                case TraceState.Done: return "done";
                case TraceState.NoAnswer: return "noanswer";
            }
            return "failed";
        }

        static string Clip(string s, int n)
        {
            if (s == null) return "";
            return s.Length <= n ? s : s.Substring(0, n);
        }

        static string Address(ulong a) { return a.ToString("X12", CultureInfo.InvariantCulture); }

        static string Hex(byte[] b)
        {
            if (b == null) return "";
            var sb = new StringBuilder(b.Length * 3);
            for (int i = 0; i < b.Length; i++) { if (i > 0) sb.Append(' '); sb.Append(b[i].ToString("X2")); }
            return sb.ToString();
        }

        static bool IsHex(string s, int min, int max)
        {
            if (s == null || s.Length < min || s.Length > max) return false;
            foreach (char c in s) if (!Uri.IsHexDigit(c)) return false;
            return true;
        }

        // ------------------------------------------------------------------ builders: data parts

        public Dictionary<string, object> Msg(ChatMessage m)
        {
            return Json.O(
                "id", m.Id, "outgoing", m.Outgoing, "sender", m.Sender ?? "", "text", m.Text ?? "",
                "time", UnixMs(m.Local), "state", StateName(m.State), "snr", D(m.Snr),
                "hops", m.Hops < 0 ? null : (object)m.Hops, "tripMs", m.State == MsgState.Delivered ? (object)m.TripMs : null,
                "attempt", m.Attempt, "error", Nul(m.Error), "scope", m.Outgoing ? null : m.Scope ?? (session.IsDemo ? null : scopeBook.Get(m.Local)));
        }

        object StateData()
        {
            string b = session.Buzzer;
            return Json.O(
                "state", session.State.ToString(), "status", session.StatusText, "linkName", Nul(session.LinkName),
                "demo", session.IsDemo, "historyProblem", Nul(session.HistoryProblem ?? FolderProblem()),
                "beeper", b == "on" ? (object)true : b == "off" ? (object)false : null, "unread", session.TotalUnread);
        }

        bool Offline { get { return session.State == SessionState.Offline; } }

        /// <summary>Said from the start, not only once a radio is connected: a data folder that cannot be written to loses new messages.</summary>
        string FolderProblem()
        {
            if (store == null || store.Dir == null || store.Writable || !settings.SaveHistory) return null;
            return "This folder cannot be written to, so new messages and settings are not saved. Move MESHDOS to a folder you can change, such as Documents.";
        }

        object SelfData()
        {
            SelfInfo s = session.Self;
            if (s == null || Offline) return null;
            bool pos = s.LatE6 != 0 || s.LonE6 != 0;
            return Json.O(
                "name", s.Name ?? "", "keyHex", Util.Hex(s.PublicKey, 0, 32), "key", Util.Hex(s.PublicKey, 0, 6),
                "lat", Deg(s.LatE6, pos), "lon", Deg(s.LonE6, pos),
                "freqKHz", s.FreqKHz, "bwHz", s.BwHz, "sf", s.Sf, "cr", s.Cr, "txPower", s.TxPower, "maxTxPower", s.MaxTxPower > 0 ? (object)s.MaxTxPower : null, "shareLoc", s.AdvertLocPolicy != 0);
        }

        Dictionary<string, object> DeviceData()
        {
            DeviceInfo d = session.Device;
            if (d == null || Offline) return null;
            DateTime? clk = session.DeviceClockUtc;
            return Json.O(
                "model", Nul(d.Model), "version", Nul(d.Version), "buildDate", Nul(d.BuildDate),
                "maxContacts", d.MaxContacts, "maxChannels", d.MaxChannels, "gps", session.GpsOn.HasValue ? (object)session.GpsOn.Value : null,
                "clockUtc", clk.HasValue ? (object)Util.ToUnix(clk.Value) : null);
        }

        object RegionsData()
        {
            return Json.O("supported", !Offline && session.RegionsSupported, "known", !Offline && session.RegionKnown,
                "default", Offline ? null : Nul(session.RegionDefault), "defaultSupported", !Offline && session.RegionDefaultSupported);
        }

        object BatteryData()
        {
            BatteryInfo b = session.Battery;
            if (b == null || Offline) return null;
            return Json.O("mv", b.MilliVolts, "percent", Util.BatteryPercent(b.MilliVolts), "usedKb", b.UsedKb, "totalKb", b.TotalKb);
        }

        object StatsData()
        {
            StatsInfo s = session.Stats;
            if (s == null || Offline || !(s.HasCore || s.HasRadio || s.HasPackets)) return null;
            return Json.O(
                "hasCore", s.HasCore, "hasRadio", s.HasRadio, "hasPackets", s.HasPackets,
                "batteryMv", s.BatteryMv, "uptimeSecs", s.UptimeSecs, "errFlags", s.ErrFlags, "queueLen", s.QueueLen,
                "noiseFloor", s.NoiseFloor, "lastRssi", s.LastRssi, "lastSnr", D(s.LastSnr), "txAirSecs", s.TxAirSecs, "rxAirSecs", s.RxAirSecs,
                "recv", s.Recv, "sent", s.Sent, "sentFlood", s.SentFlood, "sentDirect", s.SentDirect,
                "recvFlood", s.RecvFlood, "recvDirect", s.RecvDirect, "recvErrors", s.RecvErrors,
                "updated", s.Updated == default(DateTime) ? null : (object)Util.ToUnix(s.Updated.ToUniversalTime()));
        }

        object StopData(RouteStop s)
        {
            return Json.O("name", s.Name, "key", s.Key, "hash", s.Hash, "guess", s.Guess, "self", s.Self,
                "lat", s.HasPos ? (object)s.Lat : null, "lon", s.HasPos ? (object)s.Lon : null, "hasPos", s.HasPos);
        }

        List<object> StopsData(IList<RouteStop> stops)
        {
            var l = new List<object>();
            foreach (RouteStop s in stops) l.Add(StopData(s));
            return l;
        }

        string OwnKey()
        {
            SelfInfo s = session.Self;
            return s != null && s.PublicKey != null && s.PublicKey.Length >= 6 ? Util.Hex(s.PublicKey, 0, 6) : null;
        }

        void ObserveBook()
        {
            string radio = OwnKey();
            if (radio == null || Offline) return;
            var keys = new List<string>();
            foreach (Contact c in session.Contacts) keys.Add(c.KeyHex);
            if (book.Observe(radio, keys, session.State == SessionState.Ready, Util.UnixNow()))
            {
                bookDirty = true;
            }
        }

        void SaveBook()
        {
            if (!bookDirty) return;
            bookDirty = false;
            if (!persistBook) return;
            // the demo radio is never written to disk
            string demoKey = session.IsDemo ? OwnKey() : null;
            ui.SaveBook(book, demoKey);
        }

        // the region of each channel, by channel name. The demo keeps its own, in memory only.
        readonly Dictionary<string, string> demoScopes = new Dictionary<string, string>();
        Dictionary<string, string> realScopes;
        Dictionary<string, string> Scopes
        {
            get
            {
                if (session.IsDemo) return demoScopes;
                if (realScopes == null) realScopes = ui.LoadScopes();
                return realScopes;
            }
        }

        string[] known;
        string knownSig;
        /// <summary>Names to look for in overheard packets: the published ones, those the owner added, chose or used, and the default of the radio.</summary>
        IEnumerable<string> KnownRegions()
        {
            var list = new List<string>(RegionKit.Published);
            var more = new List<string>(Scopes.Values);
            if (session.RegionDefault != null) more.Add(session.RegionDefault);
            Dictionary<string, object> page = ui.ForPage();
            foreach (string key in new[] { "regionsKnown", "regionsRecent" })
            {
                object o;
                var l = page.TryGetValue(key, out o) ? o as List<object> : null;
                if (l != null) foreach (object x in l) if (x is string) more.Add((string)x);
            }
            string sig = string.Join(",", more);
            if (sig == knownSig) return known;
            foreach (string s in more)
            {
                string name, why;
                if (list.Count < 60 && RegionKit.TryRegion(s, out name, out why) && name != "*" && !list.Contains(name)) list.Add(name);
            }
            known = list.ToArray(); knownSig = sig;
            return known;
        }

        RoomVault Vault { get { return session.IsDemo ? vaultDemo : vaultReal; } }

        object RoomData(Contact c)
        {
            if (c.Type != ContactType.Room) return null;
            return Json.O("open", session.RoomOpen(c), "saved", Vault.Has(c.KeyHex));
        }

        object ContactsData()
        {
            var list = new List<object>();
            SelfInfo self = session.Self;
            string radio = OwnKey();
            IList<Contact> cs = session.Contacts;
            foreach (Contact c in cs)
            {
                if (c.PublicKey == null || c.PublicKey.Length != 32) continue;
                bool pos = c.LatE6 != 0 || c.LonE6 != 0;
                string why = session.WhyNoTrace(c);
                List<RouteStop> route = ViewKit.ShortRoute(c, self, cs);
                if (route != null && radio != null && !Offline && session.State != SessionState.Connecting) reach.ObserveRoute(radio, c.KeyHex, route, Util.UnixNow());
                Conversation conv = session.Find(c.ConversationId);
                uint? first = book.Get(radio, c.KeyHex);
                list.Add(Json.O(
                    "key", c.KeyHex, "keyFull", Util.Hex(c.PublicKey, 0, 32),
                    "name", string.IsNullOrEmpty(c.Name) ? c.KeyHex : c.Name, "type", ViewKit.TypeName(c.Type),
                    "lat", Deg(c.LatE6, pos), "lon", Deg(c.LonE6, pos), "hasPos", pos,
                    "lastSeen", Sec(c.LastAdvert), "hops", c.Hops, "favourite", c.Favourite, "onDevice", c.OnDevice,
                    "conv", conv == null ? null : conv.Id, "whyNoTrace", Nul(why),
                    "route", route == null ? null : StopsData(route),
                    "firstSeen", first.HasValue ? (object)first.Value : null, "room", RoomData(c)));
            }
            return list;
        }

        object ConversationsData()
        {
            var list = new List<object>();
            foreach (Conversation c in session.Conversations)
            {
                object last = null;
                if (c.Messages.Count > 0)
                {
                    ChatMessage m = c.Messages[c.Messages.Count - 1];
                    last = Json.O("text", Clip(m.Text, 140), "sender", m.Sender ?? "", "outgoing", m.Outgoing, "time", UnixMs(m.Local));
                }
                list.Add(Json.O(
                    "id", c.Id, "title", c.Title ?? "", "isChannel", c.IsChannel,
                    "channelIndex", c.IsChannel ? (object)c.ChannelIndex : null,
                    "key", c.KeyPrefix != null && !c.IsChannel ? Util.Hex(c.KeyPrefix, 0, 6) : null,
                    "unread", c.Unread, "available", c.Available, "last", last,
                    "lastActivity", c.LastActivity > DateTime.MinValue.AddDays(2) ? (object)(UnixMs(c.LastActivity) / 1000) : null,
                    "maxBytes", session.MaxTextBytes(c), "scope", session.ScopeOf(c)));
            }
            return list;
        }

        object TraceData()
        {
            TraceRun r = session.Trace;
            if (r == null) return null;
            SelfInfo self = session.Self;
            int sf = self != null ? self.Sf : 7;
            List<RouteNode> nodes = ViewKit.TraceNodes(r, self, session.Contacts);
            TraceLink[] ls = ViewKit.TraceLinks(r, sf);
            var links2 = new List<object>();
            var grades = new List<object>();
            foreach (TraceLink l in ls)
            {
                links2.Add(Json.O("out", l.Out, "back", l.Back, "grade", l.Grade));
                grades.Add(l.Grade);
            }
            Contact t = r.Target;
            return Json.O(
                "state", TraceName(r.State), "text", r.Text ?? "",
                "target", t == null ? null : (string.IsNullOrEmpty(t.Name) ? t.KeyHex : t.Name), "targetKey", t == null ? null : t.KeyHex,
                "startedMs", UnixMs(r.StartedUtc), "timeoutMs", r.TimeoutMs > 0 ? (object)r.TimeoutMs : null,
                "tripMs", r.State == TraceState.Done ? (object)r.TripMs : null, "reachesTarget", r.ReachesTarget,
                "nodes", StopsData(ViewKit.Stops(nodes, self)), "links", links2, "grades", grades);
        }

        Dictionary<string, object> SettingsData()
        {
            string id = settings.LastDeviceId ?? "";
            ulong a;
            if (id.Length > 0 && ulong.TryParse(id, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out a)) id = Address(a);
            return Json.O(
                "sound", settings.Sound, "messageBeep", settings.MessageBeep, "notify", settings.Notify, "autoClock", settings.AutoClock,
                "saveHistory", settings.SaveHistory, "clock24", settings.Clock24,
                "lastDeviceId", Nul(id), "lastDeviceName", Nul(settings.LastDeviceName));
        }

        // ------------------------------------------------------------------ events out

        void Emit(string ev, object data)
        {
            if (closed) return;
            EventsSent++;
            host.Send(Json.Write(Json.O("ev", ev, "data", data)));
        }

        /// <summary>Sends the part when it differs from what the page has. signature may differ from the data (for values that tick on their own).</summary>
        void Part(string name, object data, string signature)
        {
            string s = signature ?? Json.Write(data);
            string old;
            if (!sig.TryGetValue(name, out old)) old = "null";
            if (s == old) return;
            sig[name] = s;
            Emit(name, data);
        }

        void Part(string name, object data) { Part(name, data, null); }

        void OnReceived(Conversation c, ChatMessage m)
        {
            dirty = true;
            if (m.Scope != null && !session.IsDemo && settings.SaveHistory) scopeBook.Put(m.Local, m.Scope);
            if (pageReady) Emit("message", Json.O("conv", c.Id, "msg", Msg(m)));
            if (!host.Focused)
            {
                if (settings.Notify && !Marked("hidden", c) && (!Muted(c) || MentionsMe(m))) host.Flash();              // the sound is played by the page (it knows the theme and the open chat)
            }
        }

        bool Muted(Conversation c) { return Marked("muted", c); }

        bool Marked(string list, Conversation c)
        {
            object o;
            if (!ui.ForPage().TryGetValue(list, out o)) return false;
            var d = o as Dictionary<string, object>;
            return d != null && d.TryGetValue(c.Id, out o) && o is bool && (bool)o;
        }

        bool MentionsMe(ChatMessage m)
        {
            SelfInfo s = session.Self;
            return s != null && !string.IsNullOrEmpty(s.Name) && (m.Text ?? "").IndexOf("@[" + s.Name + "]", StringComparison.OrdinalIgnoreCase) >= 0;
        }

        void OnUpdated(Conversation c, ChatMessage m)
        {
            dirty = true;
            if (pageReady) Emit("messageUpdate", Json.O("conv", c.Id, "msg", Msg(m)));
        }

        /// <summary>Called about 30 times a second on the UI thread.</summary>
        public void Tick()
        {
            if (closed) return;
            long now = nowMs();
            TraceRun r = session.Trace;
            string ts = r == null ? "" : TraceName(r.State) + r.StartedUtc.Ticks;
            if (ts != lastTraceState)
            {
                lastTraceState = ts;
                if (r != null && r.State != TraceState.Sending && r.State != TraceState.Waiting) lastTraceEnd = now;
                if (r != null && r.State == TraceState.Done && !Offline)
                {
                    PickReach();
                    SelfInfo self = session.Self;
                    reach.ObserveTrace(ViewKit.Stops(ViewKit.TraceNodes(r, self, session.Contacts), self), ViewKit.TraceLinks(r, self != null ? self.Sf : 7), Util.UnixNow());
                    dirty = true;
                }
            }
            if (now - lastTraceEnd < 6500) dirty = true;           // "wait a few seconds between traces" ends without any event from the session
            reachReal.Tick(now);
            scopeBook.Tick(now);
            Flush(false);
        }

        void Flush(bool force)
        {
            if (!pageReady || closed) return;
            long now = nowMs();
            if (!force && (!dirty || now - lastFlush < FlushMs)) return;
            lastFlush = now;
            dirty = false;
            ObserveBook();
            SaveBook();
            PickReach();

            Part("state", StateData());
            Part("self", SelfData());
            Dictionary<string, object> dev = DeviceData();
            if (dev == null) Part("device", null);
            else
            {
                string s = Json.Write(dev);
                // the clock keeps running by itself: only a change of its offset to this PC's time counts
                object c = dev["clockUtc"];
                long skew = c == null ? long.MinValue / 2 : (long)(uint)c - (long)Util.UnixNow();
                if (Math.Abs(skew - sentSkew) > 2) sentSkew = skew;
                dev["clockUtc"] = null;
                string signature = Json.Write(dev) + "|" + sentSkew;
                dev["clockUtc"] = c;
                Part("device", dev, signature);
            }
            Part("regions", RegionsData());
            Part("battery", BatteryData());
            Part("stats", StatsData());
            Part("contacts", ContactsData());
            Part("conversations", ConversationsData());
            Part("trace", TraceData());
            SendHeard();
            SendReach();
            SendPackets();
            SetTitle();
        }

        /// <summary>The demo has its own link book. After a disconnect the last one stays until another radio is connected, like the contacts.</summary>
        void PickReach()
        {
            if (Offline) return;
            ReachBook want = session.IsDemo ? reachDemo : reachReal;
            if (want == reach) return;
            reach = want;
            reachAll = true;
        }

        void SendReach()
        {
            List<ReachLink> list = reach.TakeChanges();
            if (reachAll) list = reach.All();
            if (list.Count == 0 && !reachAll) return;
            var o = new List<object>();
            foreach (ReachLink l in list)
            {
                var src = new List<object>();
                if ((l.Src & 1) != 0) src.Add("heard");
                if ((l.Src & 2) != 0) src.Add("route");
                if ((l.Src & 4) != 0) src.Add("trace");
                o.Add(Json.O("a", l.A, "b", l.B, "first", Sec(l.First), "last", Sec(l.Last), "times", l.Times,
                    "snr", l.Snr.HasValue ? (object)l.Snr.Value : null, "best", l.Best.HasValue ? (object)l.Best.Value : null, "src", src, "guess", l.Guess));
            }
            Emit("reach", Json.O("all", reachAll, "links", o));
            reachAll = false;
        }

        void SendHeard()
        {
            long total = session.HeardTotal;
            if (total < lastHeardTotal) lastHeardTotal = 0;
            long fresh = total - lastHeardTotal;
            lastHeardTotal = total;
            if (fresh <= 0) return;
            IList<HeardPath> all = session.Heard;
            int n = (int)Math.Min(Math.Min(fresh, all.Count), MaxHeardPerFlush);
            for (int i = all.Count - n; i < all.Count; i++)
            {
                HeardPath h = all[i];
                List<RouteNode> nodes = ViewKit.HeardNodes(h, session.Self, session.Contacts);
                List<RouteStop> stops = ViewKit.Stops(nodes, session.Self);
                reach.ObserveHeard(stops, h.Fingerprint, h.Snr, Util.ToUnix(h.Utc));
                Emit("heard", Json.O("utc", Util.ToUnix(h.Utc), "snr", D(h.Snr), "rssi", h.Rssi, "kind", ViewKit.Kind(h.PayloadType), "fp", h.Fingerprint, "hops", h.Hops.Length,
                    "nodes", StopsData(stops)));
            }
        }

        void SendPackets()
        {
            IList<PacketEntry> all = session.Packets;
            if (all.Count == 0) return;
            int first = all.Count;
            while (first > 0 && all[first - 1].Seq > lastPacketSeq && all.Count - first < MaxPacketsPerEvent) first--;
            if (first == all.Count) return;
            var list = new List<object>();
            for (int i = first; i < all.Count; i++)
            {
                PacketEntry p = all[i];
                list.Add(Json.O("seq", p.Seq, "time", Math.Round(UnixMs(p.Time) / 1000.0, 3), "tx", p.Tx, "code", (int)p.Code,
                    "name", p.Name ?? "", "summary", p.Summary ?? "", "hex", Hex(p.Data), "redacted", p.Redacted, "scope", p.Tx || p.Code != 0x88 ? null : RegionKit.PacketScope(p.Data, KnownRegions())));
            }
            lastPacketSeq = all[all.Count - 1].Seq;
            Emit("packets", list);
        }

        void SetTitle()
        {
            int unread = 0;
            foreach (Conversation c in session.Conversations) if (c.Unread > 0 && !Marked("hidden", c)) unread += c.Unread;
            string t = (unread > 0 ? "(" + unread + ") " : "") + AppInfo.Name + (session.IsDemo ? " (demo)" : "");
            if (t == lastTitle) return;
            lastTitle = t;
            host.SetTitle(t);
        }

        // ------------------------------------------------------------------ commands in

        void Reply(object id, bool ok, string text, object data)
        {
            if (closed) return;
            Commands++;
            host.Send(Json.Write(Json.O("id", id, "ok", ok, "text", text ?? "", "data", data)));
        }

        /// <summary>Handles one message from the page (any thread is NOT allowed: call on the UI thread).</summary>
        public void Handle(string json)
        {
            if (closed) return;
            object o;
            if (json == null || json.Length > 1000000 || !Json.TryParse(json, out o)) return;
            var s = o as string;                                    // a page that posts a string of JSON
            if (s != null && !Json.TryParse(s, out o)) return;
            var msg = o as Dictionary<string, object>;
            if (msg == null) return;
            object id;
            msg.TryGetValue("id", out id);
            if (!(id == null || id is double || id is string)) id = null;
            string cmd = new Args(msg).Str("cmd", null);
            if (string.IsNullOrEmpty(cmd)) { Reply(id, false, "That request had no command.", null); return; }
            var args = new Args(msg.ContainsKey("args") ? msg["args"] : null);
            try { Run(id, cmd, args); }
            catch (Exception ex)
            {
                host.Log("command " + Clip(cmd, 40) + " failed: " + ex.GetType().FullName + "\r\n" + ex.StackTrace);
                Reply(id, false, "Something went wrong inside the app. Please try again.", null);
            }
        }

        Contact FindContact(string key)
        {
            if (key == null) return null;
            string k = key.ToUpperInvariant();
            if (!IsHex(k, 12, 64) || (k.Length != 12 && k.Length != 64)) return null;
            foreach (Contact c in session.Contacts)
            {
                if (c.PublicKey == null || c.PublicKey.Length != 32) continue;
                if (k.Length == 12 ? c.KeyHex == k : Util.Hex(c.PublicKey, 0, 32) == k) return c;
            }
            return null;
        }

        /// <summary>A callback for the session that answers the page exactly once.</summary>
        Action<bool, string> Answer(object id, Func<object> data)
        {
            bool done = false;
            return delegate(bool ok, string text)
            {
                if (done) return;
                done = true;
                Reply(id, ok, text, ok && data != null ? data() : null);
            };
        }

        void Run(object id, string cmd, Args a)
        {
            switch (cmd)
            {
                case "hello": Hello(id); return;
                case "scan.start": ScanStart(id); return;
                case "scan.stop": StopScan(); Reply(id, true, "Stopped looking for radios.", null); return;
                case "connect": Connect(id, a); return;
                case "connect.demo":
                    StopScan();
                    session.Connect(links.CreateDemo());
                    Reply(id, true, "Starting the demo.", null);
                    return;
                case "disconnect": session.Disconnect(); Reply(id, true, "Disconnected.", null); return;

                case "chat.messages": ChatMessages(id, a); return;
                case "chat.send": ChatSend(id, a); return;
                case "chat.retry": ChatRetry(id, a); return;
                case "chat.read": ChatRead(id, a); return;
                case "chat.clear": ChatClear(id, a); return;
                case "chat.open": ChatOpen(id, a); return;

                case "contacts.refresh": session.RefreshContacts(Answer(id, null)); return;
                case "contact.resetPath":
                    {
                        Contact c = FindContact(a.Str("key", null));
                        if (c == null) { Reply(id, false, "I cannot find that contact.", null); return; }
                        session.ResetPath(c, Answer(id, null));
                        return;
                    }
                case "contact.remove":
                    {
                        Contact c = FindContact(a.Str("key", null));
                        if (c == null) { Reply(id, false, "I cannot find that contact.", null); return; }
                        session.RemoveContact(c, Answer(id, null));
                        return;
                    }
                case "trace.start": TraceStart(id, a); return;
                case "stats.refresh": session.RefreshStats(Answer(id, null)); return;
                case "advert": session.SendAdvert(a.Bool("flood") == true, Answer(id, null)); return;
                case "radio.set": RadioSet(id, a); return;
                case "radio.power":
                    {
                        long? dbm = a.Int("dbm");
                        if (!dbm.HasValue) { Reply(id, false, "Give the power in dBm.", null); return; }
                        session.SetTxPower((int)Math.Max(-100, Math.Min(100, dbm.Value)), Answer(id, null));
                        return;
                    }
                case "device.name": session.SetName(a.Str("name", ""), Answer(id, null)); return;
                case "device.clock": session.SyncClock(Answer(id, null)); return;
                case "device.beeper":
                    {
                        bool? on = a.Bool("on");
                        if (!on.HasValue) { Reply(id, false, "Say whether the beeper should be on or off.", null); return; }
                        session.SetBuzzer(on.Value, Answer(id, null));
                        return;
                    }
                case "device.reboot": session.Reboot(Answer(id, null)); return;
                case "scope.set": ScopeSet(id, a); return;
                case "region.default": session.SetDefaultRegion(a.Str("name", null), Answer(id, null)); return;
                case "channel.join": ChannelJoin(id, a); return;
                case "channel.leave":
                    {
                        Conversation c = session.Find(a.Str("conv", null));
                        if (c == null || !c.IsChannel) { Reply(id, false, "I cannot find that channel.", null); return; }
                        session.LeaveChannel(c, Answer(id, null));
                        return;
                    }
                case "loc.set":
                    {
                        double? la = a.Num("lat"), lo = a.Num("lon");
                        int y, x;
                        if (!la.HasValue || !lo.HasValue || !RegionKit.TryLocation(la.Value, lo.Value, out y, out x)) { Reply(id, false, "That is not a place on the earth. Latitude goes from -90 to 90, longitude from -180 to 180.", null); return; }
                        session.SetLocation(y, x, Answer(id, null));
                        return;
                    }
                case "loc.clear": session.SetLocation(0, 0, Answer(id, null)); return;
                case "loc.share":
                    {
                        bool? on = a.Bool("on");
                        if (!on.HasValue) { Reply(id, false, "Say whether your location should be shared.", null); return; }
                        session.ShareLocation(on.Value, Answer(id, null));
                        return;
                    }
                case "contact.add": ContactAdd(id, a); return;
                case "room.login": RoomLogin(id, a); return;
                case "room.logout":
                case "room.forget":
                    {
                        Contact c = FindContact(a.Str("key", null));
                        if (c == null || c.Type != ContactType.Room) { Reply(id, false, "I cannot find that room.", null); return; }
                        dirty = true;
                        if (cmd == "room.logout") { session.RoomLogout(c, Answer(id, null)); return; }
                        Vault.Remove(c.KeyHex);
                        Reply(id, true, "The password is forgotten.", null);
                        return;
                    }
                case "reach.clear":
                    reach.Clear();
                    reachAll = true; dirty = true;
                    Reply(id, true, "The list of links is empty now. It fills up again while you listen.", null);
                    return;
                case "packets.clear": session.ClearPackets(); Reply(id, true, "Packet list cleared.", null); return;

                case "settings.set": SettingsSet(id, a); return;
                case "ui.set":
                    {
                        Dictionary<string, object> patch = a.Raw;
                        string err = ui.Merge(patch);
                        if (err != null) { Reply(id, false, err, null); return; }
                        Reply(id, true, "", ui.ForPage());
                        return;
                    }
                case "data.open":
                    {
                        if (store.Dir == null) { Reply(id, false, "There is no data folder.", null); return; }
                        host.OpenFolder(store.Dir);
                        Reply(id, true, "Opening the data folder.", null);
                        return;
                    }
                case "win.theme": WinTheme(id, a); return;
                case "clipboard":
                    {
                        string t = a.Str("text", null);
                        if (t == null) { Reply(id, false, "Nothing to copy.", null); return; }
                        host.SetClipboard(Clip(t, MaxClipboard));
                        Reply(id, true, "Copied.", null);
                        return;
                    }
                case "sound": PlaySound(id, a); return;
            }
            Reply(id, false, "I do not know the command '" + Clip(cmd, 40) + "'.", null);
        }

        void Hello(object id)
        {
            Reply(id, true, "", Json.O(
                "version", AppInfo.Version, "settings", SettingsData(), "ui", ui.ForPage(), "bleAvailable", links.BleAvailable, "state", StateData()));
            sig.Clear();
            lastPacketSeq = 0;
            lastHeardTotal = session.HeardTotal;
            reachAll = true;
            pageReady = true;
            Flush(true);
        }

        // ---- connecting

        void StopScan()
        {
            IScanner s = scanner;
            scanner = null;
            if (s == null) return;
            try { s.Stop(); } catch (Exception) { }
            try { s.Dispose(); } catch (Exception) { }
        }

        void ScanStart(object id)
        {
            if (!links.BleAvailable) { Reply(id, false, "Bluetooth is not available on this PC.", null); return; }
            if (scanner == null)
            {
                IScanner s;
                try { s = links.CreateScanner(); }
                catch (Exception) { Reply(id, false, "Bluetooth is not available on this PC.", null); return; }
                scanner = s;
                scanSeen.Clear();
                s.Found += delegate(DeviceHit h) { host.Post(delegate { if (scanner == s) OnFound(h); }); };
                s.Error += delegate(string t) { host.Post(delegate { if (scanner == s) Emit("scanError", Json.O("text", t ?? "")); }); };
                try { s.Start(); }
                catch (Exception) { scanner = null; Reply(id, false, "Could not start looking for radios.", null); return; }
            }
            Reply(id, true, "Looking for radios...", null);
        }

        void OnFound(DeviceHit h)
        {
            if (h == null || !pageReady) return;
            long now = nowMs(), last;
            if (scanSeen.TryGetValue(h.Address, out last) && now - last < 400) return;
            scanSeen[h.Address] = now;
            Emit("scan", Json.O("address", Address(h.Address), "name", h.Name ?? "", "rssi", h.Rssi, "paired", h.Paired, "meshcore", h.IsMeshCore));
        }

        void Connect(object id, Args a)
        {
            string addr = a.Str("address", null);
            ulong address;
            if (!IsHex(addr, 1, 16) || !ulong.TryParse(addr, NumberStyles.HexNumber, CultureInfo.InvariantCulture, out address) || address == 0)
            {
                Reply(id, false, "That is not a radio address.", null);
                return;
            }
            if (!links.BleAvailable) { Reply(id, false, "Bluetooth is not available on this PC.", null); return; }
            string name = a.Str("name", "");
            var sb = new StringBuilder();
            foreach (char c in name) if (c >= 32 && c != 127 && sb.Length < 60) sb.Append(c);
            name = sb.ToString().Trim();
            StopScan();
            ILink link;
            try { link = links.CreateBle(address, name); }
            catch (Exception) { Reply(id, false, "Could not start the Bluetooth connection.", null); return; }
            settings.LastDeviceId = address.ToString("X", CultureInfo.InvariantCulture);
            settings.LastDeviceName = name;
            store.SaveSettings(settings);
            session.Connect(link);
            Reply(id, true, "Connecting to " + (name.Length > 0 ? name : "the radio") + "...", null);
        }

        // ---- chats

        void ChatMessages(object id, Args a)
        {
            Conversation c = session.Find(a.Str("conv", null));
            if (c == null) { Reply(id, false, "I cannot find that chat.", null); return; }
            long? lim = a.Int("limit");
            int limit = (int)Math.Max(1, Math.Min(200, lim.HasValue ? lim.Value : 50));
            int end = c.Messages.Count;
            long? before = a.Int("before");
            if (before.HasValue)
                for (int i = 0; i < c.Messages.Count; i++)
                    if (c.Messages[i].Id == before.Value) { end = i; break; }
            int start = Math.Max(0, end - limit);
            var list = new List<object>();
            for (int i = start; i < end; i++) list.Add(Msg(c.Messages[i]));
            Reply(id, true, "", Json.O("conv", c.Id, "messages", list, "more", start > 0));
        }

        void ChatSend(object id, Args a)
        {
            Conversation c = session.Find(a.Str("conv", null));
            if (c == null) { Reply(id, false, "I cannot find that chat.", null); return; }
            string text = a.Str("text", null);
            if (string.IsNullOrWhiteSpace(text)) { Reply(id, false, "Type a message first.", null); return; }
            session.SendText(c, text);
            ChatMessage m = c.Messages.Count > 0 ? c.Messages[c.Messages.Count - 1] : null;
            if (m == null || !m.Outgoing || m.Text != text) { Reply(id, false, "The message could not be sent.", null); return; }
            dirty = true;
            if (pageReady) Emit("message", Json.O("conv", c.Id, "msg", Msg(m)));
            if (m.State == MsgState.Failed) Reply(id, false, string.IsNullOrEmpty(m.Error) ? "The message could not be sent." : m.Error, Json.O("msg", Msg(m)));
            else Reply(id, true, "Sending...", Json.O("msg", Msg(m)));
        }

        void ChatRetry(object id, Args a)
        {
            Conversation c = session.Find(a.Str("conv", null));
            if (c == null) { Reply(id, false, "I cannot find that chat.", null); return; }
            long? mid = a.Int("id");
            ChatMessage m = null;
            if (mid.HasValue) foreach (ChatMessage x in c.Messages) if (x.Id == mid.Value) { m = x; break; }
            if (m == null || !m.Outgoing) { Reply(id, false, "I cannot find that message.", null); return; }
            if (m.State != MsgState.Failed && m.State != MsgState.NoAck && !(c.IsChannel && m.State == MsgState.Sent)) { Reply(id, false, "That message does not need to be sent again.", null); return; }
            session.Retry(c, m);
            dirty = true;
            if (m.State == MsgState.Failed) Reply(id, false, string.IsNullOrEmpty(m.Error) ? "The message could not be sent." : m.Error, Json.O("msg", Msg(m)));
            else Reply(id, true, "Trying again...", Json.O("msg", Msg(m)));
        }

        void ChatRead(object id, Args a)
        {
            if (a.Bool("all") == true)
            {
                foreach (Conversation x in new List<Conversation>(session.Conversations)) if (x.Unread > 0) session.MarkRead(x);
                Reply(id, true, "", null);
                return;
            }
            Conversation c = session.Find(a.Str("conv", null));
            if (c == null) { Reply(id, false, "I cannot find that chat.", null); return; }
            session.MarkRead(c);
            Reply(id, true, "", null);
        }

        void ChatClear(object id, Args a)
        {
            if (a.Bool("all") == true)
            {
                bool ok = true;
                var all = new List<Conversation>(session.Conversations);
                foreach (Conversation c in all) if (!session.ClearHistory(c)) ok = false;
                if (!store.DeleteAllHistory()) ok = false;
                scopeBook.ForgetAll(); scopeBook.Save();
                dirty = true;
                Reply(id, ok, ok ? "All chats were cleared on this PC." : "Some saved chats could not be deleted. Close other programs that use them and try again.", null);
                return;
            }
            Conversation one = session.Find(a.Str("conv", null));
            if (one == null) { Reply(id, false, "I cannot find that chat.", null); return; }
            foreach (ChatMessage m in one.Messages) scopeBook.Forget(m.Local);
            bool done = session.ClearHistory(one);
            dirty = true;
            Reply(id, done, done ? "Chat cleared on this PC." : "The saved chat could not be deleted. Close other programs that use it and try again.", null);
        }

        void ChatOpen(object id, Args a)
        {
            Contact c = FindContact(a.Str("key", null));
            if (c == null) { Reply(id, false, "I cannot find that contact.", null); return; }
            Conversation conv = session.ForContact(c);
            if (conv == null) { Reply(id, false, "I cannot open a chat with that contact.", null); return; }
            dirty = true;
            Reply(id, true, "", Json.O("conv", conv.Id));
        }

        // ---- radio and device

        void TraceStart(object id, Args a)
        {
            Contact c = FindContact(a.Str("key", null));
            if (c == null) { Reply(id, false, "I cannot find that contact.", null); return; }
            bool sync = true;
            string failed = null;
            session.TraceRoute(c, delegate(bool ok, string text) { if (sync && !ok) failed = text; });
            sync = false;
            dirty = true;
            if (failed != null) Reply(id, false, failed, null);
            else Reply(id, true, "Trace started.", null);
        }

        void ScopeSet(object id, Args a)
        {
            Conversation c = session.Find(a.Str("conv", null));
            if (c == null || !c.IsChannel) { Reply(id, false, "I cannot find that channel.", null); return; }
            string typed = a.Str("scope", null), name, why;
            if (typed == null) Scopes.Remove(c.Title);
            else
            {
                if (!RegionKit.TryRegion(typed, out name, out why)) { Reply(id, false, why, null); return; }
                Scopes[c.Title] = name;
            }
            dirty = true;
            if (!session.IsDemo && !ui.SaveScopes(Scopes)) { Reply(id, false, "The region is used now, but it could not be saved on this PC.", null); return; }
            Reply(id, true, "", null);
        }

        /// <summary>A typed key goes to the radio and nowhere else.</summary>
        void ChannelJoin(object id, Args a)
        {
            byte[] key = null;
            string typed = a.Str("key", null);
            if (!string.IsNullOrEmpty(typed) && !RegionKit.TryKey(typed, out key)) { Reply(id, false, "That key does not look right. A channel key has 32 digits and letters from a to f, or 24 characters ending in ==.", null); return; }
            session.JoinChannel(a.Str("name", ""), key, delegate(bool ok, string text)
            {
                if (key != null) Array.Clear(key, 0, key.Length);
                dirty = true;
                Reply(id, ok, ok ? "The channel is on your radio." : text, ok ? Json.O("conv", text) : null);
                if (ok) Flush(true);
            });
        }

        void ContactAdd(object id, Args a)
        {
            string key = a.Str("key", null), name = a.Str("name", "");
            if (!IsHex(key, 64, 64)) { Reply(id, false, "That contact card is damaged.", null); return; }
            ContactType type;
            switch (a.Str("type", ""))
            {
                case "person": type = ContactType.Chat; break;
                case "repeater": type = ContactType.Repeater; break;
                case "room": type = ContactType.Room; break;
                case "sensor": type = ContactType.Sensor; break;
                default: Reply(id, false, "I do not know that kind of contact.", null); return;
            }
            var sb = new StringBuilder();
            foreach (char ch in name) if (!char.IsControl(ch) && sb.Length < 31) sb.Append(ch);
            name = sb.ToString().Trim();
            if (name.Length == 0) { Reply(id, false, "That contact card has no name.", null); return; }
            var k = new byte[32];
            for (int i = 0; i < 32; i++) k[i] = byte.Parse(key.Substring(2 * i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture);
            session.AddContact(k, name, type, Answer(id, null));
        }

        /// <summary>The password is handed to the radio and, only when asked, to the vault. It is never logged and never sent back.</summary>
        void RoomLogin(object id, Args a)
        {
            Contact c = FindContact(a.Str("key", null));
            if (c == null || c.Type != ContactType.Room) { Reply(id, false, "I cannot find that room.", null); return; }
            RoomVault vault = Vault;
            string room = c.KeyHex, typed = a.Str("password", null), pw = typed ?? vault.Get(room);
            if (pw == null) { Reply(id, false, "Type the password of this room.", null); return; }
            if (Encoding.UTF8.GetByteCount(pw) > 15) { Reply(id, false, "Room passwords have at most 15 letters.", null); return; }
            bool keep = !string.IsNullOrEmpty(typed) && a.Bool("remember") == true, done = false;
            session.RoomLogin(c, pw, delegate(bool ok, string text)
            {
                if (done) return;
                done = true; dirty = true;
                if (ok && keep && !vault.Set(room, pw)) text = (text ?? "") + " The password could not be saved on this PC.";
                Reply(id, ok, text, null);
            });
        }

        void RadioSet(object id, Args a)
        {
            double? f = a.Num("freqKHz"), bw = a.Num("bwHz");
            long? sf = a.Int("sf"), cr = a.Int("cr");
            if (!f.HasValue || !bw.HasValue || !sf.HasValue || !cr.HasValue || f.Value < 0 || bw.Value < 0 || f.Value > 4e9 || bw.Value > 4e9)
            {
                Reply(id, false, "Give the frequency, bandwidth, spreading factor and coding rate.", null);
                return;
            }
            session.SetRadio((uint)Math.Round(f.Value), (uint)Math.Round(bw.Value), (int)Math.Max(-1, Math.Min(99, sf.Value)), (int)Math.Max(-1, Math.Min(99, cr.Value)), Answer(id, null));
        }

        // ---- settings, window, sounds

        void SettingsSet(object id, Args a)
        {
            var pend = new List<KeyValuePair<string, bool>>();
            foreach (KeyValuePair<string, object> kv in a.Raw)
            {
                switch (kv.Key)
                {
                    case "sound": case "messageBeep": case "notify": case "autoClock": case "saveHistory": case "clock24": break;
                    default: Reply(id, false, "I do not know the setting '" + Clip(kv.Key, 40) + "'.", null); return;
                }
                if (!(kv.Value is bool)) { Reply(id, false, "The setting '" + kv.Key + "' must be on or off.", null); return; }
                pend.Add(new KeyValuePair<string, bool>(kv.Key, (bool)kv.Value));
            }
            foreach (KeyValuePair<string, bool> p in pend)
            {
                switch (p.Key)
                {
                    case "sound": settings.Sound = p.Value; break;
                    case "messageBeep": settings.MessageBeep = p.Value; break;
                    case "notify": settings.Notify = p.Value; break;
                    case "autoClock": settings.AutoClock = p.Value; break;
                    case "saveHistory": settings.SaveHistory = p.Value; break;
                    case "clock24": settings.Clock24 = p.Value; break;
                }
            }
            store.SaveSettings(settings);
            string err = store.TakeError();
            if (err != null) { Reply(id, false, err, SettingsData()); return; }
            Reply(id, true, "", SettingsData());
        }

        void WinTheme(object id, Args a)
        {
            string cap = WindowPrefs.Color(a.Str("caption", null)), txt = WindowPrefs.Color(a.Str("text", null));
            bool? dark = a.Bool("dark");
            if (!dark.HasValue) { Reply(id, false, "Say whether the title bar is dark.", null); return; }
            if ((a.Has("caption") && cap == null) || (a.Has("text") && txt == null)) { Reply(id, false, "Colours look like #1f2430.", null); return; }
            host.WinTheme(dark.Value, cap, txt);
            Reply(id, true, "", null);
        }

        static readonly string[] SoundNames = { "message", "sent", "delivered", "connect", "disconnect", "error" };

        void PlaySound(object id, Args a)
        {
            string n = a.Str("name", "");
            if (Array.IndexOf(SoundNames, n) < 0) { Reply(id, false, "I do not know that sound.", null); return; }
            if (settings.Sound)
            {
                if (a.Str("style", "") == "dos" && dosSound != null)
                {
                    Sfx f;
                    if (Enum.TryParse(n, true, out f)) dosSound.Play(f);
                }
                else host.WindowsSound(n);
            }
            Reply(id, true, "", null);
        }

        // ------------------------------------------------------------------ closing

        /// <summary>Stops scanning, saves what is pending and closes the radio link. Safe to call twice.</summary>
        public void Close()
        {
            if (closed) return;
            StopScan();
            try { SaveBook(); } catch (Exception) { }
            reachReal.Save();
            scopeBook.Save();
            try { store.SaveSettings(settings); } catch (Exception) { }
            try { session.Closing(); } catch (Exception) { }
            closed = true;
        }
    }
}
