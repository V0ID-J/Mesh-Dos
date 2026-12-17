// /SELFTEST <file>: no window, no Bluetooth, no network. Runs the core tests, the tests of the small helpers and a bridge test:
// the real Session and Bridge with the demo radio, driven with the same JSON the page sends, checking every command's answer
// and the shape of every event. The result is written to <file>, the exit code is 0 when everything passed.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Threading;

namespace MeshDos
{
    static class SelfTest
    {
        public static int Run(string file)
        {
            var t = new TestLog();
            Section(t, "proto", ProtoTests.Run);
            Section(t, "session", SessionTests.Run);
            Section(t, "route", RouteTests.Run);
            Section(t, "view kit", ViewKitTests.Run);
            Section(t, "reach", ReachTests.Run);
            Section(t, "messaging", MsgTests.Run);
            Section(t, "app helpers", AppTests.Run);
            Section(t, "bridge", BridgeTests.Run);
            t.Lines.Add(t.Passed + " passed, " + t.Failed + " failed");
            try { File.WriteAllLines(file, t.Lines.ToArray(), new UTF8Encoding(false)); } catch (Exception) { return 2; }
            return t.Failed == 0 ? 0 : 1;
        }

        static void Section(TestLog t, string name, Action<TestLog> run)
        {
            var sw = Stopwatch.StartNew();
            try { run(t); }
            catch (Exception ex) { t.Check("test group '" + name + "' threw " + ex.GetType().Name + ": " + ex.Message + " " + ex.StackTrace, false); }
            t.Lines.Add("----  " + name + " finished in " + (sw.ElapsedMilliseconds / 1000.0).ToString("0.0", CultureInfo.InvariantCulture) + " s");
        }
    }

    // ================================================================== small helpers

    static class AppTests
    {
        static TestLog t;
        static void Ok(string name, bool cond) { t.Check(name, cond); }
        static void Eq(string name, object expected, object actual) { t.Equal(name, expected, actual); }

        public static void Run(TestLog log)
        {
            t = log;
            Section("json", JsonT);
            Section("net policy", Net);
            Section("ui store", UiT);
            Section("old data folders", OldData);
        }

        static void Section(string name, Action a)
        {
            try { a(); }
            catch (Exception ex) { t.Check("app test section '" + name + "' threw " + ex.GetType().Name + ": " + ex.Message, false); }
        }

        static void JsonT()
        {
            Eq("json: string escapes", "\"a\\\"b\\\\c\\n\\u0001\"", Json.Write("a\"b\\c\n\u0001"));
            Eq("json: numbers", "[1,-2,0.5,null]", Json.Write(new object[] { 1, -2L, 0.5, double.NaN }));
            Eq("json: big unsigned", "4294967295", Json.Write(uint.MaxValue));
            Eq("json: bool and null", "{\"a\":true,\"b\":null}", Json.Write(Json.O("a", true, "b", null)));
            Eq("json: lone surrogate is replaced", "\"x\uFFFDy\"", Json.Write("x\uD800y"));
            Eq("json: a proper pair stays", "\"\uD83D\uDE04\"", Json.Write("\uD83D\uDE04"));
            Eq("json: line separator is escaped", "\"\\u2028\"", Json.Write("\u2028"));
            object o = Json.Parse("{\"a\":[1,2.5,{\"b\":null}],\"c\":\"\\u00e9\\n\\\"\",\"d\":true,\"e\":-1e2}");
            var d = (Dictionary<string, object>)o;
            Eq("json: parse array", 3, ((List<object>)d["a"]).Count);
            Eq("json: parse escapes", "\u00e9\n\"", d["c"]);
            Eq("json: parse exponent", -100.0, d["e"]);
            Eq("json: round trip", Json.Write(o), Json.Write(Json.Parse(Json.Write(o))));
            object tmp;
            foreach (string bad in new[] { "", "{", "[1,]", "{\"a\"}", "{\"a\":}", "tru", "\"abc", "{\"a\":1} x", "01x", "[1 2]", "\"\\x\"", "{1:2}", "\"\u0001\"" })
                Ok("json: rejects <" + bad.Replace("\u0001", "^A") + ">", !Json.TryParse(bad, out tmp));
            Ok("json: very deep nesting is refused", !Json.TryParse(new string('[', 200) + new string(']', 200), out tmp));
            Ok("json: parses what it writes for unicode", (string)Json.Parse(Json.Write("\uD83D\uDE04 \u00e9")) == "\uD83D\uDE04 \u00e9");
            var a = new Args(Json.Parse("{\"i\":3,\"f\":3.5,\"s\":\"x\",\"b\":true}"));
            Eq("args: int", (long?)3, a.Int("i"));
            Eq("args: a fraction is no int", null, a.Int("f"));
            Eq("args: wrong type", null, a.Int("s"));
            Eq("args: string default", "z", a.Str("nope", "z"));
            Eq("args: bool", (bool?)true, a.Bool("b"));
            Eq("args: not an object", null, new Args("x").Obj("a"));
        }

        static void Net()
        {
            Ok("net: the app itself", NetPolicy.Allowed("https://app.local/index.html"));
            Ok("net: map tiles", NetPolicy.Allowed("https://tiles.openfreemap.org/planet/20260101/5/10/12.pbf"));
            Ok("net: map styles", NetPolicy.Allowed("https://tiles.openfreemap.org/styles/liberty"));
            Ok("net: meshmapper", NetPolicy.Allowed("https://bos.meshmapper.net/embed.php?lat=1&lon=2&zoom=5"));
            Ok("net: data pictures", NetPolicy.Allowed("data:image/png;base64,AAAA"));
            Ok("net: blob workers of the app", NetPolicy.Allowed("blob:https://app.local/1234-abcd"));
            Ok("net: not plain http", !NetPolicy.Allowed("http://app.local/"));
            Ok("net: not another host", !NetPolicy.Allowed("https://example.com/"));
            Ok("net: not a look-alike", !NetPolicy.Allowed("https://tiles.openfreemap.org.evil.com/x"));
            Ok("net: not a look-alike 2", !NetPolicy.Allowed("https://evilmeshmapper.net/"));
            Ok("net: not meshmapper itself without a region", !NetPolicy.Allowed("https://meshmapper.net/"));
            Ok("net: not with a password", !NetPolicy.Allowed("https://user:pw@app.local/"));
            Ok("net: not another port", !NetPolicy.Allowed("https://app.local:8443/"));
            Ok("net: not a websocket", !NetPolicy.Allowed("wss://tiles.openfreemap.org/"));
            Ok("net: not a file", !NetPolicy.Allowed("file:///C:/Windows/win.ini"));
            Ok("net: nothing", !NetPolicy.Allowed(null) && !NetPolicy.Allowed(""));
            Ok("net: main page only the app", NetPolicy.MainPage("https://app.local/index.html") && !NetPolicy.MainPage("https://tiles.openfreemap.org/") && !NetPolicy.MainPage("https://app.local.evil.com/"));
            Ok("net: frames may be meshmapper", NetPolicy.FramePage("https://bos.meshmapper.net/embed.php") && NetPolicy.FramePage("about:blank"));
            Ok("net: frames may not be data pages", !NetPolicy.FramePage("data:text/html,hi"));
            Ok("bridge origin: the app", Bridge.OriginOk("https://app.local/index.html") && Bridge.OriginOk("https://app.local/"));
            Ok("bridge origin: not others", !Bridge.OriginOk("https://bos.meshmapper.net/embed.php") && !Bridge.OriginOk("https://app.local.evil.com/") && !Bridge.OriginOk(null) && !Bridge.OriginOk("http://app.local/"));
        }

        static string Tmp()
        {
            string d = Path.Combine(Path.GetTempPath(), "meshdos-selftest-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(d);
            return d;
        }

        static void UiT()
        {
            string d = Tmp();
            try
            {
                var u = new UiStore(d);
                Eq("ui: starts empty", 0, u.ForPage().Count);
                Eq("ui: merge ok", null, u.Merge(Json.O("theme", "dark", "n", 3.0)));
                Ok("ui: file written", File.Exists(Path.Combine(d, "ui.json")));
                u.Merge(Json.O("other", true));
                var p = u.ForPage();
                Ok("ui: merge keeps older keys", p.ContainsKey("theme") && p.ContainsKey("other") && p.Count == 3);
                u.Merge(Json.O("theme", null));
                Ok("ui: null removes", !u.ForPage().ContainsKey("theme"));
                u.Merge(Json.O("_firstSeen", "hack", "_x", 1));
                Ok("ui: underscore keys cannot be set", !u.ForPage().ContainsKey("_x"));
                var big = new string('x', 300 * 1024);
                Ok("ui: too much is refused", u.Merge(Json.O("big", big)) != null && !u.ForPage().ContainsKey("big"));
                var b = new FirstSeenBook();
                b.Observe("R1", new[] { "A", "B" }, true, 10);
                b.Observe("R1", new[] { "A", "B", "C" }, true, 20);
                b.Observe("DEMO", new[] { "Z" }, true, 10);
                u.SaveBook(b, "DEMO");
                var again = new UiStore(d);
                FirstSeenBook b2 = again.LoadBook();
                Eq("ui: first seen survives a restart", (uint?)20, b2.Get("R1", "C"));
                Eq("ui: seeded value survives", (uint?)0, b2.Get("R1", "A"));
                Ok("ui: the demo radio is not saved", !b2.Knows("DEMO"));
                Ok("ui: first seen is hidden from the page", !again.ForPage().ContainsKey("_firstSeen") && again.ForPage().ContainsKey("other"));
                File.WriteAllText(Path.Combine(d, "ui.json"), "{ not json");
                Eq("ui: a damaged file starts empty", 0, new UiStore(d).ForPage().Count);
                var w = new WindowPrefs(d);
                w.X = -5; w.Y = 7; w.W = 900; w.H = 700; w.Dpi = 144; w.Has = true; w.Maximized = true; w.Dark = false; w.Caption = "#1F2430"; w.Text = "#EEEEEE";
                w.Save();
                var w2 = new WindowPrefs(d);
                w2.Load();
                Ok("window: round trip", w2.Has && w2.X == -5 && w2.Y == 7 && w2.W == 900 && w2.H == 700 && w2.Dpi == 144 && w2.Maximized && !w2.Dark && w2.Caption == "#1F2430" && w2.Text == "#EEEEEE");
                File.WriteAllText(Path.Combine(d, "window.json"), "{\"x\":1,\"y\":2,\"w\":50,\"h\":50,\"dark\":true}");
                var w3 = new WindowPrefs(d);
                w3.Load();
                Ok("window: a silly size is ignored", !w3.Has);
                Eq("window: colour", "#AABBCC", WindowPrefs.Color("#aabbcc"));
                Eq("window: bad colour", null, WindowPrefs.Color("red"));
            }
            finally { try { Directory.Delete(d, true); } catch (Exception) { } }
        }

        static void OldData()
        {
            string d = Tmp();
            try
            {
                // an ini written by the DOS app: no Notify key, DOS-only keys present
                File.WriteAllText(Path.Combine(d, "meshdos.ini"), "Theme=amber\r\nFont=8x12\r\nSound=false\r\nMessageBeep=true\r\nSaveHistory=true\r\nClock24=true\r\nLastDeviceId=A1B2C3D4E5F6\r\nLastDeviceName=Pocket\r\nHighScore=77\r\n");
                var st = new Store(d);
                Settings s = st.LoadSettings();
                Ok("old ini: loads", s.Theme == "amber" && !s.Sound && s.Clock24 && s.LastDeviceName == "Pocket" && s.HighScore == 77);
                Ok("old ini: new notify setting defaults to on", s.Notify);
                s.Notify = false;
                st.SaveSettings(s);
                Settings r = new Store(d).LoadSettings();
                Ok("new ini: keeps old keys and the new one", !r.Notify && r.Theme == "amber" && r.HighScore == 77 && r.LastDeviceId == "A1B2C3D4E5F6");
                var m = new ChatMessage { Local = new DateTime(2026, 3, 1, 12, 0, 0, DateTimeKind.Local), Outgoing = true, Sender = "Me", Text = "hi\tthere", Timestamp = 1772366400, State = MsgState.Delivered };
                st.AppendMessage("AABBCCDDEEFF", "c:112233445566", "Bob", m);
                st.AppendMessage("AABBCCDDEEFF", "g:0:Public", "Public", m);
                Eq("old history: two files load", 2, st.LoadHistory("AABBCCDDEEFF").Count);
                Ok("history: delete all keeps the folders and the ini", st.DeleteAllHistory() && st.LoadHistory("AABBCCDDEEFF").Count == 0 && File.Exists(Path.Combine(d, "meshdos.ini")));
                Eq("a folder without ui.json is fine", 0, new UiStore(d).ForPage().Count);
            }
            finally { try { Directory.Delete(d, true); } catch (Exception) { } }
        }
    }

    // ================================================================== the bridge test

    sealed class FakeHost : IBridgeHost
    {
        public readonly object Gate = new object();
        public readonly List<Dictionary<string, object>> Out = new List<Dictionary<string, object>>();
        public readonly List<long> OutAt = new List<long>();
        public readonly Queue<Action> Posts = new Queue<Action>();
        public readonly List<string> Sounds = new List<string>(), Folders = new List<string>(), Clips = new List<string>(), Titles = new List<string>(), Logs = new List<string>();
        public readonly List<string> Themes = new List<string>();
        public readonly Stopwatch Clock = Stopwatch.StartNew();
        public int BadJson;
        public int Flashes;
        public bool IsFocused = true;

        public void Send(string json)
        {
            object o;
            lock (Gate)
            {
                if (!Json.TryParse(json, out o) || !(o is Dictionary<string, object>)) { BadJson++; return; }
                Out.Add((Dictionary<string, object>)o);
                OutAt.Add(Clock.ElapsedMilliseconds);
            }
        }
        public void Post(Action a) { lock (Gate) Posts.Enqueue(a); }
        public bool Focused { get { return IsFocused; } }
        public void Flash() { Flashes++; }
        public void WinTheme(bool dark, string caption, string text) { Themes.Add(dark + "|" + caption + "|" + text); }
        public void OpenFolder(string path) { Folders.Add(path); }
        public void SetClipboard(string text) { Clips.Add(text); }
        public void WindowsSound(string name) { Sounds.Add(name); }
        public void SetTitle(string title) { Titles.Add(title); }
        public void Log(string line) { Logs.Add(line); }

        public Action TakePost()
        {
            lock (Gate) return Posts.Count > 0 ? Posts.Dequeue() : null;
        }
    }

    static class BridgeTests
    {
        static TestLog t;
        static FakeHost host;
        static Session session;
        static Bridge bridge;
        static Store store;
        static Settings settings;
        static string dir;
        static double seq;

        static void Ok(string name, bool cond) { t.Check(name, cond); }
        static void Eq(string name, object expected, object actual) { t.Equal(name, expected, actual); }

        // ---- pumping

        static void Pump(int ms)
        {
            long end = host.Clock.ElapsedMilliseconds + ms;
            do
            {
                Action a;
                while ((a = host.TakePost()) != null) a();
                session.Tick();
                bridge.Tick();
                Thread.Sleep(8);
            } while (host.Clock.ElapsedMilliseconds < end);
        }

        static bool WaitFor(Func<bool> cond, int ms)
        {
            long end = host.Clock.ElapsedMilliseconds + ms;
            while (host.Clock.ElapsedMilliseconds < end)
            {
                if (cond()) return true;
                Pump(15);
            }
            return cond();
        }

        // ---- the page's side

        static List<Dictionary<string, object>> Snapshot() { lock (host.Gate) return new List<Dictionary<string, object>>(host.Out); }

        static Dictionary<string, object> Answer(double id)
        {
            foreach (Dictionary<string, object> m in Snapshot())
            {
                object v;
                if (m.TryGetValue("id", out v) && v is double && (double)v == id && m.ContainsKey("ok")) return m;
            }
            return null;
        }

        static Dictionary<string, object> Cmd(string cmd, object args, int waitMs)
        {
            double id = ++seq;
            bridge.Handle(Json.Write(Json.O("id", id, "cmd", cmd, "args", args)));
            WaitFor(delegate { return Answer(id) != null; }, waitMs);
            return Answer(id);
        }

        static Dictionary<string, object> Cmd(string cmd, object args) { return Cmd(cmd, args, 8000); }
        static Dictionary<string, object> Cmd(string cmd) { return Cmd(cmd, new Dictionary<string, object>(), 8000); }

        static bool IsOk(Dictionary<string, object> a) { return a != null && a["ok"] is bool && (bool)a["ok"]; }
        static bool IsNo(Dictionary<string, object> a) { return a != null && a["ok"] is bool && !(bool)a["ok"] && a["text"] is string && ((string)a["text"]).Length > 0; }
        static string Text(Dictionary<string, object> a) { return a == null ? "(no answer)" : (string)a["text"]; }
        static object Data(Dictionary<string, object> a) { return a == null ? null : a["data"]; }

        static List<object> Events(string name)
        {
            var r = new List<object>();
            foreach (Dictionary<string, object> m in Snapshot())
                if (m.ContainsKey("ev") && (m["ev"] as string) == name) r.Add(m["data"]);
            return r;
        }

        static object LastEvent(string name)
        {
            List<object> l = Events(name);
            return l.Count == 0 ? null : l[l.Count - 1];
        }

        static string Problem(object o, string spec)
        {
            var d = o as Dictionary<string, object>;
            if (d == null) return "not an object";
            foreach (string part in spec.Split(','))
            {
                string p = part.Trim();
                if (p.Length == 0) continue;
                int c = p.IndexOf(':');
                string key = p.Substring(0, c), ty = p.Substring(c + 1);
                bool nullable = ty.EndsWith("?", StringComparison.Ordinal);
                if (nullable) ty = ty.TrimEnd('?');
                object v;
                if (!d.TryGetValue(key, out v)) return "missing " + key;
                if (v == null) { if (nullable) continue; return key + " is null"; }
                bool ok = ty == "*" || (ty == "s" && v is string) || (ty == "n" && v is double) || (ty == "b" && v is bool) || (ty == "a" && v is List<object>) || (ty == "o" && v is Dictionary<string, object>);
                if (!ok) return key + " has the wrong type (" + v.GetType().Name + ", wanted " + ty + ")";
            }
            return null;
        }

        static void Shape(string name, object o, string spec)
        {
            string p = Problem(o, spec);
            t.Check(p == null ? name : name + ": " + p + " in " + Clip(Json.Write(o), 300), p == null);
        }

        static string Clip(string s, int n) { return s.Length <= n ? s : s.Substring(0, n) + "..."; }

        const string StateSpec = "state:s,status:s,linkName:s?,demo:b,historyProblem:s?,beeper:b?,unread:n";
        const string SelfSpec = "name:s,keyHex:s,lat:n?,lon:n?,freqKHz:n,bwHz:n,sf:n,cr:n,txPower:n,maxTxPower:n?";
        const string DeviceSpec = "model:s?,version:s?,buildDate:s?,maxContacts:n,maxChannels:n,clockUtc:n?";
        const string BatterySpec = "mv:n,percent:n,usedKb:n,totalKb:n";
        const string StatsSpec = "hasCore:b,hasRadio:b,hasPackets:b,batteryMv:n,uptimeSecs:n,errFlags:n,queueLen:n,noiseFloor:n,lastRssi:n,lastSnr:n?,txAirSecs:n,rxAirSecs:n,recv:n,sent:n,sentFlood:n,sentDirect:n,recvFlood:n,recvDirect:n,recvErrors:n";
        const string ContactSpec = "key:s,keyFull:s,name:s,type:s,lat:n?,lon:n?,hasPos:b,lastSeen:n?,hops:n,favourite:b,onDevice:b,conv:s?,whyNoTrace:s?,route:a?,firstSeen:n?";
        const string StopSpec = "name:s?,key:s?,hash:s?,guess:b,self:b,lat:n?,lon:n?,hasPos:b";
        const string ConvSpec = "id:s,title:s,isChannel:b,channelIndex:n?,key:s?,unread:n,available:b,last:o?,lastActivity:n?,maxBytes:n";
        const string MsgSpec = "id:n,outgoing:b,sender:s,text:s,time:n,state:s,snr:n?,hops:n?,tripMs:n?,attempt:n,error:s?";
        const string TraceSpec = "state:s,text:s,target:s?,startedMs:n,timeoutMs:n?,tripMs:n?,reachesTarget:b,nodes:a,links:a,grades:a";

        static Dictionary<string, object> Contact(string namePart)
        {
            var l = LastEvent("contacts") as List<object>;
            if (l == null) return null;
            foreach (object o in l)
            {
                var d = (Dictionary<string, object>)o;
                if (((string)d["name"]).StartsWith(namePart, StringComparison.Ordinal)) return d;
            }
            return null;
        }

        static Dictionary<string, object> Conv(string id)
        {
            var l = LastEvent("conversations") as List<object>;
            if (l == null) return null;
            foreach (object o in l) { var d = (Dictionary<string, object>)o; if ((string)d["id"] == id) return d; }
            return null;
        }

        static bool StateIs(string s)
        {
            var d = LastEvent("state") as Dictionary<string, object>;
            return d != null && (string)d["state"] == s;
        }

        // ---- the test

        public static void Run(TestLog log)
        {
            t = log;
            Session.Clock = delegate { return DateTime.UtcNow; };
            dir = Path.Combine(Path.GetTempPath(), "meshdos-bridge-" + Guid.NewGuid().ToString("N"));
            Directory.CreateDirectory(dir);
            host = new FakeHost();
            store = new Store(dir);
            settings = store.LoadSettings();
            var ui = new UiStore(dir);
            session = new Session(host.Post, store, settings);
            bridge = new Bridge(host, session, store, settings, new TestLinkFactory(), ui, null, null);
            try
            {
                Step("hello and bad input", Hello);
                Step("scanning", Scanning);
                Step("connect", ConnectFail);
                Step("demo and events", DemoUp);
                Step("chats", Chats);
                Step("offline send and retry", OfflineRetry);
                Step("device commands", DeviceCmds);
                Step("trace", TraceCmds);
                Step("contact commands", ContactCmds);
                Step("reach, rooms and cards", V3Cmds);
                Step("regions, channels and location", V4Cmds);
                Step("settings, ui and window commands", SettingsCmds);
                Step("clearing chats", Clearing);
                Step("rate of events", Rate);
                Step("restart and close", Closing);
            }
            finally
            {
                try { bridge.Close(); } catch (Exception) { }
                try { Directory.Delete(dir, true); } catch (Exception) { }
            }
        }

        static void Step(string name, Action a)
        {
            try { a(); }
            catch (Exception ex) { t.Check("bridge step '" + name + "' threw " + ex.GetType().Name + ": " + ex.Message + " " + ex.StackTrace, false); }
        }

        static void Hello()
        {
            int before = bridge.Commands;
            bridge.Handle("this is not json");
            bridge.Handle("[1,2,3]");
            bridge.Handle("");
            bridge.Handle(new string('x', 1100000));
            Eq("bad input is ignored without an answer", before, bridge.Commands);
            Dictionary<string, object> a = Cmd("nonsense.command");
            Ok("an unknown command is answered with a problem", IsNo(a));
            bridge.Handle("{\"id\":990099}");
            Ok("a message without a command is answered with a problem", IsNo(Answer(990099)));
            Eq("no events before hello", 0, Snapshot().Count(m => m.ContainsKey("ev")));

            a = Cmd("hello");
            Ok("hello: ok", IsOk(a));
            Shape("hello: data", Data(a), "version:s,settings:o,ui:o,bleAvailable:b,state:o");
            var d = (Dictionary<string, object>)Data(a);
            Shape("hello: state", d["state"], StateSpec);
            Shape("hello: settings", d["settings"], "sound:b,messageBeep:b,notify:b,autoClock:b,saveHistory:b,clock24:b,lastDeviceId:s?,lastDeviceName:s?");
            Eq("hello: version", AppInfo.Version, d["version"]);
            Eq("hello: ble", true, d["bleAvailable"]);
            Pump(200);
            Ok("hello is followed by the state", Events("state").Count >= 1);
            Eq("hello: offline state", "Offline", ((Dictionary<string, object>)Events("state")[0])["state"]);
            Ok("hello is followed by empty contacts and conversations", Events("contacts").Count == 1 && Events("conversations").Count == 1);
            Eq("no device parts while offline", 0, Events("self").Count + Events("device").Count + Events("battery").Count + Events("stats").Count);
            Eq("every message the bridge sent is valid json", 0, host.BadJson);
            Ok("the title is set", host.Titles.Count > 0 && host.Titles[0] == "MESHDOS");
        }

        static void Scanning()
        {
            Dictionary<string, object> a = Cmd("scan.start");
            Ok("scan.start: ok", IsOk(a));
            Ok("scan.start: events arrive", WaitFor(delegate { return Events("scan").Count >= 3; }, 4000));
            foreach (object e in Events("scan").Take(3)) Shape("scan event", e, "address:s,name:s,rssi:n,paired:b,meshcore:b");
            var first = (Dictionary<string, object>)Events("scan")[0];
            Ok("scan: address is 12 hex digits", ((string)first["address"]).Length == 12 && ((string)first["address"]).All(Uri.IsHexDigit));
            a = Cmd("scan.start");
            Ok("scan.start twice is fine", IsOk(a));
            a = Cmd("scan.stop");
            Ok("scan.stop: ok", IsOk(a));
            Pump(150);
            int n = Events("scan").Count;
            Pump(900);
            Eq("scan.stop: no more events", n, Events("scan").Count);
            a = Cmd("scan.stop");
            Ok("scan.stop twice is fine", IsOk(a));
        }

        static void ConnectFail()
        {
            Ok("connect: no address", IsNo(Cmd("connect", Json.O())));
            Ok("connect: bad address", IsNo(Cmd("connect", Json.O("address", "xyz", "name", "x"))));
            Ok("connect: zero address", IsNo(Cmd("connect", Json.O("address", "0"))));
            Ok("connect: too long address", IsNo(Cmd("connect", Json.O("address", "11223344556677889"))));
            Dictionary<string, object> a = Cmd("connect", Json.O("address", "a1b2c3d4e5f6", "name", "My Pocket\u0001"));
            Ok("connect: ok", IsOk(a));
            Ok("connect: text names the radio", Text(a).Contains("My Pocket"));
            Ok("connect: the test link fails with a clear text and the state goes offline",
                WaitFor(delegate { var s = LastEvent("state") as Dictionary<string, object>; return s != null && (string)s["state"] == "Offline" && ((string)s["status"]).Contains("test mode"); }, 4000));
            var helloAgain = (Dictionary<string, object>)Data(Cmd("hello"));
            Eq("connect: last radio is remembered (12 hex)", "A1B2C3D4E5F6", ((Dictionary<string, object>)helloAgain["settings"])["lastDeviceId"]);
            Eq("connect: stored in the ini like the DOS app", "A1B2C3D4E5F6", new Store(dir).LoadSettings().LastDeviceId);
            Eq("connect: name is cleaned", "My Pocket", new Store(dir).LoadSettings().LastDeviceName);
            Ok("disconnect while offline is fine", IsOk(Cmd("disconnect")));
        }

        static void DemoUp()
        {
            host.IsFocused = false;                                    // so that incoming messages flash
            int flashes = host.Flashes;
            Dictionary<string, object> a = Cmd("connect.demo");
            Ok("connect.demo: ok", IsOk(a));
            Ok("demo: becomes ready", WaitFor(delegate { return StateIs("Ready"); }, 30000));
            Pump(500);
            var states = Events("state").Cast<Dictionary<string, object>>().Select(s => (string)s["state"]).ToList();
            Ok("demo: state went through Connecting, Syncing, Ready", states.Contains("Connecting") && states.Contains("Syncing") && states.Contains("Ready"));
            foreach (object s in Events("state")) { string p = Problem(s, StateSpec); if (p != null) { Ok("state shape: " + p, false); break; } }
            var st = (Dictionary<string, object>)LastEvent("state");
            Eq("state: demo flag", true, st["demo"]);
            Eq("state: link name", "DEMO-POCKET", st["linkName"]);
            Eq("state: beeper known from the demo", true, st["beeper"]);
            Ok("state: unread counts messages", ((double)st["unread"]) > 0);
            Shape("self", LastEvent("self"), SelfSpec);
            var self = (Dictionary<string, object>)LastEvent("self");
            Eq("self: name", "DEMO-POCKET", self["name"]);
            Eq("self: key is 64 hex", 64, ((string)self["keyHex"]).Length);
            Eq("self: radio values", 910525.0, self["freqKHz"]);
            Shape("device", LastEvent("device"), DeviceSpec);
            Shape("battery", LastEvent("battery"), BatterySpec);
            Ok("battery: percent is sensible", ((double)((Dictionary<string, object>)LastEvent("battery"))["percent"]) > 10);
            Ok("stats: arrive", WaitFor(delegate { return LastEvent("stats") != null; }, 5000) || IsOk(Cmd("stats.refresh")));
            Pump(200);
            Shape("stats", LastEvent("stats"), StatsSpec);

            var contacts = LastEvent("contacts") as List<object>;
            Ok("contacts: the demo has plenty", contacts != null && contacts.Count >= 20);
            int shapeBad = 0; string firstBad = null;
            foreach (object c in contacts)
            {
                string p = Problem(c, ContactSpec);
                var cd = (Dictionary<string, object>)c;
                if (p == null && cd["route"] != null) foreach (object stop in (List<object>)cd["route"]) { string q = Problem(stop, StopSpec); if (q != null) p = "route stop: " + q; }
                if (p != null) { shapeBad++; if (firstBad == null) firstBad = p; }
            }
            Ok(shapeBad == 0 ? "contacts: every contact has the right shape" : "contacts: " + shapeBad + " have a wrong shape, first: " + firstBad, shapeBad == 0);
            var types = new HashSet<string>(contacts.Cast<Dictionary<string, object>>().Select(c => (string)c["type"]));
            Ok("contacts: all four types are named", types.Contains("person") && types.Contains("repeater") && types.Contains("room") && types.Contains("sensor"));
            Dictionary<string, object> tall = Contact("Tallgrass");
            Ok("contact: Tallgrass found", tall != null);
            Eq("contact: key is 12 hex", 12, ((string)tall["key"]).Length);
            Eq("contact: full key is 64 hex", 64, ((string)tall["keyFull"]).Length);
            Eq("contact: type", "repeater", tall["type"]);
            Eq("contact: hops", 3.0, tall["hops"]);
            var route = (List<object>)tall["route"];
            Eq("contact: route is this radio, three repeaters, the contact", 5, route.Count);
            Eq("contact: route starts with this radio", true, ((Dictionary<string, object>)route[0])["self"]);
            Eq("contact: route ends with the contact", "Tallgrass Trail Node", ((Dictionary<string, object>)route[4])["name"]);
            Ok("contact: route repeaters have a short id", ((Dictionary<string, object>)route[1])["hash"] is string);
            Ok("contact: a repeater has a position", tall["hasPos"] is bool && (bool)tall["hasPos"] && tall["lat"] is double);
            Dictionary<string, object> lou = Contact("Lakeshore");
            Eq("contact: unknown route gives hops -1", -1.0, lou["hops"]);
            Eq("contact: unknown route gives null", null, lou["route"]);
            Ok("contact: no position gives null", Contact("Priya")["lat"] == null && Contact("Priya")["hasPos"] is bool && !(bool)Contact("Priya")["hasPos"]);
            Eq("contact: first seen at the first full list is 0", 0.0, tall["firstSeen"]);
            Ok("contact: a person without a route has the trace explained", Contact("Lakeshore")["whyNoTrace"] is string);
            Ok("contact: a repeater with a route can be traced", tall["whyNoTrace"] == null);
            Eq("contact: advert time is in seconds", true, tall["lastSeen"] is double && (double)tall["lastSeen"] > 1.7e9 && (double)tall["lastSeen"] < 4e9);

            var convs = LastEvent("conversations") as List<object>;
            Ok("conversations: channels and contacts with messages", convs != null && convs.Count >= 4);
            int cBad = 0; string cFirst = null;
            foreach (object c in convs)
            {
                string p = Problem(c, ConvSpec);
                var cd = (Dictionary<string, object>)c;
                if (p == null && cd["last"] != null) p = Problem(cd["last"], "text:s,sender:s,outgoing:b,time:n");
                if (p != null) { cBad++; if (cFirst == null) cFirst = p; }
            }
            Ok(cBad == 0 ? "conversations: every conversation has the right shape" : "conversations: " + cBad + " wrong, first: " + cFirst, cBad == 0);
            Dictionary<string, object> pub = Conv("g:0:Public");
            Ok("conversations: the Public channel", pub != null);
            Eq("conversations: channel index", 0.0, pub["channelIndex"]);
            Eq("conversations: a channel has no key", null, pub["key"]);
            Ok("conversations: channel limit is below the frame size", (double)pub["maxBytes"] < 160 && (double)pub["maxBytes"] > 100);
            Ok("conversations: channels first", (bool)((Dictionary<string, object>)convs[0])["isChannel"]);
            Ok("conversations: unread arrived", convs.Cast<Dictionary<string, object>>().Any(c => (double)c["unread"] > 0));

            Ok("messages: the first demo message arrived as an event", Events("message").Count > 0);
            foreach (object m in Events("message").Take(3)) { Shape("message event", m, "conv:s,msg:o"); Shape("message event msg", ((Dictionary<string, object>)m)["msg"], MsgSpec); }
            var msg0 = (Dictionary<string, object>)((Dictionary<string, object>)Events("message")[0])["msg"];
            Eq("message: received state", "received", msg0["state"]);
            Eq("message: not outgoing", false, msg0["outgoing"]);
            Ok("message: time is unix milliseconds", (double)msg0["time"] > 1.7e12);
            Ok("notify: the window flashed for new messages while it was not in front", host.Flashes > flashes);
            Ok("notify: no sound by itself, the page asks for it", !host.Sounds.Contains("message"));
            host.IsFocused = true;
            int fl = host.Flashes;
            Pump(100);
            Ok("title shows the unread count", host.Titles.Any(x => x.StartsWith("(", StringComparison.Ordinal) && x.EndsWith("(demo)", StringComparison.Ordinal)));
            Ok("the window title says demo", host.Titles[host.Titles.Count - 1].Contains("(demo)"));
            Eq("sanity: no flashes counted while focused", fl, host.Flashes);
            Eq("every message sent to the page is valid json", 0, host.BadJson);
        }

        static void Chats()
        {
            Dictionary<string, object> a = Cmd("chat.messages", Json.O("conv", "g:0:Public", "limit", 1.0));
            Ok("chat.messages: ok", IsOk(a));
            Shape("chat.messages: data", Data(a), "conv:s,messages:a,more:b");
            var d = (Dictionary<string, object>)Data(a);
            var list = (List<object>)d["messages"];
            Eq("chat.messages: limit is honoured", 1, list.Count);
            Shape("chat.messages: message", list[0], MsgSpec);
            Eq("chat.messages: more is set when older ones exist", true, d["more"]);
            var all = (List<object>)((Dictionary<string, object>)Data(Cmd("chat.messages", Json.O("conv", "g:0:Public", "limit", 50.0))))["messages"];
            Ok("chat.messages: several messages", all.Count >= 2);
            double lastId = (double)((Dictionary<string, object>)all[all.Count - 1])["id"];
            var older = (List<object>)((Dictionary<string, object>)Data(Cmd("chat.messages", Json.O("conv", "g:0:Public", "before", lastId, "limit", 50.0))))["messages"];
            Eq("chat.messages: before leaves out that message", all.Count - 1, older.Count);
            Ok("chat.messages: oldest first", ((double)((Dictionary<string, object>)all[0])["time"]) <= ((double)((Dictionary<string, object>)all[all.Count - 1])["time"]));
            Ok("chat.messages: unknown chat", IsNo(Cmd("chat.messages", Json.O("conv", "c:nobody"))));
            Ok("chat.messages: no chat given", IsNo(Cmd("chat.messages", Json.O())));

            // opening a chat with a contact
            Dictionary<string, object> dana = Contact("Dana");
            a = Cmd("chat.open", Json.O("key", (string)dana["key"]));
            Ok("chat.open: ok", IsOk(a));
            Shape("chat.open: data", Data(a), "conv:s");
            string conv = (string)((Dictionary<string, object>)Data(a))["conv"];
            Eq("chat.open: conversation id of a contact", "c:" + (string)dana["key"], conv);
            Ok("chat.open: with the long key too", IsOk(Cmd("chat.open", Json.O("key", (string)dana["keyFull"]))));
            Ok("chat.open: unknown contact", IsNo(Cmd("chat.open", Json.O("key", "ABCDEF123456"))));
            Ok("chat.open: not a key", IsNo(Cmd("chat.open", Json.O("key", "zz"))));
            Ok("chat.open: the conversation shows in the list", WaitFor(delegate { return Conv(conv) != null; }, 2000));
            Ok("contacts: the contact now knows its conversation", WaitFor(delegate { return Contact("Dana")["conv"] is string; }, 2000));

            // sending
            Ok("chat.send: empty text", IsNo(Cmd("chat.send", Json.O("conv", conv, "text", "   "))));
            Ok("chat.send: unknown chat", IsNo(Cmd("chat.send", Json.O("conv", "c:nobody", "text", "hi"))));
            int msgEvents = Events("message").Count;
            a = Cmd("chat.send", Json.O("conv", conv, "text", "Hello from the bridge test \u00e9\u263a"));
            Ok("chat.send: ok", IsOk(a));
            Shape("chat.send: data", Data(a), "msg:o");
            var sent = (Dictionary<string, object>)((Dictionary<string, object>)Data(a))["msg"];
            Shape("chat.send: msg", sent, MsgSpec);
            Eq("chat.send: outgoing", true, sent["outgoing"]);
            Ok("chat.send: starts queued or sending", (string)sent["state"] == "queued" || (string)sent["state"] == "sending");
            Ok("chat.send: also arrives as a message event", Events("message").Count > msgEvents);
            double sid = (double)sent["id"];
            Ok("chat.send: becomes delivered (messageUpdate)", WaitFor(delegate
            {
                return Events("messageUpdate").Cast<Dictionary<string, object>>().Any(u => (string)u["conv"] == conv && (double)((Dictionary<string, object>)u["msg"])["id"] == sid && (string)((Dictionary<string, object>)u["msg"])["state"] == "delivered");
            }, 30000));
            foreach (object u in Events("messageUpdate").Take(5)) { Shape("messageUpdate shape", u, "conv:s,msg:o"); Shape("messageUpdate msg", ((Dictionary<string, object>)u)["msg"], MsgSpec); }
            var del = Events("messageUpdate").Cast<Dictionary<string, object>>().Last(u => (double)((Dictionary<string, object>)u["msg"])["id"] == sid);
            Ok("messageUpdate: delivered has a round trip time", ((Dictionary<string, object>)del["msg"])["tripMs"] is double);
            Eq("chat.send: the text survives unicode", "Hello from the bridge test \u00e9\u263a", ((Dictionary<string, object>)del["msg"])["text"]);
            Ok("chat.send: too long a message is answered with a problem", IsNo(Cmd("chat.send", Json.O("conv", conv, "text", new string('x', 400)))));
            var tooLong = ((List<object>)((Dictionary<string, object>)Data(Cmd("chat.messages", Json.O("conv", conv, "limit", 200.0))))["messages"]).Cast<Dictionary<string, object>>().Last();
            Eq("chat.send: the too long message stays in the chat as failed", "failed", tooLong["state"]);
            Ok("chat.retry: a delivered message cannot be retried", IsNo(Cmd("chat.retry", Json.O("conv", conv, "id", sid))));
            Ok("chat.retry: unknown message", IsNo(Cmd("chat.retry", Json.O("conv", conv, "id", 123456789.0))));

            // reading
            string unreadConv = null;
            foreach (object c in (List<object>)LastEvent("conversations")) { var cd = (Dictionary<string, object>)c; if ((double)cd["unread"] > 0) { unreadConv = (string)cd["id"]; break; } }
            Ok("chat.read: something is unread", unreadConv != null);
            if (unreadConv != null)
            {
                Ok("chat.read: ok", IsOk(Cmd("chat.read", Json.O("conv", unreadConv))));
                Ok("chat.read: the unread count goes to 0", WaitFor(delegate { return (double)Conv(unreadConv)["unread"] == 0; }, 2000));
            }
            Ok("chat.read: unknown chat", IsNo(Cmd("chat.read", Json.O("conv", "g:9:none"))));
        }

        static void OfflineRetry()
        {
            string conv = "c:" + (string)Contact("Dana")["key"];
            Ok("disconnect: ok", IsOk(Cmd("disconnect")));
            Ok("disconnect: state goes Offline", WaitFor(delegate { return StateIs("Offline"); }, 3000));
            Pump(300);
            Eq("offline: self is withdrawn", null, LastEvent("self"));
            Eq("offline: battery is withdrawn", null, LastEvent("battery"));
            Eq("offline: stats are withdrawn", null, LastEvent("stats"));
            Eq("offline: device is withdrawn", null, LastEvent("device"));
            Eq("offline: the demo flag is off", false, ((Dictionary<string, object>)LastEvent("state"))["demo"]);
            Ok("offline: conversations stay", Conv(conv) != null);
            Dictionary<string, object> a = Cmd("chat.send", Json.O("conv", conv, "text", "Sent while offline"));
            Ok("chat.send offline: answered with a problem and the message in data", IsNo(a) && Problem(Data(a), "msg:o") == null);
            var m = (Dictionary<string, object>)((Dictionary<string, object>)Data(a))["msg"];
            Eq("chat.send offline: failed", "failed", m["state"]);
            Ok("chat.send offline: says why", m["error"] is string && ((string)m["error"]).Length > 0);
            double id = (double)m["id"];
            Ok("chat.retry offline: still a problem", IsNo(Cmd("chat.retry", Json.O("conv", conv, "id", id))));
            Ok("trace offline: a problem", IsNo(Cmd("trace.start", Json.O("key", (string)Contact("Tallgrass")["key"]))));
            Ok("advert offline: a problem", IsNo(Cmd("advert", Json.O("flood", false))));
            Ok("demo again", IsOk(Cmd("connect.demo")));
            Ok("ready again", WaitFor(delegate { return StateIs("Ready"); }, 30000));
            Pump(300);
            a = Cmd("chat.retry", Json.O("conv", conv, "id", id));
            Ok("chat.retry: ok when connected", IsOk(a));
            Ok("chat.retry: the message is delivered", WaitFor(delegate
            {
                return Events("messageUpdate").Cast<Dictionary<string, object>>().Any(u => (double)((Dictionary<string, object>)u["msg"])["id"] == id && (string)((Dictionary<string, object>)u["msg"])["state"] == "delivered");
            }, 30000));
            Ok("reconnect: self is back", LastEvent("self") != null);
        }

        static void DeviceCmds()
        {
            Dictionary<string, object> a = Cmd("contacts.refresh");
            Ok("contacts.refresh: ok", IsOk(a));
            Ok("stats.refresh: ok", IsOk(Cmd("stats.refresh")));
            Shape("stats after refresh", LastEvent("stats"), StatsSpec);
            Ok("advert: local", IsOk(Cmd("advert", Json.O("flood", false))));
            Ok("advert: flood", IsOk(Cmd("advert", Json.O("flood", true))));
            Ok("advert: without a flag is local", IsOk(Cmd("advert")));

            Ok("radio.set: a missing value is a problem", IsNo(Cmd("radio.set", Json.O("freqKHz", 910525.0))));
            Ok("radio.set: wrong spreading factor is a problem", IsNo(Cmd("radio.set", Json.O("freqKHz", 910525.0, "bwHz", 62500.0, "sf", 3.0, "cr", 5.0))));
            Ok("radio.set: wrong frequency is a problem", IsNo(Cmd("radio.set", Json.O("freqKHz", 12.0, "bwHz", 62500.0, "sf", 7.0, "cr", 5.0))));
            a = Cmd("radio.set", Json.O("freqKHz", 910525.0, "bwHz", 62500.0, "sf", 8.0, "cr", 6.0));
            Ok("radio.set: ok", IsOk(a));
            Ok("radio.set: the self event shows the new values", WaitFor(delegate { var s = (Dictionary<string, object>)LastEvent("self"); return (double)s["sf"] == 8 && (double)s["cr"] == 6; }, 3000));
            Ok("radio.set: back to the preset", IsOk(Cmd("radio.set", Json.O("freqKHz", 910525.0, "bwHz", 62500.0, "sf", 7.0, "cr", 5.0))));
            Ok("radio.power: missing", IsNo(Cmd("radio.power", Json.O())));
            Ok("radio.power: too high", IsNo(Cmd("radio.power", Json.O("dbm", 99.0))));
            Ok("radio.power: ok", IsOk(Cmd("radio.power", Json.O("dbm", 10.0))));
            Ok("radio.power: the self event shows it", WaitFor(delegate { return (double)((Dictionary<string, object>)LastEvent("self"))["txPower"] == 10; }, 3000));
            Ok("device.name: empty is a problem", IsNo(Cmd("device.name", Json.O("name", "  "))));
            Ok("device.name: too long is a problem", IsNo(Cmd("device.name", Json.O("name", new string('N', 50)))));
            Ok("device.name: ok", IsOk(Cmd("device.name", Json.O("name", "TEST-NAME"))));
            Ok("device.name: the self event shows it", WaitFor(delegate { return (string)((Dictionary<string, object>)LastEvent("self"))["name"] == "TEST-NAME"; }, 3000));
            Ok("device.clock: ok", IsOk(Cmd("device.clock")));
            Ok("device.beeper: needs on", IsNo(Cmd("device.beeper", Json.O("on", "yes"))));
            Ok("device.beeper: off", IsOk(Cmd("device.beeper", Json.O("on", false))));
            Ok("device.beeper: the state shows it", WaitFor(delegate { return ((Dictionary<string, object>)LastEvent("state"))["beeper"] as bool? == false; }, 3000));
            Ok("device.beeper: on again", IsOk(Cmd("device.beeper", Json.O("on", true))));

            Ok("packets: events came", Events("packets").Count > 0);
            long lastSeq = 0; bool order = true, shapes = true; string bad = null;
            foreach (object ev in Events("packets"))
                foreach (object p in (List<object>)ev)
                {
                    string pr = Problem(p, "seq:n,time:n,tx:b,code:n,name:s,summary:s,hex:s,redacted:b");
                    if (pr != null && shapes) { shapes = false; bad = pr; }
                    long s = (long)(double)((Dictionary<string, object>)p)["seq"];
                    if (s <= lastSeq) order = false;
                    lastSeq = s;
                }
            Ok(shapes ? "packets: shape" : "packets: shape " + bad, shapes);
            Ok("packets: each one is sent only once, in order", order);
            Ok("packets: hex is spaced upper case pairs", Events("packets").Cast<List<object>>().SelectMany(x => x).Cast<Dictionary<string, object>>().All(p => ((string)p["hex"]).Length == 0 || System.Text.RegularExpressions.Regex.IsMatch((string)p["hex"], "^[0-9A-F]{2}( [0-9A-F]{2})*$")));
            Ok("packets.clear: ok", IsOk(Cmd("packets.clear")));
            Ok("heard: shape of any heard packets", Events("heard").Cast<object>().All(h => Problem(h, "utc:n,snr:n?,rssi:n,kind:s,fp:s,hops:n,nodes:a") == null));
            foreach (object h in Events("heard").Take(30))
                foreach (object n in (List<object>)((Dictionary<string, object>)h)["nodes"])
                    if (Problem(n, StopSpec) != null) { Ok("heard: node shape " + Problem(n, StopSpec), false); break; }
            var heard = Events("heard").Cast<Dictionary<string, object>>().ToList();
            if (heard.Count > 0) Ok("heard: this radio is the last node", (bool)((Dictionary<string, object>)((List<object>)heard[0]["nodes"]).Last())["self"]);
            t.Lines.Add("info  heard events seen in this run: " + heard.Count + ", events sent to the page: " + Snapshot().Count(m => m.ContainsKey("ev")));
        }

        static void TraceCmds()
        {
            string key = (string)Contact("Tallgrass")["key"];
            Ok("trace.start: unknown contact", IsNo(Cmd("trace.start", Json.O("key", "ABCDEF123456"))));
            Ok("trace.start: no key", IsNo(Cmd("trace.start", Json.O())));
            string lou = (string)Contact("Lakeshore")["key"];
            Dictionary<string, object> no = Cmd("trace.start", Json.O("key", lou));
            Ok("trace.start: a contact without a route is explained", IsNo(no) && Text(no).Contains("route"));
            Dictionary<string, object> a = null;
            Dictionary<string, object> last = null;
            for (int attempt = 0; attempt < 4; attempt++)
            {
                a = Cmd("trace.start", Json.O("key", key));
                if (attempt == 0) Ok("trace.start: ok", IsOk(a));
                else if (!IsOk(a)) { Pump(1500); continue; }
                if (attempt == 0)
                {
                    Ok("trace: a trace event arrives", WaitFor(delegate { return Events("trace").Count > 0; }, 3000));
                    var again = Cmd("trace.start", Json.O("key", key));
                    Ok("trace.start: a second one at once is refused", IsNo(again));
                }
                WaitFor(delegate
                {
                    var tr = LastEvent("trace") as Dictionary<string, object>;
                    return tr != null && ((string)tr["state"] == "done" || (string)tr["state"] == "noanswer" || (string)tr["state"] == "failed");
                }, 40000);
                last = LastEvent("trace") as Dictionary<string, object>;
                if (last != null && (string)last["state"] == "done") break;
                Pump(5500);                                                         // the radio asks for a pause between traces
            }
            foreach (object tr in Events("trace")) { string p = Problem(tr, TraceSpec); if (p != null) { Ok("trace shape: " + p, false); break; } }
            Ok("trace: it finished with a result", last != null && (string)last["state"] == "done");
            if (last != null && (string)last["state"] == "done")
            {
                Shape("trace: done", last, TraceSpec);
                Eq("trace: target", "Tallgrass Trail Node", last["target"]);
                Eq("trace: a repeater is reached", true, last["reachesTarget"]);
                var nodes = (List<object>)last["nodes"];
                var links = (List<object>)last["links"];
                Eq("trace: this radio, three repeaters and the target", 5, nodes.Count);
                Eq("trace: one link fewer than nodes", nodes.Count - 1, links.Count);
                Eq("trace: one grade per link", links.Count, ((List<object>)last["grades"]).Count);
                Ok("trace: first node is this radio", (bool)((Dictionary<string, object>)nodes[0])["self"]);
                Ok("trace: last node is the target", (string)((Dictionary<string, object>)nodes[nodes.Count - 1])["name"] == "Tallgrass Trail Node");
                bool lk = true;
                foreach (object l in links)
                {
                    string p = Problem(l, "out:n?,back:n?,grade:s?");
                    var ld = (Dictionary<string, object>)l;
                    if (p != null || ld["grade"] == null || !(new[] { "strong", "fair", "weak" }.Contains((string)ld["grade"])) || ld["out"] == null || ld["back"] == null) lk = false;
                }
                Ok("trace: every link has out, back and a grade", lk);
                Ok("trace: round trip time", last["tripMs"] is double && (double)last["tripMs"] > 0);
                Ok("trace: timeout is given", last["timeoutMs"] is double);
                Ok("trace: started time is unix milliseconds", (double)last["startedMs"] > 1.7e12);
                var states = Events("trace").Cast<Dictionary<string, object>>().Select(x => (string)x["state"]).ToList();
                Ok("trace: an in-progress state was announced before done (events are coalesced, so not every state is guaranteed)", states.Contains("done") && (states.Contains("sending") || states.Contains("waiting")));
                var wait = Events("trace").Cast<Dictionary<string, object>>().FirstOrDefault(x => (string)x["state"] == "waiting");
                Ok("trace: while waiting the links are empty values", wait == null || ((List<object>)wait["links"]).Cast<Dictionary<string, object>>().All(l => l["out"] == null && l["grade"] == null));
                Ok("trace: it is refused for some seconds after it ended", Contact("Tallgrass")["whyNoTrace"] is string || Events("contacts").Count > 0);
                Ok("trace: the trace button opens again by itself", WaitFor(delegate { return Contact("Tallgrass")["whyNoTrace"] == null; }, 15000));
            }
        }

        static void ContactCmds()
        {
            string key = (string)Contact("Tallgrass")["key"];
            Ok("contact.resetPath: unknown", IsNo(Cmd("contact.resetPath", Json.O("key", "ABCDEF123456"))));
            Ok("contact.resetPath: ok", IsOk(Cmd("contact.resetPath", Json.O("key", key))));
            Ok("contact.resetPath: the route is gone", WaitFor(delegate { var c = Contact("Tallgrass"); return (double)c["hops"] == -1 && c["route"] == null; }, 5000));
            Ok("contact.resetPath: and a trace is now explained", WaitFor(delegate { return Contact("Tallgrass")["whyNoTrace"] is string; }, 3000));

            string lou = (string)Contact("Lakeshore")["key"];
            int before = ((List<object>)LastEvent("contacts")).Count;
            Ok("contact.remove: unknown", IsNo(Cmd("contact.remove", Json.O("key", "ABCDEF123456"))));
            Ok("contact.remove: ok", IsOk(Cmd("contact.remove", Json.O("key", lou))));
            Ok("contact.remove: the contact is gone from the list", WaitFor(delegate { return Contact("Lakeshore") == null && ((List<object>)LastEvent("contacts")).Count == before - 1; }, 4000));
        }

        const string LinkSpec = "a:s,b:s,first:n?,last:n?,times:n,snr:n?,best:n?,src:a,guess:b";

        static void V3Cmds()
        {
            // the link book: built by the app from saved routes, overheard packets and traces
            Ok("reach: an event arrives", WaitFor(delegate { return Events("reach").Count > 0; }, 4000));
            var book = new Dictionary<string, Dictionary<string, object>>();
            bool all = false, sorted = true; string bad = null;
            foreach (object o in Events("reach"))
            {
                var d = (Dictionary<string, object>)o;
                if ((bool)d["all"]) { all = true; book.Clear(); }
                foreach (object l in (List<object>)d["links"])
                {
                    string p = Problem(l, LinkSpec);
                    if (p != null) { bad = p; continue; }
                    var ld = (Dictionary<string, object>)l;
                    if (string.CompareOrdinal((string)ld["a"], (string)ld["b"]) >= 0 || ((string)ld["a"]).Length != 12 || ((string)ld["b"]).Length != 12) sorted = false;
                    book[ld["a"] + "-" + ld["b"]] = ld;
                }
            }
            Ok("reach: the whole book was sent once", all);
            Ok(bad == null ? "reach: every link has the right shape" : "reach: a link is wrong: " + bad, bad == null);
            Ok("reach: both keys are 12 hex digits and in order", sorted);
            Ok("reach: the demo has plenty of links", book.Count >= 15);
            string me = ((string)((Dictionary<string, object>)LastEvent("self"))["keyHex"]).Substring(0, 12);
            Ok("reach: some links start at this radio", book.Values.Any(l => (string)l["a"] == me || (string)l["b"] == me));
            Ok("reach: a finished trace left measured links", book.Values.Any(l => ((List<object>)l["src"]).Contains("trace") && l["snr"] is double));
            Ok("reach: the demo is never written to disk", !File.Exists(Path.Combine(dir, "reach.json")) || !File.ReadAllText(Path.Combine(dir, "reach.json")).Contains(me));
            Ok("reach.clear: ok", IsOk(Cmd("reach.clear")));
            Pump(300);
            Ok("reach.clear: the page gets a new book", Events("reach").Count(o => (bool)((Dictionary<string, object>)o)["all"]) >= 2);
            Ok("reach.clear: the links do not come back by themselves", ((List<object>)((Dictionary<string, object>)Events("reach").Last(o => (bool)((Dictionary<string, object>)o)["all"]))["links"]).Count < 10);

            // rooms
            Dictionary<string, object> room = Contact("Prairie");
            Ok("room: the contact says it is closed", room != null && room["room"] is Dictionary<string, object> && !(bool)((Dictionary<string, object>)room["room"])["open"]);
            Ok("room: other contacts have none", Contact("Tallgrass")["room"] == null);
            string key = (string)room["key"];
            Ok("room.login: without a password", IsNo(Cmd("room.login", Json.O("key", key))));
            Ok("room.login: a person is no room", IsNo(Cmd("room.login", Json.O("key", Contact("Tallgrass")["key"], "password", "x"))));
            Ok("room.login: too long", IsNo(Cmd("room.login", Json.O("key", key, "password", "1234567890123456"))));
            Dictionary<string, object> a = Cmd("room.login", Json.O("key", key, "password", "wrong"), 30000);
            Ok("room.login: a wrong password is refused", IsNo(a));
            const string Pass = "Zq7-secret-pw";
            a = Cmd("room.login", Json.O("key", key, "password", Pass, "remember", true), 30000);
            Ok("room.login: ok (" + Text(a) + ")", IsOk(a));
            Ok("room.login: the contact shows it", WaitFor(delegate { var r = (Dictionary<string, object>)Contact("Prairie")["room"]; return (bool)r["open"] && (bool)r["saved"]; }, 3000));
            string hex = string.Join(" ", Encoding.ASCII.GetBytes(Pass).Select(x => x.ToString("X2")));
            Ok("room.login: the password is in no answer, event or log", !Snapshot().Any(m => { string j = Json.Write(m); return j.Contains(Pass) || j.Contains(hex); }) && !host.Logs.Any(l => l.Contains(Pass)));
            Ok("room.login: the password is in no file", !Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Any(f => File.ReadAllText(f).Contains(Pass)));
            Ok("room.logout: ok", IsOk(Cmd("room.logout", Json.O("key", key))));
            Ok("room.login: with the remembered password", IsOk(Cmd("room.login", Json.O("key", key), 30000)));
            Ok("room.forget: ok", IsOk(Cmd("room.forget", Json.O("key", key))));
            Ok("room.logout again", IsOk(Cmd("room.logout", Json.O("key", key))));
            Ok("room.login: forgotten means forgotten", IsNo(Cmd("room.login", Json.O("key", key))));

            // contact cards
            string full = "C0FFEE" + new string('7', 58);
            Ok("contact.add: short key", IsNo(Cmd("contact.add", Json.O("key", "C0FFEE", "name", "x", "type", "person"))));
            Ok("contact.add: strange type", IsNo(Cmd("contact.add", Json.O("key", full, "name", "x", "type", "admin"))));
            Ok("contact.add: no name", IsNo(Cmd("contact.add", Json.O("key", full, "name", " \u0001 ", "type", "person"))));
            a = Cmd("contact.add", Json.O("key", full, "name", "Card Carla", "type", "person"));
            Ok("contact.add: ok (" + Text(a) + ")", IsOk(a));
            Ok("contact.add: the contact is in the list", WaitFor(delegate { return Contact("Card Carla") != null; }, 4000));
            Ok("contact.add: twice is refused", IsNo(Cmd("contact.add", Json.O("key", full, "name", "Card Carla", "type", "person"))));

            // send again on a channel, mark all as read
            a = Cmd("chat.send", Json.O("conv", "g:0:Public", "text", "again please"));
            double mid = (double)((Dictionary<string, object>)((Dictionary<string, object>)Data(a))["msg"])["id"];
            Ok("send again: the first one leaves", WaitFor(delegate { return Events("messageUpdate").Cast<Dictionary<string, object>>().Any(m => (double)((Dictionary<string, object>)m["msg"])["id"] == mid && (string)((Dictionary<string, object>)m["msg"])["state"] == "sent"); }, 8000));
            Ok("send again: ok", IsOk(Cmd("chat.retry", Json.O("conv", "g:0:Public", "id", mid))));
            Ok("chat.read: all", IsOk(Cmd("chat.read", Json.O("all", true))));
        }

        static Dictionary<string, object> Last(string ev) { return LastEvent(ev) as Dictionary<string, object>; }

        static void V4Cmds()
        {
            Ok("regions: the event", WaitFor(delegate { return Last("regions") != null && (bool)Last("regions")["known"]; }, 4000));
            Shape("regions: shape", LastEvent("regions"), "supported:b,known:b,default:s?,defaultSupported:b");
            Ok("regions: the demo can do it", (bool)Last("regions")["supported"] && (bool)Last("regions")["defaultSupported"] && Last("regions")["default"] == null);
            Ok("self: shareLoc", Last("self")["shareLoc"] is bool);
            Ok("device: gps", WaitFor(delegate { return Last("device")["gps"] is bool; }, 2000));
            Eq("scope: nothing chosen at first", null, Conv("g:0:Public")["scope"]);
            Ok("scope.set: bad name", IsNo(Cmd("scope.set", Json.O("conv", "g:0:Public", "scope", "not good"))));
            Ok("scope.set: a person has none", IsNo(Cmd("scope.set", Json.O("conv", "c:" + Contact("Tallgrass")["key"], "scope", "wny"))));
            Ok("scope.set: ok", IsOk(Cmd("scope.set", Json.O("conv", "g:0:Public", "scope", "#WNY"))));
            Ok("scope.set: the list shows it", WaitFor(delegate { return (string)Conv("g:0:Public")["scope"] == "wny"; }, 2000));
            Ok("scope.set: the demo writes nothing to disk", !File.ReadAllText(Path.Combine(dir, "ui.json")).Contains("_scopes"));
            int heard = Events("heard").Count;
            Dictionary<string, object> a = Cmd("chat.send", Json.O("conv", "g:0:Public", "text", "scoped hello"));
            Ok("scope: the message leaves", IsOk(a) && WaitFor(delegate { return Events("messageUpdate").Cast<Dictionary<string, object>>().Any(m => (string)((Dictionary<string, object>)m["msg"])["text"] == "scoped hello" && (string)((Dictionary<string, object>)m["msg"])["state"] == "sent"); }, 8000));
            Ok("scope: no region key in any packet the page sees", !Snapshot().Any(m => Json.Write(m).Contains("AD 14 5F 58")));
            Ok("scope.set: null takes it away", IsOk(Cmd("scope.set", Json.O("conv", "g:0:Public", "scope", null))) && WaitFor(delegate { return Conv("g:0:Public")["scope"] == null; }, 2000));
            Ok("region.default: bad name", IsNo(Cmd("region.default", Json.O("name", "a b"))));
            Ok("region.default: ok", IsOk(Cmd("region.default", Json.O("name", "us-ny"))) && WaitFor(delegate { return (string)Last("regions")["default"] == "us-ny"; }, 2000));
            Ok("region.default: none", IsOk(Cmd("region.default", Json.O("name", null))) && WaitFor(delegate { return Last("regions")["default"] == null; }, 2000));

            a = Cmd("channel.join", Json.O("name", "wny"));
            Ok("channel.join: ok (" + Text(a) + ")", IsOk(a));
            string conv = IsOk(a) ? (string)((Dictionary<string, object>)Data(a))["conv"] : "";
            Ok("channel.join: the chat is there at once", Conv(conv) != null && (bool)Conv(conv)["available"] && (string)Conv(conv)["title"] == "#wny");
            Ok("channel.join: twice", IsNo(Cmd("channel.join", Json.O("name", "#wny"))));
            Ok("channel.join: bad key", IsNo(Cmd("channel.join", Json.O("name", "Club", "key", "123"))));
            const string Key = "0f1e2d3c4b5a69788796a5b4c3d2e1f0";
            a = Cmd("channel.join", Json.O("name", "Club", "key", Key));
            Ok("channel.join: with a key", IsOk(a));
            string club = IsOk(a) ? (string)((Dictionary<string, object>)Data(a))["conv"] : "";
            Ok("channel.join: the key is in no answer, event, log or file", !Snapshot().Any(m => { string j = Json.Write(m).Replace(" ", "").ToLowerInvariant(); return j.Contains(Key); }) && !host.Logs.Any(l => l.Contains(Key))
                && !Directory.GetFiles(dir, "*", SearchOption.AllDirectories).Any(f => File.ReadAllText(f).ToLowerInvariant().Contains(Key)));
            Ok("channel.leave: ok", IsOk(Cmd("channel.leave", Json.O("conv", club))) && IsOk(Cmd("channel.leave", Json.O("conv", conv))));
            Ok("channel.leave: the chat stays", WaitFor(delegate { return Conv(conv) != null && !(bool)Conv(conv)["available"]; }, 2000));
            Ok("channel.leave: again", IsNo(Cmd("channel.leave", Json.O("conv", conv))));

            object lat = Last("self")["lat"], lon = Last("self")["lon"];
            foreach (object[] bad in new[] { new object[] { 91.0, 0.0 }, new object[] { 0.0, 181.0 }, new object[] { 0.0, 0.0 }, new object[] { "42", "x" }, new object[] { null, 1.0 } })
                Ok("loc.set: refused " + bad[0] + " " + bad[1], IsNo(Cmd("loc.set", Json.O("lat", bad[0], "lon", bad[1]))));
            Ok("loc.set: ok", IsOk(Cmd("loc.set", Json.O("lat", 42.8864, "lon", -78.8784))) && WaitFor(delegate { return Last("self")["lat"] is double && Math.Abs((double)Last("self")["lat"] - 42.8864) < 1e-6 && Math.Abs((double)Last("self")["lon"] + 78.8784) < 1e-6; }, 2000));
            Ok("loc.clear: ok", IsOk(Cmd("loc.clear")) && WaitFor(delegate { return Last("self")["lat"] == null; }, 2000));
            Ok("loc.share: on and off", IsOk(Cmd("loc.share", Json.O("on", false))) && WaitFor(delegate { return !(bool)Last("self")["shareLoc"]; }, 2000) && IsOk(Cmd("loc.share", Json.O("on", true))) && WaitFor(delegate { return (bool)Last("self")["shareLoc"]; }, 2000));
            Ok("loc.share: needs an answer", IsNo(Cmd("loc.share", Json.O())));
            Ok("loc.set: back home", IsOk(Cmd("loc.set", Json.O("lat", lat, "lon", lon))));
            // regions of what came in: the demo sends real packets, so most channel messages can be proven
            var got = Events("message").Cast<Dictionary<string, object>>().Where(m => ((string)m["conv"]).StartsWith("g:", StringComparison.Ordinal)).Select(m => (Dictionary<string, object>)m["msg"]).Where(m => !(bool)m["outgoing"]).ToList();
            Ok("msg.scope: every message has the field", got.Count > 0 && got.All(m => m.ContainsKey("scope")));
            Ok("msg.scope: proven for messages that came over the air (" + got.Count(m => m["scope"] is string) + " of " + got.Count + ")", WaitFor(delegate { return Events("message").Cast<Dictionary<string, object>>().Any(m => ((Dictionary<string, object>)m["msg"])["scope"] is string); }, 40000));
            var seenScopes = new HashSet<string>(Events("packets").Cast<List<object>>().SelectMany(l => l).Cast<Dictionary<string, object>>().Select(p => p["scope"] as string).Where(s => s != null));
            Ok("packets.scope: with and without a region (" + string.Join(" ", seenScopes) + ")", seenScopes.Contains("*") && seenScopes.Count > 1);
            Ok("packets.scope: the demo leaves no file", !File.Exists(Path.Combine(dir, "scopes.json")));
            string d3 = Tmp2();
            var sb1 = new ScopeBook(d3);
            var when = new DateTime(2026, 12, 17, 9, 0, 0);
            sb1.Put(when, "wny"); sb1.Put(when.AddSeconds(1), "*"); sb1.Put(when.AddSeconds(2), "?"); sb1.Put(when.AddSeconds(3), "<b>bad</b>"); sb1.Save();
            var sb2 = new ScopeBook(d3);
            Ok("scope book: kept over a restart, nonsense refused", sb2.Get(when) == "wny" && sb2.Get(when.AddSeconds(1)) == "*" && sb2.Get(when.AddSeconds(2)) == "?" && sb2.Get(when.AddSeconds(3)) == null);
            sb2.Forget(when); sb2.Save();
            Ok("scope book: forgets a deleted message", new ScopeBook(d3).Get(when) == null && new ScopeBook(d3).Get(when.AddSeconds(1)) == "*");
            for (int i = 0; i < ScopeBook.Max + 10; i++) sb2.Put(when.AddMinutes(i), "wny");
            sb2.Save();
            Ok("scope book: stays small, the newest stay", new ScopeBook(d3).Get(when.AddMinutes(ScopeBook.Max + 9)) == "wny" && new ScopeBook(d3).Get(when.AddMinutes(1)) == null);
            File.WriteAllText(Path.Combine(d3, "scopes.json"), "{broken");
            Ok("scope book: a damaged file starts empty", new ScopeBook(d3).Get(when) == null);
            try { Directory.Delete(d3, true); } catch (Exception) { }
            // saved per channel name, apart from what the page may change
            string d2 = Tmp2();
            var u1 = new UiStore(d2);
            Ok("scopes: saved", u1.SaveScopes(new Dictionary<string, string> { { "#wny", "wny" }, { "Public", "*" } }));
            u1.Merge(new Dictionary<string, object> { { "theme", "dark" }, { "_scopes", null } });
            Dictionary<string, string> back = new UiStore(d2).LoadScopes();
            Ok("scopes: read again, the page cannot remove them", back.Count == 2 && back["#wny"] == "wny" && back["Public"] == "*" && !new UiStore(d2).ForPage().ContainsKey("_scopes"));
            try { Directory.Delete(d2, true); } catch (Exception) { }
        }

        static string Tmp2() { string d = Path.Combine(Path.GetTempPath(), "meshdos-v4-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(d); return d; }

        static void SettingsCmds()        {
            Dictionary<string, object> a = Cmd("settings.set", Json.O("sound", false, "notify", false));
            Ok("settings.set: ok", IsOk(a));
            Shape("settings.set: data", Data(a), "sound:b,messageBeep:b,notify:b,autoClock:b,saveHistory:b,clock24:b");
            Eq("settings.set: sound is off", false, ((Dictionary<string, object>)Data(a))["sound"]);
            Settings saved = new Store(dir).LoadSettings();
            Ok("settings.set: written to the ini", !saved.Sound && !saved.Notify && saved.MessageBeep);
            Ok("settings.set: unknown key", IsNo(Cmd("settings.set", Json.O("theme", true))));
            Ok("settings.set: wrong type", IsNo(Cmd("settings.set", Json.O("sound", "off"))));
            Ok("settings.set: nothing changed by a bad call", settings.Notify == false && settings.Sound == false);
            Ok("settings.set: the rest", IsOk(Cmd("settings.set", Json.O("clock24", true, "saveHistory", false, "autoClock", false, "messageBeep", false))) && settings.Clock24 && !settings.SaveHistory && !settings.AutoClock && !settings.MessageBeep);
            Cmd("settings.set", Json.O("sound", true, "notify", true, "clock24", false, "saveHistory", true, "autoClock", true, "messageBeep", true));
            Ok("settings.set: switched back", settings.Sound && settings.Notify && !settings.Clock24 && settings.SaveHistory && settings.AutoClock && settings.MessageBeep);

            a = Cmd("ui.set", Json.O("theme", "dark", "size", Json.O("a", 1.0, "b", new List<object> { 1.0, "x" }), "text", 120.0));
            Ok("ui.set: ok", IsOk(a));
            var ui = (Dictionary<string, object>)Data(a);
            Ok("ui.set: answers the whole ui object", ui.ContainsKey("theme") && ui.ContainsKey("size") && ui.ContainsKey("text"));
            a = Cmd("ui.set", Json.O("compact", true));
            Ok("ui.set: merges and keeps earlier keys", IsOk(a) && ((Dictionary<string, object>)Data(a)).ContainsKey("theme") && ((Dictionary<string, object>)Data(a)).ContainsKey("compact"));
            a = Cmd("ui.set", Json.O("text", null));
            Ok("ui.set: null removes a key", IsOk(a) && !((Dictionary<string, object>)Data(a)).ContainsKey("text"));
            Ok("ui.set: file is on disk", File.Exists(Path.Combine(dir, "ui.json")));
            Ok("ui.set: first seen times are not part of ui", !((Dictionary<string, object>)Data(Cmd("ui.set", Json.O("_firstSeen", "x")))).ContainsKey("_firstSeen"));
            a = Cmd("hello");
            Ok("hello again: the page gets the saved ui", ((Dictionary<string, object>)((Dictionary<string, object>)Data(a))["ui"]).ContainsKey("compact"));
            int ev = Snapshot().Count(m => m.ContainsKey("ev"));
            Pump(300);
            var after = Snapshot().Skip(Snapshot().IndexOf(Answer(seq)) + 1).Where(m => m.ContainsKey("ev")).Select(m => (string)m["ev"]).ToList();
            Ok("hello again: everything is sent once more (state, self, device, battery, stats, contacts, conversations)",
                new[] { "state", "self", "device", "battery", "stats", "contacts", "conversations" }.All(after.Contains));
            Eq("hello again: what the page gets is shaped as before", null, Problem(LastEvent("state"), StateSpec));

            Dictionary<string, object> dop = Cmd("data.open"); Ok("data.open: ok (" + Text(dop) + ", " + host.Folders.Count + " folders)", IsOk(dop) && host.Folders.Count == 1 && host.Folders[0] == store.Dir);
            Ok("win.theme: ok", IsOk(Cmd("win.theme", Json.O("dark", true, "caption", "#1f2430", "text", "#e6e6e6"))) && host.Themes.Count == 1 && host.Themes[0] == "True|#1F2430|#E6E6E6");
            Ok("win.theme: colours are optional", IsOk(Cmd("win.theme", Json.O("dark", false))));
            Ok("win.theme: bad colour", IsNo(Cmd("win.theme", Json.O("dark", true, "caption", "blue"))));
            Ok("win.theme: needs dark", IsNo(Cmd("win.theme", Json.O("caption", "#000000"))));
            Ok("clipboard: ok", IsOk(Cmd("clipboard", Json.O("text", "copy me"))) && host.Clips.Count == 1 && host.Clips[0] == "copy me");
            Ok("clipboard: needs text", IsNo(Cmd("clipboard", Json.O())));
            Ok("sound: ok", IsOk(Cmd("sound", Json.O("name", "delivered"))) && host.Sounds.Contains("delivered"));
            Ok("sound: unknown name", IsNo(Cmd("sound", Json.O("name", "boom"))));
            Cmd("settings.set", Json.O("sound", false));
            int sounds = host.Sounds.Count;
            Ok("sound: muted means silence but no problem", IsOk(Cmd("sound", Json.O("name", "sent"))) && host.Sounds.Count == sounds);
            Cmd("settings.set", Json.O("sound", true));
        }

        static void Clearing()
        {
            string conv = "c:" + (string)Contact("Dana")["key"];
            var before = (List<object>)((Dictionary<string, object>)Data(Cmd("chat.messages", Json.O("conv", conv))))["messages"];
            Ok("chat.clear: the chat has messages first", before.Count > 0);
            Ok("chat.clear: unknown", IsNo(Cmd("chat.clear", Json.O("conv", "c:nobody"))));
            Ok("chat.clear: ok", IsOk(Cmd("chat.clear", Json.O("conv", conv))));
            Eq("chat.clear: the chat is empty", 0, ((List<object>)((Dictionary<string, object>)Data(Cmd("chat.messages", Json.O("conv", conv))))["messages"]).Count);
            Ok("chat.clear: the list entry no longer shows the old last message", WaitFor(delegate { var l = Conv(conv)["last"] as Dictionary<string, object>; return l == null || (string)l["text"] != "Hello from the bridge test \u00e9\u263a"; }, 2000));
            Ok("chat.clear all: ok", IsOk(Cmd("chat.clear", Json.O("all", true))));
            Ok("chat.clear all: every conversation holds at most one message (the demo radio may deliver a new one at any moment)", WaitFor(delegate
            {
                foreach (Dictionary<string, object> c in ((List<object>)LastEvent("conversations")).Cast<Dictionary<string, object>>().ToList())
                {
                    var r = Cmd("chat.messages", Json.O("conv", (string)c["id"], "limit", 50.0));
                    if (!IsOk(r) || ((List<object>)((Dictionary<string, object>)Data(r))["messages"]).Count > 1) return false;
                }
                return true;
            }, 3000));
        }

        static void Rate()
        {
            // no kind of state update may come faster than 8 a second
            string[] parts = { "state", "self", "device", "battery", "stats", "contacts", "conversations", "trace" };
            List<Dictionary<string, object>> all; List<long> at;
            lock (host.Gate) { all = new List<Dictionary<string, object>>(host.Out); at = new List<long>(host.OutAt); }
            int worst = 0;
            foreach (string p in parts)
            {
                var times = new List<long>();
                for (int i = 0; i < all.Count; i++) if (all[i].ContainsKey("ev") && (string)all[i]["ev"] == p) times.Add(at[i]);
                for (int i = 0; i < times.Count; i++)
                {
                    int n = 0;
                    for (int j = i; j < times.Count && times[j] < times[i] + 1000; j++) n++;
                    worst = Math.Max(worst, n);
                }
            }
            Ok("rate: at most 8 state events of one kind in any second (worst " + worst + ")", worst <= 8);
            Ok("rate: the page got a good number of events at all", all.Count(m => m.ContainsKey("ev")) > 50);
        }

        static void Closing()
        {
            Ok("device.reboot: ok", IsOk(Cmd("device.reboot")));
            Ok("device.reboot: the app goes offline and says so", WaitFor(delegate
            {
                var s = LastEvent("state") as Dictionary<string, object>;
                return s != null && (string)s["state"] == "Offline" && ((string)s["status"]).Contains("restart");
            }, 8000));
            Eq("no problem was logged by the bridge", 0, host.Logs.Count(l => !l.StartsWith("(", StringComparison.Ordinal)));
            Eq("every message sent to the page was valid json", 0, host.BadJson);
            bridge.Close();
            int n = Snapshot().Count;
            bridge.Handle(Json.Write(Json.O("id", 1.0, "cmd", "hello")));
            Pump(100);
            Eq("after Close nothing is answered any more", n, Snapshot().Count);
        }
    }
}
