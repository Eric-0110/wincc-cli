using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using GRAFEXELib;

namespace CliAnything.WinCC.Utils
{
    /// <summary>
    /// Runs work inside the Graphics Designer process. Every COM call from here to the Designer costs 0.3 - 3 ms (a new proxy per object / property),
    /// so reading 700 objects takes seconds; a VBA macro inside the Designer reads the same objects in a few hundredths of a second.
    /// The macro lives in a helper document (<c>%LOCALAPPDATA%\cli-anything-wincc\vba\tools-&lt;hash&gt;.pdl</c>, generated once through the VBA extensibility
    /// object model, not part of any project). Opening it from COM fires its Document_Opened event: the macro reads req.txt, writes resp.txt, and
    /// Documents.Open returns when it is done. Anything unexpected (no VBA, a dialog, a bad answer) returns null and the caller uses the COM path.
    /// WINCC_CLI_NO_VBA=1 switches it off.
    /// </summary>
    public static class VbaHost
    {
        public static string LastError;
        /// <summary>WINCC_CLI_VERIFY_DEEP=1: a snapshot reads Compiled and the trigger of every dynamic dialog (50 ms each) instead of once per distinct expression.</summary>
        public static bool Deep { get { return !string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WINCC_CLI_VERIFY_DEEP")); } }
        static bool disabled;

        public static bool Enabled { get { return !disabled && string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WINCC_CLI_NO_VBA")); } }

        static string Dir { get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), @"cli-anything-wincc\vba"); } }
        static string ReqFile { get { return Path.Combine(Dir, "req.txt"); } }
        static string RespFile { get { return Path.Combine(Dir, "resp.txt"); } }
        static string N(object e) { return ((int)e).ToString(System.Globalization.CultureInfo.InvariantCulture); }

        /// <summary>The macro with the file paths and the numeric values of the Designer's enumerations filled in (VBA has no access to the type library names).</summary>
        static string Source()
        {
            return VbaSource.Code.Replace("<<REQ>>", ReqFile).Replace("<<RESP>>", RespFile)
                .Replace("<<C_EVT_OPEN>>", N(HMIEventType.hmiEventTypePictureOpen))
                .Replace("<<C_ACT_DIRECT>>", N(HMIActionCreationType.hmiActionCreationTypeDirectConnection))
                .Replace("<<C_SRC_CONST>>", N(HMISourceType.hmiSourceTypeConstant))
                .Replace("<<C_DST_VAR>>", N(HMIDestType.hmiDestTypeVariableDirect))
                .Replace("<<C_DST_PROP>>", N(HMIDestType.hmiDestTypeProperty))
                .Replace("<<C_DYN_DIALOG>>", N(HMIDynamicCreationType.hmiDynamicCreationTypeDynamicDialog))
                .Replace("<<C_RES_ANALOG>>", N(HMIResultType.hmiResultTypeAnalog))
                .Replace("<<C_CYC_ONCHANGE>>", N(HMIVariableCycleType.hmiVariableCycleTypeOnChange))
                .Replace("<<C_ACT_VBS>>", N(HMIActionCreationType.hmiActionCreationTypeVBScript))
                .Replace("<<C_DYN_VBS>>", N(HMIDynamicCreationType.hmiDynamicCreationTypeVBScript))
                .Replace("<<C_TRIG_STD>>", N(HMITriggerType.hmiTriggerTypeStandardCycle))
                .Replace("<<C_STATE_DIALOG>>", N(HMIDynamicStateType.hmiDynamicStateTypeDynamicDialog))
            .Replace("<<C_EVT_CLOSE>>", N(HMIEventType.hmiEventTypePictureClose))
            .Replace("<<C_STATE_SCRIPT>>", N(HMIDynamicStateType.hmiDynamicStateTypeScript))
            .Replace("<<C_STATE_VARDIRECT>>", N(HMIDynamicStateType.hmiDynamicStateTypeVariableDirect))
            .Replace("<<C_DYN_VARDIRECT>>", N(HMIDynamicCreationType.hmiDynamicCreationTypeVariableDirect));
        }

        /// <summary>Runs op lines (add / set / dialog / connect ...) on an open document inside the Designer. True = all done; false = see LastError (when Enabled is still true the helper works and an op failed).</summary>
        /// <summary>What the last Apply reported on the side (an op that is allowed to fail, e.g. adding a member to a group).</summary>
        public static readonly List<string> Notes = new List<string>();
        /// <summary>Values an op reported (key -> value) in the last Apply: e.g. "removed" and "images" of rminvisible.</summary>
        public static readonly Dictionary<string, string> Results = new Dictionary<string, string>();

        /// <summary>Seconds a macro run may take at least (set from the amount of work of the op list being run; the watchdog takes the larger of this and WINCC_CLI_VBA_TIMEOUT).</summary>
        public static volatile int TimeoutHint;

        public static bool Apply(Application app, string docName, List<string> ops)
        {
            Notes.Clear(); Results.Clear();
            // a macro that is slow but healthy must not be taken for stuck: about 0.3 s per dynamic dialog (the Designer's own pace), 0.02 s per other op
            int dialogs = ops.Count(o => o.StartsWith("dialog\t", StringComparison.Ordinal));
            TimeoutHint = 30 + (int)(dialogs * 0.7) + ops.Count / 50;
            try { return ApplyCore(app, docName, ops); } finally { TimeoutHint = 0; }
        }

        static bool ApplyCore(Application app, string docName, List<string> ops)
        {
            var req = new List<string> { "op=apply", "doc=" + docName };
            req.AddRange(ops.Select(o => "@" + o));
            var lines = Run(app, req.ToArray());
            if (lines != null)
                foreach (string ln in lines)
                {
                    string[] f = ln.Split('\t');
                    if (f[0] == "N" && f.Length >= 2) Notes.Add(Unesc(f[1]));
                    else if (f[0] == "K" && f.Length >= 3) Results[f[1]] = f[2];
                    else if (Prof.On && f[0] == "T" && f.Length >= 4) Console.Error.WriteLine("    op " + f[1].PadRight(10) + f[2].PadLeft(6) + " x " + f[3].PadLeft(7) + " ms");
                }
            return lines != null;
        }

        /// <summary>Reads back the named objects (properties, dynamic dialogs, events) and the picture itself in one pass; request lines "obj TAB name TAB dynamic properties TAB events".</summary>
        public static List<string> Snap(Application app, string docName, List<string> objLines, string mark = null)
        {
            var req = new List<string> { "op=snap", "doc=" + docName };
            if (!string.IsNullOrEmpty(mark)) req.Add("@mark\t" + mark);
            if (Deep) req.Add("@deep");   // read compile state and trigger of every dynamic dialog, not once per distinct expression
            req.AddRange(objLines.Select(o => "@obj\t" + o));
            return Run(app, req.ToArray());
        }

        public static string Esc(string s) { return s.Replace("\\", "\\\\").Replace("\t", "\\t").Replace("\r", "\\r").Replace("\n", "\\n"); }

        /// <summary>A value as the macro reads it back (see Untg in helper.vba).</summary>
        public static string Tag(object v)
        {
            if (v == null) return "n";
            if (v is bool) return (bool)v ? "b1" : "b0";
            if (v is string) return "s" + Esc((string)v);
            if (v is int || v is short || v is byte || v is sbyte || v is ushort) return "i" + Convert.ToInt32(v, System.Globalization.CultureInfo.InvariantCulture).ToString(System.Globalization.CultureInfo.InvariantCulture);
            if (v is long || v is uint) { long l = Convert.ToInt64(v, System.Globalization.CultureInfo.InvariantCulture); if (l >= int.MinValue && l <= int.MaxValue) return "i" + l.ToString(System.Globalization.CultureInfo.InvariantCulture); }
            return "d" + Convert.ToDouble(v, System.Globalization.CultureInfo.InvariantCulture).ToString("R", System.Globalization.CultureInfo.InvariantCulture);
        }

        static string Hash(string s)
        {
            using (var md5 = MD5.Create()) return string.Concat(md5.ComputeHash(Encoding.UTF8.GetBytes(s)).Take(4).Select(b => b.ToString("x2")));
        }

        static void Fail(string why)
        {
            LastError = why; disabled = true;
            StepLog.Write("vba helper off: " + why);
            Console.Error.WriteLine("note: the in-Designer VBA helper is not used (" + why + "); this command takes the slower COM path");
        }

        /// <summary>One line for project status: whether the helper is ready, not yet made, or switched off and why.</summary>
        public static string Status()
        {
            if (!string.IsNullOrEmpty(Environment.GetEnvironmentVariable("WINCC_CLI_NO_VBA"))) return "off (WINCC_CLI_NO_VBA)";
            string path = Path.Combine(Dir, "tools-" + Hash(Source()) + ".pdl");
            if (File.Exists(path + ".bad")) { string why = ""; try { why = File.ReadAllText(path + ".bad").Trim(); } catch (IOException) { } return "off: failed before (" + (why.Length > 0 ? why : "no reason recorded") + "); delete " + path + ".bad to try again"; }
            return File.Exists(path) ? "ready (" + Path.GetFileName(path) + ")" : "not made yet (created on first use, about 1 s)";
        }

        /// <summary>Request lines "key=value" in, response lines (without #ok / #end) out; null = not available, use the COM path.</summary>
        public static List<string> Run(Application app, params string[] request)
        {
            if (!Enabled) return null;
            try { return RunCore(app, request); }
            catch (Exception ex) { Fail(ex.GetType().Name + ": " + ex.Message); return null; }
        }

        static List<string> RunCore(Application app, string[] request)
        {
            string op = request.Length > 0 ? request[0] : "?";
            using (Prof.Scope("vba: " + op))
            {
                Directory.CreateDirectory(Dir);
                bool owned;
                using (var mx = new Mutex(false, @"Local\cli-anything-wincc-vba"))
                {
                    try { owned = mx.WaitOne(60000); } catch (AbandonedMutexException) { owned = true; }
                    if (!owned) { Fail("another command holds the helper for more than 60 s"); return null; }
                    try
                    {
                        string tools = EnsureTools(app);
                        return tools == null ? null : Execute(app, tools, request);
                    }
                    finally { mx.ReleaseMutex(); }
                }
            }
        }

        static List<string> Execute(Application app, string tools, string[] request)
        {
            if (File.Exists(RespFile)) File.Delete(RespFile);
            File.WriteAllLines(ReqFile, request, Encoding.Unicode);
            var wd = new Watchdog(Process.GetProcessesByName("Grafexe").Select(p => (uint)p.Id).ToArray());
            Document t = null;
            try { using (Prof.Scope("vba: open helper document (the macro runs inside)")) t = app.Documents.Open(tools, HMIOpenDocumentType.hmiOpenDocumentTypeInvisible); }
            finally { wd.Stop(); if (t != null) { try { t.Close(); } catch (COMException) { } } }
            if (wd.Dismissed > 0 || wd.TimedOut)
            {
                bool drill = request.Length > 0 && request[0] == "op=sleep";   // project vba-check --hang: a test on purpose, the helper stays on
                if (!drill) { try { File.WriteAllText(tools + ".bad", wd.Last); } catch (IOException) { } }
                try { if (File.Exists(RespFile)) File.Delete(RespFile); } catch (IOException) { }
                Fail("the VBA helper " + (wd.TimedOut ? "did not finish: " : "raised a dialog: ") + wd.Last);
                return null;
            }
            if (!File.Exists(RespFile)) { Fail("the VBA helper wrote no answer"); return null; }
            var lines = File.ReadAllLines(RespFile, Encoding.Unicode).ToList();
            File.Delete(RespFile);
            if (lines.Count == 0) { Fail("empty answer"); return null; }
            if (lines[0].StartsWith("#error", StringComparison.Ordinal)) { LastError = lines[0]; StepLog.Write("vba helper: " + lines[0]); return null; }   // a request problem, the helper itself works
            if (lines[0] != "#ok" || lines[lines.Count - 1] != "#end") { Fail("truncated answer"); return null; }
            return lines.Skip(1).Take(lines.Count - 2).ToList();
        }

        /// <summary>The helper document for the current VBA source: generated once (a new picture whose ThisDocument module gets the macro), then checked with a ping.</summary>
        static string EnsureTools(Application app)
        {
            string src = Source();
            string path = Path.Combine(Dir, "tools-" + Hash(src) + ".pdl"), bad = path + ".bad";
            if (File.Exists(bad)) { Fail("the VBA helper is switched off (it failed before; delete " + bad + " to try again)"); return null; }
            if (File.Exists(path)) return path;
            using (Prof.Scope("vba: generate helper document"))
            {
                string tmp = Path.Combine(Dir, "gen-" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".pdl");
                dynamic vbe = app.VBE;
                var before = new HashSet<string>();
                int n = vbe.VBProjects.Count;
                for (int i = 1; i <= n; i++) before.Add((string)vbe.VBProjects.Item(i).Name);
                Document doc = app.Documents.Add(HMIOpenDocumentType.hmiOpenDocumentTypeInvisible);
                try
                {
                    dynamic proj = null;
                    n = vbe.VBProjects.Count;
                    for (int i = 1; i <= n; i++) { dynamic p = vbe.VBProjects.Item(i); if (!before.Contains((string)p.Name)) proj = p; }
                    if (proj == null) throw new InvalidOperationException("the new picture has no VBA project");
                    proj.VBComponents.Item("ThisDocument").CodeModule.AddFromString(src);
                    doc.SaveAs(tmp);
                }
                finally
                {
                    try { doc.Close(); } catch (COMException) { }
                    try { vbe.MainWindow.Visible = false; } catch (Exception) { }
                }
                File.Move(tmp, path);
                string sav = Path.ChangeExtension(tmp, ".sav"); if (File.Exists(sav)) File.Delete(sav);
                foreach (string old in Directory.GetFiles(Dir, "tools-*"))   // helpers of earlier versions of the macro
                    if (!old.StartsWith(path, StringComparison.OrdinalIgnoreCase)) { try { File.Delete(old); } catch (IOException) { } }
            }
            var pong = Execute(app, path, new[] { "op=ping" });
            if (pong == null || pong.Count != 1 || pong[0] != "pong")
            {
                try { File.WriteAllText(path + ".bad", LastError ?? "ping failed"); } catch (IOException) { }
                Fail("the VBA helper does not answer a ping" + (LastError != null ? " (" + LastError + ")" : ""));
                return null;
            }
            return path;
        }

        // ------------------------------------------------------------------ answer lines

        public static string[] Split(string line) { return line.Split('\t'); }

        public static string Unesc(string s)
        {
            if (s.IndexOf('\\') < 0) return s;
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                char c = s[i];
                if (c != '\\' || i + 1 >= s.Length) { sb.Append(c); continue; }
                char d = s[++i];
                sb.Append(d == 't' ? '\t' : d == 'r' ? '\r' : d == 'n' ? '\n' : d);
            }
            return sb.ToString();
        }

        /// <summary>A value the macro tagged by type: b1 / b0, i-number, d-number, s-text, n (empty).</summary>
        public static object Untag(string t)
        {
            if (string.IsNullOrEmpty(t) || t[0] == 'n') return null;
            string v = t.Substring(1);
            switch (t[0])
            {
                case 'b': return v == "1";
                case 'i': return int.Parse(v, System.Globalization.CultureInfo.InvariantCulture);
                case 'd': return double.Parse(v, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture);
                default: return Unesc(v);
            }
        }

        // ------------------------------------------------------------------ a modal VBA message box would block the Designer (and the call): answer it, and report it

        sealed class Watchdog
        {
            delegate bool EnumProc(IntPtr h, IntPtr l);
            [DllImport("user32.dll")] static extern bool EnumWindows(EnumProc p, IntPtr l);
            [DllImport("user32.dll")] static extern bool EnumChildWindows(IntPtr parent, EnumProc p, IntPtr l);
            [DllImport("user32.dll")] static extern uint GetWindowThreadProcessId(IntPtr h, out uint pid);
            [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetWindowText(IntPtr h, StringBuilder s, int n);
            [DllImport("user32.dll", CharSet = CharSet.Unicode)] static extern int GetClassName(IntPtr h, StringBuilder s, int n);
            [DllImport("user32.dll")] static extern IntPtr SendMessage(IntPtr h, uint msg, IntPtr w, IntPtr l);

            public volatile int Dismissed; public volatile bool TimedOut; public volatile string Last = "";
            readonly uint[] pids; volatile bool stop; readonly Thread thread; readonly DateTime started = DateTime.UtcNow; bool resetDone;

            /// <summary>How long a macro may run (WINCC_CLI_VBA_TIMEOUT seconds, default 60) before it is taken for stuck.</summary>
            static int TimeoutSeconds { get { int s; int basis = int.TryParse(Environment.GetEnvironmentVariable("WINCC_CLI_VBA_TIMEOUT"), out s) && s > 0 ? s : 60; return Math.Max(basis, VbaHost.TimeoutHint); } }

            public Watchdog(uint[] pids)
            {
                this.pids = pids;
                thread = new Thread(Loop) { IsBackground = true };
                thread.Start();
            }

            public void Stop() { stop = true; thread.Join(2000); }

            static string Text(IntPtr h) { var sb = new StringBuilder(512); GetWindowText(h, sb, 512); return sb.ToString(); }
            static string Cls(IntPtr h) { var sb = new StringBuilder(128); GetClassName(h, sb, 128); return sb.ToString(); }

            void Loop()
            {
                while (!stop)
                {
                    try { Dismissed += Dismiss(); } catch (Exception) { }
                    if (!resetDone && (DateTime.UtcNow - started).TotalSeconds > TimeoutSeconds) { resetDone = true; try { Reset(); } catch (Exception ex) { Last = "reset failed: " + ex.Message; TimedOut = true; } }
                    Thread.Sleep(150);
                }
            }

            /// <summary>
            /// A macro that stops in the VBA debugger (an unhandled error in break mode) never returns to Documents.Open, and the thread that called it cannot help.
            /// This thread has its own proxy of the Designer and presses the VBA editor's "Reset" command (id 228) through the command-bar object model: no mouse, no keyboard.
            /// </summary>
            void Reset()
            {
                dynamic app = Activator.CreateInstance(Type.GetTypeFromProgID("Grafexe.Application", true));
                dynamic c = app.VBE.CommandBars.FindControl(Type.Missing, 228);
                if (c.Enabled) c.Execute();
                try { app.VBE.MainWindow.Visible = false; } catch (Exception) { }
                Last = "the macro ran longer than " + TimeoutSeconds + " s and was reset (set WINCC_CLI_VBA_TIMEOUT to allow longer)";
                TimedOut = true;
            }

            int Dismiss()
            {
                int n = 0;
                EnumWindows((h, x) =>
                {
                    uint p; GetWindowThreadProcessId(h, out p);
                    if (Array.IndexOf(pids, p) < 0 || Cls(h) != "#32770" || Text(h) != "Microsoft Visual Basic for Applications") return true;
                    IntPtr ok = IntPtr.Zero; string body = "";
                    EnumChildWindows(h, (c, y) =>
                    {
                        string cc = Cls(c), t = Text(c).Replace("&", "");
                        if (cc == "Button" && ok == IntPtr.Zero && (t.StartsWith("\u786E\u5B9A") || t.StartsWith("\u7ED3\u675F") || t == "OK" || t == "End")) ok = c;   // OK / End (the compile and run-time error boxes)
                        if (cc == "Static") body += t + " ";
                        return true;
                    }, IntPtr.Zero);
                    if (ok != IntPtr.Zero) { Last = body.Trim(); SendMessage(ok, 0xF5, IntPtr.Zero, IntPtr.Zero); n++; }   // BM_CLICK: a message to the button, no mouse, no keyboard
                    return true;
                }, IntPtr.Zero);
                return n;
            }
        }
    }
}