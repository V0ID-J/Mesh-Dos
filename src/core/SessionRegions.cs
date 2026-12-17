// The part of the session for regions (scopes), joining and leaving channels, and the location of this radio.
using System;
using System.Collections.Generic;
using System.Collections.ObjectModel;
using System.Text;

namespace MeshDos
{
    public sealed partial class Session
    {
        const int ScopeCode = 8, EverywhereCode = 12;       // firmware codes from which CMD 54 [0] and [1] exist (MyMesh.cpp 56, 1977)

        /// <summary>Set by the app: the region chosen for a channel. Null = not chosen, "*" = everywhere, else a name.</summary>
        public Func<Conversation, string> ScopeOf { get; set; }

        public Func<IEnumerable<string>> KnownRegions { get; set; }

        const int MaxChannelFrames = 300;
        readonly Queue<byte[]> channelFrames = new Queue<byte[]>();      // overheard channel texts of this connection, still encrypted

        void KeepChannelFrame(byte[] f)
        {
            if (RegionKit.ChannelTextPayload(f) == null) return;
            channelFrames.Enqueue((byte[])f.Clone());
            while (channelFrames.Count > MaxChannelFrames) channelFrames.Dequeue();
        }

        /// <summary>The region a channel message was sent with, or null when that cannot be proven. The radio gives the text and, separately, the raw packets.
        /// The text is packed again the way the sender's radio did it; only a packet with exactly the same bytes is taken to be this message.</summary>
        string ProveScope(string channel, IncomingMessage m)
        {
            byte[] secret = RegionKit.OpenSecret(channel);
            if (secret == null || m.Raw == null || m.Raw.Length == 0 || channelFrames.Count == 0) return null;
            for (byte kind = 0; kind < 4; kind++)
            {
                byte[] want = RegionKit.MakeChannelText(secret, m.Timestamp, kind, m.Raw);
                foreach (byte[] f in channelFrames)
                {
                    byte[] p = RegionKit.ChannelTextPayload(f);
                    if (p.Length != want.Length) continue;
                    int diff = 0;
                    for (int i = 0; i < p.Length; i++) diff |= p[i] ^ want[i];
                    if (diff == 0) return RegionKit.PacketScope(f, KnownRegions != null ? KnownRegions() : RegionKit.Published);
                }
            }
            return null;
        }

        bool regionKnown, regionDefaultOk;
        string regionDefault;
        bool? gpsOn;
        bool scopeDirty;                                    // a region may still be set on the radio
        int scopeResets;                                    // resets waiting in the queue

        public bool RegionsSupported { get { return device != null && device.FirmwareCode >= ScopeCode; } }
        public bool RegionKnown { get { return regionKnown; } }
        public bool RegionDefaultSupported { get { return regionDefaultOk; } }
        public string RegionDefault { get { return regionDefault; } }
        public bool? GpsOn { get { return gpsOn; } }

        void ForgetExtras() { regionKnown = false; regionDefaultOk = false; regionDefault = null; gpsOn = null; scopeResets = 0; channelFrames.Clear(); }

        /// <summary>Reads what the pages need but the handshake does not: the default region and whether the GPS is on. Only questions, no changes.</summary>
        public void ReadExtras()
        {
            if (state != SessionState.Ready) return;
            int g = gen;
            // the radio keeps the last region in its memory: from a connection that broke in the middle of a message, or from a phone app
            if (RegionsSupported) { scopeDirty = true; ResetScope(PrioUser); }
            Enqueue(Mk(Proto.GetDefaultRegion(), PrioBg, Codes(28),
                delegate(byte[] f)
                {
                    if (g != gen) return true;
                    string name;
                    regionDefaultOk = !IsErr(f) && Proto.TryDefaultRegion(f, out name);
                    regionDefault = null;
                    if (regionDefaultOk) { Proto.TryDefaultRegion(f, out name); regionDefault = name; }
                    regionKnown = true;
                    Fire();
                    return true;
                },
                delegate(string t) { }));
            Enqueue(Mk(Proto.GetCustomVars(), PrioBg, Codes(21),
                delegate(byte[] f)
                {
                    if (g != gen) return true;
                    string v;
                    gpsOn = !IsErr(f) && Proto.TryCustomVar(f, "gps", out v) ? (bool?)(v == "1") : null;
                    Fire();
                    return true;
                },
                delegate(string t) { }));
        }

        void ResetScope(int prio)
        {
            int g = gen;
            scopeResets++;
            Enqueue(Mk(Proto.ScopeDefault(), prio, Codes(0),
                delegate(byte[] f)
                {
                    if (g != gen) return true;
                    scopeResets--;
                    if (f[0] == 0 && scopeResets == 0) scopeDirty = false;
                    return true;
                },
                delegate(string t) { if (g == gen) scopeResets--; }));
        }

        /// <summary>The command that has to go right before a message on this channel, or null when the radio already does the right thing. why = the message must not be sent.</summary>
        byte[] ScopeFrame(Conversation c, out string why)
        {
            why = null;
            string s = c.IsChannel && ScopeOf != null ? ScopeOf(c) : null;
            if (string.IsNullOrEmpty(s)) return null;
            if (s == "*")
            {
                if (regionKnown && regionDefault == null) return null;         // no default: the radio sends everywhere by itself
                return device != null && device.FirmwareCode >= EverywhereCode ? Proto.ScopeEverywhere() : null;
            }
            string name;
            if (!RegionKit.TryRegion(s, out name, out why)) return null;
            if (!RegionsSupported) { why = "The software on your radio is too old for regions. Update it, or choose Everywhere for this channel."; return null; }
            why = null;
            return Proto.ScopeKey(RegionKit.RegionKey(name));
        }

        /// <summary>Queues the message with its region around it: set, send, take back. The three stay together in the queue.
        /// When the region cannot be set, the message is not sent: it must not go out over other repeaters than the owner chose.</summary>
        bool EnqueueScoped(Out o, Cmd send)
        {
            string why;
            byte[] pre = ScopeFrame(o.Conv, out why);
            if (why != null) { FailOut(o, why); return false; }
            if (pre == null)
            {
                if (scopeDirty && scopeResets == 0 && RegionsSupported) ResetScope(PrioUser);
                Enqueue(send);
                return true;
            }
            const string Problem = "The region could not be set on the radio, so the message was not sent.";
            scopeDirty = true;
            bool set = false;
            Func<bool> gone = send.Cancelled;
            send.Cancelled = delegate { return !set || (gone != null && gone()); };
            Cmd first = Mk(pre, PrioUser, Codes(0),
                delegate(byte[] f)
                {
                    if (f[0] == 0) set = true;
                    else if (!o.Final) FailAttempt(o, Problem);
                    return true;
                },
                delegate(string t) { if (!o.Final) FailAttempt(o, Problem); });
            // the queue may start with the first command at once, so it must not be empty behind it
            bool was = pumping;
            pumping = true;
            try { Enqueue(first); Enqueue(send); ResetScope(PrioUser); }
            finally { pumping = was; }
            if (!was) Pump();
            return true;
        }

        /// <summary>Stores the default region on the radio (null or "*" = none).</summary>
        public void SetDefaultRegion(string region, Action<bool, string> done)
        {
            if (!NeedReady(done)) return;
            string name, why;
            if (!RegionKit.TryRegion(region, out name, out why)) { Done(done, false, why); return; }
            if (!regionKnown) { ReadExtras(); Done(done, false, "The radio has not said yet which region it uses. Try again in a moment."); return; }
            if (!regionDefaultOk) { Done(done, false, "The software on your radio is too old for a default region."); return; }
            bool none = name == "*";
            Enqueue(Mk(none ? Proto.ClearDefaultRegion() : Proto.SetDefaultRegion(name, RegionKit.RegionKey(name)), PrioUser, Codes(0),
                delegate(byte[] f)
                {
                    if (f[0] != 0) { Done(done, false, ErrText(f)); return true; }
                    regionDefault = none ? null : name; regionKnown = true;
                    Fire();
                    Done(done, true, none ? "Your radio sends everywhere again." : "Your default region is " + name + " now.");
                    return true;
                },
                delegate(string t) { Done(done, false, t); }));
        }

        // ------------------------------------------------------------------ joining and leaving channels

        /// <summary>Puts a channel on the radio. secret null: a hashtag channel or Public, whose keys follow from the name. The secret is passed along and forgotten.
        /// done gets the conversation id as text when it worked.</summary>
        public void JoinChannel(string name, byte[] secret, Action<bool, string> done)
        {
            if (!NeedReady(done)) return;
            string n = (name ?? "").Trim(), why;
            if (secret == null)
            {
                if (string.Equals(n, "Public", StringComparison.OrdinalIgnoreCase)) { n = "Public"; secret = RegionKit.PublicSecret(); }
                else
                {
                    string tag;
                    if (!RegionKit.TryHashtag(n, out tag, out why)) { Done(done, false, why); return; }
                    n = tag; secret = RegionKit.HashtagSecret(tag);
                }
            }
            else
            {
                var sb = new StringBuilder();
                foreach (char ch in n) if (!char.IsControl(ch)) sb.Append(ch);
                n = sb.ToString().Trim();
                if (n.Length == 0) { Done(done, false, "Type the name of the channel."); return; }
                if (Encoding.UTF8.GetByteCount(n) > RegionKit.MaxChannelName) { Done(done, false, "That channel name is too long."); return; }
                if (secret.Length != 16) { Done(done, false, "That key does not fit."); return; }
                secret = (byte[])secret.Clone();
            }
            foreach (Channel ch in channels) if (string.Equals(ch.Name, n, StringComparison.Ordinal)) { Done(done, false, "That channel is already on your radio."); return; }
            int max = device != null && device.MaxChannels > 0 ? Math.Min(device.MaxChannels, 64) : 8;
            // the slot it had before comes first, so that the saved messages are found again
            var slots = new List<int>();
            foreach (Conversation c in convList) if (c.IsChannel && !c.Available && c.Title == n && c.ChannelIndex >= 0 && c.ChannelIndex < max && FindChannel(c.ChannelIndex) == null) slots.Add(c.ChannelIndex);
            for (int i = 0; i < max; i++) if (FindChannel(i) == null && !slots.Contains(i)) slots.Add(i);
            JoinAt(gen, slots, 0, n, secret, done);
        }

        void JoinAt(int g, List<int> slots, int at, string name, byte[] secret, Action<bool, string> done)
        {
            if (at >= slots.Count) { Array.Clear(secret, 0, secret.Length); Done(done, false, "Every channel place on your radio is taken. Leave another channel first."); return; }
            int slot = slots[at];
            // look first: a slot that could not be read while connecting may hold a channel
            Enqueue(Mk(Proto.GetChannel(slot), PrioUser, Codes(18),
                delegate(byte[] f)
                {
                    if (g != gen) { Done(done, false, "The connection ended."); return true; }
                    Channel there;
                    if (f[0] != 18 || !Proto.TryChannel(f, out there) || there.Index != slot || !string.IsNullOrEmpty(there.Name)) { JoinAt(g, slots, at + 1, name, secret, done); return true; }
                    byte[] frame = Proto.SetChannel(slot, name, secret);
                    Array.Clear(secret, 0, secret.Length);
                    Enqueue(Mk(frame, PrioUser, Codes(0),
                        delegate(byte[] r)
                        {
                            if (r[0] != 0) { Done(done, false, ErrText(r)); return true; }
                            var list = new List<Channel>(channels);
                            var ch = new Channel(); ch.Index = slot; ch.Name = name;
                            list.Add(ch);
                            ApplyChannels(list);
                            Done(done, true, ch.ConversationId);
                            return true;
                        },
                        delegate(string t) { Done(done, false, t); }));
                    return true;
                },
                delegate(string t) { Array.Clear(secret, 0, secret.Length); Done(done, false, t); }));
        }

        /// <summary>Takes a channel off the radio (empty name and key, as the protocol document says). Saved messages stay on this PC.</summary>
        public void LeaveChannel(Conversation c, Action<bool, string> done)
        {
            if (!NeedReady(done)) return;
            Channel mine = c == null || !c.IsChannel ? null : FindChannel(c.ChannelIndex);
            if (mine == null || mine.ConversationId != c.Id) { Done(done, false, "That channel is not on your radio."); return; }
            int g = gen, slot = mine.Index;
            string name = mine.Name;
            Enqueue(Mk(Proto.GetChannel(slot), PrioUser, Codes(18),
                delegate(byte[] f)
                {
                    Channel there;
                    if (g != gen) { Done(done, false, "The connection ended."); return true; }
                    if (f[0] != 18 || !Proto.TryChannel(f, out there) || there.Index != slot || there.Name != name)
                    { Done(done, false, "The channels on your radio have changed. Connect again and try once more."); return true; }
                    Enqueue(Mk(Proto.SetChannel(slot, "", new byte[16]), PrioUser, Codes(0),
                        delegate(byte[] r)
                        {
                            if (r[0] != 0) { Done(done, false, ErrText(r)); return true; }
                            var list = new List<Channel>();
                            foreach (Channel ch in channels) if (ch.Index != slot) list.Add(ch);
                            ApplyChannels(list);
                            Done(done, true, name + " is off your radio. Your saved messages are still here.");
                            return true;
                        },
                        delegate(string t) { Done(done, false, t); }));
                    return true;
                },
                delegate(string t) { Done(done, false, t); }));
        }

        // ------------------------------------------------------------------ the place of this radio

        /// <summary>0,0 clears the location.</summary>
        public void SetLocation(int latE6, int lonE6, Action<bool, string> done)
        {
            if (!NeedReady(done)) return;
            if (latE6 < -90000000 || latE6 > 90000000 || lonE6 < -180000000 || lonE6 > 180000000) { Done(done, false, "That is not a place on the earth."); return; }
            bool none = latE6 == 0 && lonE6 == 0;
            Enqueue(Mk(Proto.SetLocation(latE6, lonE6), PrioUser, Codes(0),
                delegate(byte[] f)
                {
                    if (f[0] != 0) { Done(done, false, ErrText(f)); return true; }
                    if (self != null) { self.LatE6 = latE6; self.LonE6 = lonE6; }
                    Fire();
                    Done(done, true, none ? "The location is cleared." : "The location is saved on your radio.");
                    return true;
                },
                delegate(string t) { Done(done, false, t); }));
        }

        public void ShareLocation(bool on, Action<bool, string> done)
        {
            if (!NeedReady(done)) return;
            if (self == null) { Done(done, false, "Not connected."); return; }
            byte policy = (byte)(on ? 1 : 0);
            Enqueue(Mk(Proto.SetOtherParams(self.ManualAdd, self.TelemetryModes, policy, self.MultiAcks), PrioUser, Codes(0),
                delegate(byte[] f)
                {
                    if (f[0] != 0) { Done(done, false, ErrText(f)); return true; }
                    if (self != null) self.AdvertLocPolicy = policy;
                    Fire();
                    Done(done, true, on ? "Your location goes out with your next announcement." : "Your location stays private from now on.");
                    return true;
                },
                delegate(string t) { Done(done, false, t); }));
        }
    }
}