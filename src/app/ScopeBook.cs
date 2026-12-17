// data\scopes.json: with which region a received channel message came in, so the tags survive a restart.
// Only the time stamp that names a message in the history and the region are kept, no text and no names. The chat files are never touched.
using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;

namespace MeshDos
{
    public sealed class ScopeBook
    {
        public const int Max = 5000;
        readonly string path;
        readonly Dictionary<long, string> map = new Dictionary<long, string>();
        bool dirty;
        long lastTry = long.MinValue / 2;

        /// <summary>A null folder keeps everything in memory.</summary>
        public ScopeBook(string dir)
        {
            path = string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, "scopes.json");
            if (path == null) return;
            object o;
            string text = FileUtil.ReadText(path, 1024 * 1024);
            if (text == null || !Json.TryParse(text, out o)) return;
            var d = o as Dictionary<string, object>;
            object m;
            if (d == null || !d.TryGetValue("messages", out m) || !(m is Dictionary<string, object>)) return;
            foreach (KeyValuePair<string, object> kv in (Dictionary<string, object>)m)
            {
                long id;
                var s = kv.Value as string;
                if (map.Count < Max && Valid(s) && long.TryParse(kv.Key, NumberStyles.None, CultureInfo.InvariantCulture, out id)) map[id] = s;
            }
        }

        static bool Valid(string s)
        {
            string name, why;
            return s == "?" || s == "*" || (!string.IsNullOrEmpty(s) && RegionKit.TryRegion(s, out name, out why) && name == s);
        }

        public string Get(DateTime local)
        {
            string s;
            return map.TryGetValue(local.Ticks, out s) ? s : null;
        }

        public void Put(DateTime local, string scope)
        {
            if (!Valid(scope)) return;
            map[local.Ticks] = scope;
            dirty = true;
            if (map.Count <= Max) return;
            var ids = new List<long>(map.Keys);
            ids.Sort();
            for (int i = 0; i < Max / 10; i++) map.Remove(ids[i]);          // the oldest go
        }

        public void Forget(DateTime local) { if (map.Remove(local.Ticks)) dirty = true; }
        public void ForgetAll() { if (map.Count > 0) { map.Clear(); dirty = true; } }

        /// <summary>Saves at most every 30 seconds.</summary>
        public void Tick(long nowMs) { if (dirty && nowMs - lastTry > 30000) { lastTry = nowMs; Save(); } }

        public void Save()
        {
            if (!dirty) return;
            if (path == null) { dirty = false; return; }
            var m = new Dictionary<string, object>();
            foreach (KeyValuePair<long, string> kv in map) m[kv.Key.ToString(CultureInfo.InvariantCulture)] = kv.Value;
            try { Directory.CreateDirectory(Path.GetDirectoryName(path)); } catch (Exception) { }
            if (FileUtil.WriteAtomic(path, Json.Write(Json.O("v", 1, "messages", m)))) dirty = false;
        }
    }
}