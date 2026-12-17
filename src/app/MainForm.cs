// The one window: a WinForms form that hosts WebView2 and the radio session. It is also the IBridgeHost for the real app.
// In test mode (/UITEST) the window is created off screen, never activated and not in the taskbar.
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.IO;
using System.Media;
using System.Runtime.InteropServices;
using System.Text;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace MeshDos
{
    sealed class AppOptions
    {
        public bool Test;                       // /UITEST: off screen, own data folder, fake Bluetooth
        public string Script, OutDir;
        public string DataDir, WebDir, ExeDir;
    }

    sealed class MainForm : Form, IBridgeHost
    {
        public const string ShowMessageName = "MESHDOS_SHOW_WINDOW_v1";
        public static readonly uint ShowMessage = RegisterWindowMessage(ShowMessageName);

        const int WM_GETMINMAXINFO = 0x0024;
        const int WS_EX_NOACTIVATE = 0x08000000, WS_EX_TOOLWINDOW = 0x00000080;
        const int MinW = 420, MinH = 560;       // client area, in 96 dpi pixels
        const int OffScreen = -32000;

        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern uint RegisterWindowMessage(string name);
        [DllImport("user32.dll")] static extern int GetWindowLong(IntPtr h, int i);
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool FlashWindowEx(ref FLASHWINFO f);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern uint GetDpiForWindow(IntPtr h);
        [DllImport("user32.dll")] static extern IntPtr GetWindowDpiAwarenessContext(IntPtr h);
        [DllImport("user32.dll")] static extern int GetAwarenessFromDpiAwarenessContext(IntPtr c);
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [DllImport("dwmapi.dll")] static extern int DwmSetWindowAttribute(IntPtr hwnd, int attr, ref int value, int size);

        [StructLayout(LayoutKind.Sequential)]
        struct FLASHWINFO { public uint cbSize; public IntPtr hwnd; public uint dwFlags; public uint uCount; public uint dwTimeout; }

        [StructLayout(LayoutKind.Sequential)]
        struct POINT { public int x, y; }

        [StructLayout(LayoutKind.Sequential)]
        struct MINMAXINFO { public POINT ptReserved, ptMaxSize, ptMaxPosition, ptMinTrackSize, ptMaxTrackSize; }

        readonly AppOptions opt;
        readonly Store store;
        readonly Settings settings;
        readonly UiStore ui;
        readonly WindowPrefs prefs;
        readonly Session session;
        readonly Bridge bridge;
        readonly SoundFx dosSound;
        readonly Timer timer = new Timer();
        readonly Timer showTimer = new Timer();
        readonly string dataDir;
        readonly Color bg;

        CoreWebView2Environment env;
        CoreWebView2Controller controller;
        CoreWebView2 core;
        UiTest uitest;
        bool shown, closing, fatal, fallbackPage;
        long lastReload;
        public string LastClipboard = "";       // test mode keeps the clipboard text here instead of touching the real clipboard

        public MainForm(AppOptions o)
        {
            opt = o;
            dataDir = o.DataDir;
            AutoScaleMode = AutoScaleMode.None;
            Text = AppInfo.Name;
            try { Icon = Icon.ExtractAssociatedIcon(Application.ExecutablePath); } catch (Exception) { }

            store = new Store(dataDir);
            settings = store.LoadSettings();
            ui = new UiStore(dataDir);
            prefs = new WindowPrefs(o.Test ? null : dataDir);
            if (!o.Test) prefs.Load();
            if (prefs.Caption == null) prefs.Dark = SystemUsesDarkApps();
            bg = prefs.Caption != null ? ColorTranslator.FromHtml(prefs.Caption) : (prefs.Dark ? Color.FromArgb(0x1F, 0x1F, 0x1F) : Color.FromArgb(0xF3, 0xF3, 0xF3));
            BackColor = bg;

            ILinkFactory links = o.Test ? (ILinkFactory)new TestLinkFactory() : new LinkFactory();
            dosSound = o.Test ? null : new SoundFx(settings);
            session = new Session(Post, store, settings);
            bridge = new Bridge(this, session, store, settings, links, ui, dosSound, null);

            StartPosition = FormStartPosition.Manual;
            if (o.Test)
            {
                ShowInTaskbar = false;
                Location = new Point(OffScreen, OffScreen);
                ClientSize = new Size(1280, 800);
            }
            else PlaceFromPrefs();

            timer.Interval = 33;
            timer.Tick += delegate { OnTick(); };
            showTimer.Interval = 4000;
            showTimer.Tick += delegate { showTimer.Stop(); if (!shown) ShowNow(); };
        }

        // ------------------------------------------------------------------ window basics

        protected override CreateParams CreateParams
        {
            get
            {
                CreateParams cp = base.CreateParams;
                if (opt != null && opt.Test)
                {
                    cp.ExStyle |= WS_EX_NOACTIVATE | WS_EX_TOOLWINDOW;
                    cp.X = OffScreen; cp.Y = OffScreen;
                }
                return cp;
            }
        }

        protected override bool ShowWithoutActivation { get { return opt.Test; } }

        static bool SystemUsesDarkApps()
        {
            try
            {
                using (Microsoft.Win32.RegistryKey k = Microsoft.Win32.Registry.CurrentUser.OpenSubKey(@"Software\Microsoft\Windows\CurrentVersion\Themes\Personalize"))
                {
                    object v = k == null ? null : k.GetValue("AppsUseLightTheme");
                    return v is int && (int)v == 0;
                }
            }
            catch (Exception) { return false; }
        }

        [DllImport("user32.dll")] static extern uint GetDpiForSystem();

        // Form.DeviceDpi stays at 96 in .NET Framework unless high-dpi resizing is switched on, so ask Windows
        int WinDpi
        {
            get
            {
                try { if (IsHandleCreated) { uint d = GetDpiForWindow(Handle); if (d >= 48 && d <= 960) return (int)d; } } catch (Exception) { }
                return SystemDpi();
            }
        }

        static int SystemDpi()
        {
            try { uint d = GetDpiForSystem(); return d >= 48 && d <= 960 ? (int)d : 96; }
            catch (Exception) { return 96; }
        }

        void PlaceFromPrefs()
        {
            Rectangle work = Screen.PrimaryScreen.WorkingArea;
            if (prefs.Has)
            {
                var r = new Rectangle(prefs.X, prefs.Y, prefs.W, prefs.H);
                Rectangle best = Rectangle.Empty;
                foreach (Screen s in Screen.AllScreens)
                {
                    Rectangle i = Rectangle.Intersect(s.WorkingArea, r);
                    if (i.Width * i.Height > best.Width * best.Height) best = i;
                }
                if (best.Width >= 120 && best.Height >= 60)
                {
                    Location = new Point(prefs.X, prefs.Y);
                    Size = new Size(prefs.W, prefs.H);
                    return;
                }
            }
            double k = SystemDpi() / 96.0;                     // 1180 x 780 at 96 dpi
            int w = Math.Min((int)(1180 * k), work.Width - (int)(80 * k)), h = Math.Min((int)(780 * k), work.Height - (int)(80 * k));
            Size = new Size(Math.Max(w, (int)(500 * k)), Math.Max(h, (int)(560 * k)));
            Location = new Point(work.Left + (work.Width - Width) / 2, work.Top + (work.Height - Height) / 2);
        }

        protected override void OnHandleCreated(EventArgs e)
        {
            base.OnHandleCreated(e);
            ApplyDwm();
        }

        void ApplyDwm()
        {
            if (!IsHandleCreated) return;
            try
            {
                int dark = prefs.Dark ? 1 : 0;
                Dwm(20, ref dark);         // dark title bar (Windows 10 2004 and later)
                if (!DwmOk) Dwm(19, ref dark);         // older builds
                if (prefs.Caption != null)
                {
                    int cap = Colorref(prefs.Caption);
                    Dwm(35, ref cap);      // caption colour (Windows 11)
                    Dwm(34, ref cap);      // border colour
                }
                if (prefs.Text != null)
                {
                    int tx = Colorref(prefs.Text);
                    Dwm(36, ref tx);       // caption text
                }
            }
            catch (Exception) { }                                       // older Windows: the plain title bar stays
        }

        bool DwmOk;

        void Dwm(int attr, ref int value)
        {
            int hr = DwmSetWindowAttribute(Handle, attr, ref value, 4);
            DwmOk = hr == 0;
            if (hr != 0 && opt.Test) Log("dwm attribute " + attr + " not accepted: 0x" + hr.ToString("X8"));
        }

        static int Colorref(string html)
        {
            Color c = ColorTranslator.FromHtml(html);
            return c.R | (c.G << 8) | (c.B << 16);
        }

        protected override void WndProc(ref Message m)
        {
            if (m.Msg == WM_GETMINMAXINFO && IsHandleCreated)
            {
                base.WndProc(ref m);
                try
                {
                    var mmi = (MINMAXINFO)Marshal.PtrToStructure(m.LParam, typeof(MINMAXINFO));
                    double scale = opt.Test ? 1.0 : WinDpi / 96.0;
                    int ncw = Width - ClientSize.Width, nch = Height - ClientSize.Height;
                    mmi.ptMinTrackSize.x = (int)Math.Round(MinW * scale) + Math.Max(0, ncw);
                    mmi.ptMinTrackSize.y = (int)Math.Round(MinH * scale) + Math.Max(0, nch);
                    Marshal.StructureToPtr(mmi, m.LParam, false);
                }
                catch (Exception) { }
                return;
            }
            if (m.Msg == (int)ShowMessage && ShowMessage != 0)
            {
                if (shown && !opt.Test)
                {
                    if (WindowState == FormWindowState.Minimized) WindowState = FormWindowState.Normal;
                    Show();
                    SetForegroundWindow(Handle);
                    Activate();
                }
                return;
            }
            base.WndProc(ref m);
        }

        protected override void OnResize(EventArgs e)
        {
            base.OnResize(e);
            FitWeb();
        }

        protected override void OnResizeEnd(EventArgs e)
        {
            base.OnResizeEnd(e);
            SavePrefs();
        }

        protected override void OnActivated(EventArgs e)
        {
            base.OnActivated(e);
            try { if (controller != null && !opt.Test) controller.MoveFocus(CoreWebView2MoveFocusReason.Programmatic); } catch (Exception) { }
        }

        void FitWeb()
        {
            if (controller == null || WindowState == FormWindowState.Minimized) return;
            try { controller.Bounds = new Rectangle(0, 0, Math.Max(1, ClientSize.Width), Math.Max(1, ClientSize.Height)); } catch (Exception) { }
        }

        void SavePrefs()
        {
            if (opt.Test || !shown || WindowState == FormWindowState.Minimized) return;
            Rectangle r = WindowState == FormWindowState.Normal ? Bounds : RestoreBounds;
            prefs.X = r.X; prefs.Y = r.Y; prefs.W = r.Width; prefs.H = r.Height; prefs.Dpi = WinDpi;
            prefs.Maximized = WindowState == FormWindowState.Maximized;
            prefs.Has = true;
            prefs.Save();
        }

        // ------------------------------------------------------------------ start up

        /// <summary>Creates the window handle (the window stays hidden) and starts the web view. The window appears when the page has loaded.</summary>
        public void Begin()
        {
            IntPtr h = Handle;
            if (opt.Test)
            {
                if (!string.IsNullOrEmpty(opt.Script)) uitest = new UiTest(this, opt.Script, opt.OutDir);
                else uitest = null;
            }
            timer.Start();
            showTimer.Start();
            InitWeb();
        }

        async void InitWeb()
        {
            try
            {
                string udf = Path.Combine(dataDir, "webview");
                Directory.CreateDirectory(udf);
                var o = new CoreWebView2EnvironmentOptions();
                if (opt.Test) o.AdditionalBrowserArguments = "--disable-features=CalculateNativeWinOcclusion --disable-backgrounding-occluded-windows --disable-renderer-backgrounding --disable-background-timer-throttling";
                env = await CoreWebView2Environment.CreateAsync(null, udf, o);
                controller = await env.CreateCoreWebView2ControllerAsync(Handle);
                core = controller.CoreWebView2;
                controller.DefaultBackgroundColor = bg;
                if (opt.Test)
                {
                    controller.ShouldDetectMonitorScaleChanges = false;
                    controller.RasterizationScale = 1.0;                // one CSS pixel is one picture pixel
                }
                Configure();
                if (uitest != null) await uitest.AttachAsync(core);
                FitWeb();
                controller.IsVisible = true;
                string index = Path.Combine(opt.WebDir, "index.html");
                if (File.Exists(index)) core.Navigate("https://" + NetPolicy.AppHost + "/index.html");
                else
                {
                    fallbackPage = true;
                    core.NavigateToString("<!doctype html><meta charset=utf-8><body style='font:16px Segoe UI,sans-serif;padding:32px;background:#1f1f1f;color:#eee'><h2>MESHDOS</h2><p>The interface files are missing. Please unpack the whole MESHDOS folder again and keep the folder called web next to MESHDOS.EXE.</p>");
                }
            }
            catch (Exception ex)
            {
                Fatal(ex);
            }
        }

        void Configure()
        {
            CoreWebView2Settings s = core.Settings;
            s.AreDevToolsEnabled = false;
            s.AreDefaultContextMenusEnabled = false;
            s.AreDefaultScriptDialogsEnabled = false;
            s.AreHostObjectsAllowed = false;
            s.IsBuiltInErrorPageEnabled = false;
            s.IsStatusBarEnabled = false;
            s.IsZoomControlEnabled = false;
            s.IsPinchZoomEnabled = false;
            s.IsSwipeNavigationEnabled = false;
            s.IsPasswordAutosaveEnabled = false;
            s.IsGeneralAutofillEnabled = false;
            s.AreBrowserAcceleratorKeysEnabled = false;
            s.IsWebMessageEnabled = true;
            s.IsScriptEnabled = true;
            // SmartScreen (IsReputationCheckingRequired) is left at its default: on.

            core.SetVirtualHostNameToFolderMapping(NetPolicy.AppHost, opt.WebDir, CoreWebView2HostResourceAccessKind.DenyCors);
            core.AddWebResourceRequestedFilter("*", CoreWebView2WebResourceContext.All);
            core.WebResourceRequested += OnResourceRequested;
            core.NavigationStarting += delegate(object sender, CoreWebView2NavigationStartingEventArgs e)
            {
                bool ok = NetPolicy.MainPage(e.Uri) || (fallbackPage && e.Uri.StartsWith("data:", StringComparison.OrdinalIgnoreCase));
                if (!ok) { e.Cancel = true; Log("blocked navigation"); }
            };
            core.FrameNavigationStarting += delegate(object sender, CoreWebView2NavigationStartingEventArgs e)
            {
                if (!NetPolicy.FramePage(e.Uri)) { e.Cancel = true; Log("blocked frame navigation"); }
            };
            core.NewWindowRequested += delegate(object sender, CoreWebView2NewWindowRequestedEventArgs e) { e.Handled = true; };
            core.DownloadStarting += delegate(object sender, CoreWebView2DownloadStartingEventArgs e) { e.Cancel = true; e.Handled = true; };
            core.PermissionRequested += delegate(object sender, CoreWebView2PermissionRequestedEventArgs e) { e.State = CoreWebView2PermissionState.Deny; };
            core.ScriptDialogOpening += delegate(object sender, CoreWebView2ScriptDialogOpeningEventArgs e) { Log("script dialog suppressed"); };
            core.ProcessFailed += OnProcessFailed;
            core.WebMessageReceived += OnWebMessage;
            core.NavigationCompleted += OnNavigated;
        }

        void OnResourceRequested(object sender, CoreWebView2WebResourceRequestedEventArgs e)
        {
            string uri = e.Request.Uri;
            if (NetPolicy.Allowed(uri)) return;
            e.Response = env.CreateWebResourceResponse(null, 403, "Blocked", "Content-Type: text/plain");
            Log("blocked request to " + HostOf(uri));
        }

        static string HostOf(string uri)
        {
            Uri u;
            return Uri.TryCreate(uri, UriKind.Absolute, out u) ? u.Scheme + "://" + u.Host : "?";
        }

        void OnNavigated(object sender, CoreWebView2NavigationCompletedEventArgs e)
        {
            if (!shown) ShowNow();
            if (uitest != null) uitest.PageLoaded(e.IsSuccess);
        }

        void OnProcessFailed(object sender, CoreWebView2ProcessFailedEventArgs e)
        {
            Log("web process failed: " + e.ProcessFailedKind);
            if (e.ProcessFailedKind == CoreWebView2ProcessFailedKind.BrowserProcessExited)
            {
                Fatal(new InvalidOperationException("browser process exited"));
                return;
            }
            long now = Environment.TickCount;
            if (now - lastReload < 5000) return;                // not in a loop
            lastReload = now;
            try { core.Reload(); } catch (Exception) { }
        }

        void OnWebMessage(object sender, CoreWebView2WebMessageReceivedEventArgs e)
        {
            if (closing) return;
            if (!Bridge.OriginOk(e.Source)) { Log("message from another page ignored"); return; }
            string json = e.WebMessageAsJson;
            if (uitest != null && uitest.TryHandle(json)) return;
            bridge.Handle(json);
        }

        void ShowNow()
        {
            if (shown || closing) return;
            shown = true;
            showTimer.Stop();
            if (!opt.Test && prefs.Has && prefs.Dpi > 0 && prefs.Dpi != WinDpi && WindowState == FormWindowState.Normal) Size = new Size(prefs.W * WinDpi / prefs.Dpi, prefs.H * WinDpi / prefs.Dpi);
            if (!opt.Test && prefs.Has && prefs.Maximized) WindowState = FormWindowState.Maximized;
            Show();
            FitWeb();
            if (opt.Test) SelfCheck();
            if (opt.Test) Log("window shown off screen at " + Left + "," + Top + ", dpi " + WinDpi + ", min width " + MinW + ", style noactivate+toolwindow");
            if (!opt.Test) { Activate(); }
        }

        /// <summary>Test mode only: writes what the window manager says about this window to the log.</summary>
        void SelfCheck()
        {
            try
            {
                int aw = GetAwarenessFromDpiAwarenessContext(GetWindowDpiAwarenessContext(Handle));      // 0 unaware, 1 system, 2 per monitor (2 also for V2: see the context)
                RECT r;
                GetWindowRect(Handle, out r);
                IntPtr mm = Marshal.AllocHGlobal(Marshal.SizeOf(typeof(MINMAXINFO)));
                try
                {
                    Marshal.StructureToPtr(new MINMAXINFO(), mm, false);
                    SendMessage(Handle, WM_GETMINMAXINFO, IntPtr.Zero, mm);
                    var m = (MINMAXINFO)Marshal.PtrToStructure(mm, typeof(MINMAXINFO));
                    Log("window check: awareness " + aw + " (2 = per monitor), window dpi " + GetDpiForWindow(Handle) + ", system dpi " + SystemDpi() + ", rect " + r.L + "," + r.T + " " + (r.R - r.L) + "x" + (r.B - r.T) + ", exstyle 0x" + GetWindowLong(Handle, -20).ToString("X") + ", minimum window size " + m.ptMinTrackSize.x + "x" + m.ptMinTrackSize.y + " for a client of " + MinW + "x" + MinH + ", taskbar " + ShowInTaskbar);
                }
                finally { Marshal.FreeHGlobal(mm); }
            }
            catch (Exception ex) { Log("window check failed: " + ex.GetType().Name); }
        }

        void Fatal(Exception ex)
        {
            if (fatal) return;
            fatal = true;
            Log("fatal: " + ex.GetType().FullName + "\r\n" + ex.StackTrace);
            Program.ExitCode = 3;
            string text = "MESHDOS could not start its web view.\r\n\r\n" +
                (ex is WebView2RuntimeNotFoundException ? Program.MissingRuntimeText : "Restart MESHDOS. If this keeps happening, restart the PC.");
            if (!opt.Test) { try { MessageBox.Show(text, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning); } catch (Exception) { } }
            closing = true;
            Application.ExitThread();
        }

        // ------------------------------------------------------------------ session pump

        void Post(Action a)
        {
            try { if (IsHandleCreated && !IsDisposed && !closing) BeginInvoke(a); }
            catch (InvalidOperationException) { }              // the window is closing
        }

        bool tickFailed;

        void OnTick()
        {
            if (closing) return;
            try { session.Tick(); bridge.Tick(); }
            catch (Exception ex)
            {
                if (!tickFailed) { tickFailed = true; Log("tick: " + ex.GetType().FullName + "\r\n" + ex.StackTrace); }
            }
        }

        protected override void OnFormClosing(FormClosingEventArgs e)
        {
            base.OnFormClosing(e);
            if (closing) return;
            closing = true;
            timer.Stop(); showTimer.Stop();
            try { SavePrefs(); } catch (Exception) { }
            try { bridge.Close(); } catch (Exception) { }
        }

        protected override void OnFormClosed(FormClosedEventArgs e)
        {
            base.OnFormClosed(e);
            try { if (controller != null) controller.Close(); } catch (Exception) { }
        }

        // ------------------------------------------------------------------ IBridgeHost

        public void Send(string json)
        {
            if (core == null || closing) return;
            if (uitest != null) uitest.Outgoing(json);
            try { core.PostWebMessageAsJson(json); } catch (Exception) { }
        }

        void IBridgeHost.Post(Action a) { Post(a); }

        bool IBridgeHost.Focused
        {
            get { return opt.Test || Form.ActiveForm == this; }
        }

        public void Flash()
        {
            if (opt.Test || !IsHandleCreated) return;
            var f = new FLASHWINFO();
            f.cbSize = (uint)Marshal.SizeOf(typeof(FLASHWINFO));
            f.hwnd = Handle; f.dwFlags = 3 | 12; f.uCount = 3; f.dwTimeout = 0;      // FLASHW_ALL | FLASHW_TIMERNOFG
            try { FlashWindowEx(ref f); } catch (Exception) { }
        }

        public void WinTheme(bool dark, string caption, string text)
        {
            prefs.Dark = dark;
            if (caption != null) prefs.Caption = caption;
            if (text != null) prefs.Text = text;
            ApplyDwm();
            if (!opt.Test) prefs.Save();
        }

        public void OpenFolder(string path)
        {
            if (opt.Test) { Log("open folder skipped in test mode"); return; }
            try { Process.Start(new ProcessStartInfo("explorer.exe", "\"" + path + "\"") { UseShellExecute = false }); } catch (Exception) { }
        }

        public void SetClipboard(string text)
        {
            if (opt.Test) { LastClipboard = text; return; }
            try { Clipboard.SetDataObject(text, true, 8, 60); } catch (Exception) { }
        }

        public void WindowsSound(string name)
        {
            if (opt.Test) return;
            try
            {
                switch (name)
                {
                    case "error": SystemSounds.Hand.Play(); break;
                    case "message": SystemSounds.Asterisk.Play(); break;
                    default: SystemSounds.Beep.Play(); break;
                }
            }
            catch (Exception) { }
        }

        public void SetTitle(string title) { if (Text != title) Text = title; }

        public void Log(string line)
        {
            if (uitest != null) uitest.Log("host: " + line);
            try
            {
                Directory.CreateDirectory(dataDir);
                File.AppendAllText(Path.Combine(dataDir, "crash.log"), DateTime.Now.ToString("s") + " " + line + "\r\n");
            }
            catch (Exception) { }
        }

        // ------------------------------------------------------------------ for the test driver

        internal CoreWebView2 Core { get { return core; } }
        internal bool IsShown { get { return shown; } }

        internal void SetClientSizeTest(int w, int h)
        {
            ClientSize = new Size(Math.Max(100, w), Math.Max(100, h));
            FitWeb();
        }

        internal Size ClientSizeNow { get { return ClientSize; } }

        internal void EndTest(int code)
        {
            Program.ExitCode = code;
            if (!closing) Close();
            Application.ExitThread();
        }
    }
}
