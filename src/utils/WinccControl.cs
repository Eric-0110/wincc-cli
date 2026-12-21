using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Reflection;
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
        public static Process WaitRuntimeWindow(int seconds)
        {
            DateTime end = DateTime.Now.AddSeconds(seconds);
            while (DateTime.Now < end)
            {
                Process p = Process.GetProcessesByName("PdlRt").FirstOrDefault();
                if (p != null) { p.Refresh(); if (p.MainWindowHandle != IntPtr.Zero) { Thread.Sleep(5000); return p; } }
                Thread.Sleep(1000);
            }
            throw new CliException("the Runtime window did not appear within " + seconds + " s");
        }
    }
}
