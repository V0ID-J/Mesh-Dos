// Protocol state over an ILink: handshake, command queue, contacts, channels, messages and delivery tracking.
// Everything runs on the UI thread. Link events come in through post and are tagged with the link they belong to.
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Globalization;
using System.Linq;
using System.Text;

namespace MeshDos
{
    public sealed partial class Session : ISession
    {
        /// <summary>Time source. Tests replace it to run timeouts without waiting.</summary>
        internal static Func<DateTime> Clock = delegate { return DateTime.UtcNow; };

        const int TimeoutMs = 5000;
        const int QuietMs = 1500;
        const int ConnectTimeoutMs = 90000;
        const int MaxMessages = 1000;
        const int MaxPackets = 500;
        const int MaxTries = 3;
        const int AutoRefreshSecs = 60;
        const int MaxHeardOnly = 100;
        const uint MaxAutoClockJump = 86400;        // seconds; a bigger jump is not set automatically
        const uint SaneClockUnix = 1735689600;      // 2025-01-01: a device clock after this date looks set
        const string ContactsNote = "Contacts could not be read. Press F3, then R to try again.";
        const string ChannelsNote = "Some channels could not be read. Connect again to retry.";
        const int PrioUser = 0, PrioMsg = 1, PrioBg = 2;

        static DateTime Now() { return Clock(); }
        static DateTime LocalNow() { return Clock().ToLocalTime(); }

        sealed class Cmd
        {
            public byte[] Frame;
            public byte[] Accept;
            public bool AcceptUnknown;              // also takes a reply code that no other command uses (sync queue entries)
            public int Prio;
            public string Tag;
            public bool NoReply;                    // completes as soon as it is sent
            public Func<byte[], bool> OnReply;      // true = finished; false = more frames follow
            public Action<string> OnFail;           // plain-language reason
            public Func<bool> Cancelled;
            public DateTime Deadline;
        }

        /// <summary>A contact text that is still being sent or is waiting for its delivery receipt.</summary>
        sealed class Out
        {
            public Conversation Conv;
            public ChatMessage Msg;
            public int Attempt;
            public readonly List<uint> Acks = new List<uint>();
            public bool WaitAck;
            public DateTime ResendAt;
            public bool Late;                       // gave up waiting, still accepts a late receipt
            public DateTime ExpireAt;
            public bool Final;
        }

        readonly Action<Action> post;
        readonly Store store;
        readonly Settings settings;

        ILink link;
        Action<byte[]> onFrame;
        Action<LinkState, string> onState;
        string linkName = "";
        bool demo;
        int gen;                                    // changes whenever the link is replaced or dropped
        DateTime connectDeadline;

        SessionState state = SessionState.Offline;
        string status = "Not connected.";
        SelfInfo self;
        DeviceInfo device;
        BatteryInfo battery;
        readonly StatsInfo stats = new StatsInfo();
        string buzzer = "";
        bool hasDevClock;
        uint devClockUnix;
        DateTime devClockSeen;
        bool expectRestart;

        List<Contact> contacts = new List<Contact>();
        ReadOnlyCollection<Contact> contactsRO;
        List<Channel> channels = new List<Channel>();
        ReadOnlyCollection<Channel> channelsRO;
        readonly Dictionary<string, Conversation> convById = new Dictionary<string, Conversation>();
        readonly Dictionary<string, HashSet<string>> seen = new Dictionary<string, HashSet<string>>();
        readonly List<Conversation> convList = new List<Conversation>();
        readonly ReadOnlyCollection<Conversation> convRO;
        bool convDirty;
        readonly List<PacketEntry> packets = new List<PacketEntry>();
        readonly ReadOnlyCollection<PacketEntry> packetsRO;
        long packetSeq, nextMsgId;

        string loadedKey;                           // own key (12 hex) the conversations in memory belong to
        public string HistoryProblem { get { return historyNote; } }
        string historyNote;                         // shown after the status when saving history failed or is not possible
        string clockNote;                           // shown after the status when the device clock was left alone
        string hsNote;                              // handshake problems, shown in the "Connected" text
        bool syncRetry;                             // a sync failed; ask again as soon as the queue allows

        readonly List<Cmd> queue = new List<Cmd>();
        Cmd cur;
        bool pumping;
        DateTime quietUntil = DateTime.MinValue;
        int timeoutsInRow;
        bool syncActive, syncAgain, syncStage;
        DateTime nextAuto;
        bool autoPending;
        readonly List<Out> tracks = new List<Out>();

        // radio map: overheard paths and the newest trace
        const int MaxHeard = 400;
        const int TraceGapMs = 5000;
        const int TraceMarginMs = 3000, TraceMinMs = 4000, TraceMaxMs = 60000;

        /// <summary>The newest trace of this connection, finished or not.</summary>
        sealed class TraceCtx
        {
            public uint Tag;
            public int Gen;
            public byte[] Ids;                      // as sent, all entries one after the other
            public int IdSize;
            public Action<bool, string> Done;
            public bool Finished;                   // the callback has been called
            public DateTime SentAt;
            public TraceRun Run;
        }

        readonly List<HeardPath> heard = new List<HeardPath>();
        ReadOnlyCollection<HeardPath> heardRO;
        long heardTotal;
        TraceCtx tctx;
        DateTime lastTraceStart = DateTime.MinValue;
        readonly Random tagRng = new Random();

        public event Action Changed;
        public event Action<Conversation, ChatMessage> MessageReceived;
        public event Action<Conversation, ChatMessage> MessageUpdated;
        public event Action<SessionState> StateChanged;

        public Session(Action<Action> post, Store store, Settings settings)
        {
            this.post = post;
            this.store = store ?? new Store(null);
            this.settings = settings ?? new Settings();
            contactsRO = new ReadOnlyCollection<Contact>(contacts);
            channelsRO = new ReadOnlyCollection<Channel>(channels);
            convRO = new ReadOnlyCollection<Conversation>(convList);
            packetsRO = new ReadOnlyCollection<PacketEntry>(packets);
            heardRO = new ReadOnlyCollection<HeardPath>(heard);
        }

        // ------------------------------------------------------------------ simple properties

        public SessionState State { get { return state; } }
        public string StatusText
        {
            get
            {
                string s = status;
                if (clockNote != null) s += " " + clockNote;
                if (historyNote != null) s += " " + historyNote;
                return s;
            }
        }
        public string LinkName { get { return linkName; } }
        public bool IsDemo { get { return link != null && demo; } }
        public SelfInfo Self { get { return self; } }
        public DeviceInfo Device { get { return device; } }
        public BatteryInfo Battery { get { return battery; } }
        public StatsInfo Stats { get { return stats; } }
        public string Buzzer { get { return buzzer; } }
        public IList<Contact> Contacts { get { return contactsRO; } }
        public IList<Channel> Channels { get { return channelsRO; } }
        public IList<PacketEntry> Packets { get { return packetsRO; } }

        public DateTime? DeviceClockUtc
        {
            get
            {
                if (!hasDevClock) return null;
                return Util.FromUnix(devClockUnix).Add(Now() - devClockSeen);
            }
        }

        public IList<Conversation> Conversations
        {
            get
            {
                if (convDirty)
                {
                    convList.Sort(CompareConv);
                    convDirty = false;
                }
                return convRO;
            }
        }

        public int TotalUnread
        {
            get
            {
                int n = 0;
                foreach (Conversation c in convList) n += c.Unread;
                return n;
            }
        }

        static int CompareConv(Conversation a, Conversation b)
        {
            if (a.IsChannel != b.IsChannel) return a.IsChannel ? -1 : 1;
            if (a.IsChannel)
            {
                int ci = a.ChannelIndex.CompareTo(b.ChannelIndex);
                return ci != 0 ? ci : string.CompareOrdinal(a.Id, b.Id);
            }
            int r = b.LastActivity.CompareTo(a.LastActivity);
            if (r != 0) return r;
            r = string.Compare(a.Title, b.Title, StringComparison.OrdinalIgnoreCase);
            return r != 0 ? r : string.CompareOrdinal(a.Id, b.Id);
        }

        static int CompareContacts(Contact a, Contact b)
        {
            int r = string.Compare(a.Name, b.Name, StringComparison.OrdinalIgnoreCase);
            return r != 0 ? r : string.CompareOrdinal(KeyOf(a), KeyOf(b));
        }

        static string KeyOf(Contact c) { return Util.Hex(c.PublicKey, 0, 32); }

        // ------------------------------------------------------------------ events

        void Fire() { Action h = Changed; if (h != null) h(); }

        void SetStatus(string text) { status = text; Fire(); }

        void SetState(SessionState s, string text)
        {
            bool changed = s != state;
            state = s;
            status = text;
            if (changed) { Action<SessionState> h = StateChanged; if (h != null) h(s); }
            Fire();
        }

        void Updated(Conversation c, ChatMessage m)
        {
            Action<Conversation, ChatMessage> h = MessageUpdated;
            if (h != null) h(c, m);
            Fire();
        }

        static void Done(Action<bool, string> done, bool ok, string text) { if (done != null) done(ok, text); }

        // ------------------------------------------------------------------ connect / disconnect

        public void Connect(ILink l)
        {
            if (l == null) return;
            if (link != null || state != SessionState.Offline) TearDown("Disconnected.");
            gen++;
            ClearMap("The connection was replaced.");
            lctx = null; roomsOpen.Clear(); ForgetExtras();
            link = l;
            demo = l.IsDemo;
            linkName = l.Name ?? "";
            self = null; device = null; battery = null; buzzer = ""; hasDevClock = false; expectRestart = false;
            ResetStats();
            timeoutsInRow = 0; quietUntil = DateTime.MinValue;
            syncActive = false; syncAgain = false; syncStage = false; autoPending = false; syncRetry = false;
            connectDeadline = Now().AddMilliseconds(ConnectTimeoutMs);
            historyNote = null; clockNote = null; hsNote = null;

            ILink mine = l;
            onFrame = delegate(byte[] f)
            {
                byte[] copy = f == null ? null : (byte[])f.Clone();
                post(delegate { OnFrame(mine, copy); });
            };
            onState = delegate(LinkState s, string t) { post(delegate { OnLinkState(mine, s, t); }); };
            l.FrameReceived += onFrame;
            l.StateChanged += onState;
            SetState(SessionState.Connecting, "Connecting to " + (linkName.Length > 0 ? linkName : "the device") + "...");
            try { l.Open(); }
            catch (Exception) { if (link == mine) Fail("Could not open the connection to the device."); }
        }

        public void Disconnect()
        {
            if (link == null && state == SessionState.Offline) return;
            TearDown("Disconnected.");
        }

        public void Closing() { Disconnect(); }

        void Fail(string text)
        {
            if (link == null && state == SessionState.Offline) return;
            TearDown(text);
        }

        void ResetStats()
        {
            var n = new StatsInfo();
            stats.HasCore = n.HasCore; stats.HasRadio = n.HasRadio; stats.HasPackets = n.HasPackets;
            stats.BatteryMv = 0; stats.UptimeSecs = 0; stats.ErrFlags = 0; stats.QueueLen = 0;
            stats.NoiseFloor = 0; stats.LastRssi = 0; stats.LastSnr = 0; stats.TxAirSecs = 0; stats.RxAirSecs = 0;
            stats.Recv = 0; stats.Sent = 0; stats.SentFlood = 0; stats.SentDirect = 0;
            stats.RecvFlood = 0; stats.RecvDirect = 0; stats.RecvErrors = 0; stats.Updated = n.Updated;
        }

        void TearDown(string text)
        {
            ILink old = link;
            gen++;
            link = null;
            if (old != null)
            {
                if (onFrame != null) old.FrameReceived -= onFrame;
                if (onState != null) old.StateChanged -= onState;
                try { old.Close(); } catch (Exception) { }
                try { old.Dispose(); } catch (Exception) { }
            }
            onFrame = null; onState = null;

            var pending = new List<Cmd>();
            if (cur != null) pending.Add(cur);
            pending.AddRange(queue);
            cur = null; queue.Clear();
            quietUntil = DateTime.MinValue; timeoutsInRow = 0;
            syncActive = false; syncAgain = false; syncStage = false; autoPending = false; syncRetry = false;
            clockNote = null; hsNote = null;
            hasDevClock = false;
            if (expectRestart) text = "The radio is restarting. Connect again in a few seconds.";
            expectRestart = false;

            bool wasOffline = state == SessionState.Offline;
            state = SessionState.Offline;
            status = text;
            if (!wasOffline) { Action<SessionState> h = StateChanged; if (h != null) h(state); }

            foreach (Cmd c in pending)
                if (c.OnFail != null) c.OnFail(text);
            ClearMap(text);
            if (lctx != null) EndLogin(lctx, false, text);
            lctx = null;
            roomsOpen.Clear();

            foreach (Out o in tracks.ToArray())
            {
                if (o.Final) continue;
                if (o.Msg.State == MsgState.Sent) MarkNoAck(o, "The connection was lost before a delivery receipt arrived.");
                else if (o.Msg.State == MsgState.Sending || o.Msg.State == MsgState.Queued) FailOut(o, text);
            }
            tracks.Clear();
            Fire();
        }

        void OnLinkState(ILink from, LinkState s, string text)
        {
            if (from != link) return;
            string reason = string.IsNullOrEmpty(text) ? null : text;
            switch (s)
            {
                case LinkState.Open:
                    if (state == SessionState.Connecting) BeginHandshake();
                    break;
                case LinkState.Failed:
                    Fail(reason ?? "The connection to the device failed.");
                    break;
                case LinkState.Closed:
                    if (state != SessionState.Offline) Fail(reason ?? "The connection to the device was closed.");
                    break;
            }
        }

        // ------------------------------------------------------------------ queue

        static byte[] Codes(params byte[] c) { return c; }

        static Cmd Mk(byte[] frame, int prio, byte[] accept, Func<byte[], bool> onReply, Action<string> onFail)
        {
            var c = new Cmd();
            c.Frame = frame; c.Prio = prio; c.Accept = accept; c.OnReply = onReply; c.OnFail = onFail;
            return c;
        }

        void Enqueue(Cmd c)
        {
            if (link == null) { if (c.OnFail != null) c.OnFail("Not connected."); return; }
            int i = queue.Count;
            while (i > 0 && queue[i - 1].Prio > c.Prio) i--;
            queue.Insert(i, c);
            Pump();
        }

        void Pump()
        {
            if (pumping) return;
            pumping = true;
            try
            {
                while (link != null && cur == null && queue.Count > 0)
                {
                    if (Now() < quietUntil) break;
                    Cmd c = queue[0];
                    queue.RemoveAt(0);
                    if (c.Cancelled != null && c.Cancelled()) continue;
                    c.Deadline = Now().AddMilliseconds(TimeoutMs);
                    cur = c;
                    Transmit(c.Frame);
                    if (link == null || cur != c) continue;
                    if (c.NoReply)
                    {
                        cur = null;
                        if (c.OnReply != null) c.OnReply(null);
                    }
                }
            }
            finally { pumping = false; }
        }

        void Transmit(byte[] frame)
        {
            LogPacket(frame, true);
            try { link.Send(frame); }
            catch (Exception) { Fail("The connection to the device was lost."); }
        }

        void LogPacket(byte[] frame, bool tx)
        {
            PacketEntry e = Proto.Describe(frame, tx);
            if (e == null) return;
            e.Seq = ++packetSeq;
            e.Time = LocalNow();
            packets.Add(e);
            if (packets.Count > MaxPackets) packets.RemoveRange(0, packets.Count - MaxPackets);
        }

        void OnFrame(ILink from, byte[] f)
        {
            if (from != link || f == null || f.Length == 0) return;
            LogPacket(f, false);
            if (Proto.IsPush(f)) { HandlePush(f); Fire(); return; }
            Cmd c = cur;
            if (c == null || !Accepts(c, f[0]))
            {
                // a stray or late reply is only logged, except a message frame: the radio has already deleted it
                if (IsMessageCode(f[0])) LateMessage(f);
                Fire();
                return;
            }
            timeoutsInRow = 0;
            bool finished = c.OnReply == null || c.OnReply(f);
            if (cur == c)
            {
                if (finished) cur = null; else c.Deadline = Now().AddMilliseconds(TimeoutMs);
            }
            if (link != null) Pump();
            Fire();
        }

        static bool Accepts(Cmd c, byte code)
        {
            if (code == 1 || code == 15) return true;
            if (c.Accept != null && Array.IndexOf(c.Accept, code) >= 0) return true;
            return c.AcceptUnknown && !KnownReply(code);
        }

        static bool IsMessageCode(byte code) { return code == 7 || code == 8 || code == 16 || code == 17; }

        // reply codes that belong to some other command; an unknown code in the sync queue is none of these
        static bool KnownReply(byte code)
        {
            switch (code)
            {
                case 0: case 2: case 3: case 4: case 5: case 6: case 9: case 12: case 13: case 18: case 21: case 24: case 28: case 29:
                    return true;
            }
            return false;
        }

        void LateMessage(byte[] f)
        {
            IncomingMessage m;
            if (Proto.TryMessage(f, out m)) AddIncoming(m);
        }

        static bool IsErr(byte[] f) { return f != null && f.Length > 0 && (f[0] == 1 || f[0] == 15); }

        static string ErrText(byte[] f)
        {
            string t = Proto.ErrorText(f);
            return t.Length > 0 ? t : "The radio reported a problem.";
        }

        void OnTimeout()
        {
            Cmd c = cur;
            cur = null;
            timeoutsInRow++;
            quietUntil = Now().AddMilliseconds(QuietMs);
            if (c != null && c.OnFail != null) c.OnFail("The device did not answer in time.");
            if (timeoutsInRow >= 2) Fail("The device stopped answering. Make sure it is on and nearby, then connect again.");
        }

        public void Tick()
        {
            DateTime now = Now();
            if (state == SessionState.Connecting && now >= connectDeadline)
            {
                Fail("Could not reach the device. Check that it is on and nearby.");
                return;
            }
            if (cur != null && now >= cur.Deadline) OnTimeout();
            if (link != null) Pump();
            CheckResends(now);
            CheckTrace(now);
            CheckLogin(now);
            if (syncRetry && syncStage && !syncActive && link != null)
            {
                syncRetry = false;
                EnqueueSync(null);
            }
            if (state == SessionState.Ready && now >= nextAuto)
            {
                nextAuto = now.AddSeconds(AutoRefreshSecs);
                ScheduleSync();                     // a lost "message waiting" push cannot strand messages for long
                if (!autoPending)
                {
                    autoPending = true;
                    RefreshStatsCore(PrioBg, delegate(bool ok, string t) { autoPending = false; });
                }
            }
        }

        // ------------------------------------------------------------------ handshake

        void BeginHandshake()
        {
            int g = gen;
            SetState(SessionState.Syncing, "Talking to the device...");
            HsAppStart(g, false);
        }

        void HsAppStart(int g, bool retried)
        {
            Enqueue(Mk(Proto.AppStart(AppInfo.Name), PrioBg, Codes(5),
                delegate(byte[] f)
                {
                    if (g != gen) return true;
                    SelfInfo si;
                    if (f[0] != 5 || !Proto.TrySelfInfo(f, out si)) { Fail("That device did not answer like a MeshCore radio."); return true; }
                    self = si;
                    OnSelfKnown();
                    HsDeviceQuery(g, false);
                    return true;
                },
                delegate(string t)
                {
                    if (g != gen) return;
                    if (!retried) HsAppStart(g, true);       // the first reply can get lost while Windows finishes setting up the link
                    else Fail(t);
                }));
        }

        void HsDeviceQuery(int g, bool retried)
        {
            if (!retried) SetStatus("Reading device information...");
            Enqueue(Mk(Proto.DeviceQuery(), PrioBg, Codes(13),
                delegate(byte[] f)
                {
                    if (g != gen) return true;
                    DeviceInfo d;
                    if (f[0] != 13 || !Proto.TryDeviceInfo(f, out d)) { Fail("This radio's software is too old for " + AppInfo.Name + ". Update its MeshCore firmware."); return true; }
                    device = d;
                    HsGetTime(g);
                    return true;
                },
                delegate(string t)
                {
                    if (g != gen) return;
                    if (!retried) HsDeviceQuery(g, true);
                    else Fail(t);
                }));
        }

        void SetDevClock(uint unix) { hasDevClock = true; devClockUnix = unix; devClockSeen = Now(); }

        void HsGetTime(int g)
        {
            Enqueue(Mk(Proto.GetDeviceTime(), PrioBg, Codes(9),
                delegate(byte[] f)
                {
                    if (g != gen) return true;
                    uint dev;
                    if (f[0] == 9 && Proto.TryTime(f, out dev))
                    {
                        SetDevClock(dev);
                        uint pc = Util.ToUnix(Now());
                        if (settings.AutoClock && pc > dev && pc - dev > 2)
                        {
                            if (pc - dev > MaxAutoClockJump && dev > SaneClockUnix)
                            {
                                // the device clock looks right and the PC is far ahead: the PC is probably wrong, and the radio cannot go back
                                clockNote = "The PC clock is more than a day ahead of the device clock, so the device clock was not set. Check the PC date, then use Sync clock.";
                            }
                            else { HsSetTime(g, pc); return true; }
                        }
                    }
                    HsContacts(g);
                    return true;
                },
                delegate(string t) { if (g == gen) HsContacts(g); }));
        }

        void HsSetTime(int g, uint pc)
        {
            Enqueue(Mk(Proto.SetDeviceTime(pc), PrioBg, Codes(0),
                delegate(byte[] f)
                {
                    if (g != gen) return true;
                    if (f[0] == 0) SetDevClock(pc);
                    HsContacts(g);
                    return true;
                },
                delegate(string t) { if (g == gen) HsContacts(g); }));
        }

        void HsContacts(int g) { HsContacts(g, false); }

        void HsContacts(int g, bool retried)
        {
            SetStatus(retried ? "Reading contacts again..." : "Reading contacts...");
            EnqueueContacts(PrioBg, delegate(bool ok, string t)
            {
                if (g != gen) return;
                if (!ok && !retried) { HsContacts(g, true); return; }
                if (!ok) hsNote = ContactsNote;
                HsChannels(g);
            });
        }

        void HsChannels(int g)
        {
            SetStatus("Reading channels...");
            int max = device != null && device.MaxChannels > 0 ? Math.Min(device.MaxChannels, 64) : 8;
            HsChannel(g, 0, max, new List<Channel>(), false, 0);
        }

        void HsChannel(int g, int i, int max, List<Channel> found, bool retried, int gaps)
        {
            if (i >= max)
            {
                ApplyChannels(found);
                if (gaps > 0) hsNote = hsNote == null ? ChannelsNote : hsNote + " " + ChannelsNote;
                HsSync(g);
                return;
            }
            Enqueue(Mk(Proto.GetChannel(i), PrioBg, Codes(18),
                delegate(byte[] f)
                {
                    if (g != gen) return true;
                    Channel ch;
                    if (f[0] == 18 && Proto.TryChannel(f, out ch))
                    {
                        if (!string.IsNullOrEmpty(ch.Name)) { ch.Index = i; found.Add(ch); }
                        HsChannel(g, i + 1, max, found, false, gaps);
                    }
                    else if (IsErr(f) && f.Length > 1 && f[1] == 2) HsChannel(g, i + 1, max, found, false, gaps);       // not found: an empty slot
                    else if (!retried) HsChannel(g, i, max, found, true, gaps);
                    else HsChannel(g, i + 1, max, found, false, gaps + 1);
                    return true;
                },
                delegate(string t)
                {
                    if (g != gen) return;
                    if (!retried) HsChannel(g, i, max, found, true, gaps);
                    else HsChannel(g, i + 1, max, found, false, gaps + 1);
                }));
        }

        void HsSync(int g)
        {
            SetStatus("Fetching messages...");
            syncStage = true;
            EnqueueSync(delegate { if (g == gen) HsStatus(g); });
        }

        void HsStatus(int g)
        {
            SetStatus("Reading device status...");
            RefreshStatsCore(PrioBg, delegate(bool ok, string t) { if (g == gen) HsBuzzer(g); });
        }

        void HsBuzzer(int g)
        {
            Enqueue(Mk(Proto.CliGetBuzzer(), PrioBg, Codes(29),
                delegate(byte[] f)
                {
                    if (g != gen) return true;
                    buzzer = ParseBuzzer(f);
                    HsReady(g);
                    return true;
                },
                delegate(string t) { if (g == gen) HsReady(g); }));
        }

        static string ParseBuzzer(byte[] f)
        {
            string t;
            if (f == null || f.Length == 0 || f[0] != 29 || !Proto.TryCliReply(f, out t)) return "";
            t = t.Trim().TrimStart('>').Trim().ToLowerInvariant();
            if (t == "on" || t == "off") return t;
            return "";
        }

        void HsReady(int g)
        {
            if (g != gen) return;
            string n = self != null && !string.IsNullOrEmpty(self.Name) ? self.Name : linkName;
            nextAuto = Now().AddSeconds(AutoRefreshSecs);
            if (historyNote == null && !demo && settings.SaveHistory && store.Dir != null && !store.Writable)
                historyNote = "History cannot be saved here: messages you receive will be lost when you close the program.";
            SetState(SessionState.Ready, "Connected to " + (n.Length > 0 ? n : "the device") + "." + (hsNote == null ? "" : " " + hsNote));
        }

        // ------------------------------------------------------------------ statistics, battery

        void RefreshStatsCore(int prio, Action<bool, string> done)
        {
            Enqueue(Mk(Proto.GetBattery(), prio, Codes(12),
                delegate(byte[] f)
                {
                    BatteryInfo b;
                    if (f[0] == 12 && Proto.TryBattery(f, out b)) battery = b;
                    StatsStep(prio, 0, done);
                    return true;
                },
                delegate(string t) { Done(done, false, t); }));
        }

        void StatsStep(int prio, int type, Action<bool, string> done)
        {
            if (type > 2) { Done(done, true, "Status updated."); return; }
            Enqueue(Mk(Proto.GetStats(type), prio, Codes(24),
                delegate(byte[] f)
                {
                    if (f[0] == 24) Proto.TryStats(f, stats);
                    StatsStep(prio, type + 1, done);
                    return true;
                },
                delegate(string t) { Done(done, false, t); }));
        }

        public void RefreshStats(Action<bool, string> done)
        {
            if (!NeedReady(done)) return;
            RefreshStatsCore(PrioMsg, done);
        }

        bool NeedReady(Action<bool, string> done)
        {
            if (state == SessionState.Ready && link != null) return true;
            Done(done, false, "Not connected. Connect to your device first.");
            return false;
        }

        // ------------------------------------------------------------------ contacts

        void EnqueueContacts(int prio, Action<bool, string> done)
        {
            List<Contact> acc = new List<Contact>();
            Enqueue(Mk(Proto.GetContacts(), prio, Codes(2, 3, 4),
                delegate(byte[] f)
                {
                    if (IsErr(f)) { Done(done, false, ErrText(f)); return true; }
                    if (f[0] == 2) { acc.Clear(); return false; }
                    if (f[0] == 3)
                    {
                        Contact c;
                        if (Proto.TryContact(f, out c)) { c.OnDevice = true; acc.Add(c); }
                        return false;
                    }
                    ApplyContacts(acc);
                    Done(done, true, Util.Plural(acc.Count, "contact", "contacts") + " on the device.");
                    return true;
                },
                delegate(string t) { Done(done, false, t); }));
        }

        public void RefreshContacts(Action<bool, string> done)
        {
            if (!NeedReady(done)) return;
            EnqueueContacts(PrioMsg, done);
        }

        void ApplyContacts(List<Contact> incoming)
        {
            var byKey = new Dictionary<string, Contact>();
            foreach (Contact c in incoming)
            {
                if (c.PublicKey == null || c.PublicKey.Length != 32) continue;
                c.OnDevice = true;
                byKey[KeyOf(c)] = c;
            }
            foreach (Contact old in contacts)
                if (!old.OnDevice && !byKey.ContainsKey(KeyOf(old))) byKey[KeyOf(old)] = old;      // heard, not stored
            var list = new List<Contact>(byKey.Values);
            list.Sort(CompareContacts);
            contacts = list;
            contactsRO = new ReadOnlyCollection<Contact>(list);
            LinkContactConversations();
            Fire();
        }

        Contact FindContact(byte[] prefix, int n)
        {
            if (prefix == null || prefix.Length < n) return null;
            foreach (Contact c in contacts)
            {
                if (c.PublicKey == null || c.PublicKey.Length < n) continue;
                bool same = true;
                for (int i = 0; i < n && same; i++) same = c.PublicKey[i] == prefix[i];
                if (same) return c;
            }
            return null;
        }

        void LinkContactConversations()
        {
            foreach (Conversation conv in convList)
            {
                if (conv.IsChannel || conv.KeyPrefix == null) continue;
                Contact c = FindContact(conv.KeyPrefix, 6);
                conv.Available = c != null && c.OnDevice;
                if (c != null && !string.IsNullOrEmpty(c.Name)) conv.Title = c.Name;
            }
            convDirty = true;
        }

        void UpsertContact(Contact c)
        {
            string k = KeyOf(c);
            for (int i = 0; i < contacts.Count; i++)
                if (KeyOf(contacts[i]) == k) { contacts.RemoveAt(i); break; }
            contacts.Add(c);
            if (!c.OnDevice)
            {
                // keep the list of heard-only nodes small
                while (contacts.Count(x => !x.OnDevice) > MaxHeardOnly)
                {
                    Contact oldest = null;
                    foreach (Contact x in contacts) if (!x.OnDevice && (oldest == null || x.LastAdvert < oldest.LastAdvert)) oldest = x;
                    contacts.Remove(oldest);
                }
            }
            contacts.Sort(CompareContacts);
            LinkContactConversations();
        }

        void RefreshContactByKey(byte[] key)
        {
            string tag = "key:" + Util.Hex(key, 0, 32);
            foreach (Cmd q in queue) if (q.Tag == tag) return;
            Cmd c = Mk(Proto.GetContactByKey(key), PrioBg, Codes(3),
                delegate(byte[] f)
                {
                    Contact ct;
                    if (f[0] == 3 && Proto.TryContact(f, out ct)) { ct.OnDevice = true; UpsertContact(ct); }
                    return true;
                }, null);
            c.Tag = tag;
            Enqueue(c);
        }

        // ------------------------------------------------------------------ pushes

        void HandlePush(byte[] f)
        {
            switch (f[0])
            {
                case 0x83:
                    ScheduleSync();
                    break;
                case 0x82:
                    HandleConfirmed(f);
                    break;
                case 0x85:
                case 0x86:
                    HandleLoginPush(f);
                    break;
                case 0x88:
                    {
                        KeepChannelFrame(f);
                        HeardPath h;
                        if (!RouteKit.TryHeard(f, Now(), out h)) break;
                        heard.Add(h);
                        heardTotal++;
                        if (heard.Count > MaxHeard) heard.RemoveRange(0, heard.Count - MaxHeard);
                        break;
                    }
                case 0x89:
                    HandleTrace(f);
                    break;
                case 0x80:
                case 0x81:
                    {
                        byte[] key;
                        if (Proto.TryKeyPush(f, out key) && state != SessionState.Connecting) RefreshContactByKey(key);
                        break;
                    }
                case 0x8F:
                    {
                        byte[] key;
                        if (Proto.TryKeyPush(f, out key)) RemoveContactLocal(key);
                        break;
                    }
                case 0x8A:
                    {
                        Contact c;
                        if (!Proto.TryContact(f, out c)) break;
                        Contact have = FindContact(c.PublicKey, 32);
                        if (have != null && have.OnDevice) break;
                        c.OnDevice = false;
                        UpsertContact(c);
                        break;
                    }
            }
        }

        void RemoveContactLocal(byte[] key)
        {
            string k = Util.Hex(key, 0, 32);
            for (int i = 0; i < contacts.Count; i++)
                if (KeyOf(contacts[i]) == k) { contacts.RemoveAt(i); break; }
            LinkContactConversations();
        }

        // ------------------------------------------------------------------ channels

        void ApplyChannels(List<Channel> found)
        {
            found.Sort(delegate(Channel a, Channel b) { return a.Index.CompareTo(b.Index); });
            channels = found;
            channelsRO = new ReadOnlyCollection<Channel>(found);
            foreach (Channel ch in found)
            {
                Conversation c = GetConv(ch.ConversationId, ch.Name, true, ch.Index, null);
                c.Title = ch.Name; c.Available = true;
            }
            foreach (Conversation c in convList)
            {
                if (!c.IsChannel) continue;
                bool there = false;
                foreach (Channel ch in found) if (ch.ConversationId == c.Id) there = true;
                c.Available = there;
            }
            convDirty = true;
            Fire();
        }

        Channel FindChannel(int index)
        {
            foreach (Channel ch in channels) if (ch.Index == index) return ch;
            return null;
        }

        // ------------------------------------------------------------------ conversations

        Conversation GetConv(string id, string title, bool isChannel, int channelIndex, byte[] prefix)
        {
            Conversation c;
            if (convById.TryGetValue(id, out c)) return c;
            c = new Conversation();
            c.Id = id; c.Title = title ?? ""; c.IsChannel = isChannel; c.ChannelIndex = channelIndex;
            c.KeyPrefix = prefix; c.LastActivity = DateTime.MinValue;
            convById[id] = c;
            convList.Add(c);
            seen[id] = new HashSet<string>();
            convDirty = true;
            return c;
        }

        public Conversation Find(string id)
        {
            Conversation c;
            return id != null && convById.TryGetValue(id, out c) ? c : null;
        }

        public Conversation ForContact(Contact c)
        {
            if (c == null || c.PublicKey == null || c.PublicKey.Length < 6) return null;
            byte[] prefix = new byte[6];
            Array.Copy(c.PublicKey, prefix, 6);
            Conversation conv = GetConv(c.ConversationId, string.IsNullOrEmpty(c.Name) ? c.KeyHex : c.Name, false, -1, prefix);
            conv.Available = c.OnDevice;
            return conv;
        }

        public int MaxTextBytes(Conversation c)
        {
            if (c == null || !c.IsChannel) return Proto.MaxText;
            string n = self == null ? "" : self.Name ?? "";
            return Math.Max(0, Proto.MaxText - Encoding.UTF8.GetByteCount(n) - 2);
        }

        public void MarkRead(Conversation c)
        {
            if (c == null || c.Unread == 0) return;
            c.Unread = 0;
            Fire();
        }

        public bool ClearHistory(Conversation c)
        {
            if (c == null) return true;
            foreach (Out o in tracks.ToArray())
                if (o.Conv == c) { o.Final = true; tracks.Remove(o); }
            c.Messages.Clear();
            c.Unread = 0;
            HashSet<string> s;
            if (seen.TryGetValue(c.Id, out s)) s.Clear();
            bool ok = true;
            if (loadedKey != null && !demo) ok = store.DeleteHistory(loadedKey, c.Id);
            Fire();
            return ok;
        }

        static string MsgKey(Conversation c, ChatMessage m)
        {
            return (m.Outgoing ? "o|" : "i|") + m.Timestamp.ToString(CultureInfo.InvariantCulture) + "|" + m.Sender + "|" + m.Text;
        }

        void AddMessage(Conversation c, ChatMessage m)
        {
            c.Messages.Add(m);
            if (c.Messages.Count > MaxMessages) c.Messages.RemoveRange(0, c.Messages.Count - MaxMessages);
            if (m.Local > c.LastActivity) c.LastActivity = m.Local;
            convDirty = true;
        }

        // ------------------------------------------------------------------ history

        bool HistoryOn() { return loadedKey != null && !demo && settings.SaveHistory && store.Writable; }

        void ReportStoreError()
        {
            string e = store.TakeError();
            if (e == null || historyNote != null) return;
            historyNote = e;
            Fire();
        }

        void Persist(Conversation c, ChatMessage m)
        {
            if (!HistoryOn()) return;
            store.AppendMessage(loadedKey, c.Id, c.Title, m);
            ReportStoreError();
        }

        void PersistState(Conversation c, ChatMessage m)
        {
            if (!HistoryOn()) return;
            store.AppendState(loadedKey, c.Id, c.Title, m);
            ReportStoreError();
        }

        void OnSelfKnown()
        {
            string hex = self != null && self.PublicKey != null && self.PublicKey.Length >= 6 ? Util.Hex(self.PublicKey, 0, 6) : null;
            if (hex == null || hex == loadedKey) return;
            if (loadedKey != null)
            {
                // another radio: its conversations, contacts and channels do not belong here
                convById.Clear(); convList.Clear(); seen.Clear(); tracks.Clear();
                contacts = new List<Contact>(); contactsRO = new ReadOnlyCollection<Contact>(contacts);
                channels = new List<Channel>(); channelsRO = new ReadOnlyCollection<Channel>(channels);
                convDirty = true;
            }
            loadedKey = hex;
            if (!demo && store.Dir != null) MergeHistory(store.LoadHistory(hex));
            Fire();
        }

        static byte[] HexBytes(string h)
        {
            if (h == null || h.Length % 2 != 0) return null;
            var b = new byte[h.Length / 2];
            for (int i = 0; i < b.Length; i++)
            {
                int hi = Uri.IsHexDigit(h[2 * i]) ? Convert.ToInt32(h[2 * i].ToString(), 16) : -1;
                int lo = Uri.IsHexDigit(h[2 * i + 1]) ? Convert.ToInt32(h[2 * i + 1].ToString(), 16) : -1;
                if (hi < 0 || lo < 0) return null;
                b[i] = (byte)(hi * 16 + lo);
            }
            return b;
        }

        Conversation ConvFromId(string id, string title)
        {
            if (string.IsNullOrEmpty(id) || id.Length < 3) return null;
            if (id.StartsWith("c:", StringComparison.Ordinal))
            {
                byte[] p = HexBytes(id.Substring(2));
                if (p == null || p.Length != 6) return null;
                Conversation c = GetConv(id, string.IsNullOrEmpty(title) ? id.Substring(2) : title, false, -1, p);
                return c;
            }
            if (id.StartsWith("g:", StringComparison.Ordinal))
            {
                int k = id.IndexOf(':', 2);
                int idx;
                if (k < 0 || !int.TryParse(id.Substring(2, k - 2), NumberStyles.None, CultureInfo.InvariantCulture, out idx) || idx > 255) return null;
                string name = id.Substring(k + 1);
                return GetConv(id, name.Length > 0 ? name : (string.IsNullOrEmpty(title) ? "Channel " + idx : title), true, idx, null);
            }
            return null;
        }

        void MergeHistory(List<HistoryConversation> loaded)
        {
            foreach (HistoryConversation hc in loaded)
            {
                bool isNew = !convById.ContainsKey(hc.Id);
                Conversation conv = ConvFromId(hc.Id, hc.Title);
                if (conv == null) continue;
                if (isNew) conv.Available = false;
                HashSet<string> s = seen[conv.Id];
                var add = new List<ChatMessage>();
                foreach (ChatMessage m in hc.Messages)
                {
                    if (!s.Add(MsgKey(conv, m))) continue;
                    if (m.Outgoing)
                    {
                        if (m.State == MsgState.Queued || m.State == MsgState.Sending) { m.State = MsgState.Failed; m.Error = "This message was not sent."; }
                        else if (m.State == MsgState.Sent && !conv.IsChannel) m.State = MsgState.NoAck;
                    }
                    else m.State = MsgState.Received;
                    m.Id = ++nextMsgId;
                    add.Add(m);
                }
                if (add.Count == 0) continue;
                var all = conv.Messages.Concat(add).OrderBy(x => x.Local.Ticks).ToList();      // stable
                conv.Messages.Clear();
                conv.Messages.AddRange(all);
                if (conv.Messages.Count > MaxMessages) conv.Messages.RemoveRange(0, conv.Messages.Count - MaxMessages);
                DateTime last = conv.Messages[conv.Messages.Count - 1].Local;
                if (last > conv.LastActivity) conv.LastActivity = last;
            }
            convDirty = true;
        }

        // ------------------------------------------------------------------ incoming messages

        void ScheduleSync()
        {
            if (!syncStage || link == null) return;
            if (syncActive) { syncAgain = true; return; }
            EnqueueSync(null);
        }

        void EnqueueSync(Action finished)
        {
            int g = gen;
            syncActive = true;
            Cmd sc = Mk(Proto.SyncNext(), PrioMsg, Codes(7, 8, 16, 17, 10),
                delegate(byte[] f)
                {
                    if (g != gen) return true;
                    if (f[0] == 10 || IsErr(f))
                    {
                        if (f[0] == 10 && syncAgain) { syncAgain = false; EnqueueSync(finished); return true; }
                        syncActive = false; syncAgain = false;
                        if (finished != null) finished();
                        return true;
                    }
                    IncomingMessage m;
                    if (IsMessageCode(f[0]) && Proto.TryMessage(f, out m)) AddIncoming(m);        // saved before the next one is asked for; an unknown code is one consumed entry
                    EnqueueSync(finished);
                    return true;
                },
                delegate(string t)
                {
                    if (g != gen) return;
                    syncActive = false; syncAgain = false;
                    syncRetry = true;                   // ask again later so no message stays on the radio
                    if (finished != null) finished();
                });
            sc.AcceptUnknown = true;
            Enqueue(sc);
        }

        void AddIncoming(IncomingMessage m)
        {
            Conversation conv;
            string sender = m.Sender ?? "";
            string text = m.Text ?? "";
            if (m.IsChannel)
            {
                Channel ch = FindChannel(m.ChannelIndex);
                string id = ch != null ? ch.ConversationId : "g:" + m.ChannelIndex + ":";
                bool existed = convById.ContainsKey(id);
                conv = GetConv(id, ch != null ? ch.Name : "Channel " + m.ChannelIndex, true, m.ChannelIndex, null);
                if (!existed) conv.Available = ch != null;
            }
            else
            {
                byte[] p = m.Prefix != null && m.Prefix.Length >= 6 ? m.Prefix : new byte[6];
                Contact c = FindContact(p, 6);
                byte[] prefix = new byte[6];
                Array.Copy(p, prefix, 6);
                string hex = Util.Hex(prefix, 0, 6);
                bool existed = convById.ContainsKey("c:" + hex);
                conv = GetConv("c:" + hex, c != null && !string.IsNullOrEmpty(c.Name) ? c.Name : hex, false, -1, prefix);
                if (!existed) conv.Available = c != null && c.OnDevice;
                sender = conv.Title;
                if (m.TxtType == 2)
                {
                    byte[] sp = m.SignerPrefix;
                    Contact signer = FindContact(sp, 4);
                    sender = signer != null && !string.IsNullOrEmpty(signer.Name) ? signer.Name : Util.Hex(sp, 0, 4);
                }
                else if (m.TxtType == 1 || m.TxtType == 3) text = "[cli] " + text;
            }
            var cm = new ChatMessage();
            cm.Id = ++nextMsgId;
            cm.Outgoing = false; cm.Sender = sender; cm.Text = text; cm.Timestamp = m.Timestamp;
            cm.Local = UniqueLocal(conv, LocalNow());
            cm.State = MsgState.Received; cm.Snr = m.Snr; cm.Hops = m.Hops;
            if (m.IsChannel) cm.Scope = ProveScope(conv.Title, m);
            if (!seen[conv.Id].Add(MsgKey(conv, cm))) return;
            AddMessage(conv, cm);
            conv.Unread++;
            Persist(conv, cm);
            Action<Conversation, ChatMessage> h = MessageReceived;
            if (h != null) h(conv, cm);
            Fire();
        }

        static DateTime UniqueLocal(Conversation c, DateTime t)
        {
            if (c.Messages.Count > 0)
            {
                DateTime last = c.Messages[c.Messages.Count - 1].Local;
                if (t <= last) t = last < DateTime.MaxValue.AddTicks(-1) ? last.AddTicks(1) : last;
            }
            return t;
        }

        // ------------------------------------------------------------------ sending

        string CannotSend(Conversation c, string text)
        {
            if (state != SessionState.Ready || link == null) return "Not connected. Connect to your device and try again.";
            if (c.IsChannel)
            {
                if (!c.Available || FindChannel(c.ChannelIndex) == null) return "That channel is not on your device.";
            }
            else
            {
                Contact ct = FindContact(c.KeyPrefix, 6);
                if (ct == null || !ct.OnDevice) return "That contact is not saved on your device.";
            }
            if (Encoding.UTF8.GetByteCount(text) > MaxTextBytes(c)) return "That message is too long.";
            return null;
        }

        public void SendText(Conversation c, string text)
        {
            if (c == null || string.IsNullOrWhiteSpace(text)) return;
            var m = new ChatMessage();
            m.Id = ++nextMsgId;
            m.Outgoing = true; m.Text = text;
            m.Sender = self == null || self.Name == null ? "" : self.Name;
            m.Timestamp = Util.ToUnix(Now());
            m.Local = UniqueLocal(c, LocalNow());
            m.State = MsgState.Queued;
            AddMessage(c, m);
            seen[c.Id].Add(MsgKey(c, m));
            Persist(c, m);
            var o = new Out();
            o.Conv = c; o.Msg = m;
            string why = CannotSend(c, text);
            if (why != null) { FailOut(o, why); return; }
            tracks.Add(o);
            StartAttempt(o);
        }

        public void Retry(Conversation c, ChatMessage m)
        {
            if (c == null || m == null || !m.Outgoing) return;
            bool again = m.State == MsgState.Failed || m.State == MsgState.NoAck || (c.IsChannel && m.State == MsgState.Sent);
            if (!again) return;
            var o = new Out();
            o.Conv = c; o.Msg = m;
            foreach (Out old in tracks.ToArray())
                if (old.Msg == m) { old.Final = true; tracks.Remove(old); o.Acks.AddRange(old.Acks); }     // an earlier receipt still proves delivery
            uint ts = Util.ToUnix(Now());
            m.Timestamp = ts > m.Timestamp ? ts : m.Timestamp + 1;
            m.Attempt = 0; m.TripMs = 0; m.Error = "";
            string why = CannotSend(c, m.Text);
            if (why != null) { FailAttempt(o, why); return; }
            tracks.Add(o);
            StartAttempt(o);
        }

        void StartAttempt(Out o)
        {
            ChatMessage m = o.Msg; Conversation c = o.Conv;
            m.State = MsgState.Sending; m.Attempt = o.Attempt; m.Error = "";
            o.WaitAck = false;
            PersistState(c, m);
            Updated(c, m);
            byte[] frame;
            try
            {
                frame = c.IsChannel ? Proto.SendChannelText(c.ChannelIndex, m.Timestamp, m.Text)
                                    : Proto.SendText(c.KeyPrefix, (byte)o.Attempt, m.Timestamp, m.Text);
            }
            catch (ArgumentException) { FailOut(o, "That message could not be sent."); return; }
            Cmd cmd = Mk(frame, PrioUser, Codes(0, 6),
                delegate(byte[] f) { HandleSent(o, f); return true; },
                delegate(string t) { if (!o.Final) FailAttempt(o, t); });
            cmd.Cancelled = delegate { return o.Final; };
            EnqueueScoped(o, cmd);
        }

        void HandleSent(Out o, byte[] f)
        {
            if (o.Final) return;
            ChatMessage m = o.Msg;
            if (IsErr(f)) { FailAttempt(o, ErrText(f)); return; }
            bool flood; uint ack, tmo;
            if (f[0] == 6 && !o.Conv.IsChannel && Proto.TrySent(f, out flood, out ack, out tmo) && ack != 0)
            {
                o.Acks.Add(ack);
                o.WaitAck = true;
                o.ResendAt = Now().AddMilliseconds(Math.Max(2000, Math.Min(60000, (double)tmo)));
            }
            else
            {
                o.Final = true;                     // channels never get a receipt; ack 0 means none is expected
                tracks.Remove(o);
            }
            m.State = MsgState.Sent;
            PersistState(o.Conv, m);
            Updated(o.Conv, m);
        }

        void FailOut(Out o, string text)
        {
            o.Final = true;
            tracks.Remove(o);
            o.Msg.State = MsgState.Failed;
            o.Msg.Error = text;
            PersistState(o.Conv, o.Msg);
            Updated(o.Conv, o.Msg);
        }

        /// <summary>An attempt failed. When an earlier attempt was accepted, its receipt may still come, so keep listening.</summary>
        void FailAttempt(Out o, string text)
        {
            if (o.Final) return;
            if (o.Acks.Count == 0) { FailOut(o, text); return; }
            if (!tracks.Contains(o)) tracks.Add(o);
            MarkNoAck(o, text);
        }

        void MarkNoAck(Out o, string text)
        {
            o.WaitAck = false;
            o.Late = true;
            o.ExpireAt = Now().AddMinutes(5);
            o.Msg.State = MsgState.NoAck;
            o.Msg.Error = text;
            PersistState(o.Conv, o.Msg);
            Updated(o.Conv, o.Msg);
        }

        void CheckResends(DateTime now)
        {
            if (tracks.Count == 0) return;
            foreach (Out o in tracks.ToArray())
            {
                if (o.Final) { tracks.Remove(o); continue; }
                if (o.WaitAck && o.Msg.State == MsgState.Sent && now >= o.ResendAt)
                {
                    if (state == SessionState.Ready && o.Attempt + 1 < MaxTries) { o.Attempt++; StartAttempt(o); }
                    else MarkNoAck(o, "No delivery receipt arrived. The message may still have reached them.");
                }
                else if (o.Late && now >= o.ExpireAt) { o.Final = true; tracks.Remove(o); }
            }
        }

        void HandleConfirmed(byte[] f)
        {
            uint ack, trip;
            if (!Proto.TryConfirmed(f, out ack, out trip) || ack == 0) return;
            foreach (Out o in tracks)
            {
                if (o.Final || !o.Acks.Contains(ack)) continue;
                o.Final = true;
                tracks.Remove(o);
                o.Msg.State = MsgState.Delivered;
                o.Msg.TripMs = (int)Math.Min(trip, (uint)int.MaxValue);
                o.Msg.Error = "";
                PersistState(o.Conv, o.Msg);
                Updated(o.Conv, o.Msg);
                return;
            }
        }

        // ------------------------------------------------------------------ device writes

        public void SendAdvert(bool flood, Action<bool, string> done)
        {
            if (!NeedReady(done)) return;
            Enqueue(Mk(Proto.SendAdvert(flood), PrioUser, Codes(0),
                delegate(byte[] f)
                {
                    if (f[0] == 0) Done(done, true, flood ? "Advert sent through the whole mesh." : "Advert sent to nearby radios.");
                    else Done(done, false, ErrText(f));
                    return true;
                },
                delegate(string t) { Done(done, false, t); }));
        }

        public void SetRadio(uint freqKHz, uint bwHz, int sf, int cr, Action<bool, string> done)
        {
            if (!NeedReady(done)) return;
            if (freqKHz < 150000 || freqKHz > 2500000) { Done(done, false, "The frequency must be between 150 and 2500 MHz."); return; }
            if (bwHz < 7000 || bwHz > 500000) { Done(done, false, "The bandwidth must be between 7 and 500 kHz."); return; }
            if (sf < 5 || sf > 12) { Done(done, false, "The spreading factor must be between 5 and 12."); return; }
            if (cr < 5 || cr > 8) { Done(done, false, "The coding rate must be between 5 and 8."); return; }
            bool repeat = device != null && device.RepeatKnown && device.Repeat;       // keep it as it is; off when unknown
            Enqueue(Mk(Proto.SetRadio(freqKHz, bwHz, sf, cr, repeat), PrioUser, Codes(0),
                delegate(byte[] f)
                {
                    if (f[0] != 0) { Done(done, false, ErrText(f)); return true; }
                    if (self != null) { self.FreqKHz = freqKHz; self.BwHz = bwHz; self.Sf = sf; self.Cr = cr; }
                    Fire();
                    Done(done, true, "Radio settings saved.");
                    return true;
                },
                delegate(string t) { Done(done, false, t); }));
        }

        public void SetTxPower(int dbm, Action<bool, string> done)
        {
            if (!NeedReady(done)) return;
            int max = self != null && self.MaxTxPower > 0 ? Math.Min(self.MaxTxPower, 40) : 40;
            if (dbm < -9 || dbm > max) { Done(done, false, "The power must be between -9 and " + max + " dBm."); return; }
            Enqueue(Mk(Proto.SetTxPower(dbm), PrioUser, Codes(0),
                delegate(byte[] f)
                {
                    if (f[0] != 0) { Done(done, false, ErrText(f)); return true; }
                    if (self != null) self.TxPower = dbm;
                    Fire();
                    Done(done, true, "Transmit power saved.");
                    return true;
                },
                delegate(string t) { Done(done, false, t); }));
        }

        public void SetName(string name, Action<bool, string> done)
        {
            if (!NeedReady(done)) return;
            var clean = new StringBuilder();
            foreach (char ch in name ?? "") if (ch >= 32 && ch != 127) clean.Append(ch);
            string n = clean.ToString().Trim();
            if (n.Length == 0) { Done(done, false, "The name cannot be empty."); return; }
            if (Encoding.UTF8.GetByteCount(n) > Proto.MaxName) { Done(done, false, "That name is too long. Use at most 31 letters."); return; }
            Enqueue(Mk(Proto.SetName(n), PrioUser, Codes(0),
                delegate(byte[] f)
                {
                    if (f[0] != 0) { Done(done, false, ErrText(f)); return true; }
                    if (self != null) self.Name = n;
                    if (state == SessionState.Ready) status = "Connected to " + n + ".";
                    Fire();
                    Done(done, true, "Name changed.");
                    return true;
                },
                delegate(string t) { Done(done, false, t); }));
        }

        public void SyncClock(Action<bool, string> done)
        {
            if (!NeedReady(done)) return;
            Enqueue(Mk(Proto.GetDeviceTime(), PrioUser, Codes(9),
                delegate(byte[] f)
                {
                    uint dev;
                    if (f[0] != 9 || !Proto.TryTime(f, out dev)) { Done(done, false, IsErr(f) ? ErrText(f) : "The device gave an unexpected answer."); return true; }
                    SetDevClock(dev);
                    uint pc = Util.ToUnix(Now());
                    if (dev > pc && dev - pc > 2) { Done(done, false, "The device clock is ahead of this PC, so it was left alone."); return true; }
                    if (pc <= dev || pc - dev <= 2) { Done(done, true, "The device clock is already right."); return true; }
                    Enqueue(Mk(Proto.SetDeviceTime(pc), PrioUser, Codes(0),
                        delegate(byte[] g)
                        {
                            if (g[0] != 0) { Done(done, false, ErrText(g)); return true; }
                            SetDevClock(pc);
                            clockNote = null;
                            Fire();
                            Done(done, true, "The device clock was set to this PC's time.");
                            return true;
                        },
                        delegate(string t) { Done(done, false, t); }));
                    return true;
                },
                delegate(string t) { Done(done, false, t); }));
        }

        public void SetBuzzer(bool on, Action<bool, string> done)
        {
            if (!NeedReady(done)) return;
            Enqueue(Mk(Proto.CliSetBuzzer(on), PrioUser, Codes(29),
                delegate(byte[] f)
                {
                    string t;
                    if (IsErr(f) || !Proto.TryCliReply(f, out t)) { Done(done, false, "This device cannot change its buzzer."); return true; }
                    t = t.Trim().ToLowerInvariant();
                    if (t.IndexOf("unknown", StringComparison.Ordinal) >= 0 || t.IndexOf("err", StringComparison.Ordinal) >= 0)
                    {
                        buzzer = "";
                        Fire();
                        Done(done, false, "This device cannot change its buzzer.");
                        return true;
                    }
                    buzzer = on ? "on" : "off";
                    Fire();
                    Done(done, true, on ? "Buzzer is on." : "Buzzer is off.");
                    return true;
                },
                delegate(string t) { Done(done, false, t); }));
        }

        public void ResetPath(Contact c, Action<bool, string> done)
        {
            if (!NeedReady(done)) return;
            if (c == null || c.PublicKey == null || c.PublicKey.Length != 32 || !c.OnDevice) { Done(done, false, "That contact is not saved on your device."); return; }
            Enqueue(Mk(Proto.ResetPath(c.PublicKey), PrioUser, Codes(0),
                delegate(byte[] f)
                {
                    if (f[0] != 0) { Done(done, false, ErrText(f)); return true; }
                    c.PathLen = 0xFF; c.Path = new byte[0];
                    Fire();
                    RefreshContactByKey(c.PublicKey);
                    Done(done, true, "Route forgotten. The next message will look for a new one.");
                    return true;
                },
                delegate(string t) { Done(done, false, t); }));
        }

        public void RemoveContact(Contact c, Action<bool, string> done)
        {
            if (!NeedReady(done)) return;
            if (c == null || c.PublicKey == null || c.PublicKey.Length != 32 || !c.OnDevice) { Done(done, false, "That contact is not saved on your device."); return; }
            Enqueue(Mk(Proto.RemoveContact(c.PublicKey), PrioUser, Codes(0),
                delegate(byte[] f)
                {
                    if (f[0] != 0) { Done(done, false, ErrText(f)); return true; }
                    RemoveContactLocal(c.PublicKey);
                    Fire();
                    Done(done, true, "Contact removed from the device.");
                    return true;
                },
                delegate(string t) { Done(done, false, t); }));
        }

        public void Reboot(Action<bool, string> done)
        {
            if (!NeedReady(done)) return;
            Cmd c = Mk(Proto.Reboot(), PrioUser, Codes(0),
                delegate(byte[] f)
                {
                    expectRestart = true;
                    Done(done, true, "The radio is restarting. Connect again in a few seconds.");
                    return true;
                },
                delegate(string t) { Done(done, false, t); });
            c.NoReply = true;                       // the radio restarts without answering
            Enqueue(c);
        }

        // ------------------------------------------------------------------ rooms and contacts

        const int LoginMinMs = 8000, LoginMaxMs = 60000, LoginMarginMs = 3000;

        /// <summary>The login in progress. Holds no password.</summary>
        sealed class LoginCtx
        {
            public byte[] Prefix;                   // first 6 bytes of the room key
            public string KeyHex;
            public Action<bool, string> Done;
            public bool Waiting, Finished;
            public DateTime Deadline;
        }

        LoginCtx lctx;
        readonly HashSet<string> roomsOpen = new HashSet<string>();

        public bool RoomOpen(Contact c)
        {
            return c != null && c.PublicKey != null && c.PublicKey.Length == 32 && roomsOpen.Contains(KeyOf(c));
        }

        void EndLogin(LoginCtx x, bool ok, string text)
        {
            if (x == null || x.Finished) return;
            x.Finished = true;
            if (ok) roomsOpen.Add(x.KeyHex); else roomsOpen.Remove(x.KeyHex);
            Fire();
            Done(x.Done, ok, text);
        }

        void CheckLogin(DateTime now)
        {
            LoginCtx x = lctx;
            if (x == null || x.Finished || !x.Waiting || now < x.Deadline) return;
            EndLogin(x, false, "No answer came back. Check the password and that the room is in range, then try again.");
        }

        void HandleLoginPush(byte[] f)
        {
            LoginCtx x = lctx;
            bool ok, admin; byte[] p;
            if (x == null || x.Finished || !Proto.TryLoginPush(f, out ok, out admin, out p)) return;
            for (int i = 0; i < 6; i++) if (p[i] != x.Prefix[i]) return;       // somebody else's answer
            EndLogin(x, ok, ok ? "Logged in." : "The room did not accept that password.");
        }

        static bool KeyOk(Contact c) { return c != null && c.PublicKey != null && c.PublicKey.Length == 32 && c.OnDevice; }

        public void RoomLogin(Contact c, string password, Action<bool, string> done)
        {
            if (!NeedReady(done)) return;
            if (!KeyOk(c)) { Done(done, false, "That contact is not saved on your device."); return; }
            if (lctx != null && !lctx.Finished) { Done(done, false, "Another login is still waiting for an answer. Try again in a moment."); return; }
            string pw = password ?? "";
            if (Encoding.UTF8.GetByteCount(pw) > Proto.MaxPassword) { Done(done, false, "The password can have at most 15 letters."); return; }
            foreach (char ch in pw) if (ch < 32 || ch == 127) { Done(done, false, "The password cannot contain control characters."); return; }
            byte[] frame;
            try { frame = Proto.Login(c.PublicKey, pw); }
            catch (ArgumentException) { Done(done, false, "That login could not be sent."); return; }
            pw = null;
            var x = new LoginCtx();
            x.Prefix = new byte[6]; Array.Copy(c.PublicKey, x.Prefix, 6);
            x.KeyHex = KeyOf(c); x.Done = done;
            lctx = x;
            Enqueue(Mk(frame, PrioUser, Codes(6),
                delegate(byte[] f)
                {
                    if (x.Finished) return true;
                    bool fl; uint tag, tmo;
                    if (IsErr(f)) { EndLogin(x, false, ErrText(f)); return true; }
                    if (f[0] != 6 || !Proto.TrySent(f, out fl, out tag, out tmo)) { EndLogin(x, false, "The radio answered with something unexpected."); return true; }
                    x.Waiting = true;
                    x.Deadline = Now().AddMilliseconds(Math.Max(LoginMinMs, Math.Min(LoginMaxMs, (double)tmo + LoginMarginMs)));
                    Fire();
                    return true;
                },
                delegate(string t) { EndLogin(x, false, string.IsNullOrEmpty(t) ? "The login could not be sent." : t); }));
        }

        public void RoomLogout(Contact c, Action<bool, string> done)
        {
            if (!NeedReady(done)) return;
            if (!KeyOk(c)) { Done(done, false, "That contact is not saved on your device."); return; }
            string k = KeyOf(c);
            Enqueue(Mk(Proto.Logout(c.PublicKey), PrioUser, Codes(0),
                delegate(byte[] f)
                {
                    if (f[0] != 0) { Done(done, false, ErrText(f)); return true; }
                    roomsOpen.Remove(k);
                    Fire();
                    Done(done, true, "Logged out.");
                    return true;
                },
                delegate(string t) { Done(done, false, t); }));
        }

        public void AddContact(byte[] key32, string name, ContactType type, Action<bool, string> done)
        {
            if (!NeedReady(done)) return;
            if (key32 == null || key32.Length != 32) { Done(done, false, "That contact key is not valid."); return; }
            if (type == ContactType.None || (int)type > 4) { Done(done, false, "That kind of contact cannot be added."); return; }
            if (self != null && self.PublicKey != null && self.PublicKey.Length == 32 && Util.Hex(self.PublicKey, 0, 32) == Util.Hex(key32, 0, 32))
            { Done(done, false, "That is your own radio."); return; }
            Contact have = FindContact(key32, 32);
            if (have != null && have.OnDevice) { Done(done, false, "That contact is already on your radio."); return; }
            var clean = new StringBuilder();
            foreach (char ch in name ?? "") if (ch >= 32 && ch != 127) clean.Append(ch);
            string n = clean.ToString().Trim();
            if (n.Length == 0) { Done(done, false, "The name cannot be empty."); return; }
            byte[] nameBytes = Proto.Utf8Clamp(n, Proto.MaxName);
            n = Proto.DecodeUtf8(nameBytes, 0, nameBytes.Length, false);
            byte[] key = (byte[])key32.Clone();
            Enqueue(Mk(Proto.AddContact(key, type, n), PrioUser, Codes(0),
                delegate(byte[] f)
                {
                    if (f[0] != 0) { Done(done, false, ErrText(f)); return true; }
                    var ct = new Contact();
                    ct.PublicKey = key; ct.Type = type; ct.Flags = 0; ct.PathLen = 0xFF; ct.Path = new byte[0];
                    ct.Name = n; ct.OnDevice = true;
                    UpsertContact(ct);
                    RefreshContactByKey(key);           // the radio's own record replaces ours
                    Fire();
                    Done(done, true, n + " was added to your radio.");
                    return true;
                },
                delegate(string t) { Done(done, false, t); }));
        }

        // ------------------------------------------------------------------ radio map: overheard paths and traces

        public IList<HeardPath> Heard { get { return heardRO; } }
        public long HeardTotal { get { return heardTotal; } }
        public TraceRun Trace { get { return tctx == null ? null : tctx.Run; } }

        static bool Active(TraceCtx x)
        {
            return x != null && !x.Finished && (x.Run.State == TraceState.Sending || x.Run.State == TraceState.Waiting);
        }

        public string WhyNoTrace(Contact c)
        {
            if (state != SessionState.Ready || link == null) return "Not connected. Connect to your device first.";
            if (Active(tctx)) return "A trace is already running. Wait for it to finish.";
            if (tctx != null && (Now() - lastTraceStart).TotalMilliseconds < TraceGapMs) return "Please wait a few seconds between traces.";
            byte[][] hops; int turn; bool reaches; string why;
            if (!RouteKit.PlanTrace(c, out hops, out turn, out reaches, out why)) return why.Length > 0 ? why : "This contact cannot be traced.";
            return "";
        }

        public void TraceRoute(Contact c, Action<bool, string> done)
        {
            string no = WhyNoTrace(c);
            if (no.Length > 0) { Done(done, false, no); return; }
            byte[][] hops; int turn; bool reaches; string why;
            if (!RouteKit.PlanTrace(c, out hops, out turn, out reaches, out why)) { Done(done, false, why); return; }
            int size = hops[0].Length;
            int exp = size == 1 ? 0 : size == 2 ? 1 : size == 4 ? 2 : 3;
            var ids = new byte[hops.Length * size];
            for (int i = 0; i < hops.Length; i++) Array.Copy(hops[i], 0, ids, i * size, size);
            uint tag = 0;
            var tb = new byte[4];
            while (tag == 0 || (tctx != null && tctx.Tag == tag)) { tagRng.NextBytes(tb); tag = BitConverter.ToUInt32(tb, 0); }
            byte[] frame;
            try { frame = Proto.TraceRoute(tag, exp, ids); }
            catch (ArgumentException) { Done(done, false, "The route is too long to trace in one go."); return; }

            var run = new TraceRun();
            run.Target = c; run.State = TraceState.Sending; run.Text = "Sending the trace...";
            run.StartedUtc = Now(); run.Hops = hops; run.Turn = turn; run.ReachesTarget = reaches;
            var x = new TraceCtx();
            x.Tag = tag; x.Gen = gen; x.Ids = ids; x.IdSize = size; x.Done = done; x.Run = run;
            tctx = x;
            lastTraceStart = Now();
            Fire();

            Enqueue(Mk(frame, PrioUser, Codes(6),
                delegate(byte[] f)
                {
                    if (x != tctx || x.Finished) return true;       // a push has already answered it, or the trace was dropped
                    if (IsErr(f)) { EndTrace(x, TraceState.Failed, ErrText(f)); return true; }
                    bool fl; uint ack, est;
                    if (f[0] != 6 || !Proto.TrySent(f, out fl, out ack, out est) || ack != x.Tag)
                    {
                        EndTrace(x, TraceState.Failed, "The radio answered with something unexpected.");
                        return true;
                    }
                    if (x.Run.State == TraceState.Sending)
                    {
                        x.SentAt = Now();
                        long total = (long)est + TraceMarginMs;
                        x.Run.TimeoutMs = (int)Math.Max(TraceMinMs, Math.Min(TraceMaxMs, total));
                        x.Run.State = TraceState.Waiting;
                        x.Run.Text = "Waiting for the trace to come back...";
                        Fire();
                    }
                    return true;
                },
                delegate(string t) { if (x == tctx) EndTrace(x, TraceState.Failed, string.IsNullOrEmpty(t) ? "The trace could not be sent." : t); }));
        }

        void EndTrace(TraceCtx x, TraceState s, string text)
        {
            if (x == null || x.Finished) return;
            x.Finished = true;
            x.Run.State = s; x.Run.Text = text;
            Fire();
            Done(x.Done, false, text);
        }

        void CheckTrace(DateTime now)
        {
            TraceCtx x = tctx;
            if (x == null || x.Finished || x.Run.State != TraceState.Waiting) return;
            if ((now - x.SentAt).TotalMilliseconds < x.Run.TimeoutMs) return;
            EndTrace(x, TraceState.NoAnswer, "No answer came back. The trace may have been lost, or a repeater on the way did not pass it on.");
        }

        void HandleTrace(byte[] f)
        {
            TraceCtx x = tctx;
            uint tag; int size; byte[][] ids; double[] snr;
            if (x == null || !Proto.TryTrace(f, out tag, out size, out ids, out snr) || tag != x.Tag) return;
            TraceState st = x.Run.State;
            bool open = !x.Finished && (st == TraceState.Sending || st == TraceState.Waiting);
            bool late = x.Finished && st == TraceState.NoAnswer;           // still the newest trace: a late answer is welcome
            if (!open && !late) return;
            bool same = size == x.IdSize && ids.Length * size == x.Ids.Length;
            for (int i = 0; same && i < ids.Length; i++)
                for (int k = 0; k < size; k++)
                    if (ids[i][k] != x.Ids[i * size + k]) same = false;
            if (!same)
            {
                if (open) EndTrace(x, TraceState.Failed, "The radio sent back a different route than the one that was asked for.");
                return;
            }
            x.Run.Snr = snr;
            DateTime t0 = x.SentAt != default(DateTime) ? x.SentAt : x.Run.StartedUtc;     // without the wait in our own queue
            x.Run.TripMs = (int)Math.Max(0, Math.Min(int.MaxValue, (Now() - t0).TotalMilliseconds));
            x.Run.State = TraceState.Done;
            x.Run.Text = "Trace finished. The round trip took " + (x.Run.TripMs / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " s.";
            bool call = !x.Finished;
            x.Finished = true;
            Fire();
            if (call) Done(x.Done, true, x.Run.Text);
        }

        /// <summary>Forgets overheard paths and the trace. An unfinished trace ends as failed first, so its callback is called.</summary>
        void ClearMap(string text)
        {
            if (tctx != null && !tctx.Finished) EndTrace(tctx, TraceState.Failed, string.IsNullOrEmpty(text) ? "The connection was lost before the trace came back." : text);
            tctx = null;
            heard.Clear(); heardTotal = 0;
            lastTraceStart = DateTime.MinValue;
        }

        public void ClearPackets()
        {
            packets.Clear();
            Fire();
        }
    }
}
