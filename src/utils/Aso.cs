using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CCPROJECTMGRLib;
using CliAnything.WinCC.Cli;

namespace CliAnything.WinCC.Utils
{
    /// <summary>Access to the configuration ASOs (Automation Server Objects) of the project open in WinCC Explorer.</summary>
    public static class Aso
    {
        public static ICCProjectStorage Storage()
        {
            Backend.RequireExplorer();
            var pm = (ICCProjectConnector)Activator.CreateInstance(Type.GetTypeFromProgID("WinCC.ProjectOrganization.1", true));
            object st = pm.FindProjectByDSN(Backend.Settings.Dsn);
            if (st == null) throw new CliException("project with DSN " + Backend.Settings.Dsn + " is not open in WinCC Explorer");
            return (ICCProjectStorage)st;
        }

        /// <summary>1-D or n x 1 SAFEARRAY from an ASO -> flat object[].</summary>
        public static object[] Flat(object o)
        {
            var a = o as Array;
            if (a == null) return new object[0];
            var r = new List<object>();
            foreach (object x in a) r.Add(x);
            return r.ToArray();
        }

        /// <summary>The DM ASO wants records as n x 1 matrices.</summary>
        public static object Matrix(object[] row)
        {
            var m = new object[row.Length, 1];
            for (int i = 0; i < row.Length; i++) m[i, 0] = row[i];
            return m;
        }

        /// <summary>ASO error output: null / 0 = fine, anything else is a failure.</summary>
        public static void Check(object errors, string what)
        {
            if (errors == null || errors is DBNull) return;
            foreach (object e in errors is Array ? Flat(errors) : new[] { errors })
            {
                if (e == null || e is DBNull) continue;
                long code; try { code = Convert.ToInt64(e, CultureInfo.InvariantCulture); } catch { code = 1; }
                if (code != 0) throw new CliException(what + ": ASO error " + Convert.ToString(e, CultureInfo.InvariantCulture));
            }
        }

        public static CliException Wrap(string what, Exception ex)
        {
            while ((ex is System.Reflection.TargetInvocationException) && ex.InnerException != null) ex = ex.InnerException;
            var com = ex as System.Runtime.InteropServices.COMException;
            return new CliException(what + ": " + ex.Message.Trim() + (com != null ? " (0x" + ((uint)com.ErrorCode).ToString("X8") + ")" : ""));
        }
    }

    /// <summary>INI files through the Windows profile API (keeps the file layout WinCC expects).</summary>
    public static class Ini
    {
        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern bool WritePrivateProfileString(string section, string key, string value, string file);
        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int GetPrivateProfileString(string section, string key, string def, System.Text.StringBuilder ret, int size, string file);
        [System.Runtime.InteropServices.DllImport("kernel32.dll", CharSet = System.Runtime.InteropServices.CharSet.Unicode)]
        static extern int GetPrivateProfileSection(string section, char[] ret, int size, string file);

        public static string Get(string file, string section, string key)
        {
            var sb = new System.Text.StringBuilder(1024);
            GetPrivateProfileString(section, key, "\u0001", sb, sb.Capacity, file);
            return sb.ToString() == "\u0001" ? null : sb.ToString();
        }
        public static void Set(string file, string section, string key, string value)
        {
            if (!WritePrivateProfileString(section, key, value, file)) throw new CliException("cannot write " + file + " [" + section + "] " + key);
        }
        public static List<KeyValuePair<string, string>> Section(string file, string section)
        {
            var buf = new char[32768];
            int n = GetPrivateProfileSection(section, buf, buf.Length, file);
            var r = new List<KeyValuePair<string, string>>();
            foreach (string line in new string(buf, 0, Math.Max(0, n)).Split('\0'))
            {
                if (line.Length == 0) continue;
                int eq = line.IndexOf('=');
                if (eq > 0) r.Add(new KeyValuePair<string, string>(line.Substring(0, eq), line.Substring(eq + 1)));
            }
            return r;
        }
    }
}