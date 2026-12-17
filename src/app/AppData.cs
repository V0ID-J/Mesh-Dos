// Files of the app that are not chats or radio settings: ui.json (page settings), window.json (size and place),
// the data folder choice. All of it lives in the data folder beside the exe (meshdos.ini and history\ belong to Store).
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace MeshDos
{
    static class FileUtil
    {
        static readonly UTF8Encoding Utf8 = new UTF8Encoding(false);

        public static bool WriteAtomic(string path, string text)
        {
            string tmp = path + ".tmp";
            try
            {
                File.WriteAllBytes(tmp, Utf8.GetBytes(text));
                try
                {
                    if (File.Exists(path)) File.Replace(tmp, path, null); else File.Move(tmp, path);
                }
                catch (Exception)
                {
                    File.Copy(tmp, path, true);
                    File.Delete(tmp);
                }
                return true;
            }
            catch (Exception)
            {
                try { if (File.Exists(tmp)) File.Delete(tmp); } catch (Exception) { }
                return false;
            }
        }

        public static string ReadText(string path, long maxBytes)
        {
            try
            {
                var fi = new FileInfo(path);
                if (!fi.Exists || fi.Length > maxBytes) return null;
                return File.ReadAllText(path, Encoding.UTF8);
            }
            catch (Exception) { return null; }
        }

        /// <summary>The data folder: beside the exe when that can be written, else under the user's local application data.</summary>
        public static string PickDataFolder(string exeDir, string forced)
        {
            if (!string.IsNullOrEmpty(forced)) return Path.GetFullPath(forced);
            string d = Path.Combine(exeDir, "data");
            if (CanWrite(d)) return d;
            string alt = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "MESHDOS", "data");
            return alt;
        }

        public static bool CanWrite(string dir)
        {
            try
            {
                Directory.CreateDirectory(dir);
                string p = Path.Combine(dir, ".probe-" + Guid.NewGuid().ToString("N"));
                File.WriteAllText(p, "1");
                File.Delete(p);
                return true;
            }
            catch (Exception) { return false; }
        }
    }

    /// <summary>data\ui.json: whatever the page wants to remember. Keys that start with an underscore belong to the host
    /// (first-seen times) and are never shown to the page or changed by it. A null folder keeps everything in memory.</summary>
    public sealed class UiStore
    {
        const long MaxBytes = 256 * 1024;
        readonly string path;
        Dictionary<string, object> data = new Dictionary<string, object>();

        public UiStore(string dir)
        {
            path = string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, "ui.json");
            if (path == null) return;
            string text = FileUtil.ReadText(path, MaxBytes * 4);
            object o;
            if (text != null && Json.TryParse(text, out o) && o is Dictionary<string, object>) data = (Dictionary<string, object>)o;
        }

        /// <summary>What the page may see.</summary>
        public Dictionary<string, object> ForPage()
        {
            var r = new Dictionary<string, object>();
            foreach (KeyValuePair<string, object> kv in data) if (!kv.Key.StartsWith("_", StringComparison.Ordinal)) r[kv.Key] = kv.Value;
            return r;
        }

        /// <summary>Sets the given keys (null removes a key). Returns null, or why nothing was changed.</summary>
        public string Merge(Dictionary<string, object> patch)
        {
            if (patch == null) return "Nothing to save.";
            var next = new Dictionary<string, object>(data);
            foreach (KeyValuePair<string, object> kv in patch)
            {
                if (kv.Key.Length == 0 || kv.Key.StartsWith("_", StringComparison.Ordinal)) continue;
                if (kv.Value == null) next.Remove(kv.Key); else next[kv.Key] = kv.Value;
            }
            string text = Json.Write(next);
            if (text.Length > MaxBytes) return "That is too much to remember.";
            data = next;
            Save(text);
            return null;
        }

        /// <summary>The region of each channel, by channel name. Kept apart from the page settings, so the page cannot overwrite them by accident.</summary>
        public Dictionary<string, string> LoadScopes()
        {
            var r = new Dictionary<string, string>();
            object o;
            if (!data.TryGetValue("_scopes", out o)) return r;
            var d = o as Dictionary<string, object>;
            if (d == null) return r;
            foreach (KeyValuePair<string, object> kv in d)
            {
                string name, why;
                if (kv.Value is string && r.Count < 500 && RegionKit.TryRegion((string)kv.Value, out name, out why)) r[kv.Key] = name;
            }
            return r;
        }

        public bool SaveScopes(Dictionary<string, string> scopes)
        {
            var d = new Dictionary<string, object>();
            foreach (KeyValuePair<string, string> kv in scopes) d[kv.Key] = kv.Value;
            data["_scopes"] = d;
            return Save(Json.Write(data));
        }

        bool Save(string text)
        {
            if (path == null) return false;
            try { Directory.CreateDirectory(Path.GetDirectoryName(path)); } catch (Exception) { }
            return FileUtil.WriteAtomic(path, text);
        }

        public FirstSeenBook LoadBook()
        {
            var b = new FirstSeenBook();
            object o;
            if (!data.TryGetValue("_firstSeen", out o)) return b;
            var radios = o as Dictionary<string, object>;
            if (radios == null) return b;
            foreach (KeyValuePair<string, object> r in radios)
            {
                var keys = r.Value as Dictionary<string, object>;
                if (keys == null) continue;
                foreach (KeyValuePair<string, object> k in keys)
                    if (k.Value is double && (double)k.Value >= 0 && (double)k.Value < 4e9) b.Load(r.Key, k.Key, (uint)(double)k.Value);
            }
            return b;
        }

        public void SaveBook(FirstSeenBook b, string skipRadio)
        {
            var radios = new Dictionary<string, object>();
            foreach (KeyValuePair<string, Dictionary<string, uint>> r in b.Data)
            {
                if (r.Key == skipRadio) continue;
                var keys = new Dictionary<string, object>();
                foreach (KeyValuePair<string, uint> k in r.Value) keys[k.Key] = k.Value;
                radios[r.Key] = keys;
            }
            data["_firstSeen"] = radios;
            Save(Json.Write(data));
        }
    }

    /// <summary>data\window.json: where the window was, and the title bar colours the page asked for last.</summary>
    sealed class WindowPrefs
    {
        public int X, Y, W, H, Dpi = 96;
        public bool Has, Maximized;
        public bool Dark = true;
        public string Caption, Text;

        readonly string path;

        public WindowPrefs(string dir) { path = string.IsNullOrEmpty(dir) ? null : Path.Combine(dir, "window.json"); }

        public void Load()
        {
            if (path == null) return;
            string text = FileUtil.ReadText(path, 16 * 1024);
            object o;
            if (text == null || !Json.TryParse(text, out o)) return;
            var a = new Args(o);
            long? x = a.Int("x"), y = a.Int("y"), w = a.Int("w"), h = a.Int("h"), dpi = a.Int("dpi");
            if (x.HasValue && y.HasValue && w.HasValue && h.HasValue && w.Value >= 200 && h.Value >= 200 && w.Value < 20000 && h.Value < 20000 && Math.Abs(x.Value) < 40000 && Math.Abs(y.Value) < 40000)
            {
                X = (int)x.Value; Y = (int)y.Value; W = (int)w.Value; H = (int)h.Value; Has = true;
                if (dpi.HasValue && dpi.Value >= 48 && dpi.Value <= 960) Dpi = (int)dpi.Value;
            }
            Maximized = a.Bool("max") == true;
            if (a.Bool("dark").HasValue) Dark = a.Bool("dark").Value;
            Caption = Color(a.Str("caption", null));
            Text = Color(a.Str("text", null));
        }

        public void Save()
        {
            if (path == null) return;
            var d = Json.O("dark", Dark);
            if (Has) { d["x"] = X; d["y"] = Y; d["w"] = W; d["h"] = H; d["dpi"] = Dpi; d["max"] = Maximized; }
            if (Caption != null) d["caption"] = Caption;
            if (Text != null) d["text"] = Text;
            try { Directory.CreateDirectory(Path.GetDirectoryName(path)); } catch (Exception) { }
            FileUtil.WriteAtomic(path, Json.Write(d));
        }

        /// <summary>"#rrggbb" in, "#RRGGBB" out; null for anything else.</summary>
        public static string Color(string s)
        {
            if (s == null || s.Length != 7 || s[0] != '#') return null;
            for (int i = 1; i < 7; i++) if (!Uri.IsHexDigit(s[i])) return null;
            return s.ToUpperInvariant();
        }
    }
}
