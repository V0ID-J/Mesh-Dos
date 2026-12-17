// /UITEST <script.js> <outdir>: runs the real app with an off-screen, never-activated window and lets a script drive the page.
// Script helpers (all async, use await): shot(name) wait(ms) until(fn, ms) size(w, h) click(sel) type(sel, text) key(combo) log(text) done(code)
// hover(sel) clickAt(x, y) report() -> {errors, problems, clipboard}; errors are script errors of the page, problems are commands answered with ok:false.
// Selectors are CSS, or text=Some words to find a visible element by its text. key() takes combos like Ctrl+K, Escape, Shift+Tab, ArrowDown.
// Pictures go to <outdir>\<name>.png (one CSS pixel is one picture pixel), the log to <outdir>\uitest.log, the exit code says how it went:
// 0 fine, 1 script error, 2 time limit (5 minutes) or no page, 3 web view problem, 5 the script went well but the page had errors.
using System;
using System.Collections.Generic;
using System.IO;
using System.Text;
using System.Threading.Tasks;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace MeshDos
{
    sealed class UiTest
    {
        const int LimitMs = 5 * 60 * 1000;

        readonly MainForm form;
        readonly string script, outDir, logPath;
        readonly Timer limit = new Timer();
        readonly Timer helloWait = new Timer();
        readonly DateTime t0 = DateTime.UtcNow;
        readonly Dictionary<string, int> events = new Dictionary<string, int>();
        CoreWebView2 core;
        bool helloSeen, started, finished;
        int helloTries, answersFailed;
        readonly List<object> pageErrors = new List<object>(), problems = new List<object>();

        public UiTest(MainForm f, string scriptPath, string outDir)
        {
            form = f;
            this.outDir = Path.GetFullPath(outDir);
            Directory.CreateDirectory(this.outDir);
            logPath = Path.Combine(this.outDir, "uitest.log");
            File.WriteAllText(logPath, "");
            string text;
            try { text = File.ReadAllText(scriptPath, Encoding.UTF8); }
            catch (Exception ex) { text = null; Log("cannot read the script: " + ex.Message); }
            script = text;
            limit.Interval = LimitMs;
            limit.Tick += delegate { limit.Stop(); Log("TIME LIMIT: the test ran for 5 minutes"); Finish(2); };
            limit.Start();
            helloWait.Interval = 50;
            helloWait.Tick += delegate { WaitForHello(); };
            if (script == null) form.BeginInvoke((Action)delegate { Finish(1); });
        }

        public void Log(string text)
        {
            double s = (DateTime.UtcNow - t0).TotalSeconds;
            try { File.AppendAllText(logPath, "[+" + s.ToString("0.0", System.Globalization.CultureInfo.InvariantCulture) + "s] " + text + "\r\n"); } catch (Exception) { }
        }

        // ------------------------------------------------------------------ set up

        public async Task AttachAsync(CoreWebView2 c)
        {
            core = c;
            await core.AddScriptToExecuteOnDocumentCreatedAsync(Prelude);
            await core.CallDevToolsProtocolMethodAsync("Runtime.enable", "{}");
            await core.CallDevToolsProtocolMethodAsync("Log.enable", "{}");
            await core.CallDevToolsProtocolMethodAsync("Emulation.setFocusEmulationEnabled", "{\"enabled\":true}");
            core.GetDevToolsProtocolEventReceiver("Runtime.exceptionThrown").DevToolsProtocolEventReceived +=
                delegate(object s, CoreWebView2DevToolsProtocolEventReceivedEventArgs e) { PageError("PAGE EXCEPTION " + Clip(Describe(e.ParameterObjectAsJson, "exceptionDetails"), 600)); };
            core.GetDevToolsProtocolEventReceiver("Runtime.consoleAPICalled").DevToolsProtocolEventReceived +=
                delegate(object s, CoreWebView2DevToolsProtocolEventReceivedEventArgs e) { OnConsole(e.ParameterObjectAsJson); };
            core.GetDevToolsProtocolEventReceiver("Log.entryAdded").DevToolsProtocolEventReceived +=
                delegate(object s, CoreWebView2DevToolsProtocolEventReceivedEventArgs e) { OnLogEntry(e.ParameterObjectAsJson); };
        }

        void PageError(string text)
        {
            if (pageErrors.Count < 100) pageErrors.Add(text);
            Log(text);
        }

        static string Clip(string s, int n) { return s == null ? "" : s.Length <= n ? s : s.Substring(0, n) + "..."; }

        static string Describe(string json, string key)
        {
            object o;
            if (!Json.TryParse(json, out o)) return json;
            var d = o as Dictionary<string, object>;
            if (d == null || !d.ContainsKey(key)) return json;
            var x = d[key] as Dictionary<string, object>;
            if (x == null) return Json.Write(d[key]);
            object ex;
            var exc = x.TryGetValue("exception", out ex) ? ex as Dictionary<string, object> : null;
            string desc = exc != null && exc.ContainsKey("description") ? exc["description"] as string : null;
            object line;
            x.TryGetValue("lineNumber", out line);
            return (desc ?? Json.Write(x.ContainsKey("text") ? x["text"] : "?")) + " (line " + Json.Write(line) + ")";
        }

        void OnConsole(string json)
        {
            object o;
            if (!Json.TryParse(json, out o)) return;
            var d = o as Dictionary<string, object>;
            if (d == null) return;
            string type = new Args(d).Str("type", "");
            if (type != "error" && type != "warning" && type != "assert") return;
            var sb = new StringBuilder();
            var args = d.ContainsKey("args") ? d["args"] as List<object> : null;
            if (args != null)
                foreach (object a in args)
                {
                    var ad = a as Dictionary<string, object>;
                    if (ad == null) continue;
                    object v;
                    if (ad.TryGetValue("value", out v)) sb.Append(Json.Write(v)).Append(' ');
                    else if (ad.TryGetValue("description", out v)) sb.Append(v).Append(' ');
                }
            string line = "console." + type + ": " + Clip(sb.ToString().Trim(), 500);
            if (type == "warning") Log(line); else PageError(line);
        }

        void OnLogEntry(string json)
        {
            object o;
            if (!Json.TryParse(json, out o)) return;
            var d = o as Dictionary<string, object>;
            var e = d != null && d.ContainsKey("entry") ? d["entry"] as Dictionary<string, object> : null;
            if (e == null) return;
            var a = new Args(e);
            string level = a.Str("level", "");
            if (level != "error" && level != "warning") return;
            string source = a.Str("source", "?"), url = a.Str("url", "");
            string line = "browser " + level + " (" + source + "): " + Clip(a.Str("text", ""), 300) + " " + Clip(url, 100);
            // a map tile that does not load is the weather of the internet; everything else is a fault of the page
            if (level == "error" && (source != "network" || NetPolicy.MainPage(url))) PageError(line); else Log(line);
        }

        // ------------------------------------------------------------------ messages in and out

        /// <summary>Every message from the page comes here first. True when it was a test command.</summary>
        public bool TryHandle(string json)
        {
            object o;
            if (!Json.TryParse(json, out o)) return false;
            var d = o as Dictionary<string, object>;
            if (d == null) return false;
            var a = new Args(d);
            string cmd = a.Str("cmd", "");
            if (cmd == "hello") helloSeen = true;
            if (!cmd.StartsWith("uitest.", StringComparison.Ordinal)) return false;
            object id;
            d.TryGetValue("id", out id);
            Run(id as string, cmd.Substring(7), new Args(d.ContainsKey("args") ? d["args"] : null));
            return true;
        }

        /// <summary>Everything the app sends to the page passes by here, for the summary at the end.</summary>
        public void Outgoing(string json)
        {
            object o;
            if (!Json.TryParse(json, out o)) return;
            var d = o as Dictionary<string, object>;
            if (d == null) return;
            var a = new Args(d);
            string ev = a.Str("ev", null);
            if (ev != null) { int n; events.TryGetValue(ev, out n); events[ev] = n + 1; return; }
            if (a.Bool("ok") == false) { answersFailed++; if (problems.Count < 100) problems.Add(a.Str("text", "")); Log("command answered with a problem: " + Clip(a.Str("text", ""), 200)); }
        }

        void Reply(string id, bool ok, object data, string text)
        {
            if (core == null || id == null) return;
            string js = "window.__ut&&window.__ut.reply(" + Json.Write(id) + "," + (ok ? "true" : "false") + "," + Json.Write(data) + "," + Json.Write(text ?? "") + ")";
            try { core.ExecuteScriptAsync(js); } catch (Exception) { }
        }

        async void Run(string id, string op, Args a)
        {
            string err = null;
            object data = null;
            try { data = await Exec(op, a); }
            catch (Exception ex) { err = ex.Message; }
            if (err != null) Log("test command " + op + " failed: " + err);
            Reply(id, err == null, data, err);
        }

        async Task<object> Exec(string op, Args a)
        {
            switch (op)
            {
                case "shot":
                    {
                        string name = Safe(a.Str("name", "shot"));
                        if (!name.EndsWith(".png", StringComparison.OrdinalIgnoreCase)) name += ".png";
                        string path = Path.Combine(outDir, name);
                        using (FileStream fs = File.Create(path))
                            await core.CapturePreviewAsync(CoreWebView2CapturePreviewImageFormat.Png, fs);
                        Log("picture " + name + " " + form.ClientSizeNow.Width + "x" + form.ClientSizeNow.Height);
                        return path;
                    }
                case "size":
                    {
                        long? w = a.Int("w"), h = a.Int("h");
                        if (!w.HasValue || !h.HasValue || w.Value < 100 || h.Value < 100 || w.Value > 8000 || h.Value > 8000) throw new ArgumentException("size needs width and height between 100 and 8000");
                        form.SetClientSizeTest((int)w.Value, (int)h.Value);
                        await Task.Delay(120);
                        Log("size " + form.ClientSizeNow.Width + "x" + form.ClientSizeNow.Height);
                        return Json.O("w", form.ClientSizeNow.Width, "h", form.ClientSizeNow.Height);
                    }
                case "mouse":
                    {
                        double x = a.Num("x") ?? 0, y = a.Num("y") ?? 0;
                        string pos = "\"x\":" + Json.Write(x) + ",\"y\":" + Json.Write(y);
                        await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", "{\"type\":\"mouseMoved\"," + pos + "}");
                        await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", "{\"type\":\"mousePressed\"," + pos + ",\"button\":\"left\",\"buttons\":1,\"clickCount\":1}");
                        await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", "{\"type\":\"mouseReleased\"," + pos + ",\"button\":\"left\",\"buttons\":0,\"clickCount\":1}");
                        return null;
                    }
                case "insert":
                    await core.CallDevToolsProtocolMethodAsync("Input.insertText", Json.Write(Json.O("text", a.Str("text", ""))));
                    return null;
                case "key":
                    {
                        int mods = (int)(a.Int("mods") ?? 0);
                        string text = a.Str("text", null);
                        var p = Json.O("key", a.Str("key", ""), "code", a.Str("code", ""), "windowsVirtualKeyCode", (int)(a.Int("vk") ?? 0), "modifiers", mods);
                        bool typed = text != null && (mods & 3) == 0;            // no Alt or Ctrl
                        p["type"] = typed ? "keyDown" : "rawKeyDown";
                        if (typed) p["text"] = text;
                        await core.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", Json.Write(p));
                        p["type"] = "keyUp";
                        p.Remove("text");
                        await core.CallDevToolsProtocolMethodAsync("Input.dispatchKeyEvent", Json.Write(p));
                        return null;
                    }
                case "hover":
                    await core.CallDevToolsProtocolMethodAsync("Input.dispatchMouseEvent", "{\"type\":\"mouseMoved\",\"x\":" + Json.Write(a.Num("x") ?? 0) + ",\"y\":" + Json.Write(a.Num("y") ?? 0) + "}");
                    return null;
                case "report":
                    return Json.O("errors", pageErrors, "problems", problems, "clipboard", form.LastClipboard);
                case "log":
                    Log("script: " + Clip(a.Str("text", ""), 2000));
                    return null;
                case "done":
                    {
                        long? code = a.Int("code");
                        form.BeginInvoke((Action)delegate { Finish((int)(code ?? 0)); });
                        return null;
                    }
                case "fail":
                    Log("SCRIPT ERROR: " + Clip(a.Str("text", ""), 2000));
                    form.BeginInvoke((Action)delegate { Finish(1); });
                    return null;
            }
            throw new ArgumentException("unknown test command " + op);
        }

        static string Safe(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in s ?? "") if (sb.Length < 80 && ((c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || (c >= '0' && c <= '9') || c == '-' || c == '_' || c == '.')) sb.Append(c);
            string r = sb.ToString().Trim('.');
            return r.Length == 0 ? "shot" : r;
        }

        // ------------------------------------------------------------------ running the script

        public void PageLoaded(bool ok)
        {
            if (started || finished) return;
            if (!ok) { Log("the page did not load"); Finish(2); return; }
            started = true;
            Log("page loaded");
            helloWait.Start();
        }

        void WaitForHello()
        {
            if (!helloSeen && ++helloTries < 120) return;               // up to 6 seconds
            helloWait.Stop();
            Log(helloSeen ? "page said hello" : "the page did not say hello within 6 seconds; running the script anyway");
            RunScript();
        }

        async void RunScript()
        {
            string wrapped = "(async function(){try{\n" + script + "\n}catch(e){await window.__ut.fail(e);return;}await window.__ut.end();})();";
            string err = null;
            try
            {
                CoreWebView2ExecuteScriptResult r = await core.ExecuteScriptWithResultAsync(wrapped);
                if (!r.Succeeded) err = r.Exception != null ? r.Exception.Message : "the script could not start";
            }
            catch (Exception ex) { err = ex.Message; }
            if (err != null) { Log("SCRIPT ERROR (start): " + Clip(err, 1000)); Finish(1); }
        }

        void Finish(int code)
        {
            if (finished) return;
            finished = true;
            limit.Stop(); helloWait.Stop();
            if (code == 0 && pageErrors.Count > 0) { Log("THE PAGE HAD " + pageErrors.Count + " ERROR(S), see above"); code = 5; }
            var sb = new StringBuilder("events: ");
            foreach (KeyValuePair<string, int> kv in events) sb.Append(kv.Key).Append('=').Append(kv.Value).Append(' ');
            Log(sb.ToString().Trim());
            Log("RESULT exit code " + code + (answersFailed > 0 ? " (" + answersFailed + " commands were answered with a problem)" : ""));
            form.EndTest(code);
        }

        // ------------------------------------------------------------------ page side helpers

        const string Prelude = @"
(function () {
  if (window.top !== window || window.__ut) return;
  var seq = 0, pend = {};
  function host(op, a) {
    return new Promise(function (res, rej) {
      var id = 'ut' + (++seq);
      pend[id] = { res: res, rej: rej };
      window.chrome.webview.postMessage({ id: id, cmd: 'uitest.' + op, args: a || {} });
    });
  }
  window.__ut = {
    reply: function (id, ok, data, text) { var p = pend[id]; if (!p) return; delete pend[id]; if (ok) p.res(data); else p.rej(new Error(text || 'failed')); },
    fail: function (e) { return host('fail', { text: String((e && e.stack) || e) }); },
    end: function () { return host('done', { code: 0 }); }
  };
  function frames() { return new Promise(function (r) { requestAnimationFrame(function () { requestAnimationFrame(r); }); }); }
  window.wait = function (ms) { return new Promise(function (r) { setTimeout(r, ms); }); };
  window.until = async function (fn, ms, what) {
    var end = Date.now() + (ms || 10000), v;
    while (true) {
      try { v = await fn(); } catch (e) { v = null; }
      if (v) return v;
      if (Date.now() > end) throw new Error('timed out waiting for ' + (what || String(fn).slice(0, 100)));
      await window.wait(50);
    }
  };
  function shown(el) {
    if (!el || !el.getClientRects().length) return false;
    var s = getComputedStyle(el);
    return s.visibility !== 'hidden' && s.display !== 'none';
  }
  function find(sel) {
    if (sel.indexOf('text=') === 0) {
      var want = sel.slice(5).trim().toLowerCase(), best = null, bestLen = 1e9;
      var all = document.querySelectorAll('button, a, input[type=button], [role], label, summary, li, h1, h2, h3, h4, p, span, div');
      for (var i = 0; i < all.length; i++) {
        var t = (all[i].innerText || all[i].value || all[i].getAttribute('aria-label') || '').trim().toLowerCase();
        if (t.indexOf(want) >= 0 && shown(all[i]) && t.length < bestLen) { best = all[i]; bestLen = t.length; }
      }
      return best;
    }
    var el = document.querySelector(sel);
    return shown(el) ? el : null;
  }
  window.shot = async function (name) { await frames(); await window.wait(80); return host('shot', { name: name }); };
  window.size = async function (w, h) { await host('size', { w: w, h: h }); await frames(); await window.wait(200); };
  window.click = async function (sel) {
    var el = await window.until(function () { return find(sel); }, 8000, 'something to click: ' + sel);
    el.scrollIntoView({ block: 'center', inline: 'center' });
    await frames();
    var r = el.getBoundingClientRect();
    await host('mouse', { x: r.left + r.width / 2, y: r.top + r.height / 2 });
    await window.wait(80);
  };
  window.clickAt = async function (x, y) { await host('mouse', { x: x, y: y }); await window.wait(80); };
  window.hover = async function (sel) {
    var el = await window.until(function () { return find(sel); }, 8000, 'something to point at: ' + sel), r = el.getBoundingClientRect();
    await host('hover', { x: r.left + r.width / 2, y: r.top + r.height / 2 });
    await window.wait(80);
  };
  window.report = function () { return host('report'); };
  window.type = async function (sel, text, opts) {
    await window.click(sel);
    var el = document.activeElement;
    if (opts && opts.replace && el && el.select) el.select();
    await host('insert', { text: text });
    await window.wait(40);
  };
  var NAMED = {
    enter: ['Enter', 'Enter', 13, '\r'], escape: ['Escape', 'Escape', 27], esc: ['Escape', 'Escape', 27], tab: ['Tab', 'Tab', 9],
    backspace: ['Backspace', 'Backspace', 8], delete: ['Delete', 'Delete', 46], space: [' ', 'Space', 32, ' '],
    arrowup: ['ArrowUp', 'ArrowUp', 38], arrowdown: ['ArrowDown', 'ArrowDown', 40], arrowleft: ['ArrowLeft', 'ArrowLeft', 37], arrowright: ['ArrowRight', 'ArrowRight', 39],
    home: ['Home', 'Home', 36], end: ['End', 'End', 35], pageup: ['PageUp', 'PageUp', 33], pagedown: ['PageDown', 'PageDown', 34]
  };
  var PUNCT = { '/': ['Slash', 191], ',': ['Comma', 188], '.': ['Period', 190], '-': ['Minus', 189], '=': ['Equal', 187], ';': ['Semicolon', 186], '?': ['Slash', 191] };
  function combo(c) {
    var parts = c.split('+'), k = parts.pop(), mods = 0, ctrl = false, alt = false, shift = false;
    parts.forEach(function (p) {
      p = p.toLowerCase();
      if (p === 'ctrl' || p === 'control') { mods |= 2; ctrl = true; } else if (p === 'alt') { mods |= 1; alt = true; }
      else if (p === 'shift') { mods |= 8; shift = true; } else if (p === 'meta' || p === 'cmd' || p === 'win') mods |= 4;
    });
    var lk = k.toLowerCase(), n = NAMED[lk], o = { mods: mods };
    if (n) { o.key = n[0]; o.code = n[1]; o.vk = n[2]; if (n[3]) o.text = n[3]; return o; }
    if (/^f([1-9]|1[0-2])$/.test(lk)) { o.key = k.toUpperCase(); o.code = o.key; o.vk = 111 + parseInt(lk.slice(1), 10); return o; }
    if (k.length === 1) {
      var up = k.toUpperCase();
      if (/[a-z]/i.test(k)) { o.key = shift ? up : k.toLowerCase(); o.code = 'Key' + up; o.vk = up.charCodeAt(0); }
      else if (/[0-9]/.test(k)) { o.key = k; o.code = 'Digit' + k; o.vk = k.charCodeAt(0); }
      else { var pc = PUNCT[k] || ['', 0]; o.key = k; o.code = pc[0]; o.vk = pc[1]; }
      o.text = o.key;
      return o;
    }
    throw new Error('unknown key: ' + c);
  }
  window.key = async function (c) { await host('key', combo(c)); await window.wait(60); };
  window.log = function (t) { return host('log', { text: String(t) }); };
  window.done = function (code) { return host('done', { code: code | 0 }); };
})();
";
    }
}
