using System;
using System.IO;
using System.Reflection;
using System.Text;
using System.Threading;
using System.Collections.Generic;
using CCPROJECTMGRLib;

class AsoProbe {
  static string dir = AppDomain.CurrentDomain.BaseDirectory;
  static StringBuilder o = new StringBuilder();
  static void W(string s) { Console.WriteLine(s); }

  static string Show(object v, int depth) {
    if (v == null) return "null";
    if (v is DBNull) return "DBNull";
    if (v is string) return "\"" + v + "\"";
    Array a = v as Array;
    if (a != null && depth < 3) {
      var parts = new List<string>(); int n = 0;
      foreach (object x in a) { if (n++ >= 40) { parts.Add("..."); break; } parts.Add(Show(x, depth + 1)); }
      return "[" + string.Join(", ", parts.ToArray()) + "]";
    }
    return v.GetType().Name + ":" + v;
  }

  static void Probe(ICCProjectStorage st, string title, string progId, string lib, string asoName, string enumSuffix) {
    W("== " + title + "  " + progId);
    object aso;
    try { aso = st.GetAso(progId); } catch (Exception e) { W("   GetAso FAILED " + Err(e)); return; }
    if (aso == null) { W("   GetAso returned null"); return; }
    Assembly asm = Assembly.LoadFrom(Path.Combine(dir, "Interop." + lib + ".dll"));
    Type t = FindType(asm, asoName);
    if (t == null || !t.IsInstanceOfType(aso)) { W("   not a " + asoName); return; }
    W("   GetAso ok, " + asoName);
    MethodInfo grw = t.GetMethod("GetRwInterface");
    ParameterInfo[] gp = grw.GetParameters();
    Type enumType = gp[0].ParameterType.IsEnum ? gp[0].ParameterType : null;
    Type enumIface = FindType(asm, asoName + "Enum");
    object enumerator = null;
    try { enumerator = t.GetMethod("CreateEnumerator").Invoke(aso, new object[t.GetMethod("CreateEnumerator").GetParameters().Length]); } catch (Exception e) { W("   CreateEnumerator failed " + Err(e)); }
    if (enumType == null) { W("   GetRwInterface takes " + gp[0].ParameterType.Name + " (no enum)"); return; }
    var seen = new HashSet<long>();
    foreach (string name in Enum.GetNames(enumType)) {
      long val = Convert.ToInt64(Enum.Parse(enumType, name));
      if (!seen.Add(val)) continue;
      var line = new StringBuilder("   " + name + "=" + val);
      object ev = Enum.ToObject(enumType, val);
      try {
        object rw = grw.Invoke(aso, new object[] { ev });
        line.Append("  rw=ok");
      } catch (Exception e) { line.Append("  rw=FAIL(" + Err(e) + ")"); }
      if (enumerator != null && enumIface != null && enumIface.IsInstanceOfType(enumerator)) {
        try {
          MethodInfo gc = enumIface.GetMethod("GetCount");
          ParameterInfo[] cp = gc.GetParameters();
          object[] args = new object[cp.Length];
          args[0] = ev;
          for (int i = 1; i < cp.Length; i++) args[i] = cp[i].ParameterType == typeof(int) ? (object)0 : null;
          object cnt = gc.Invoke(enumerator, args);
          line.Append("  count=" + Show(cnt, 0));
        } catch (Exception e) { line.Append("  count=FAIL(" + Err(e) + ")"); }
      }
      try {
        MethodInfo gci = t.GetMethod("GetCheckInterface");
        if (gci != null) {
          object chk = gci.Invoke(aso, new object[] { ev, "" });
          if (chk != null) {
            foreach (Type it in asm.GetTypes()) {
              if (!it.IsInterface || it.GetMethod("GetDefaultValues") == null) continue;
              if (!it.IsInstanceOfType(chk)) continue;
              object def = it.GetMethod("GetDefaultValues").Invoke(chk, null);
              line.Append("\r\n        defaults(" + it.Name + ")=" + Show(def, 0));
              break;
            }
          }
        }
      } catch (Exception e) { line.Append("  check=FAIL(" + Err(e) + ")"); }
      W(line.ToString());
    }
  }

  static Type FindType(Assembly asm, string name) { foreach (Type x in asm.GetTypes()) if (x.Name == name) return x; return null; }
  static string Err(Exception e) {
    while (e is TargetInvocationException && e.InnerException != null) e = e.InnerException;
    return e.GetType().Name + " 0x" + e.HResult.ToString("X8") + " " + e.Message.Replace("\r", " ").Replace("\n", " ");
  }

  static int Main(string[] a) {
    string dsn = a[0]; string only = a.Length > 1 ? a[1] : "";
    Exception err = null;
    var t = new Thread(() => { try {
      var pm = (ICCProjectConnector)Activator.CreateInstance(Type.GetTypeFromProgID("WinCC.ProjectOrganization.1", true));
      var st = (ICCProjectStorage)pm.FindProjectByDSN(dsn);
      if (st == null) { W("project not open"); return; }
      W("project " + st.PathMCP);
      var all = new[] {
        new[] { "Tag management (DM)",   "WinCC.CCDmRDPAso.1",        "CCDMASOLib",        "ICCDmAso" },
        new[] { "Alarm Logging",         "WinCC.CCAlarmRDPAso.1",     "CCALARMASOLib",     "ICCAlarmAso" },
        new[] { "Tag Logging",           "WinCC.CCTlgRDPAso.1",       "CCTlgAsoLib",       "ICCTlgAso" },
        new[] { "User Administrator",    "WinCC.CCUserAdminRDPAso.1", "CCUSERADMINASOLib", "ICCUserAdminAso" },
        new[] { "User Archives",         "WinCC.CCUserArchiveRDPAso.1","CCUSERARCHIVEASOLib","ICCUserArchiveAso" },
        new[] { "Picture Tree Manager",  "WinCC.CCPtmAso.1",          "CCPTMASOLib",       "ICCPtmAso" },
        new[] { "Lifebeat Monitoring",   "WinCC.CCLBMAso.1",          "CCLBMASOLib",       "ICCLBMAso" },
      };
      foreach (var x in all) if (only == "" || x[0].IndexOf(only, StringComparison.OrdinalIgnoreCase) >= 0) Probe(st, x[0], x[1], x[2], x[3], "Enum");
    } catch (Exception e) { err = e; } });
    t.SetApartmentState(ApartmentState.STA); t.Start();
    if (!t.Join(TimeSpan.FromSeconds(120))) { W("TIMEOUT"); return 2; }
    if (err != null) { W("ERR " + Err(err)); return 1; }
    return 0;
  }
}

