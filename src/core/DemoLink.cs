// DemoLink: a pretend RAK WisMesh Pocket V3 (firmware v1.19.0 style) that speaks the device side of the
// companion byte protocol. It does not use Proto: frames are encoded and decoded by hand on purpose.
// Everything runs on one background thread; all device state is touched only under 'gate'.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Text;
using System.Threading;

namespace MeshDos
{
    public sealed class DemoLink : ILink
    {
        const int MaxFrame = 176;
        const int MaxChannels = 40;
        const int QueueMax = 16;
        const int MaxTxDbm = 22;
        const string Board = "RAK WisMesh Pocket V3";
        const string FwVersion = "v1.19.0";
        const string FwDate = "3 Dec 2026";

        // ------------------------------------------------------------ small types

        sealed class DContact
        {
            public byte[] Key;
            public byte Type, Flags, PathLen;
            public byte[] Path = new byte[0];
            public string Name;
            public uint LastAdvert, LastMod;
            public int Lat, Lon;
            public int Behaviour;           // 0 acknowledges, 1 never, 2 only the second attempt
        }

        sealed class QMsg
        {
            public bool Channel;
            public int ChanIdx;
            public byte[] Prefix;
            public byte PathLen, TxtType;
            public uint Ts;
            public byte[] Extra;
            public string Text;
            public int Snr4;
        }

        sealed class Sched { public long Due; public int Seq; public Action Run; }
        sealed class StateEv { public LinkState S; public string Text; }

        sealed class Buf
        {
            public readonly List<byte> L = new List<byte>(180);
            public Buf(int code) { L.Add((byte)code); }
            public int Count { get { return L.Count; } }
            public Buf B(int v) { L.Add((byte)v); return this; }
            public Buf U16(int v) { L.Add((byte)v); L.Add((byte)(v >> 8)); return this; }
            public Buf U32(uint v) { for (int i = 0; i < 4; i++) L.Add((byte)(v >> (8 * i))); return this; }
            public Buf I32(int v) { return U32(unchecked((uint)v)); }
            public Buf Bytes(byte[] b) { L.AddRange(b); return this; }
            public Buf Pad(byte[] b, int n) { for (int i = 0; i < n; i++) L.Add(i < b.Length ? b[i] : (byte)0); return this; }
            public Buf Str(string s, int n) { return Pad(Utf8Cut(s, n - 1), n); }
            public byte[] Done() { if (L.Count > MaxFrame) L.RemoveRange(MaxFrame, L.Count - MaxFrame); return L.ToArray(); }
        }

        // ------------------------------------------------------------ link plumbing

        readonly object gate = new object();
        readonly Stopwatch sw = new Stopwatch();
        readonly List<Sched> sched = new List<Sched>();
        readonly List<object> outbox = new List<object>();
        int seq;
        long lastCmdDue;
        Random rngFixed = new Random(20260115), rngLive = new Random(), rngCmd = new Random();
        LinkState state = LinkState.Closed;
        bool closed = true, exitWorker;
        ManualResetEvent stopEv;

        public string Name { get { return "DEMO-POCKET"; } }
        public bool IsDemo { get { return true; } }
        public event Action<byte[]> FrameReceived;
        public event Action<LinkState, string> StateChanged;

        // ------------------------------------------------------------ device state

        byte[] selfKey;
        string nodeName;
        int txPower, sf, cr, appVer, pathHashMode, selfLat, selfLon;
        uint freqKhz, bwHz;
        bool repeatOn, buzzerOn;
        long clockOffset;
        byte[] scopeKey; bool scopeAll; string regionName = ""; byte[] regionKey; byte locPolicy = 1, manualAdd, telemetry;
        static readonly string[] DemoRegions = { "wny", "us-ny", "onny", "northeast", "na", "us" };      // what the pretend repeaters carry
        byte[] nextCodes;                               // region codes for the next packet
        string[] chanName;
        byte[][] chanSecret;
        List<DContact> contacts;
        List<QMsg> queue;
        List<string> recent = new List<string>();
        byte[][] otherKeys;

        bool iterOn; int iterId, iterPos; uint iterSince, iterMost; DContact[] iterSnap;

        uint recv, sent, sentFlood, sentDirect, recvFlood, recvDirect, recvErr;
        double rxAirMs, txAirMs;
        uint uptimeBase;
        int lastRssi;
        double lastSnr;
        long txBusyUntil;

        Random R { get { return sw.ElapsedMilliseconds < 10000 ? rngFixed : rngLive; } }

        // ------------------------------------------------------------ content

        static readonly string[] PoolPublic = {
            "Good morning mesh! Radio check from the north side of town.",
            "Just got my first repeater hop, 3 hops from home. Pretty cool!",
            "Anyone out near the fairgrounds? I'm getting a strong signal there.",
            "Radio check, how am I reading?",
            "Coffee's on, antenna's up. Good day to be on the air.",
            "Heard a new node on the east side tonight, welcome aboard!",
            "Battery's lasting almost three days with the screen off.",
            "Tip: put the antenna up high and away from metal if you can.",
            "Is the hilltop repeater still up? Showing 2 hops from here.",
            "Saw a lot of traffic last night, the network is growing nicely.",
            "Taking the radio on the road trip this weekend, wish me range!",
            "Reading you 5 by 5 from the water tower."
        };
        static readonly string[] PoolWeather = {
            "Sky is clear, 62°F and a light west wind.",
            "Dark clouds building in the southwest. Rain by evening?",
            "Fog is thick on the river this morning, maybe a quarter mile of view.",
            "First frost of the season overnight, 31°F at the farm.",
            "Wind gusting to 25 mph here, hold on to your antennas.",
            "Thunderstorm just passed, got about half an inch of rain.",
            "Perfect weather for a hike today, sunny and 68°F.",
            "Barometer is dropping fast, something's coming."
        };
        static readonly string[] PoolTesting = {
            "Test 1 from the car, parked behind the library.",
            "Range test: 4 miles line of sight and the signal is still solid.",
            "Checking in from the barn roof, can anyone hear me?",
            "Testing a new antenna, switched from the stock rubber duck.",
            "Testing 1-2-3, the radio seems to be working well today.",
            "Report back with your signal numbers if you hear this please.",
            "Test from inside the garage, signal is weak but readable.",
            "Walking the dog while range testing. Signal drops past the creek."
        };
        static readonly string[] PoolHikers = {
            "Trailhead lot is nearly empty today, perfect day out.",
            "Summit in 20 minutes, the view is going to be great.",
            "Heads up: the creek crossing is high after last night's rain.",
            "Saw two deer and a hawk on the ridge trail this morning.",
            "Lost signal in the valley but picked it back up at the lookout.",
            "Taking the long loop today, back by about 3 PM.",
            "Trail is muddy but walkable. Bring boots.",
            "Found a great picnic spot just past the second bridge.",
            "Anyone hiking the lake trail Saturday morning?",
            "Radio is clipped to my pack and still reaching the ranger station."
        };
        static readonly string[][] ChanPools = { PoolPublic, PoolWeather, PoolTesting, PoolHikers };
        static readonly string[][] ChanSenders = {
            new[] { "Otis", "Jo", "Marcus (Omaha)", "Priya K", "Dana - Dubuque" },
            new[] { "Priya K", "Wren", "Jo", "Otis" },
            new[] { "Otis", "Wren", "Marcus (Omaha)", "Dana - Dubuque" },
            new[] { "Jo", "Wren", "Dana - Dubuque", "Priya K" }
        };
        static readonly string[] PoolDirect = {
            "Hey! I can see your node on my list now. Nice to meet you.",
            "Are you joining the range test this weekend?",
            "Just put up a taller mast. I should reach you better now.",
            "Coffee later? I'm near the usual spot.",
            "Try pointing your antenna straight up, it made a big difference for me.",
            "Got your advert a minute ago, you're coming in at 2 hops.",
            "Do you know if the hilltop repeater is back online?",
            "Heading out for a hike, I'll message from the top.",
            "How's your battery holding up?",
            "Thanks for the help with the settings earlier!",
            "I'll be on the air most of the afternoon if you want to test.",
            "Antenna swap done. Can you tell me how I'm reading?",
            "Weather looks good for Saturday. Still on?",
            "Did you see the clouds rolling in? Might lose signal in the storm."
        };
        static readonly string[] PoolRoom = {
            "Welcome new members! Say hi and tell us where you are.",
            "Reminder: the monthly range test is this Saturday at 10.",
            "The repeater on the grain elevator is back up after maintenance.",
            "Anyone have a spare antenna to lend for the weekend?"
        };
        static readonly string[] ReplyHello = { "Hey! Good to hear from you.", "Hello from the hills!", "Hi there, reading you fine." };
        static readonly string[] ReplyTest = { "Test received, you're coming in clear.", "Loud and clear here!", "Got your test, signal looks strong." };
        static readonly string[] ReplyWeather = { "Clear skies and a light breeze here.", "Cloudy, maybe rain by tonight.", "Windy but dry here today." };
        static readonly string[] ReplyPing = { "pong!", "pong - got it, nice and quick." };
        static readonly string[] ReplyQuestion = { "Good question, let me check and get back to you.", "Not sure, I'd say try it and see.", "Probably yes! I'll confirm later." };
        static readonly string[] ReplyGeneral = { "Got it, thanks!", "Sounds good to me.", "Copy that, talk soon.", "Nice, thanks for letting me know.", "Roger that!", "Will do. Catch you later." };
        static readonly string[][] ChanReplies = {
            new[] { "Reading you loud and clear!", "Hello and welcome to the mesh!", "Heard you here, good signal." },
            new[] { "Thanks for the update, stay dry!", "Same here, the sky is looking odd.", "Good to know, thanks." },
            new[] { "Test heard, signal looks good.", "Got you here, 2 hops.", "Heard you, nice and clear." },
            new[] { "Enjoy the trail!", "Stay safe out there, thanks for the report.", "Sounds like a great day for it." }
        };
        static readonly string[] OtherNames = { "Cornfield Relay", "Silo Hill Rptr", "Old Mill Node", "Lakeview WX", "Barn Roof Node", "Water Tower 2", "Ridge Runner", "Depot Street" };

        // ------------------------------------------------------------ public API

        public void Open()
        {
            Thread t;
            ManualResetEvent ev;
            lock (gate)
            {
                if (state == LinkState.Opening || state == LinkState.Open) return;
                ev = new ManualResetEvent(false);
                stopEv = ev;
                closed = false; exitWorker = false;
                state = LinkState.Opening;
                sched.Clear(); outbox.Clear(); seq = 0; lastCmdDue = 0;
                rngFixed = new Random(20260115);
                sw.Reset(); sw.Start();
                ResetDevice();
                outbox.Add(new StateEv { S = LinkState.Opening, Text = "Starting the demo device..." });
                At(400, delegate
                {
                    state = LinkState.Open;
                    outbox.Add(new StateEv { S = LinkState.Open, Text = "Connected to the demo device." });
                });
                At(1200, delegate { Out(new byte[] { 0x83 }); });
                ScheduleLive();
                After(R.Next(2000, 6001), AmbientStep);
                After(R.Next(20000, 40001), AdvertStep);
                After(R.Next(50000, 90001), PathStep);
                At(R.Next(38000, 42001), HeardNew);
                ScheduleShowcase();
            }
            t = new Thread(delegate() { WorkerMain(ev); });
            t.IsBackground = true;
            t.Name = "MeshDosDemoLink";
            t.Start();
        }

        public void Send(byte[] frame)
        {
            if (frame == null || frame.Length == 0) return;
            byte[] copy = (byte[])frame.Clone();
            lock (gate)
            {
                if (closed || state != LinkState.Open) return;
                long due = Math.Max(sw.ElapsedMilliseconds + rngCmd.Next(15, 61), lastCmdDue + 1);
                lastCmdDue = due;
                At(due, delegate { Handle(copy); });
            }
        }

        public void Close()
        {
            bool raise;
            ManualResetEvent ev;
            lock (gate)
            {
                if (closed) return;
                closed = true;
                raise = state == LinkState.Opening || state == LinkState.Open;
                if (raise) state = LinkState.Closed;
                sched.Clear(); outbox.Clear();
                ev = stopEv;
            }
            if (ev != null) ev.Set();
            if (raise) Raise(new StateEv { S = LinkState.Closed, Text = "Disconnected from the demo device." });
        }

        public void Dispose() { Close(); }

        // ------------------------------------------------------------ worker

        void WorkerMain(ManualResetEvent ev)
        {
            List<object> batch = new List<object>();
            while (!ev.WaitOne(3))
            {
                bool leave = false;
                lock (gate)
                {
                    if (closed || stopEv != ev) return;
                    long now = sw.ElapsedMilliseconds;
                    while (sched.Count > 0 && sched[0].Due <= now)
                    {
                        Sched s = sched[0];
                        sched.RemoveAt(0);
                        try { s.Run(); } catch (Exception) { }
                    }
                    if (outbox.Count > 0) { batch.AddRange(outbox); outbox.Clear(); }
                    leave = exitWorker;
                }
                for (int i = 0; i < batch.Count; i++)
                {
                    if (closed) break;
                    Raise(batch[i]);
                }
                batch.Clear();
                if (leave) return;
            }
        }

        void Raise(object o)
        {
            byte[] f = o as byte[];
            try
            {
                if (f != null)
                {
                    Action<byte[]> h = FrameReceived;
                    if (h != null) h(f);
                }
                else
                {
                    StateEv s = (StateEv)o;
                    Action<LinkState, string> h = StateChanged;
                    if (h != null) h(s.S, s.Text);
                }
            }
            catch (Exception) { }
        }

        void At(long due, Action a)
        {
            Sched s = new Sched();
            s.Due = due; s.Seq = seq++; s.Run = a;
            int i = sched.Count;
            while (i > 0 && sched[i - 1].Due > due) i--;
            sched.Insert(i, s);
        }

        void After(long ms, Action a) { At(sw.ElapsedMilliseconds + ms, a); }

        void Out(byte[] f)
        {
            if (f.Length > MaxFrame) Array.Resize(ref f, MaxFrame);
            outbox.Add(f);
        }

        // ------------------------------------------------------------ byte helpers

        static byte[] Utf8Cut(string s, int max)
        {
            byte[] b = Encoding.UTF8.GetBytes(s ?? "");
            if (b.Length <= max) return b;
            int n = max;
            while (n > 0 && (b[n] & 0xC0) == 0x80) n--;
            byte[] r = new byte[n];
            Array.Copy(b, r, n);
            return r;
        }

        static uint U32(byte[] f, int o) { return (uint)(f[o] | (f[o + 1] << 8) | (f[o + 2] << 16) | (f[o + 3] << 24)); }
        static byte[] Err(int code) { return new byte[] { 1, (byte)code }; }
        static byte[] Ok() { return new byte[] { 0 }; }

        byte[] Rand(int n)
        {
            byte[] b = new byte[n];
            R.NextBytes(b);
            return b;
        }

        uint DevTime() { return (uint)Math.Max(0, (long)Util.UnixNow() + clockOffset); }

        int BatteryMv() { return Math.Max(3300, 3980 - (int)(sw.ElapsedMilliseconds / 20000)); }

        uint UptimeSecs() { return uptimeBase + (uint)(sw.ElapsedMilliseconds / 1000); }

        // ------------------------------------------------------------ initial content

        void ResetDevice()
        {
            Random kr = new Random(4242);
            selfKey = new byte[32];
            kr.NextBytes(selfKey);
            nodeName = "DEMO-POCKET";
            txPower = 20; sf = 7; cr = 5; freqKhz = 910525; bwHz = 62500;
            selfLat = 41600000; selfLon = -93610000;
            appVer = 0; pathHashMode = 0; repeatOn = false; buzzerOn = true;
            clockOffset = -40;
            chanName = new string[MaxChannels];
            chanSecret = new byte[MaxChannels][];
            string[] names = { "Public", "#weather", "#testing", "#hikers" };
            for (int i = 0; i < MaxChannels; i++)
            {
                chanName[i] = i < names.Length ? names[i] : "";
                chanSecret[i] = new byte[16];
                if (i < names.Length) chanSecret[i] = Encoding.ASCII.GetBytes("FAKE-DEMO-KEY-0" + i);
            }
            otherKeys = new byte[8][];
            for (int i = 0; i < otherKeys.Length; i++) { otherKeys[i] = new byte[32]; new Random(900 + i).NextBytes(otherKeys[i]); }
            contacts = new List<DContact>();
            silo = new DContact();                          // heard through push 0x8A a little after the start
            silo.Key = new byte[32];
            new Random(555).NextBytes(silo.Key);
            silo.Type = 2; silo.Name = "Silo Hill Repeater"; silo.Lat = 41661000; silo.Lon = -91530000;
            silo.PathLen = 3; silo.Path = new byte[3];
            queue = new List<QMsg>();
            recent.Clear();
            iterOn = false; iterId++;
            recv = 2961; recvFlood = 2410; recvDirect = 480; recvErr = 71;
            sentFlood = 188; sentDirect = 214; sent = sentFlood + sentDirect;
            rxAirMs = 640000; txAirMs = 80000;
            uptimeBase = 11820;
            lastRssi = -94; lastSnr = 5.25;
            txBusyUntil = 0;
            BuildContacts();
            BuildQueue();
        }

        DContact AddContact(string name, int type, bool fav, int hops, int hashSize, int ageSecs, double lat, double lon, int behaviour)
        {
            DContact c = new DContact();
            Random r = new Random(7000 + contacts.Count);
            c.Key = new byte[32];
            r.NextBytes(c.Key);
            while (FirstTaken(c.Key[0])) c.Key[0]++;        // every first key byte is different, so a 1-byte id means one node
            c.Type = (byte)type;
            c.Flags = (byte)(fav ? 1 : 0);
            if (hops < 0) { c.PathLen = 0xFF; c.Path = new byte[0]; }
            else
            {
                c.PathLen = (byte)(((hashSize - 1) << 6) | hops);
                c.Path = new byte[hops * hashSize];         // filled in by AssignPaths once all nodes exist
            }
            c.Name = name;
            uint now = Util.UnixNow();
            c.LastAdvert = now - (uint)ageSecs;
            c.LastMod = (uint)Math.Max(1, (long)DevTime() - ageSecs);
            if (lat != 0 || lon != 0)
            {
                c.Lat = (int)Math.Round(lat * 1e6); c.Lon = (int)Math.Round(lon * 1e6);
            }
            c.Behaviour = behaviour;
            contacts.Add(c);
            return c;
        }

        void BuildContacts()
        {
            AddContact("Dana - Dubuque", 1, true, 1, 1, 180, 42.5006, -90.6646, 0);
            AddContact("Cedar Rapids Rptr", 2, false, 0, 1, 40, 41.9779, -91.6656, 1);
            AddContact("Hilltop Repeater Ames", 2, false, 2, 1, 720, 42.0308, -93.6319, 1);
            AddContact("Marcus (Omaha)", 1, false, 3, 1, 7200, 41.2565, -95.9345, 0);
            AddContact("Prairie Chat Room", 3, true, 2, 1, 480, 40.8136, -96.7026, 0);
            AddContact("WX Station Kearney", 4, false, 1, 2, 540, 40.6995, -99.0815, 1);
            AddContact("Lakeshore Lou", 1, false, -1, 1, 86400, 43.0389, -87.9065, 0);
            AddContact("Priya K", 1, false, 4, 2, 18000, 0, 0, 0);
            AddContact("Tallgrass Trail Node", 2, false, 3, 1, 1860, 38.4039, -96.1817, 1);
            AddContact("Zoë in Fargo", 1, true, 2, 1, 3120, 0, 0, 0);
            AddContact("José (Peoria)", 1, false, 1, 1, 240, 40.6936, -89.5890, 0);
            AddContact("Sam 😄 Springfield", 1, false, 2, 1, 1020, 39.7817, -89.6501, 0);
            AddContact("Great Plains Hilltop Relay East", 2, false, 2, 1, 1560, 42.0494, -92.9080, 1);
            AddContact("Dock Temp Sensor", 4, false, 3, 1, 1320, 46.8172, -95.8453, 1);
            AddContact("Nick (KC)", 1, false, 2, 1, 3600, 39.0997, -94.5786, 1);
            AddContact("Sue (Columbus)", 1, false, 3, 1, 2820, 39.9612, -82.9988, 2);

            // repeaters across Iowa and its neighbours, so most routes are chains that make sense on a map
            AddContact("Davenport Bluffs Rptr", 2, false, 2, 1, 900, 41.5236, -90.5776, 1);
            AddContact("Council Bluffs Rptr", 2, false, 1, 1, 1500, 41.2619, -95.8608, 1);
            AddContact("Bethany MO Rptr", 2, false, 2, 1, 2400, 40.2689, -94.0269, 1);
            AddContact("Kirksville MO Rptr", 2, false, 3, 2, 3300, 40.1948, -92.5832, 1);
            AddContact("Albert Lea MN Rptr", 2, false, 2, 1, 600, 43.6480, -93.3683, 1);
            AddContact("Rochester MN Rptr", 2, false, 3, 1, 4200, 44.0121, -92.4802, 1);
            AddContact("Madison WI Rptr", 2, false, 4, 1, 5400, 43.0731, -89.4012, 1);
            // more repeaters between the others, so that every chain goes from neighbour to neighbour (steps of about 20 to 150 miles)

            AddContact("Des Moines Capitol Rptr", 2, false, 0, 1, 120, 41.5868, -93.6250, 1);
            AddContact("Newton IA Rptr", 2, false, 1, 1, 420, 41.7000, -93.0500, 1);
            AddContact("Iowa City Rptr", 2, false, 2, 1, 1100, 41.6611, -91.5302, 1);
            AddContact("Mason City Rptr", 2, false, 1, 1, 1700, 43.1536, -93.2010, 1);
            AddContact("Waterloo IA Rptr", 2, false, 2, 1, 2200, 42.4928, -92.3426, 1);
            AddContact("Sioux City Rptr", 2, false, 2, 1, 4800, 42.4963, -96.4049, 1);
            AddContact("Fairmont MN Rptr", 2, false, 2, 1, 3900, 43.6522, -94.4611, 1);
            AddContact("La Crosse WI Rptr", 2, false, 3, 1, 6000, 43.8014, -91.2396, 1);
            AddContact("Twin Cities Hub", 2, false, 3, 1, 2700, 44.9778, -93.2650, 1);
            AddContact("Alexandria MN Rptr", 2, false, 4, 1, 7800, 45.8852, -95.3778, 1);
            AddContact("Fargo Tower", 2, false, 4, 1, 9000, 46.8772, -96.7898, 1);
            AddContact("Lincoln NE Rptr", 2, false, 3, 1, 3000, 40.8000, -96.6800, 1);
            AddContact("Grand Island Rptr", 2, false, 3, 1, 5100, 40.9264, -98.3420, 1);
            AddContact("St Joseph MO Rptr", 2, false, 2, 1, 2500, 39.7675, -94.8467, 1);
            AddContact("Champaign IL Rptr", 2, false, 3, 1, 4400, 40.1164, -88.2434, 1);
            AddContact("Indianapolis Rptr", 2, false, 4, 1, 8200, 39.7684, -86.1581, 1);
            AddContact("Richmond IN Rptr", 2, false, 4, 1, 12000, 39.8289, -84.8902, 1);


            AssignPaths();
        }

        /// <summary>Saved routes follow the map: repeaters on the way from this radio to the contact.</summary>
        void AssignPaths()
        {
            foreach (DContact c in contacts)
                if (c.PathLen != 0xFF) SetPath(c, c.PathLen & 63, (c.PathLen >> 6) + 1);
        }

        void BuildQueue()
        {
            uint now = DevTime();
            AddQ(QChan(0, "Otis: Morning all! Anyone up early on the ridge?", now - 10800, 2));
            AddQ(QChan(3, "Jo: Trailhead lot is nearly empty today.", now - 9600, 1));
            AddQ(QDirect(contacts[0], "Did you get my last advert? Trying a new antenna.", now - 5700, 0, null, 1));
            AddQ(QChan(1, "Priya K: Front moving in from the west, wind picking up.", now - 4200, 3));
            AddQ(QDirect(contacts[4], "Meetup Saturday at the lake, bring snacks.", now - 2400, 2, contacts[3], 0xFF));
            AddQ(QChan(2, "Otis: Range test #1 from the water tower. Report back?", now - 1320, 1));
            AddQ(QDirect(contacts[10], "Hola! Testing the new battery pack, so far so good.", now - 540, 0, null, 0xFF));
            AddQ(QChan(0, "Jo: Anyone hear the weather net at noon?", now - 180, 2));
        }

        QMsg QChan(int idx, string text, uint ts, int hops)
        {
            QMsg q = new QMsg();
            q.Channel = true; q.ChanIdx = idx; q.PathLen = (byte)hops; q.TxtType = 0; q.Ts = ts; q.Text = text;
            q.Snr4 = 12 + idx * 5 - hops * 3;
            return q;
        }

        QMsg QDirect(DContact c, string text, uint ts, int txtType, DContact author, int pathLen)
        {
            QMsg q = new QMsg();
            q.Prefix = new byte[6];
            Array.Copy(c.Key, q.Prefix, 6);
            q.PathLen = (byte)pathLen; q.TxtType = (byte)txtType; q.Ts = ts; q.Text = text;
            if (author != null) { q.Extra = new byte[4]; Array.Copy(author.Key, q.Extra, 4); }
            q.Snr4 = 20 - pathLen % 7 * 3;
            return q;
        }

        void AddQ(QMsg q)
        {
            queue.Add(q);
            if (queue.Count > QueueMax) queue.RemoveAt(0);
        }

        // ------------------------------------------------------------ frame writers

        byte[] ContactFrame(int code, DContact c)
        {
            Buf b = new Buf(code);
            b.Bytes(c.Key).B(c.Type).B(c.Flags).B(c.PathLen).Pad(c.Path, 64).Str(c.Name, 32);
            b.U32(c.LastAdvert).I32(c.Lat).I32(c.Lon).U32(c.LastMod);
            return b.Done();
        }

        byte[] SelfInfoFrame()
        {
            Buf b = new Buf(5);
            b.B(1).B(txPower).B(MaxTxDbm).Bytes(selfKey).I32(selfLat).I32(selfLon);
            b.B(0).B(locPolicy).B(telemetry).B(manualAdd);
            b.U32(freqKhz).U32(bwHz).B(sf).B(cr);
            b.Bytes(Utf8Cut(nodeName, 31));
            return b.Done();
        }

        byte[] DeviceInfoFrame()
        {
            Buf b = new Buf(13);
            b.B(14).B(350 / 2).B(MaxChannels);
            b.U32(0);                                   // PIN field stays zero
            b.Pad(Utf8Cut(FwDate, 11), 12);
            b.Pad(Utf8Cut(Board, 39), 40);
            b.Pad(Utf8Cut(FwVersion, 19), 20);
            b.B(repeatOn ? 1 : 0).B(pathHashMode);
            return b.Done();
        }

        byte[] EncodeQ(QMsg q)
        {
            bool v3 = appVer >= 3;
            Buf b;
            if (q.Channel)
            {
                b = new Buf(v3 ? 17 : 8);
                if (v3) b.B(q.Snr4).B(0).B(0);
                b.B(q.ChanIdx).B(q.PathLen).B(q.TxtType).U32(q.Ts);
            }
            else
            {
                b = new Buf(v3 ? 16 : 7);
                if (v3) b.B(q.Snr4).B(0).B(0);
                b.Bytes(q.Prefix).B(q.PathLen).B(q.TxtType).U32(q.Ts);
                if (q.Extra != null) b.Bytes(q.Extra);
            }
            b.Bytes(Utf8Cut(q.Text, MaxFrame - b.Count));
            return b.Done();
        }

        // ------------------------------------------------------------ radio side effects

        void Tx(bool flood, int bytes)
        {
            sent++;
            if (flood) sentFlood++; else sentDirect++;
            txAirMs += bytes * 3.5;
            txBusyUntil = sw.ElapsedMilliseconds + 250;
        }

        /// <summary>Distance from this radio to the last repeater of a path (the one that handed the packet over), when that repeater is one of ours.</summary>
        bool NearestKm(byte[] path, int hashSize, out double km)
        {
            km = 0;
            if (path == null || path.Length < hashSize) return false;
            int off = path.Length - hashSize;
            foreach (DContact c in Relays())
            {
                bool same = true;
                for (int i = 0; i < hashSize && same; i++) if (c.Key[i] != path[off + i]) same = false;
                if (!same) continue;
                km = Dkm(selfLat / 1e6, selfLon / 1e6, c.Lat / 1e6, c.Lon / 1e6);
                return true;
            }
            return false;
        }

        /// <summary>A packet arrives over the air: counters move and the raw log push (0x88) goes out.</summary>
        void Rx(int type, int route, int hops, int hashSize, byte[] payload)
        {
            Rx(type, route, AmbientIds(hops, hashSize), hashSize, payload);
        }

        /// <summary>The path holds the id bytes the packet carries, in the order it collected them.</summary>
        void Rx(int type, int route, byte[] path, int hashSize, byte[] payload)
        {
            Random r = R;
            int hops = path.Length / hashSize;
            int rssi;
            double snr, km;
            if (NearestKm(path, hashSize, out km))
            {
                // the repeater that handed it over decides: close ones are strong, far ones weak
                rssi = -(58 + (int)(km * 0.28) + r.Next(0, 9));
                if (rssi < -118) rssi = -118;
                snr = LinkSnr(km, r);
            }
            else
            {
                rssi = -(62 + r.Next(0, 54));
                snr = Math.Max(-7.25, Math.Min(12, (rssi + 118) / 3.5 + r.Next(-8, 9) / 4.0));
                snr = Math.Round(snr * 4) / 4;
            }
            List<byte> raw = new List<byte>();
            raw.Add((byte)((type << 2) | route));
            if (route == 0 || route == 3)
            {
                byte[] codes = Rand(4);
                if (nextCodes != null) codes = nextCodes; else if (route == 0 && payload.Length > 1) codes = CodesFor(RegionKit.Published[payload[1] % RegionKit.Published.Length], (byte)type, payload);
                raw.AddRange(codes); nextCodes = null;
            }
            raw.Add((byte)(((hashSize - 1) << 6) | hops));
            raw.AddRange(path);
            raw.AddRange(payload);
            if (raw.Count > MaxFrame - 3) raw.RemoveRange(MaxFrame - 3, raw.Count - (MaxFrame - 3));
            Buf b = new Buf(0x88);
            b.B((int)Math.Round(snr * 4)).B(rssi).Bytes(raw.ToArray());
            recv++;
            if (route == 0 || route == 1) recvFlood++; else recvDirect++;
            rxAirMs += raw.Count * 3.5;
            lastRssi = rssi; lastSnr = snr;
            Out(b.Done());
        }

        byte[] AdvertPayload(byte[] key, string name, int advType, int lat, int lon)
        {
            List<byte> p = new List<byte>();
            p.AddRange(key);
            uint t = DevTime();
            for (int i = 0; i < 4; i++) p.Add((byte)(t >> (8 * i)));
            p.AddRange(Rand(64));
            bool loc = lat != 0 || lon != 0;
            p.Add((byte)(advType | 0x80 | (loc ? 0x10 : 0)));
            if (loc)
            {
                for (int i = 0; i < 4; i++) p.Add((byte)(lat >> (8 * i)));
                for (int i = 0; i < 4; i++) p.Add((byte)(lon >> (8 * i)));
            }
            p.AddRange(Utf8Cut(name, 20));
            return p.ToArray();
        }

        byte[] Cipher(int dest, int src, int blocks)
        {
            List<byte> p = new List<byte>();
            p.Add((byte)dest); p.Add((byte)src);
            p.AddRange(Rand(2));
            p.AddRange(Rand(16 * blocks));
            return p.ToArray();
        }

        byte[] ChanPayload(int blocks)
        {
            List<byte> p = new List<byte>();
            p.Add((byte)R.Next(256));
            p.AddRange(Rand(2 + 16 * blocks));
            return p.ToArray();
        }

        // Public is a mix, as around Lake Ontario: mostly without a region, some from Toronto, some local, one with a name nobody published
        static readonly string[] PublicRegions = { null, "yyz", "wny", null, "onny", null, "secret-valley", "can" };
        int arrived;
        static byte[] CodesFor(string region, byte type, byte[] payload)
        {
            ushort c = RegionKit.TransportCode(RegionKit.RegionKey(region), type, payload);
            return new byte[] { (byte)c, (byte)(c >> 8), 0, 0 };
        }

        void ArriveChannel(int idx, string sender, string text, int hops)
        {
            if (chanName[idx].Length == 0) return;
            string full = sender + ": " + text;
            List<byte> pl = new List<byte>();
            pl.Add((byte)(0x31 + idx * 41)); pl.AddRange(Rand(2));
            pl.AddRange(Rand(16 * Math.Min(4, 1 + Encoding.UTF8.GetByteCount(full) / 16)));
            // the same packet a real radio would make, so the app can recognize the message again
            uint ts = DevTime() - (uint)R.Next(0, 3);
            byte[] open = RegionKit.OpenSecret(chanName[idx]);
            if (open != null) pl = new List<byte>(RegionKit.MakeChannelText(open, ts, 0, Utf8Cut(full, 160)));
            string region = idx == 0 ? PublicRegions[arrived++ % PublicRegions.Length] : idx == 1 ? "wny" : idx == 2 ? null : "us-ny";
            if (region != null) { nextCodes = CodesFor(region, 5, pl.ToArray()); Rx(5, 0, hops, 1, pl.ToArray()); }
            else Rx(5, 1, hops, 1, pl.ToArray());
            QMsg q = QChan(idx, full, ts, hops);
            q.Snr4 = (int)Math.Round(lastSnr * 4);
            AddQ(q);
            Out(new byte[] { 0x83 });
        }

        void ArriveDirect(DContact c, string text, int txtType, DContact author)
        {
            if (!contacts.Contains(c)) return;
            Random r = R;
            bool flood = r.Next(100) < 55;
            int hops = c.PathLen == 0xFF ? r.Next(1, 4) : (c.PathLen & 63);
            int shown = flood ? hops : Math.Max(1, hops);
            Rx(2, flood ? 1 : 2, FromContact(c, shown), PathHash(c), Cipher(selfKey[0], c.Key[0], 1 + text.Length / 40));
            QMsg q = QDirect(c, text, DevTime() - (uint)r.Next(0, 3), txtType, author, flood ? hops : 0xFF);
            q.Snr4 = (int)Math.Round(lastSnr * 4);
            AddQ(q);
            Tx(!flood, 12);                                 // the acknowledgement goes back out
            Out(new byte[] { 0x83 });
        }

        // ------------------------------------------------------------ living traffic

        string Pick(string[] pool)
        {
            Random r = R;
            for (int i = 0; i < 8; i++)
            {
                string s = pool[r.Next(pool.Length)];
                if (recent.Contains(s)) continue;
                recent.Add(s);
                if (recent.Count > 14) recent.RemoveAt(0);
                return s;
            }
            return pool[r.Next(pool.Length)];
        }

        /// <summary>Within the first two minutes: a reply, a mention, a shared location and a contact card arrive (always the same, at the same times).</summary>
        void ScheduleShowcase()
        {
            At(31000, delegate { ArriveChannel(0, "Otis", "@[" + nodeName + "] >Radio check from the no…\nLoud and clear here, 3 hops.", 3); });
            At(58000, delegate { ArriveChannel(0, "Jo", "Are you in for the range test Saturday, @[" + nodeName + "]?", 2); });
            At(84000, delegate { ArriveChannel(3, "Wren", "Lunch stop at the lookout. My location: 41.66480, -91.53020", 1); });
            At(108000, delegate
            {
                if (contacts.Count == 0) return;
                byte[] k = new byte[32];
                new Random(3131).NextBytes(k);
                StringBuilder hex = new StringBuilder();
                for (int i = 0; i < k.Length; i++) hex.Append(k[i].ToString("x2"));
                ArriveDirect(contacts[0], "Meet Cedar Dan: meshcore://contact/add?name=Cedar+Dan&public_key=" + hex + "&type=1", 0, null);
            });
        }

        void ScheduleLive()
        {
            Action deliver = MakeLive();
            After(R.Next(12000, 35001), delegate { deliver(); ScheduleLive(); });
        }

        Action MakeLive()
        {
            Random r = R;
            List<DContact> chats = new List<DContact>();
            DContact room = null;
            foreach (DContact c in contacts) { if (c.Type == 1) chats.Add(c); else if (c.Type == 3) room = c; }
            int roll = r.Next(100);
            if (roll < 62 || chats.Count == 0)
            {
                int w = r.Next(100);
                int ch = w < 38 ? 0 : (w < 56 ? 1 : (w < 72 ? 2 : 3));
                string text = Pick(ChanPools[ch]);
                string sender = ChanSenders[ch][r.Next(ChanSenders[ch].Length)];
                int hops = r.Next(0, 5);
                return delegate { ArriveChannel(ch, sender, text, hops); };
            }
            if (room != null && chats.Count > 0 && r.Next(100) < 14)
            {
                DContact rm = room;
                DContact author = chats[r.Next(chats.Count)];
                string post = Pick(PoolRoom);
                return delegate { if (contacts.Contains(author)) ArriveDirect(rm, post, 2, author); };
            }
            DContact from = chats[r.Next(chats.Count)];
            string t = Pick(PoolDirect);
            return delegate { ArriveDirect(from, t, 0, null); };
        }

        void AmbientStep()
        {
            Random r = R;
            int rr = r.Next(100);
            int route = rr < 68 ? 1 : (rr < 93 ? 2 : (rr < 97 ? 0 : 3));
            int hops = (route == 1 || route == 0) ? r.Next(0, 6) : r.Next(1, 5);
            int hs = r.Next(100) < 90 ? 1 : 2;
            int tr = r.Next(100);
            if (r.Next(100) < 8) { recv++; recvErr++; }
            if (tr < 30)
            {
                int k = r.Next(otherKeys.Length);
                int lat = r.Next(2) == 0 ? 0 : 41000000 + r.Next(0, 3000000);
                int lon = lat == 0 ? 0 : -94000000 + r.Next(0, 4000000);
                byte[] apath = lat == 0 ? AmbientIds(hops, hs) : RouteIds(lat / 1e6, lon / 1e6, hops, hs, null, true);
                Rx(4, route == 1 ? 1 : route, apath, hs, AdvertPayload(otherKeys[k], OtherNames[k], k % 3 == 0 ? 1 : 2, lat, lon));
            }
            else if (tr < 52) { Rx(5, route, hops, hs, ChanPayload(1 + r.Next(3))); }
            else if (tr < 67) Rx(2, route, hops, hs, Cipher(r.Next(256), r.Next(256), 1 + r.Next(2)));
            else if (tr < 82) Rx(3, route, hops, hs, Rand(4));
            else if (tr < 87) Rx(8, route, hops, hs, Cipher(r.Next(256), r.Next(256), 1 + r.Next(2)));
            else if (tr < 91)
            {
                List<byte> p = new List<byte>(Rand(9));
                p.AddRange(Rand(r.Next(2, 5)));
                Rx(9, route, hops, hs, p.ToArray());
            }
            else if (tr < 96) Rx(0, route, hops, hs, Cipher(r.Next(256), r.Next(256), 1));
            else Rx(1, route, hops, hs, Cipher(r.Next(256), r.Next(256), 1 + r.Next(2)));
            After(r.Next(2000, 6001), AmbientStep);
        }

        void AdvertStep()
        {
            Random r = R;
            List<DContact> pool = new List<DContact>();
            foreach (DContact c in contacts) if (c.Type != 1 || r.Next(100) < 35) pool.Add(c);
            if (pool.Count > 0)
            {
                DContact c = pool[r.Next(pool.Count)];
                c.LastAdvert = Util.UnixNow();
                c.LastMod = DevTime();
                Rx(4, 1, FromContact(c, c.PathLen == 0xFF ? 2 : (c.PathLen & 63)), PathHash(c), AdvertPayload(c.Key, c.Name, c.Type, c.Lat, c.Lon));
                byte[] f = new byte[33];
                f[0] = 0x80;
                Array.Copy(c.Key, 0, f, 1, 32);
                Out(f);
            }
            After(r.Next(25000, 60001), AdvertStep);
        }

        void PathStep()
        {
            Random r = R;
            if (contacts.Count > 0)
            {
                DContact c = contacts[r.Next(contacts.Count)];
                int old = c.PathLen == 0xFF ? -1 : (c.PathLen & 63);
                int hops = r.Next(1, 5);
                if (hops == old) hops = hops % 4 + 1;
                SetPath(c, hops, PathHash(c));
                c.LastMod = DevTime();
                Rx(8, 2, FromContact(c, hops), PathHash(c), Cipher(selfKey[0], c.Key[0], 1));
                byte[] f = new byte[33];
                f[0] = 0x81;
                Array.Copy(c.Key, 0, f, 1, 32);
                Out(f);
            }
            After(r.Next(50000, 90001), PathStep);
        }

        // ------------------------------------------------------------ geography of the demo mesh

        /// <summary>When more than 0, one trace in this many is lost on the way (0 = none are lost). Tests change it.</summary>
        internal static int TraceLossOneIn = 8;
        const int UnknownIdOneIn = 12;                  // about one hop in twelve is a repeater nobody has in the list

        DContact silo;                                  // the repeater that is first heard through push 0x8A

        static double Dkm(double la1, double lo1, double la2, double lo2)
        {
            double dy = (la2 - la1) * 111.2;
            double dx = (lo2 - lo1) * 111.2 * Math.Cos((la1 + la2) * Math.PI / 360.0);
            return Math.Sqrt(dx * dx + dy * dy);
        }

        static bool Forwards(DContact c) { return c.Type == 2; }

        /// <summary>Nodes that pass a trace on: the repeaters (and the Silo Hill repeater).</summary>
        List<DContact> Relays()
        {
            List<DContact> r = new List<DContact>();
            foreach (DContact c in contacts) if (Forwards(c) && (c.Lat != 0 || c.Lon != 0)) r.Add(c);
            if (silo != null) r.Add(silo);
            return r;
        }

        bool FirstTaken(byte b)
        {
            if (selfKey != null && selfKey[0] == b) return true;
            if (silo != null && silo.Key[0] == b) return true;
            if (otherKeys != null) foreach (byte[] k in otherKeys) if (k != null && k[0] == b) return true;
            foreach (DContact c in contacts) if (c.Key[0] == b) return true;
            return false;
        }

        /// <summary>An id that no node of the demo has, so it stays unknown on the map.</summary>
        byte[] UnknownId(int size, Random r)
        {
            byte[] id = new byte[size];
            r.NextBytes(id);
            while (FirstTaken(id[0])) id[0]++;
            return id;
        }

        void Position(DContact c, out double lat, out double lon)
        {
            if (c.Lat != 0 || c.Lon != 0) { lat = c.Lat / 1e6; lon = c.Lon / 1e6; return; }
            List<DContact> rel = Relays();                  // no position given: head for some repeater, chosen by the key
            DContact g = rel.Count > 0 ? rel[c.Key[1] % rel.Count] : null;
            if (g == null) { lat = selfLat / 1e6; lon = selfLon / 1e6; return; }
            lat = g.Lat / 1e6; lon = g.Lon / 1e6;
        }

        /// <summary>Repeaters between this radio and a place, in travel order away from this radio; exactly 'hops' entries, null where there are too few.
        /// The stops are spread evenly along the way and each is the repeater closest to its spot, so every step goes from one neighbour to the next.</summary>
        List<DContact> Chain(double tlat, double tlon, int hops, DContact exclude)
        {
            double sl = selfLat / 1e6, so = selfLon / 1e6;
            Random r = R;
            List<DContact> pool = new List<DContact>();
            foreach (DContact c in Relays()) if (c != exclude) pool.Add(c);
            List<DContact> res = new List<DContact>();
            for (int i = 1; i <= hops; i++)
            {
                double f = (double)i / (hops + 1);
                double il = sl + (tlat - sl) * f, io = so + (tlon - so) * f;
                DContact best = null;
                double bc = double.MaxValue;
                foreach (DContact c in pool)
                {
                    if (res.Contains(c)) continue;
                    double d = Dkm(il, io, c.Lat / 1e6, c.Lon / 1e6) + r.NextDouble() * 12;
                    if (d < bc) { bc = d; best = c; }
                }
                res.Add(best);
            }
            return res;
        }

        /// <summary>The id bytes of a route between this radio and a place. fromThere: the far end first (a packet that came to us).</summary>
        byte[] RouteIds(double lat, double lon, int hops, int hashSize, DContact exclude, bool fromThere)
        {
            if (hops <= 0) return new byte[0];
            List<DContact> ch = Chain(lat, lon, hops, exclude);
            if (fromThere) ch.Reverse();
            Random r = R;
            byte[] o = new byte[hops * hashSize];
            for (int i = 0; i < hops; i++)
            {
                DContact k = ch[i];
                byte[] id = k == null || r.Next(UnknownIdOneIn) == 0 ? UnknownId(hashSize, r) : null;
                Array.Copy(id ?? k.Key, 0, o, i * hashSize, hashSize);
            }
            return o;
        }

        /// <summary>Ids of a packet from somewhere in the mesh that we do not know by name.</summary>
        byte[] AmbientIds(int hops, int hashSize)
        {
            if (hops <= 0) return new byte[0];
            List<DContact> rel = Relays();
            if (rel.Count == 0) return Rand(hops * hashSize);
            DContact o = rel[R.Next(rel.Count)];
            return RouteIds(o.Lat / 1e6, o.Lon / 1e6, hops, hashSize, o, true);
        }

        static int PathHash(DContact c) { return c.PathLen == 0xFF ? 1 : (c.PathLen >> 6) + 1; }

        /// <summary>Ids of a packet from the contact to us. Uses the saved route backwards when it has that many hops, so the first id is the repeater next to the contact.</summary>
        byte[] FromContact(DContact c, int hops)
        {
            if (hops <= 0) return new byte[0];
            int hs = PathHash(c);
            if (c.PathLen != 0xFF && (c.PathLen & 63) == hops && c.Path.Length >= hops * hs)
            {
                byte[] o = new byte[hops * hs];
                for (int i = 0; i < hops; i++) Array.Copy(c.Path, (hops - 1 - i) * hs, o, i * hs, hs);
                return o;
            }
            double lat, lon;
            Position(c, out lat, out lon);
            return RouteIds(lat, lon, hops, hs, c, true);
        }

        void SetPath(DContact c, int hops, int hashSize)
        {
            c.PathLen = (byte)(((hashSize - 1) << 6) | hops);
            double lat, lon;
            Position(c, out lat, out lon);
            c.Path = RouteIds(lat, lon, hops, hashSize, c, false);
        }

        void HeardNew()
        {
            DContact c = silo;
            c.LastAdvert = Util.UnixNow() - 5; c.LastMod = DevTime();
            SetPath(c, 3, 1);
            Rx(4, 1, FromContact(c, 3), 1, AdvertPayload(c.Key, c.Name, 2, c.Lat, c.Lon));
            Out(ContactFrame(0x8A, c));
        }

        // ------------------------------------------------------------ commands

        DContact ByPrefix(byte[] f, int off, int n)
        {
            if (off + n > f.Length) return null;
            foreach (DContact c in contacts)
            {
                bool same = true;
                for (int i = 0; i < n && same; i++) if (c.Key[i] != f[off + i]) same = false;
                if (same) return c;
            }
            return null;
        }

        void Handle(byte[] f)
        {
            if (f.Length > MaxFrame) { Out(Err(6)); return; }
            int len = f.Length;
            switch (f[0])
            {
                case 1:
                    if (len < 8) { Out(Err(1)); break; }
                    iterOn = false; iterId++;
                    Out(SelfInfoFrame());
                    break;
                case 22:
                    if (len < 2) { Out(Err(1)); break; }
                    appVer = f[1];
                    Out(DeviceInfoFrame());
                    break;
                case 5:
                    Out(new Buf(9).U32(DevTime()).Done());
                    break;
                case 6:
                    if (len < 5) { Out(Err(1)); break; }
                    uint secs = U32(f, 1);
                    if (secs >= DevTime()) { clockOffset = (long)secs - Util.UnixNow(); Out(Ok()); }
                    else Out(Err(6));
                    break;
                case 4: StartContacts(f); break;
                case 2: SendText(f); break;
                case 3: SendChannel(f); break;
                case 7:
                    {
                        bool flood = len >= 2 && f[1] == 1;
                        Tx(flood, 120);
                        Out(Ok());
                        break;
                    }
                case 8:
                    {
                        if (len < 2) { Out(Err(1)); break; }
                        string n = Encoding.UTF8.GetString(Utf8Cut(Encoding.UTF8.GetString(f, 1, len - 1).TrimEnd('\0'), 31));
                        nodeName = n;
                        Out(Ok());
                        break;
                    }
                case 10:
                    if (queue.Count > 0) { QMsg q = queue[0]; queue.RemoveAt(0); Out(EncodeQ(q)); }
                    else Out(new byte[] { 10 });
                    break;
                case 11: SetRadio(f); break;
                case 12:
                    {
                        int p = len >= 2 ? (sbyte)f[1] : 127;
                        if (p < -9 || p > MaxTxDbm) Out(Err(6));
                        else { txPower = p; Out(Ok()); }
                        break;
                    }
                case 13:
                    {
                        DContact c = len >= 33 ? ByPrefix(f, 1, 32) : null;
                        if (len < 33) Out(Err(1));
                        else if (c == null) Out(Err(2));
                        else { c.PathLen = 0xFF; c.Path = new byte[0]; Out(Ok()); }
                        break;
                    }
                case 15:
                    {
                        DContact c = len >= 33 ? ByPrefix(f, 1, 32) : null;
                        if (c == null) Out(Err(2));
                        else { contacts.Remove(c); Out(Ok()); }
                        break;
                    }
                case 19:
                    if (len >= 7 && Encoding.ASCII.GetString(f, 1, 6) == "reboot")
                    {
                        After(300, delegate
                        {
                            state = LinkState.Failed;
                            exitWorker = true;
                            outbox.Add(new StateEv { S = LinkState.Failed, Text = "The device restarted. Connect again to carry on." });
                        });
                    }
                    else Out(Err(1));
                    break;
                case 20:
                    Out(new Buf(12).U16(BatteryMv()).U32((uint)(52 + contacts.Count * 4 + (int)(sent % 7))).U32(1024).Done());
                    break;
                case 30:
                    {
                        DContact c = len >= 33 ? ByPrefix(f, 1, 32) : null;
                        if (c == null) Out(Err(2)); else Out(ContactFrame(3, c));
                        break;
                    }
                case 31:
                    {
                        if (len < 2) { Out(Err(1)); break; }
                        int i = f[1];
                        if (i >= MaxChannels) { Out(Err(2)); break; }
                        Buf b = new Buf(18);
                        b.B(i).Str(chanName[i], 32).Bytes(chanSecret[i]);
                        Out(b.Done());
                        break;
                    }
                case 26: Login(f); break;
                case 29: Logout(f); break;
                case 9: AddContactCmd(f); break;
                case 14:
                    {
                        if (len < 9) { Out(Err(1)); break; }
                        int la = (int)U32(f, 1), lo = (int)U32(f, 5);
                        if (la < -90000000 || la > 90000000 || lo < -180000000 || lo > 180000000) { Out(Err(6)); break; }
                        selfLat = la; selfLon = lo; Out(Ok());
                        break;
                    }
                case 32:
                    {
                        if (len != 50) { Out(Err(1)); break; }
                        int i = f[1];
                        if (i >= MaxChannels) { Out(Err(2)); break; }
                        int n = 0; while (n < 32 && f[2 + n] != 0) n++;
                        chanName[i] = Encoding.UTF8.GetString(f, 2, Math.Min(n, 31));
                        chanSecret[i] = new byte[16]; Array.Copy(f, 34, chanSecret[i], 0, 16);
                        Out(Ok());
                        break;
                    }
                case 38:
                    if (len >= 2) manualAdd = f[1];
                    if (len >= 3) telemetry = f[2];
                    if (len >= 4) locPolicy = f[3];
                    Out(Ok());
                    break;
                case 40: Out(new Buf(21).Bytes(Encoding.ASCII.GetBytes("gps:0,gps_interval:0")).Done()); break;
                case 54:
                    if (len >= 18 && f[1] == 0) { scopeKey = new byte[16]; Array.Copy(f, 2, scopeKey, 0, 16); scopeAll = false; Out(Ok()); }
                    else if (len >= 2 && f[1] <= 1) { scopeKey = null; scopeAll = f[1] == 1; Out(Ok()); }
                    else Out(Err(1));
                    break;
                case 63:
                    if (len < 48) { regionName = ""; regionKey = null; Out(Ok()); break; }
                    {
                        int n = 0; while (n < 31 && f[1 + n] != 0) n++;
                        if (n < 1 || n > 30) { Out(Err(6)); break; }
                        regionName = Encoding.ASCII.GetString(f, 1, n);
                        regionKey = new byte[16]; Array.Copy(f, 32, regionKey, 0, 16);
                        Out(Ok());
                        break;
                    }
                case 64:
                    if (regionName.Length == 0) Out(new byte[] { 28 });
                    else Out(new Buf(28).Str(regionName, 31).Bytes(regionKey).Done());
                    break;
                case 36: TracePath(f); break;
                case 56: Stats(f); break;
                case 66: Cli(f); break;
                default: Out(Err(1)); break;
            }
        }

        void StartContacts(byte[] f)
        {
            if (iterOn) { Out(Err(4)); return; }
            iterSince = f.Length >= 5 ? U32(f, 1) : 0;
            Out(new Buf(2).U32((uint)contacts.Count).Done());
            iterOn = true; iterPos = 0; iterMost = 0; iterId++;
            iterSnap = contacts.ToArray();
            int id = iterId;
            After(6, delegate { IterStep(id); });
        }

        void IterStep(int id)
        {
            if (!iterOn || id != iterId) return;
            if (iterPos < iterSnap.Length)
            {
                DContact c = iterSnap[iterPos++];
                if (c.LastMod > iterSince)
                {
                    Out(ContactFrame(3, c));
                    if (c.LastMod > iterMost) iterMost = c.LastMod;
                }
                After(5, delegate { IterStep(id); });
            }
            else
            {
                Out(new Buf(4).U32(iterMost).Done());
                iterOn = false;
            }
        }

        void SetRadio(byte[] f)
        {
            if (f.Length < 11) { Out(Err(6)); return; }
            uint freq = U32(f, 1), bw = U32(f, 5);
            int nsf = f[9], ncr = f[10];
            bool rep = f.Length > 11 && f[11] != 0;
            if (rep && !(freq == 433000 || freq == 869495 || freq == 918000)) { Out(Err(6)); return; }
            if (freq >= 150000 && freq <= 2500000 && nsf >= 5 && nsf <= 12 && ncr >= 5 && ncr <= 8 && bw >= 7000 && bw <= 500000)
            {
                freqKhz = freq; bwHz = bw; sf = nsf; cr = ncr; repeatOn = rep;
                Out(Ok());
            }
            else Out(Err(6));
        }

        uint NewAck()
        {
            Random r = R;
            uint a = 0;
            while (a == 0) a = (uint)r.Next(1, int.MaxValue) ^ ((uint)r.Next(0, 1 << 20) << 11);
            return a;
        }

        void SendText(byte[] f)
        {
            if (f.Length < 14) { Out(Err(1)); return; }
            int tt = f[1], attempt = f[2];
            DContact c = ByPrefix(f, 7, 6);
            if (c == null) { Out(Err(2)); return; }
            if (tt != 0) { Out(Err(1)); return; }
            string text = Encoding.UTF8.GetString(f, 13, f.Length - 13).TrimEnd('\0');
            Random r = R;
            bool flood = c.PathLen == 0xFF;
            int hops = flood ? 3 : (c.PathLen & 63);
            uint ack = NewAck();
            uint timeout = flood ? (uint)(9000 + r.Next(0, 1500)) : (uint)(3500 + 1200 * hops);
            Out(new Buf(6).B(flood ? 1 : 0).U32(ack).U32(timeout).Done());
            Tx(flood, 20 + f.Length - 13);
            bool acks = c.Behaviour == 0 || (c.Behaviour == 2 && attempt >= 1);
            if (!acks) return;
            int delay = Math.Min(4000, 800 + hops * 350 + r.Next(0, 1501));
            After(delay, delegate { Acked(c, ack, delay, flood, text); });
        }

        void Acked(DContact c, uint ack, int tripMs, bool wasFlood, string text)
        {
            if (!contacts.Contains(c)) return;
            Rx(3, wasFlood ? 1 : 2, FromContact(c, wasFlood ? 2 : 1), PathHash(c), new byte[] { (byte)ack, (byte)(ack >> 8), (byte)(ack >> 16), (byte)(ack >> 24) });
            Out(new Buf(0x82).U32(ack).U32((uint)tripMs).Done());
            if (wasFlood && R.Next(100) < 60)
            {
                SetPath(c, R.Next(1, 4), PathHash(c));
                c.LastMod = DevTime();
                byte[] pf = new byte[33];
                pf[0] = 0x81;
                Array.Copy(c.Key, 0, pf, 1, 32);
                Out(pf);
            }
            if (c.Type == 1 && R.Next(100) < 72)
            {
                string reply = ReplyFor(text);
                After(R.Next(2500, 8001), delegate { ArriveDirect(c, reply, 0, null); });
            }
            else if (c.Type == 3 && R.Next(100) < 40)
            {
                List<DContact> chats = new List<DContact>();
                foreach (DContact x in contacts) if (x.Type == 1) chats.Add(x);
                if (chats.Count > 0)
                {
                    DContact author = chats[R.Next(chats.Count)];
                    string post = Pick(PoolRoom);
                    After(R.Next(3000, 9001), delegate { if (contacts.Contains(author)) ArriveDirect(c, post, 2, author); });
                }
            }
        }

        string ReplyFor(string text)
        {
            string t = (text ?? "").ToLowerInvariant();
            string[] pool;
            if (t.Contains("ping")) pool = ReplyPing;
            else if (t.Contains("hello") || t.StartsWith("hi ") || t.StartsWith("hi,") || t.StartsWith("hi!") || t == "hi" || t.Contains("hey")) pool = ReplyHello;
            else if (t.Contains("test")) pool = ReplyTest;
            else if (t.Contains("weather") || t.Contains("rain") || t.Contains("storm")) pool = ReplyWeather;
            else if (t.Contains("?")) pool = ReplyQuestion;
            else pool = ReplyGeneral;
            return pool[R.Next(pool.Length)];
        }

        void SendChannel(byte[] f)
        {
            if (f.Length < 7) { Out(Err(1)); return; }
            if (f[1] != 0) { Out(Err(1)); return; }
            int idx = f[2];
            if (idx >= MaxChannels || chanName[idx].Length == 0) { Out(Err(2)); return; }
            string text = f.Length > 7 ? Encoding.UTF8.GetString(f, 7, f.Length - 7).TrimEnd('\0') : "";
            Out(Ok());
            Tx(true, 20 + f.Length - 7);
            Random r = R;
            // repeaters nearby pass the message on, and the radio hears some of them: the same payload with different paths
            byte[] mine = ChanPayload(Math.Min(8, 1 + (f.Length + 8) / 16));
            int copies = r.Next(2, 4);
            // a region on the message: it carries a code, and only repeaters with that region pass it on
            byte[] key = scopeKey ?? (scopeAll ? null : regionKey);
            byte[] codes = null;
            if (key != null)
            {
                ushort code = RegionKit.TransportCode(key, 5, mine);
                codes = new byte[] { (byte)code, (byte)(code >> 8), 0, 0 };
                bool carried = false;
                foreach (string n in DemoRegions) if (RegionKit.TransportCode(RegionKit.RegionKey(n), 5, mine) == code) carried = true;
                if (!carried) copies = 0;
            }
            for (int k = 1; k <= copies; k++)
            {
                int far = k;
                After(700 + k * 900 + r.Next(0, 400), delegate { if (codes == null) Rx(5, 1, far, 1, mine); else { nextCodes = codes; Rx(5, 0, far, 1, mine); } });
            }
            int chance = idx == 0 ? 45 : (idx == 2 ? (text.ToLowerInvariant().Contains("test") ? 90 : 60) : (idx == 3 ? 35 : 30));
            if (idx < ChanReplies.Length && r.Next(100) < chance)
            {
                string who = ChanSenders[idx][r.Next(ChanSenders[idx].Length)];
                string reply = ChanReplies[idx][r.Next(ChanReplies[idx].Length)];
                int hops = r.Next(0, 4);
                After(r.Next(3000, 12001), delegate { ArriveChannel(idx, who, reply, hops); });
            }
        }

        /// <summary>The device side of CMD_SEND_TRACE_PATH (MyMesh.cpp 1804): reply SENT, then push 0x89 when every id on the path is a node that forwards.</summary>
        void TracePath(byte[] f)
        {
            int len = f.Length;
            if (len <= 10 || len - 10 >= 179) { Out(Err(1)); return; }
            int pathBytes = len - 10, flags = f[9], exp = flags & 3, size = 1 << exp;
            int n = pathBytes >> exp;
            if (n > 64 || pathBytes % size != 0) { Out(Err(6)); return; }
            uint tag = U32(f, 1), auth = U32(f, 5);
            Random r = R;
            int airtime = 60 + 4 * (9 + pathBytes);
            uint estimate = (uint)(500 + (airtime * 6 + 250) * (n + 1));
            Out(new Buf(6).B(0).U32(tag).U32(estimate).Done());
            Tx(false, 9 + pathBytes);
            if (12 + pathBytes + n + 1 > MaxFrame) return;                  // the radio could not hand the answer over
            if (TraceLossOneIn > 0 && r.Next(TraceLossOneIn) == 0) return;   // lost on the air
            double la = selfLat / 1e6, lo = selfLon / 1e6;
            byte[] snrs = new byte[n];
            for (int i = 0; i < n; i++)
            {
                DContact node = Forwarder(f, 10 + i * size, size);
                if (node == null) return;                                    // nobody with this id passes it on
                double nla, nlo;
                if (node.Lat != 0 || node.Lon != 0) { nla = node.Lat / 1e6; nlo = node.Lon / 1e6; }
                else { nla = la + 0.3; nlo = lo + 0.3; }
                snrs[i] = (byte)(int)Math.Round(LinkSnr(Dkm(la, lo, nla, nlo), r) * 4);
                la = nla; lo = nlo;
            }
            double back = LinkSnr(Dkm(la, lo, selfLat / 1e6, selfLon / 1e6), r);
            Buf b = new Buf(0x89);
            b.B(0).B(pathBytes).B(flags).U32(tag).U32(auth);
            for (int i = 0; i < pathBytes; i++) b.B(f[10 + i]);
            b.Bytes(snrs).B((int)Math.Round(back * 4));
            byte[] push = b.Done();
            int delay = Math.Max(300, n * 350 + r.Next(-120, 121));
            After(delay, delegate
            {
                recv++; recvDirect++;
                rxAirMs += push.Length * 3.5;
                Out(push);
            });
        }

        /// <summary>A node that passes a trace on and whose key starts with the id.</summary>
        DContact Forwarder(byte[] f, int off, int size)
        {
            foreach (DContact c in Relays())
            {
                bool same = true;
                for (int i = 0; i < size && same; i++) if (c.Key[i] != f[off + i]) same = false;
                if (same) return c;
            }
            return null;
        }

        /// <summary>What a link of this length might measure: strong when close, weak far away, a little noise, always within -7.25 to +12 dB (SF7 cannot receive below about -7.5).</summary>
        static double LinkSnr(double km, Random r)
        {
            double s = 11.0 - 0.075 * km + (r.NextDouble() - 0.5) * 3.0;
            s = Math.Round(s * 4) / 4;
            return Math.Max(-7.25, Math.Min(12, s));
        }

        /// <summary>Background noise: about -112 dBm, drifting slowly, a little jitter on top.</summary>
        int NoiseFloor(Random r)
        {
            return -112 + (int)Math.Round(2.4 * Math.Sin(sw.ElapsedMilliseconds / 23000.0)) + r.Next(-1, 2);
        }

        // ------------------------------------------------------------ rooms and adding contacts

        /// <summary>CMD_SEND_LOGIN 26: [26][key32][password]. Answer 6 with tag and timeout, then push 0x85 or, for the password "wrong", 0x86. The password is only compared, never kept.</summary>
        void Login(byte[] f)
        {
            if (f.Length < 33) { Out(Err(1)); return; }
            DContact c = ByPrefix(f, 1, 32);
            if (c == null || c.Type != 3) { Out(Err(2)); return; }
            bool bad = f.Length - 33 == 5 && Encoding.UTF8.GetString(f, 33, 5) == "wrong";
            uint tag = NewAck();
            Out(new Buf(6).B(1).U32(tag).U32(6000).Done());
            Tx(true, 20 + f.Length - 33);
            byte[] prefix = new byte[6];
            Array.Copy(c.Key, prefix, 6);
            After(1500 + R.Next(0, 600), delegate
            {
                if (!contacts.Contains(c)) return;
                Buf b = new Buf(bad ? 0x86 : 0x85);
                b.B(0).Bytes(prefix);
                if (!bad) b.U32(DevTime()).B(0).B(0);
                Out(b.Done());
                recv++; recvDirect++;
                if (bad) return;
                List<DContact> chats = new List<DContact>();
                foreach (DContact x in contacts) if (x.Type == 1) chats.Add(x);
                if (chats.Count == 0) return;
                DContact a1 = chats[R.Next(chats.Count)], a2 = chats[R.Next(chats.Count)];
                string p1 = PoolRoom[0], p2 = PoolRoom[R.Next(1, PoolRoom.Length)];
                After(2500, delegate { if (contacts.Contains(a1)) ArriveDirect(c, p1, 2, a1); });
                After(5000, delegate { if (contacts.Contains(a2)) ArriveDirect(c, p2, 2, a2); });
            });
        }

        /// <summary>CMD_LOGOUT 29: [29][key32].</summary>
        void Logout(byte[] f)
        {
            DContact c = f.Length >= 33 ? ByPrefix(f, 1, 32) : null;
            if (f.Length < 33) Out(Err(1));
            else if (c == null) Out(Err(2));
            else Out(Ok());
        }

        /// <summary>CMD_ADD_UPDATE_CONTACT 9: [9][key32][type][flags][path_len][path 64][name 32][last advert u32].</summary>
        void AddContactCmd(byte[] f)
        {
            if (f.Length < 136) { Out(Err(1)); return; }
            byte[] key = new byte[32];
            Array.Copy(f, 1, key, 0, 32);
            int type = f[33];
            if (type < 1 || type > 4) { Out(Err(6)); return; }
            bool same = true;
            for (int i = 0; i < 32 && same; i++) if (selfKey[i] != key[i]) same = false;
            if (same) { Out(Err(6)); return; }
            DContact c = ByPrefix(f, 1, 32);
            if (c != null) { c.Type = (byte)type; c.Flags = f[34]; c.LastMod = DevTime(); Out(Ok()); return; }
            if (contacts.Count >= 350) { Out(Err(3)); return; }
            c = new DContact();
            c.Key = key; c.Type = (byte)type; c.Flags = f[34];
            c.PathLen = 0xFF; c.Path = new byte[0];
            int n = 0;
            while (n < 32 && f[100 + n] != 0) n++;
            c.Name = Encoding.UTF8.GetString(f, 100, Math.Min(n, 31));
            c.LastAdvert = U32(f, 132); c.LastMod = DevTime();
            c.Behaviour = 1;
            contacts.Add(c);
            Out(Ok());
        }

        void Stats(byte[] f)
        {
            if (f.Length < 2) { Out(Err(1)); return; }
            Random r = R;
            if (f[1] == 0)
            {
                int queued = sw.ElapsedMilliseconds < txBusyUntil ? 1 : 0;
                Out(new Buf(24).B(0).U16(BatteryMv()).U32(UptimeSecs()).U16(0).B(queued).Done());
            }
            else if (f[1] == 1)
            {
                Out(new Buf(24).B(1).U16(NoiseFloor(r)).B(lastRssi).B((int)Math.Round(lastSnr * 4))
                    .U32((uint)(txAirMs / 1000)).U32((uint)((rxAirMs + sw.ElapsedMilliseconds * 0.04) / 1000)).Done());
            }
            else if (f[1] == 2)
            {
                Out(new Buf(24).B(2).U32(recv).U32(sent).U32(sentFlood).U32(sentDirect).U32(recvFlood).U32(recvDirect).U32(recvErr).Done());
            }
            else Out(Err(6));
        }

        void Cli(byte[] f)
        {
            if (f.Length < 3) { Out(Err(1)); return; }
            string cmd = Encoding.UTF8.GetString(f, 1, f.Length - 1).TrimEnd('\0');
            string reply;
            if (cmd == "get buzzer") reply = "> " + (buzzerOn ? "on" : "off");
            else if (cmd.StartsWith("set buzzer "))
            {
                string v = cmd.Substring(11);
                if (v == "on" || v == "off") { buzzerOn = v == "on"; reply = "OK"; }
                else reply = "Error: state must be on or off";
            }
            else if (cmd == "ver") reply = FwVersion + " (Build: " + FwDate + ")";
            else if (cmd == "board") reply = Board;
            else reply = "Unknown command";
            Out(new Buf(29).Bytes(Encoding.UTF8.GetBytes(reply)).Done());
        }
    }

}
