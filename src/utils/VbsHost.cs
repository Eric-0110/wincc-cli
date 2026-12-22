using System;
using System.Collections.Generic;
using System.Threading;
using CliAnything.WinCC.Cli;
using Interop.CCVBScriptingHost;

namespace CliAnything.WinCC.Utils
{
    /// <summary>
    /// WinCC's own VBScript host (CCVBScriptingHost): compiles VBS code the way Global Script does and runs functions without the Runtime.
    /// Only plain VBScript runs here; the HMIRuntime object exists only inside a running Runtime.
    /// </summary>
    public sealed class VbsHost : ICCVBScriptingHostCallback, IDisposable
    {
        readonly CCVBScriptingHostClass host = new CCVBScriptingHostClass();
        readonly List<string> trace = new List<string>();
        readonly Dictionary<string, int> added = new Dictionary<string, int>();
        bool executed; object result; int executedHr;
        bool started;

        public VbsHost()
        {
            if (IntPtr.Size != 4) throw new CliException("must run as a 32-bit process");
            try { host.Initialize(false, false, 0, "cli", this); } catch (System.Runtime.InteropServices.COMException ex) { throw new CliException("the VBScript host starts only while the project is activated: run 'runtime start' (" + Aso.Wrap("Initialize", ex).Message + ")"); }
        }

        /// <summary>The host, or null (reason set) when it is not available (project not activated).</summary>
        public static VbsHost TryCreate(out string reason)
        {
            reason = null;
            try { return new VbsHost(); } catch (CliException ex) { reason = ex.Message; return null; }
        }

        // ---- callbacks
        public void OnActionAdded(string module, int hr) { lock (added) added[module] = hr; }
        public void OnActionExecuted(string module, object value, int hr) { result = value; executedHr = hr; executed = true; }
        public void OnCreateDiagMessage(uint sysId, string text, uint code) { }
        public void OnTrace(string text) { lock (trace) trace.Add(text); }
        public void OnError(string text) { lock (trace) trace.Add(text); }

        static void Wait(Func<bool> done, int ms)
        {
            DateTime end = DateTime.Now.AddMilliseconds(ms);
            while (DateTime.Now < end && !done()) Thread.Sleep(50);   // Thread.Sleep pumps COM messages on an STA thread
        }

        public string TraceText() { lock (trace) return string.Join("\r\n", trace.ToArray()).Trim(); }

        /// <summary>Compiles the module; returns null when it is valid, otherwise the compiler message.</summary>
        public string AddModule(string name, string code)
        {
            lock (added) added.Remove(name);
            try { host.AddModuleCode(name, code); } catch (System.Runtime.InteropServices.COMException ex) { throw Aso.Wrap("VBScript host AddModuleCode", ex); }
            Wait(() => { lock (added) return added.ContainsKey(name); }, 5000);
            int hr; lock (added) { if (!added.TryGetValue(name, out hr)) return "the VBScript host did not answer"; }
            return hr == 0 ? null : (TraceText().Length > 0 ? TraceText() : "compile error 0x" + ((uint)hr).ToString("X8"));
        }

        /// <summary>Runs a function without arguments and returns its result.</summary>
        public object Run(string module, string function, int timeoutMs)
        {
            if (!started) { try { host.Start(false); } catch (System.Runtime.InteropServices.COMException ex) { throw Aso.Wrap("VBScript host Start", ex); } started = true; }
            executed = false; result = null; executedHr = 0;
            try { host.Execute(module, function); } catch (System.Runtime.InteropServices.COMException ex) { throw Aso.Wrap("VBScript host Execute", ex); }
            Wait(() => executed, timeoutMs);
            if (!executed) throw new CliException("the script did not finish within " + (timeoutMs / 1000) + " s");
            if (executedHr != 0) throw new CliException("script error 0x" + ((uint)executedHr).ToString("X8") + (TraceText().Length > 0 ? ": " + TraceText() : ""));
            return result;
        }

        public void Dispose() { try { host.Terminate(); } catch (Exception) { } try { System.Runtime.InteropServices.Marshal.FinalReleaseComObject(host); } catch (Exception) { } }
    }
}