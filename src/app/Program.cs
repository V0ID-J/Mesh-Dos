// MESHDOS.EXE
//   (no arguments)                  the app
//   /SELFTEST <file>                headless: core tests and the bridge test in demo mode, results written to <file>; no window at all
//   /UITEST <script.js> <outdir>    the real app with an off-screen window, driven by a script (see UiTest.cs)
//   /UITEST <script.js> <outdir> /WEB <folder>    the same with another interface folder (for pages that are not built into web\ yet)
//   /DATA <folder>                  use another data folder (the app only)
using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Windows.Forms;
using Microsoft.Web.WebView2.Core;

namespace MeshDos
{
    sealed class LinkFactory : ILinkFactory
    {
        public ILink CreateDemo() { return new DemoLink(); }
        public bool BleAvailable { get { return true; } }
        public ILink CreateBle(ulong address, string name) { return new BleLink(address, name); }
        public IScanner CreateScanner() { return new BleScanner(); }
    }

    static class Program
    {
        public static int ExitCode;
        static Mutex single;
        static bool crashed;
        static string crashDir;
        static bool testMode;

        public const string MissingRuntimeText =
            "MESHDOS needs the Microsoft Edge WebView2 Runtime. It is a free part of Windows 11 and this PC does not seem to have it.\r\n\r\n" +
            "Install the \"Evergreen Standalone Installer\" from microsoft.com (search for: WebView2 Runtime), then start MESHDOS again.";

        static string Arg(string[] a, string name)
        {
            for (int i = 0; i + 1 < a.Length; i++) if (string.Equals(a[i], name, StringComparison.OrdinalIgnoreCase)) return a[i + 1];
            return null;
        }

        static bool Has(string[] a, string name)
        {
            foreach (string s in a) if (string.Equals(s, name, StringComparison.OrdinalIgnoreCase)) return true;
            return false;
        }

        /// <summary>Null when the web view can be used, else why not.</summary>
        public static string RuntimeProblem()
        {
            if (Environment.GetEnvironmentVariable("MESHDOS_TEST_NO_WEBVIEW") == "1" && testMode) return MissingRuntimeText;
            try
            {
                string v = CoreWebView2Environment.GetAvailableBrowserVersionString();
                return string.IsNullOrEmpty(v) ? MissingRuntimeText : null;
            }
            catch (WebView2RuntimeNotFoundException) { return MissingRuntimeText; }
            catch (DllNotFoundException) { return "MESHDOS cannot find WebView2Loader.dll. Please unpack the whole MESHDOS folder again and keep all files together."; }
            catch (BadImageFormatException) { return "A part of MESHDOS does not fit this PC (WebView2Loader.dll). Please unpack the whole MESHDOS folder again."; }
            catch (Exception) { return "The web view of this PC cannot be used. Update or repair Microsoft Edge WebView2 Runtime and try again."; }
        }

        [STAThread]
        static int Main(string[] args)
        {
            string exeDir = AppDomain.CurrentDomain.BaseDirectory;
            string selftest = Arg(args, "/SELFTEST");
            if (selftest != null) return SelfTest.Run(selftest);

            var opt = new AppOptions();
            opt.ExeDir = exeDir;
            opt.WebDir = Path.Combine(exeDir, "web");
            int ut = Array.FindIndex(args, delegate(string s) { return string.Equals(s, "/UITEST", StringComparison.OrdinalIgnoreCase); });
            if (ut >= 0)
            {
                if (ut + 2 >= args.Length) return 64;                       // /UITEST needs a script and a folder
                testMode = true;
                opt.Test = true;
                opt.Script = Path.GetFullPath(args[ut + 1]);
                opt.OutDir = Path.GetFullPath(args[ut + 2]);
                opt.DataDir = Path.Combine(opt.OutDir, "data");
                string web = Arg(args, "/WEB");
                if (web != null) opt.WebDir = Path.GetFullPath(web);
                try { Directory.CreateDirectory(opt.DataDir); } catch (Exception) { return 64; }
            }
            else
            {
                opt.DataDir = FileUtil.PickDataFolder(exeDir, Arg(args, "/DATA"));
            }
            crashDir = opt.DataDir;

            if (!testMode)
            {
                bool first;
                single = new Mutex(true, "Local\\MESHDOS-web-ui-single-instance", out first);
                if (!first)
                {
                    TellFirstInstance();
                    return 0;
                }
            }

            string problem = RuntimeProblem();
            if (problem != null)
            {
                if (testMode) { try { File.WriteAllText(Path.Combine(opt.OutDir, "uitest.log"), "RESULT exit code 3: web view runtime missing\r\n"); } catch (Exception) { } }
                else MessageBox.Show(problem, AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
                return 3;
            }

            Application.EnableVisualStyles();
            Application.SetCompatibleTextRenderingDefault(false);
            Application.SetUnhandledExceptionMode(UnhandledExceptionMode.CatchException);
            Application.ThreadException += delegate(object s, ThreadExceptionEventArgs e) { Crash(e.Exception); };
            AppDomain.CurrentDomain.UnhandledException += delegate(object s, UnhandledExceptionEventArgs e) { Crash(e.ExceptionObject as Exception); };

            var form = new MainForm(opt);
            EventHandler start = null;
            start = delegate
            {
                Application.Idle -= start;
                form.Begin();
            };
            Application.Idle += start;
            Application.Run(new ApplicationContext(form));
            GC.KeepAlive(single);
            return ExitCode;
        }

        static void TellFirstInstance()
        {
            try
            {
                AllowSetForegroundWindow(-1);
                PostMessage(new IntPtr(0xFFFF), MainForm.ShowMessage, IntPtr.Zero, IntPtr.Zero);      // HWND_BROADCAST: only our window knows this message
            }
            catch (Exception) { }
        }

        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool PostMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);
        [System.Runtime.InteropServices.DllImport("user32.dll")] static extern bool AllowSetForegroundWindow(int pid);

        static void Crash(Exception e)
        {
            // Type and stack only: exception messages could contain chat text.
            try { File.AppendAllText(Path.Combine(crashDir, "crash.log"), DateTime.Now.ToString("s") + " " + (e == null ? "?" : e.GetType().FullName + "\r\n" + e.StackTrace) + "\r\n\r\n"); }
            catch (Exception) { }
            if (crashed || testMode) { if (testMode) ExitCode = 4; return; }
            crashed = true;
            MessageBox.Show("MESHDOS hit an internal error and may not work properly until you restart it.\r\nDetails are in data\\crash.log.", AppInfo.Name, MessageBoxButtons.OK, MessageBoxIcon.Warning);
        }
    }
}
