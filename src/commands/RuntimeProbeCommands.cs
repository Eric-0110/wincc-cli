using System;
using System.Collections;
using System.Collections.Generic;
using System.Diagnostics;
using System.Drawing;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Threading;
using CliAnything.WinCC.Cli;
using CliAnything.WinCC.Utils;

namespace CliAnything.WinCC.Commands
{
    /// <summary>
    /// runtime probe: one command for a Runtime check that used to need a hand-written 32-bit PowerShell script each time:
    /// set tags, click screen items by name (position from the picture-window chain, so popups need no offsets), read the focus,
    /// properties and tags after each step, sample them for a while, capture, and put the tags back.
    /// </summary>
    public static class RuntimeProbeCommands
    {
        [StructLayout(LayoutKind.Sequential)] struct POINT { public int X, Y; }
        [DllImport("user32.dll")] static extern bool ClientToScreen(IntPtr h, ref POINT p);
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
            r.Add(new Command { Group = "runtime", Name = "probe", Mutating = true,
                Options = "tags=,click=,read=,type=,esc,ui,wait=,click-wait=,watch=,every=,out=,crop=,keep",
                Usage = "",
                Summary = "Runtime check in one call: --tags A=1,B=2 (put back afterwards unless --keep), --click item|screen:item|item@dx,dy|x,y;... (moves the mouse, needs --ui), " +
                          "--read item.Prop,screen:item.Prop,tag:Name (after every step; focus always), --type keys after the last click (needs --ui), --esc after each click (needs --ui), --watch s sampling, --out png [--crop x,y,w,h]",
                Run = Probe });
            r.Add(new Command { Group = "runtime", Name = "tag", Usage = "<name> [value]", Mutating = true, Summary = "Read a Runtime tag, or write it (and read it back)", Run = Tag });
        }

        static object Get(object o, string name, params object[] a) { return o.GetType().InvokeMember(name, BindingFlags.GetProperty, null, o, a); }
        static object Call(object o, string name, params object[] a) { return o.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, o, a); }
        static string S(object o, string name) { try { return Convert.ToString(Get(o, name), CultureInfo.InvariantCulture); } catch (Exception) { return null; } }
        static double D(object o, string name) { return Convert.ToDouble(Get(o, name), CultureInfo.InvariantCulture); }

        static object Runtime()
        {
            if (Process.GetProcessesByName("PdlRt").Length == 0) throw new CliException("Graphics Runtime is not running (runtime start)");
            return Activator.CreateInstance(Type.GetTypeFromProgID("CCHMIRuntime.HMIRuntime", true));
        }

        static object TagObj(object rt, string name) { return Get(Get(rt, "Tags"), "Item", name); }
        static string ReadTag(object rt, string name) { object t = TagObj(rt, name); Call(t, "Read"); return Convert.ToString(Get(t, "Value"), CultureInfo.InvariantCulture); }
        static void WriteTag(object rt, string name, string value)
        {
            double d; object v = double.TryParse(value, NumberStyles.Float, CultureInfo.InvariantCulture, out d) ? (object)d : value;
            Call(TagObj(rt, name), "Write", v);
        }

        static int Tag(Args a, Dictionary<string, object> data)
        {
            object rt = Runtime(); string name = a.Need(0, "name");
            if (a.Pos(1) != null)
            {
                data["before"] = ReadTag(rt, name);
                if (Program.DryRun) return 0;
                WriteTag(rt, name, a.Pos(1)); Thread.Sleep(300);
            }
            data[name] = ReadTag(rt, name);
            return 0;
        }

        static Dictionary<string, object> Screens(object rt)
        {
            var d = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            foreach (object s in (IEnumerable)Get(rt, "Screens")) { string n = S(s, "ObjectName"); if (n != null) d[n] = s; }
            return d;
        }

        static readonly Dictionary<string, KeyValuePair<string, object>> items = new Dictionary<string, KeyValuePair<string, object>>(StringComparer.Ordinal);

        /// <summary>
        /// Screen item by "item" (first shown screen that has it) or "screen:item". ScreenItems.Item(name) costs ~10 ms; enumerating all
        /// items of all shown screens costs ~1 s, so items are looked up by name and cached (a cached item whose screen closed is looked up again).
        /// </summary>
        static object Item(object rt, string spec, out string screen)
        {
            KeyValuePair<string, object> hit;
            if (items.TryGetValue(spec, out hit)) { try { Get(hit.Value, "ObjectName"); screen = hit.Key; return hit.Value; } catch (Exception) { items.Remove(spec); } }
            string scr = null, name = spec;
            int c = spec.IndexOf(':');
            if (c > 0) { scr = spec.Substring(0, c); name = spec.Substring(c + 1); }
            foreach (var kv in Screens(rt))
            {
                if (scr != null && !string.Equals(kv.Key, scr, StringComparison.OrdinalIgnoreCase) && !string.Equals(kv.Key, Path.GetFileNameWithoutExtension(scr), StringComparison.OrdinalIgnoreCase)) continue;
                object i = null;
                try { i = Call(Get(kv.Value, "ScreenItems"), "Item", name); } catch (Exception) { }
                if (i == null) try { i = Get(Get(kv.Value, "ScreenItems"), "Item", name); } catch (Exception) { }
                if (i == null || !string.Equals(S(i, "ObjectName"), name, StringComparison.Ordinal)) continue;
                items[spec] = new KeyValuePair<string, object>(kv.Key, i);
                screen = kv.Key; return i;
            }
            throw new CliException("screen item " + spec + " is not on any shown picture" + (scr != null ? " (is " + scr + " open?)" : ""));
        }

        /// <summary>Offset of a screen in start-picture coordinates: sum of the picture windows that contain it.</summary>
        static PointF Offset(object screen)
        {
            float x = 0, y = 0;
            object s = screen;
            for (int depth = 0; depth < 10; depth++)
            {
                object win = null;
                try { win = Get(s, "Parent"); } catch (Exception) { }
                if (win == null || S(win, "Left") == null) break;   // the start picture: no picture window around it
                x += (float)(D(win, "Left") - D(win, "ScrollPositionX")); y += (float)(D(win, "Top") - D(win, "ScrollPositionY"));
                try { s = Get(win, "Parent"); } catch (Exception) { break; }
            }
            return new PointF(x, y);
        }

        /// <summary>Start-picture point of a click target: "x,y", or an item's centre, or item@dx,dy (from its top-left).</summary>
        static PointF Target(object rt, string spec, out string label)
        {
            var nums = spec.Split(',');
            double x, y;
            if (nums.Length == 2 && double.TryParse(nums[0], NumberStyles.Float, CultureInfo.InvariantCulture, out x) && double.TryParse(nums[1], NumberStyles.Float, CultureInfo.InvariantCulture, out y))
            { label = spec; return new PointF((float)x, (float)y); }
            string at = null; int k = spec.IndexOf('@');
            if (k > 0) { at = spec.Substring(k + 1); spec = spec.Substring(0, k); }
            string screen; object item = Item(rt, spec, out screen);
            PointF o = Offset(Screens(rt)[screen]);
            double l = D(item, "Left"), t = D(item, "Top"), w = D(item, "Width"), h = D(item, "Height");
            double px = l + w / 2, py = t + h / 2;
            if (at != null) { var p = at.Split(','); px = l + double.Parse(p[0], CultureInfo.InvariantCulture); py = t + double.Parse(p[1], CultureInfo.InvariantCulture); }
            label = screen + ":" + S(item, "ObjectName") + (at != null ? "@" + at : "");
            return new PointF((float)(o.X + px), (float)(o.Y + py));
        }

        /// <summary>Zoom of the Runtime start picture (object model), 0 when the Runtime cannot be asked.</summary>
        internal static double CurrentZoom() { try { return MainZoom(Runtime()); } catch (Exception) { return 0; } }

        static double MainZoom(object rt)
        {
            foreach (var kv in Screens(rt))
            {
                object win = null;
                try { win = Get(kv.Value, "Parent"); } catch (Exception) { }
                if (win == null || S(win, "Left") == null) return D(kv.Value, "Zoom");
            }
            return 1;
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

        /// <summary>Left click at a start-picture point (Runtime zoom from the start picture); the mouse goes back afterwards.</summary>
        static string Click(IntPtr hwnd, double zoom, PointF at)
        {
            var pt = new POINT { X = (int)Math.Round(at.X * zoom), Y = (int)Math.Round(at.Y * zoom) };
            ClientToScreen(hwnd, ref pt);
            POINT old; GetCursorPos(out old);
            SetForegroundWindow(hwnd); Thread.Sleep(150);
            uint rtPid, fg, under;
            GetWindowThreadProcessId(hwnd, out rtPid); GetWindowThreadProcessId(GetForegroundWindow(), out fg); GetWindowThreadProcessId(WindowFromPoint(pt), out under);
            if (fg != rtPid || under != rtPid) throw new CliException("Runtime window is not in front at " + pt.X + "," + pt.Y + " (foreground pid " + fg + ", point pid " + under + ", Runtime pid " + rtPid + "); not clicking");
            SetCursorPos(pt.X, pt.Y); Thread.Sleep(50);
            mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero); Thread.Sleep(50); mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
            Thread.Sleep(30);
            SetCursorPos(old.X, old.Y);
            return pt.X + "," + pt.Y;
        }

        static string Focus(object rt)
        {
            try { return S(Get(Get(rt, "ActiveScreen"), "ActiveScreenItem"), "ObjectName") ?? "-"; } catch (Exception) { return "-"; }
        }

        static List<string> Split(string v, char sep) { return (v ?? "").Split(sep).Select(x => x.Trim()).Where(x => x.Length > 0).ToList(); }

        /// <summary>Values of the --read list: tag:Name, item.Prop, screen:item.Prop (colours as #RRGGBB too).</summary>
        static Dictionary<string, object> Read(object rt, List<string> reads)
        {
            var d = new Dictionary<string, object>();
            d["focus"] = Focus(rt);
            foreach (string r in reads)
            {
                try
                {
                    if (r.StartsWith("tag:", StringComparison.OrdinalIgnoreCase)) { d[r] = ReadTag(rt, r.Substring(4)); continue; }
                    int dot = r.LastIndexOf('.');
                    if (dot <= 0) { d[r] = "(give item.Property or tag:Name)"; continue; }
                    string screen; object item = Item(rt, r.Substring(0, dot), out screen);
                    string prop = r.Substring(dot + 1), v = S(item, prop);
                    int col;
                    if (prop.EndsWith("Color", StringComparison.OrdinalIgnoreCase) && int.TryParse(v, out col)) v += " (#" + (col & 0xFF).ToString("X2") + ((col >> 8) & 0xFF).ToString("X2") + ((col >> 16) & 0xFF).ToString("X2") + ")";
                    d[r] = v;
                }
                catch (CliException ex) { d[r] = "(" + ex.Message + ")"; }
            }
            return d;
        }

        static string Line(Dictionary<string, object> d) { return string.Join("  ", d.Select(kv => kv.Key + "=" + kv.Value)); }

        static int Probe(Args a, Dictionary<string, object> data)
        {
            if (!Program.DryRun && (!string.IsNullOrEmpty(a.Opt("click")) || a.Opt("type") != null || a.Flag("esc")) && !a.Flag("ui"))
                throw new CliException("--click / --type / --esc move the real mouse or send keystrokes and are refused by default. Use --tags and --read (Runtime object model) instead, or add --ui if a real click is really needed.");
            object rt = Runtime();
            var reads = Split(a.Opt("read"), ',');
            var sets = Split(a.Opt("tags"), ',').Select(x => { int e = x.IndexOf('='); if (e <= 0) throw new CliException("--tags needs Name=value: " + x); return new KeyValuePair<string, string>(x.Substring(0, e).Trim(), x.Substring(e + 1).Trim()); }).ToList();
            var clicks = Split(a.Opt("click"), ';');
            var steps = new List<object>();
            data["steps"] = steps;
            Action<string, Dictionary<string, object>> step = (what, vals) => { vals["step"] = what; steps.Add(vals); Console.WriteLine(what.PadRight(30) + " " + Line(vals.Where(kv => kv.Key != "step").ToDictionary(kv => kv.Key, kv => kv.Value))); };
            if (Program.DryRun)
            {
                foreach (string c in clicks) { string label; PointF p = Target(rt, c, out label); Console.WriteLine("would click " + label + " at " + p.X.ToString("0.#", CultureInfo.InvariantCulture) + "," + p.Y.ToString("0.#", CultureInfo.InvariantCulture)); }
                return 0;
            }
            var before = sets.ToDictionary(kv => kv.Key, kv => ReadTag(rt, kv.Key));
            try
            {
                step("start", Read(rt, reads));
                if (sets.Count > 0)
                {
                    foreach (var kv in sets) WriteTag(rt, kv.Key, kv.Value);
                    Thread.Sleep(a.Int("wait", 1200));
                    step("tags " + string.Join(",", sets.Select(kv => kv.Key + "=" + kv.Value)), Read(rt, reads));
                }
                IntPtr hwnd = clicks.Count > 0 || a.Opt("type") != null ? Window() : IntPtr.Zero;
                double zoom = MainZoom(rt);
                for (int i = 0; i < clicks.Count; i++)
                {
                    string label; PointF p = Target(rt, clicks[i], out label);
                    Click(hwnd, zoom, p);
                    Thread.Sleep(a.Int("click-wait", 700));
                    var vals = Read(rt, reads);
                    vals["at"] = p.X.ToString("0.#", CultureInfo.InvariantCulture) + "," + p.Y.ToString("0.#", CultureInfo.InvariantCulture);
                    step("click " + label, vals);
                    bool last = i == clicks.Count - 1;
                    if (a.Flag("esc") && !(last && a.Opt("type") != null)) { System.Windows.Forms.SendKeys.SendWait("{ESC}"); Thread.Sleep(300); }
                }
                if (a.Opt("type") != null)
                {
                    SetForegroundWindow(hwnd); Thread.Sleep(100);
                    System.Windows.Forms.SendKeys.SendWait(a.Opt("type"));
                    Thread.Sleep(a.Int("click-wait", 700));
                    step("type " + a.Opt("type"), Read(rt, reads));
                }
                double watch = a.Opt("watch") == null ? 0 : double.Parse(a.Opt("watch"), CultureInfo.InvariantCulture);
                if (watch > 0)
                {
                    int every = a.Int("every", 1000);
                    var seen = reads.ToDictionary(r => r, r => new HashSet<string>());
                    var sw = Stopwatch.StartNew(); Dictionary<string, object> last = null; int samples = 0;
                    while (sw.Elapsed.TotalSeconds < watch)
                    {
                        var v = Read(rt, reads); samples++;
                        foreach (string r in reads) seen[r].Add(Convert.ToString(v[r]));
                        var changed = last == null ? v : v.Where(kv => Convert.ToString(kv.Value) != Convert.ToString(last[kv.Key])).ToDictionary(kv => kv.Key, kv => kv.Value);
                        if (changed.Count > 0) { changed["t"] = sw.Elapsed.TotalSeconds.ToString("0.0", CultureInfo.InvariantCulture) + "s"; Console.WriteLine("  " + Line(changed)); }
                        last = v;
                        Thread.Sleep(every);
                    }
                    data["watch_samples"] = samples;
                    data["changed_during_watch"] = reads.Where(r => seen[r].Count > 1).Cast<object>().ToList();
                    Console.WriteLine("watch " + watch + " s, " + samples + " samples: " + reads.Count(r => seen[r].Count > 1) + " of " + reads.Count + " values changed");
                }
                if (a.Opt("out") != null)
                {
                    string png = Path.GetFullPath(a.Opt("out"));
                    RuntimeInputCommands.CaptureCrop(Window(), MainZoom(rt), png, a.Opt("crop"));
                    data["png"] = png;
                    Console.WriteLine("png " + png);
                }
            }
            finally
            {
                if (!a.Flag("keep") && before.Count > 0)
                {
                    foreach (var kv in before) { try { WriteTag(rt, kv.Key, kv.Value); } catch (Exception) { } }
                    Thread.Sleep(400);
                    data["restored"] = before.ToDictionary(kv => kv.Key, kv => (object)kv.Value);
                    Console.WriteLine("restored " + string.Join(", ", before.Select(kv => kv.Key + "=" + kv.Value)));
                }
            }
            return 0;
        }
    }
}