using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Imaging;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using CliAnything.WinCC.Cli;
using CliAnything.WinCC.Utils;

namespace CliAnything.WinCC.Commands
{
    /// <summary>WinCC Runtime: state (stale pictures), start / stop / restart with timeouts, screenshot of the real Runtime window.</summary>
    public static class RuntimeCommands
    {
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [DllImport("user32.dll")] static extern bool GetWindowRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();

        static readonly string[] ImageExt = { ".png", ".svg", ".bmp", ".jpg", ".gif", ".emf" };

        public static void Register(Registry r)
        {
            r.Group("runtime", "WinCC Runtime: status (stale pictures), start/stop/restart, capture the real Runtime window");
            r.Add(new Command { Group = "runtime", Name = "status", Summary = "Graphics Runtime running since when; GraCS pictures changed after that (Runtime still shows the old ones)", Run = Status });
            r.Add(new Command { Group = "runtime", Name = "start", Options = "timeout=,settle=", Mutating = true, Summary = "Activate the project and wait for the Runtime window", Run = Start });
            r.Add(new Command { Group = "runtime", Name = "stop", Options = "timeout=", Mutating = true, Summary = "Deactivate the project", Run = Stop });
            r.Add(new Command { Group = "runtime", Name = "restart", Options = "timeout=,hard,force,settle=", Mutating = true,
                Summary = "Deactivate + activate so Runtime reloads pictures/lists (internal tags restart). --hard: close WinCC completely (CCCleaner), reopen, activate", Run = Restart });
            r.Add(new Command { Group = "runtime", Name = "capture", Options = "out=", Summary = "Screenshot of the Runtime window (PNG)", Run = Capture });
        }

        static Process Pdl() { return Process.GetProcessesByName("PdlRt").FirstOrDefault(); }

        static int Status(Args a, Dictionary<string, object> data)
        {
            Process p = Pdl();
            data["graphics_runtime_running"] = p != null;
            if (p == null) return 0;
            data["started"] = p.StartTime.ToString("yyyy-MM-dd HH:mm:ss");
            var stale = new DirectoryInfo(Backend.Settings.GracsDir).GetFiles("*", SearchOption.AllDirectories)
                .Where(f => ImageExt.Contains(f.Extension.ToLowerInvariant()) && f.LastWriteTime > p.StartTime)
                .Select(f => (object)f.FullName.Substring(Backend.Settings.GracsDir.Length + 1)).ToList();
            data["pictures_changed_since_start"] = stale.Count;
            data["stale"] = stale;
            if (stale.Count > 0) data["advice"] = "Runtime keeps pictures it already loaded in memory: run 'runtime restart'";
            return 0;
        }

        static void WaitNoRuntime(int seconds)
        {
            DateTime end = DateTime.Now.AddSeconds(seconds);
            while (Pdl() != null) { if (DateTime.Now > end) throw new CliException("Runtime still running " + seconds + " s after deactivation"); Thread.Sleep(1000); }
        }

        static int Start(Args a, Dictionary<string, object> data)
        {
            int t = a.Int("timeout", 120);
            if (Program.DryRun) { data["result"] = "would activate " + Backend.Settings.Mcp; return 0; }
            if (WinccControl.IsActivated(30))
            {
                if (Pdl() != null) { data["result"] = "already running"; return 0; }
                // activated but the graphics Runtime is gone (crashed with the Graphics Designer, closed by hand): activating again fails
                // with 0x80046113, so deactivate first
                Console.WriteLine("activated without a graphics Runtime: deactivating first ...");
                WinccControl.SetActivated(false, t);
                WaitNoRuntime(t);
                data["recovered"] = "deactivated a project that was activated without a graphics Runtime";
            }
            WinccControl.SetActivated(true, t);
            data["started"] = WinccControl.WaitRuntimeWindow(t, a.Int("settle", 5)).StartTime.ToString("yyyy-MM-dd HH:mm:ss");
            return 0;
        }

        static int Stop(Args a, Dictionary<string, object> data)
        {
            int t = a.Int("timeout", 120);
            if (Program.DryRun) { data["result"] = "would deactivate " + Backend.Settings.Mcp; return 0; }
            WinccControl.SetActivated(false, t);
            WaitNoRuntime(t);
            data["result"] = "deactivated";
            return 0;
        }

        /// <summary>Refuses to kill a Graphics Designer with unsaved pictures (or one that does not answer, unless force).</summary>
        public static void EnsureNothingUnsaved(bool force)
        {
            List<string> dirty = WinccControl.DesignerUnsaved(15);
            if (dirty == null && !force) throw new CliException("the Graphics Designer does not answer; unsaved edits cannot be checked (add --force to close it anyway)");
            if (dirty != null && dirty.Count > 0) throw new CliException("unsaved pictures in the Graphics Designer: " + string.Join(", ", dirty) + " (save or close them first)");
        }

        static int Restart(Args a, Dictionary<string, object> data)
        {
            int t = a.Int("timeout", 120);
            Process before = Pdl();
            data["was_running_since"] = before == null ? "" : before.StartTime.ToString("yyyy-MM-dd HH:mm:ss");
            data["mode"] = a.Flag("hard") ? "hard (close WinCC, reopen, activate)" : "deactivate + activate";
            if (Program.DryRun) { data["result"] = "would restart " + Backend.Settings.Mcp; return 0; }
            if (a.Flag("hard"))
            {
                EnsureNothingUnsaved(a.Flag("force"));
                Console.WriteLine("closing WinCC (CCCleaner -terminate) ...");
                data["closed"] = WinccControl.Terminate(t).Cast<object>().ToList();
                Console.WriteLine("opening the project ...");
                data["open"] = Backend.OpenProject(240);
                Process p = null;
                try { p = WinccControl.WaitRuntimeWindow(45); }   // a project that was active re-activates by itself
                catch (CliException)
                {
                    Console.WriteLine("activating ...");
                    WinccControl.SetActivated(true, t);
                    p = WinccControl.WaitRuntimeWindow(t, a.Int("settle", 5));
                }
                data["started"] = p.StartTime.ToString("yyyy-MM-dd HH:mm:ss");
                return 0;
            }
            bool active; using (Prof.Scope("restart: is it activated")) active = WinccControl.IsActivated(30);
            if (active)
            {
                Console.WriteLine("deactivating ...");
                using (Prof.Scope("restart: Deactivate call")) WinccControl.SetActivated(false, t);
                using (Prof.Scope("restart: wait until PdlRt has gone")) WaitNoRuntime(t);
            }
            Console.WriteLine("activating ...");
            using (Prof.Scope("restart: Activate call")) WinccControl.SetActivated(true, t);
            data["started"] = WinccControl.WaitRuntimeWindow(t, a.Int("settle", 5)).StartTime.ToString("yyyy-MM-dd HH:mm:ss");
            return 0;
        }

        static int Capture(Args a, Dictionary<string, object> data)
        {
            Process p = Pdl();
            if (p == null) throw new CliException("Graphics Runtime is not running");
            SetProcessDPIAware();
            p.Refresh();
            IntPtr hwnd = p.MainWindowHandle;
            if (hwnd == IntPtr.Zero) throw new CliException("Runtime has no main window yet");
            RECT r;
            GetWindowRect(hwnd, out r);
            string png = Path.GetFullPath(a.Opt("out") ?? Path.Combine(Backend.Settings.WorkDir, @"captures\runtime_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png"));
            Directory.CreateDirectory(Path.GetDirectoryName(png));
            using (var bmp = new Bitmap(r.R - r.L, r.B - r.T, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(bmp))
                {
                    IntPtr hdc = g.GetHdc();
                    try { if (!PrintWindow(hwnd, hdc, 2)) throw new CliException("PrintWindow failed"); }
                    finally { g.ReleaseHdc(hdc); }
                }
                bmp.Save(png, ImageFormat.Png);
            }
            data["png"] = png;
            data["window"] = (r.R - r.L) + "x" + (r.B - r.T) + " at " + r.L + "," + r.T;
            return 0;
        }
    }
}
