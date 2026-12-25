using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text;
using System.Threading;
using CCPROJECTMGRLib;
using CliAnything.WinCC.Cli;

namespace CliAnything.WinCC.Utils
{
    /// <summary>
    /// WinCC process control with timeouts. WinCC's own COM calls (activate / deactivate, Graphics Designer) can block
    /// forever when WinCC is in a bad state, so each call runs on its own STA thread and is abandoned after a timeout.
    /// </summary>
    public static class WinccControl
    {
        static readonly string[] Processes = { "PdlRt", "Grafexe", "WinCCExplorer", "CCRtsLoader_x64", "CCRtsLoader" };

        public static bool Running(string name) { return Process.GetProcessesByName(name).Length > 0; }

        public static T Timed<T>(Func<T> f, int seconds, string what)
        {
            T result = default(T);
            Exception error = null;
            var t = new Thread(() => { try { result = f(); } catch (Exception ex) { error = ex; } });
            t.SetApartmentState(ApartmentState.STA);
            t.IsBackground = true;
            t.Start();
            if (!t.Join(TimeSpan.FromSeconds(seconds)))
                throw new CliException(what + ": WinCC did not answer within " + seconds + " s (use 'runtime restart --hard' or 'project close')");
            while (error is TargetInvocationException && error.InnerException != null) error = error.InnerException;
            if (error != null) throw new CliException(what + ": " + error.GetType().Name + ": " + error.Message);
            return result;
        }

        static ICCProjectStorage Storage()
        {
            var pm = (ICCProjectConnector)Activator.CreateInstance(Type.GetTypeFromProgID("WinCC.ProjectOrganization.1", true));
            object st = pm.FindProjectByDSN(Backend.Settings.Dsn);
            if (st == null) throw new CliException("project with DSN " + Backend.Settings.Dsn + " is not open");
            return (ICCProjectStorage)st;
        }

        public static bool IsActivated(int seconds)
        {
            Backend.RequireExplorer();
            return Timed(() => Storage().IsActivated() != 0, seconds, "read activation state");
        }

        public static void SetActivated(bool on, int seconds)
        {
            Backend.RequireExplorer();
            Timed(() => { var st = Storage(); if (on) st.Activate(); else st.Deactivate(); return 0; }, seconds, on ? "activate" : "deactivate");
        }

        /// <summary>Unsaved pictures in the Graphics Designer (empty when it is not running); null when it does not answer.</summary>
        public static List<string> DesignerUnsaved(int seconds)
        {
            if (!Running("Grafexe")) return new List<string>();
            try
            {
                return Timed(() =>
                {
                    var app = (GRAFEXELib.Application)Activator.CreateInstance(Type.GetTypeFromProgID("Grafexe.Application", true));
                    var list = new List<string>();
                    foreach (GRAFEXELib.Document d in app.Documents)
                        if (d.Modified && !d.Name.EndsWith(".PDT", StringComparison.OrdinalIgnoreCase)) list.Add(d.Name);
                    return list;
                }, seconds, "Graphics Designer");
            }
            catch (CliException) { return null; }
        }

        // ---- creating / closing projects without administrator rights ----

        delegate bool EnumProc(IntPtr hwnd, IntPtr lParam);
        [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc f, IntPtr lParam);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr hwnd, out uint pid);
        [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr hwnd, StringBuilder sb, int max);
        [DllImport("user32.dll")] static extern IntPtr GetDlgItem(IntPtr hwnd, int id);
        [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
        [DllImport("user32.dll")] static extern bool PostMessage(IntPtr hwnd, int msg, IntPtr w, IntPtr l);
        const int BM_SETCHECK = 0xF1, BM_CLICK = 0xF5;

        /// <summary>
        /// WinCC Explorer asks before it exits: a dialog (#32770) with the check box "close the project on exit" (id 1001) and OK (id 1).
        /// The texts are language dependent, the control ids are not. Ticks the box and presses OK; true when such a dialog was found.
        /// </summary>
        static bool ConfirmExitDialog(int pid)
        {
            bool found = false;
            EnumWindows((h, l) =>
            {
                uint p; GetWindowThreadProcessId(h, out p);
                if (p != pid) return true;
                var cls = new StringBuilder(64); GetClassName(h, cls, 64);
                if (cls.ToString() != "#32770") return true;
                IntPtr chk = GetDlgItem(h, 1001), ok = GetDlgItem(h, 1);
                if (chk == IntPtr.Zero || ok == IntPtr.Zero) return true;
                SendMessage(chk, BM_SETCHECK, (IntPtr)1, IntPtr.Zero);
                PostMessage(ok, BM_CLICK, IntPtr.Zero, IntPtr.Zero);
                found = true;
                return false;
            }, IntPtr.Zero);
            return found;
        }

        /// <summary>
        /// The project the project manager has open, as a local path (null: none, or it does not answer within the time). The manager reports
        /// the project through its share (\\HOST\WinCC_Project_Name\Name.mcp); the share's folder comes from the registry (no administrator rights).
        /// </summary>
        public static string ManagerProjectPath(int seconds)
        {
            try
            {
                string p = Timed(() => CurrentProjectPath(Organization()), seconds, "ask the project manager");
                return p == null ? null : LocalPath(p);
            }
            catch (CliException) { return null; }
            catch (COMException) { return null; }
        }

        static string LocalPath(string p)
        {
            if (File.Exists(p) && !p.StartsWith(@"\\", StringComparison.Ordinal)) return p;
            if (p.StartsWith(@"\\", StringComparison.Ordinal))
            {
                string[] part = p.Substring(2).Split(new[] { '\\' }, 3);   // host, share, rest
                if (part.Length == 3)
                    using (var k = Microsoft.Win32.Registry.LocalMachine.OpenSubKey(@"SYSTEM\CurrentControlSet\Services\LanmanServer\Shares"))
                    {
                        object v = k == null ? null : k.GetValue(part[1]);
                        var kv = v as string[];
                        if (kv != null)
                            foreach (string item in kv)
                                if (item.StartsWith("Path=", StringComparison.OrdinalIgnoreCase)) { string local = Path.Combine(item.Substring(5), part[2]); if (File.Exists(local)) return local; }
                    }
                if (File.Exists(p)) return p;   // reachable through the share: still usable for most commands
            }
            return null;
        }

        static CCPROJECTMGRLib.ICCProjectOrganization2 Organization()
        {
            return (CCPROJECTMGRLib.ICCProjectOrganization2)Activator.CreateInstance(Type.GetTypeFromProgID("WinCC.ProjectOrganization.1", true));
        }

        /// <summary>The .mcp path of the project the project manager holds open (null: none).</summary>
        static string CurrentProjectPath(CCPROJECTMGRLib.ICCProjectOrganization2 org)
        {
            try { var st = org.GetCurrentProject("cli-anything-wincc") as ICCProjectStorage; return st == null ? null : st.PathMCP; }
            catch (System.Runtime.InteropServices.COMException) { return null; }
        }

        /// <summary>
        /// Close WinCC without CCCleaner (which needs administrator rights): deactivate the Runtime, close the Graphics Designer,
        /// close WinCC Explorer and confirm its exit dialog. Callers check for unsaved pictures first. Returns what was running.
        /// </summary>
        public static List<string> CloseGracefully(int seconds)
        {
            var running = Processes.Where(Running).ToList();
            if (running.Count == 0) return running;
            if (Running("WinCCExplorer"))
                Timed(() =>
                {
                    var org = Organization();
                    if (CurrentProjectPath(org) != null)
                    {
                        var st = (ICCProjectStorage)org.GetCurrentProject("cli-anything-wincc");
                        if (st.IsActivated() != 0) st.Deactivate();
                    }
                    return 0;
                }, Math.Min(seconds, 90), "deactivate the project");
            WaitGone("PdlRt", 60);   // Deactivate returns before the Runtime has gone
            QuitDesigner(20);         // WinCC Explorer waits for the Graphics Designer before it exits
            var explorers = Process.GetProcessesByName("WinCCExplorer");
            foreach (var p in explorers) p.CloseMainWindow();
            DateTime end = DateTime.Now.AddSeconds(seconds);
            while (DateTime.Now < end && Process.GetProcessesByName("WinCCExplorer").Length > 0)
            {
                foreach (var p in explorers) ConfirmExitDialog(p.Id);
                Thread.Sleep(500);
            }
            foreach (var p in Process.GetProcessesByName("Grafexe")) { p.Refresh(); if (p.MainWindowHandle == IntPtr.Zero) p.Kill(); }   // windowless leftover after the main window closed
            Thread.Sleep(1000);
            var left = Processes.Where(Running).ToList();
            if (left.Count > 0) throw new CliException("still running: " + string.Join(", ", left) + " (close them by hand, or run as administrator: project close uses CCCleaner)");
            return running;
        }

        static void WaitGone(string process, int seconds)
        {
            DateTime end = DateTime.Now.AddSeconds(seconds);
            while (DateTime.Now < end && Process.GetProcessesByName(process).Length > 0) Thread.Sleep(500);
        }

        /// <summary>
        /// Ends the Graphics Designer. A Designer started through COM (this tool, scripts) has no window: a close request does nothing, and
        /// WinCC Explorer then waits about two minutes for it before it exits (measured). Such a windowless Designer is ended at once; a
        /// Designer a person opened (with a window) gets the normal close request. Callers check for unsaved pictures first.
        /// Returns the number of windowless Designers ended.
        /// </summary>
        public static int QuitDesigner(int seconds) { return QuitDesigner(seconds, false); }

        /// <summary>force: also a Designer with a window is ended, unsaved pictures are lost.</summary>
        public static int QuitDesigner(int seconds, bool force)
        {
            int ended = 0;
            foreach (var p in Process.GetProcessesByName("Grafexe"))
            {
                p.Refresh();
                if (force || p.MainWindowHandle == IntPtr.Zero) { try { p.Kill(); p.WaitForExit(10000); ended++; } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { } }
                else p.CloseMainWindow();
            }
            WaitGone("Grafexe", seconds);
            foreach (var p in Process.GetProcessesByName("Grafexe")) { p.Refresh(); if (force || p.MainWindowHandle == IntPtr.Zero) { try { p.Kill(); p.WaitForExit(10000); ended++; } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { } } }
            return ended;
        }
        /// <summary>
        /// WinCC Explorer is gone (closed, crashed) but the project manager still holds the project (Runtime may still run):
        /// a new Explorer then exits at once without a message. Deactivate and release it. True when something was released.
        /// </summary>
        public static bool ReleaseStaleProject()
        {
            if (Running("WinCCExplorer")) return false;
            return Timed(() =>
            {
                var org = Organization();
                string cur = CurrentProjectPath(org);
                if (cur == null) return false;
                try { var st = (ICCProjectStorage)org.GetCurrentProject("cli-anything-wincc"); if (st.IsActivated() != 0) st.Deactivate(); }
                catch (System.Runtime.InteropServices.COMException) { }
                org.CloseProject2("cli-anything-wincc", 16, 0, cur);
                return true;
            }, 90, "release the project held by the project manager");
        }
        /// <summary>
        /// Create an empty single-user project (database, folders, languages 1033 + 2052) with the project manager, headless, and release it
        /// so WinCC Explorer can open it. Refuses while another project is open (HRESULT 0x80046107): close it first.
        /// </summary>
        public static void CreateProject(string mcp, int seconds)
        {
            Timed(() =>
            {
                var org = Organization();
                try { org.CreateProject2(mcp, 0, 1); }
                catch (System.Runtime.InteropServices.COMException ex)
                {
                    if ((uint)ex.ErrorCode != 0x80046107u || Running("WinCCExplorer")) throw;
                    // the manager still holds a project nobody has open (left over from an earlier create): release it and retry once
                    string stale = CurrentProjectPath(org);
                    if (stale == null) throw;
                    org.CloseProject2("cli-anything-wincc", 16, 0, stale);
                    org.CreateProject2(mcp, 0, 1);
                }
                org.CloseProject2("cli-anything-wincc", 16, 0, mcp);
                return 0;
            }, seconds, "create project");
        }

        /// <summary>Same as Siemens' bin\Reset_WinCC.vbs (CCCleaner.exe -terminate) without its message box. Returns what was running.</summary>
        public static List<string> Terminate(int seconds)
        {
            var running = Processes.Where(Running).ToList();
            string exe = Path.Combine(Backend.Settings.WinccBin, "CCCleaner.exe");
            if (!File.Exists(exe)) throw new CliException("not found: " + exe);
            var psi = new ProcessStartInfo(exe, "-terminate") { UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Backend.Settings.WinccBin };
            using (var p = Process.Start(psi))
                if (!p.WaitForExit(seconds * 1000)) throw new CliException("CCCleaner did not finish within " + seconds + " s");
            DateTime end = DateTime.Now.AddSeconds(30);
            while (DateTime.Now < end && Processes.Any(Running)) Thread.Sleep(1000);
            var left = Processes.Where(Running).ToList();
            if (left.Count > 0) throw new CliException("still running after CCCleaner: " + string.Join(", ", left));
            return running;
        }

        /// <summary>Waits until the graphics Runtime shows its window (start picture loading).</summary>
        public static Process WaitRuntimeWindow(int seconds, int settleSeconds = 5)
        {
            DateTime end = DateTime.Now.AddSeconds(seconds);
            while (DateTime.Now < end)
            {
                Process p = Process.GetProcessesByName("PdlRt").FirstOrDefault();
                if (p != null) { p.Refresh(); if (p.MainWindowHandle != IntPtr.Zero) { using (Prof.Scope("restart: wait after the window appeared (--settle)")) Thread.Sleep(Math.Max(0, settleSeconds) * 1000); return p; } }
                Thread.Sleep(1000);
            }
            throw new CliException("the Runtime window did not appear within " + seconds + " s");
        }
    }
}
