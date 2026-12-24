using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Threading;
using CliAnything.WinCC.Cli;
using CliAnything.WinCC.Utils;

namespace CliAnything.WinCC.Commands
{
    /// <summary>
    /// Runtime input for checks: click at start-picture coordinates and capture the client area normalised to the
    /// picture size. Moves the real mouse: only use when nobody is operating the Runtime.
    /// </summary>
    public static class RuntimeInputCommands
    {
        [StructLayout(LayoutKind.Sequential)] struct RECT { public int L, T, R, B; }
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [DllImport("user32.dll")] static extern bool GetClientRect(IntPtr h, out RECT r);
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref POINT p);
        [DllImport("user32.dll")] static extern bool PrintWindow(IntPtr h, IntPtr hdc, uint flags);
        [DllImport("user32.dll")] static extern bool SetProcessDPIAware();
        [DllImport("user32.dll")] static extern bool SetForegroundWindow(IntPtr h);
        [DllImport("user32.dll")] static extern bool SetCursorPos(int x, int y);
        [DllImport("user32.dll")] static extern bool GetCursorPos(out POINT p);
        [DllImport("user32.dll")] static extern void mouse_event(uint flags, int dx, int dy, uint data, UIntPtr extra);
        [DllImport("user32.dll")] static extern IntPtr GetForegroundWindow();
        [DllImport("user32.dll")] static extern IntPtr WindowFromPoint(POINT p);
        [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);

        public static void Register(Registry r)
        {
            r.Add(new Command { Group = "runtime", Name = "click", Usage = "<x> <y>", Options = "wait=,out=,size=,ui",
                Summary = "Left-click at start-picture coordinates in the Runtime (moves the real mouse; refused unless --ui is given, prefer runtime tag), wait, optionally capture (--out)", Run = Click });
            r.Add(new Command { Group = "runtime", Name = "view", Options = "out=,size=", Summary = "Capture the Runtime client area scaled to the start-picture size (default: project.json \"screen\", 1920x1080)", Run = View });
        }

        static IntPtr Window()
        {
            SetProcessDPIAware();
            Process p = Process.GetProcessesByName("PdlRt").FirstOrDefault();
            if (p == null) throw new CliException("Graphics Runtime is not running");
            p.Refresh();
            if (p.MainWindowHandle == IntPtr.Zero) throw new CliException("Runtime has no main window");
            return p.MainWindowHandle;
        }

        static Size PictureSize(Args a)
        {
            string def = Backend.Settings.ScreenW.ToString(CultureInfo.InvariantCulture) + "x" + Backend.Settings.ScreenH.ToString(CultureInfo.InvariantCulture);
            var s = a.Opt("size", def).Split('x');
            return new Size(int.Parse(s[0], CultureInfo.InvariantCulture), int.Parse(s[1], CultureInfo.InvariantCulture));
        }

        static string Capture(IntPtr hwnd, Size pic, string png)
        {
            RECT c;
            GetClientRect(hwnd, out c);
            using (var raw = new Bitmap(c.R, c.B, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(raw))
                {
                    IntPtr hdc = g.GetHdc();
                    try { if (!PrintWindow(hwnd, hdc, 3)) throw new CliException("PrintWindow failed"); }   // client only + full content
                    finally { g.ReleaseHdc(hdc); }
                }
                using (var outp = new Bitmap(pic.Width, pic.Height, PixelFormat.Format32bppArgb))
                using (var g = Graphics.FromImage(outp))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(raw, new Rectangle(0, 0, pic.Width, pic.Height));
                    Directory.CreateDirectory(Path.GetDirectoryName(png));
                    outp.Save(png, ImageFormat.Png);
                }
            }
            return c.R + "x" + c.B;
        }

        /// <summary>
        /// Client area at Runtime zoom (start-picture pixels = client / zoom, content starts at the client origin); crop "x,y,w,h" in
        /// start-picture coordinates, else the whole start picture area.
        /// </summary>
        internal static void CaptureCrop(IntPtr hwnd, double zoom, string png, string crop)
        {
            RECT c;
            GetClientRect(hwnd, out c);
            int[] r = crop == null ? new[] { 0, 0, (int)Math.Floor(c.R / zoom), (int)Math.Floor(c.B / zoom) } : crop.Split(',').Select(s => int.Parse(s.Trim(), CultureInfo.InvariantCulture)).ToArray();
            if (r.Length != 4) throw new CliException("--crop needs x,y,w,h");
            using (var raw = new Bitmap(c.R, c.B, PixelFormat.Format32bppArgb))
            {
                using (var g = Graphics.FromImage(raw))
                {
                    IntPtr hdc = g.GetHdc();
                    try { if (!PrintWindow(hwnd, hdc, 3)) throw new CliException("PrintWindow failed"); }
                    finally { g.ReleaseHdc(hdc); }
                }
                using (var outp = new Bitmap(r[2], r[3], PixelFormat.Format32bppArgb))
                using (var g = Graphics.FromImage(outp))
                {
                    g.InterpolationMode = InterpolationMode.HighQualityBicubic;
                    g.DrawImage(raw, new Rectangle(0, 0, r[2], r[3]), new RectangleF((float)(r[0] * zoom), (float)(r[1] * zoom), (float)(r[2] * zoom), (float)(r[3] * zoom)), GraphicsUnit.Pixel);
                    Directory.CreateDirectory(Path.GetDirectoryName(png));
                    outp.Save(png, ImageFormat.Png);
                }
            }
        }

        static string Out(Args a, string prefix)
        {
            return Path.GetFullPath(a.Opt("out") ?? Path.Combine(Backend.Settings.WorkDir, @"captures\" + prefix + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss_fff") + ".png"));
        }

        static int View(Args a, Dictionary<string, object> data)
        {
            string png = Out(a, "runtime_view");
            IntPtr hwnd = Window(); Size pic = PictureSize(a);
            // the Runtime shows the start picture at its own zoom from the client origin (1:1 in a larger window, or fitted): crop that area
            double zoom = RuntimeProbeCommands.CurrentZoom();
            if (zoom > 0) { CaptureCrop(hwnd, zoom, png, "0,0," + pic.Width.ToString(CultureInfo.InvariantCulture) + "," + pic.Height.ToString(CultureInfo.InvariantCulture)); data["zoom"] = zoom; }
            else { data["client"] = Capture(hwnd, pic, png); data["zoom"] = "unknown: the whole client area was scaled to " + pic.Width + "x" + pic.Height; }
            data["png"] = png;
            return 0;
        }

        static int Click(Args a, Dictionary<string, object> data)
        {
            double x = double.Parse(a.Need(0, "x"), CultureInfo.InvariantCulture), y = double.Parse(a.Need(1, "y"), CultureInfo.InvariantCulture);
            if (!Program.DryRun && !a.Flag("ui")) throw new CliException("runtime click moves the real mouse and is refused by default. Drive the logic through tags with: runtime tag <name> <value>. Add --ui only if a real mouse click is really needed.");
            IntPtr hwnd = Window();
            Size pic = PictureSize(a);
            RECT c;
            GetClientRect(hwnd, out c);
            double z = RuntimeProbeCommands.CurrentZoom();   // zoom the Runtime really uses (1:1 in a larger window, or fitted)
            if (z <= 0) z = Math.Min((double)c.R / pic.Width, (double)c.B / pic.Height);   // fallback: fitted, aspect ratio kept
            var pt = new POINT { X = (int)Math.Round(x * z), Y = (int)Math.Round(y * z) };
            ClientToScreen(hwnd, ref pt);
            data["screen"] = pt.X + "," + pt.Y;
            if (Program.DryRun) return 0;
            POINT old;
            GetCursorPos(out old);
            SetForegroundWindow(hwnd);
            Thread.Sleep(300);
            uint rt, fg, at;
            GetWindowThreadProcessId(hwnd, out rt);
            GetWindowThreadProcessId(GetForegroundWindow(), out fg);
            GetWindowThreadProcessId(WindowFromPoint(pt), out at);
            if (fg != rt || at != rt) throw new CliException("Runtime window is not in front at the click point (foreground pid " + fg + ", point pid " + at + ", Runtime pid " + rt + "); not clicking");
            SetCursorPos(pt.X, pt.Y);
            Thread.Sleep(80);
            mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero);   // left down
            Thread.Sleep(60);
            mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);   // left up
            Thread.Sleep(a.Int("wait", 1500));
            SetCursorPos(old.X, old.Y);
            if (a.Opt("out") != null) { data["png"] = Out(a, "runtime_click"); Capture(hwnd, pic, (string)data["png"]); }
            return 0;
        }
    }
}
