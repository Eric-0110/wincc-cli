using System;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Runtime.InteropServices;
using System.Text;
using GRAFEXELib;

namespace Figma2Pdl
{
    /// <summary>Connection to the Graphics Designer automation host (Grafexe.Application). Must run in a 32-bit STA thread.</summary>
    public sealed class WinccSession : IDisposable
    {
        public readonly Application App;
        readonly bool restoreVisible;
        readonly int restoreLanguage;
        bool visibilityChanged;

        public WinccSession(string expectedProjectFile, bool hideDesigner)
        {
            if (IntPtr.Size != 4) throw new InvalidOperationException("Figma2Pdl must run in a 32-bit process (use SysWOW64 PowerShell).");
            if (System.Threading.Thread.CurrentThread.GetApartmentState() != System.Threading.ApartmentState.STA) throw new InvalidOperationException("Figma2Pdl must run on an STA thread (powershell.exe -STA).");
            App = (Application)Activator.CreateInstance(Type.GetTypeFromProgID("Grafexe.Application", true));
            if (!App.IsConnectedToProject) throw new InvalidOperationException("Graphics Designer is not connected to a WinCC project. Open the project in WinCC Explorer first.");
            if (!string.IsNullOrEmpty(expectedProjectFile) && !SamePath(App.ProjectName, expectedProjectFile))
                throw new InvalidOperationException("Graphics Designer project mismatch: " + App.ProjectName + " (expected " + expectedProjectFile + ")");
            restoreVisible = App.Visible;
            restoreLanguage = App.CurrentDataLanguage;
            if (hideDesigner && restoreVisible) { App.Visible = false; visibilityChanged = true; }
        }

        /// <summary>Do not restore the hidden state on Dispose (user asked to see the picture).</summary>
        public void KeepVisible() { visibilityChanged = false; }
        /// <summary>The Designer was visible when the session started (a person may be working in it).</summary>
        public bool WasVisible { get { return restoreVisible; } }

        /// <summary>
        /// Closes never-saved canvases ("NewPdl1" ...) an aborted earlier run left in a hidden Designer (a later Documents.Add can hang on
        /// them). Only when the Designer was hidden: nobody draws in it. Returns their names.
        /// </summary>
        public List<string> CloseStaleCanvases()
        {
            var closed = new List<string>();
            if (restoreVisible) return closed;
            var docs = new List<Document>(); foreach (Document d in App.Documents) docs.Add(d);
            foreach (Document d in docs)
            {
                string name = null; try { name = d.Name; } catch (COMException) { continue; }
                if (!System.Text.RegularExpressions.Regex.IsMatch(name ?? "", @"^NewPdl\d+$")) continue;
                try { d.Close(); closed.Add(name); } catch (Exception) { }
            }
            return closed;
        }
        public string ProjectFile { get { return App.ProjectName; } }
        public string GraCS { get { return App.ApplicationDataPath; } }
        public int DataLanguage { get { return App.CurrentDataLanguage; } }
        public string Version { get { return App.Version; } }

        public Document NewDocument() { return App.Documents.Add(HMIOpenDocumentType.hmiOpenDocumentTypeVisible); }

        public Document FindOpenDocument(string fullPath)
        {
            string file = Path.GetFileName(fullPath);
            foreach (Document d in App.Documents)
            {
                string name = null, path = null;
                try { name = d.Name; path = d.Path; } catch (COMException) { continue; }
                if (!string.Equals(name, file, StringComparison.OrdinalIgnoreCase)) continue;
                // Path is either the folder or the full file path depending on the call site; accept both
                if (string.IsNullOrEmpty(path) || SamePath(path, fullPath) || SamePath(Path.Combine(path, name), fullPath) || SamePath(path, Path.GetDirectoryName(fullPath))) return d;
            }
            return null;
        }

        public void Dispose()
        {
            try { if (App.CurrentDataLanguage != restoreLanguage) App.CurrentDataLanguage = restoreLanguage; } catch (Exception) { }
            try { if (visibilityChanged) App.Visible = restoreVisible; } catch (Exception) { }
        }

        public static bool SamePath(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return false;
            return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(b).TrimEnd('\\'), StringComparison.OrdinalIgnoreCase);
        }
    }

    /// <summary>Name-based access to native properties; values are coerced to the type the property already holds.</summary>
    public static class Props
    {
        public static HMIProperties All(object owner)
        {
            var doc = owner as Document;
            if (doc != null) return doc.Properties;
            return ((HMIObject)owner).Properties;
        }
        public static HMIProperty Find(object owner, string name)
        {
            HMIProperties all = All(owner);
            try
            {
                HMIProperty direct = all[name];
                if (direct != null && string.Equals(direct.Name, name, StringComparison.OrdinalIgnoreCase)) return direct;
            }
            catch (COMException) { }
            catch (ArgumentException) { }
            catch (InvalidCastException) { }
            foreach (HMIProperty p in all) if (string.Equals(p.Name, name, StringComparison.Ordinal)) return p;
            return null;
        }
        public static bool Has(object owner, string name) { return Find(owner, name) != null; }
        public static object Get(object owner, string name)
        {
            HMIProperty p = Find(owner, name);
            if (p == null) throw new MissingMemberException("Native property missing: " + name);
            return p.value;
        }
        public static void Set(object owner, string name, object value)
        {
            HMIProperty p = Find(owner, name);
            if (p == null) throw new MissingMemberException("Native property missing: " + name);
            object old = null;
            try { old = p.value; } catch (COMException) { }
            p.value = Coerce(old, value);
        }
        public static bool TrySet(object owner, string name, object value)
        {
            try { Set(owner, name, value); return true; }
            catch (MissingMemberException) { return false; }
            catch (COMException) { return false; }
            catch (InvalidCastException) { return false; }
        }
        public static object Coerce(object old, object value)
        {
            if (old == null || value == null || old.GetType() == value.GetType()) return value;
            Type t = old.GetType();
            if (t == typeof(bool)) return Convert.ToBoolean(value, CultureInfo.InvariantCulture);
            if (t == typeof(string)) return Convert.ToString(value, CultureInfo.InvariantCulture);
            if (t.IsPrimitive || t == typeof(decimal))
            {
                if ((t == typeof(int) || t == typeof(short) || t == typeof(long) || t == typeof(byte)) && (value is double || value is float))
                    value = Math.Round(Convert.ToDouble(value, CultureInfo.InvariantCulture));
                return Convert.ChangeType(value, t, CultureInfo.InvariantCulture);
            }
            return value;
        }
        public static string Describe(object owner)
        {
            var sb = new StringBuilder();
            foreach (HMIProperty p in All(owner))
            {
                object v = null; try { v = p.value; } catch (COMException) { }
                sb.Append(p.Name).Append('=').Append(v == null ? "" : Convert.ToString(v, CultureInfo.InvariantCulture)).Append("; ");
            }
            return sb.ToString();
        }
    }

    /// <summary>Thin builder around a new Graphics Designer document.</summary>
    public sealed class PdlCanvas
    {
        public readonly Document Doc;
        readonly HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public PdlCanvas(WinccSession session) { Doc = session.NewDocument(); }

        public string UniqueName(string wanted)
        {
            string baseName = SanitizeName(wanted);
            string name = baseName; int n = 2;
            while (names.Contains(name)) name = baseName + "_" + (n++).ToString(CultureInfo.InvariantCulture);
            names.Add(name);
            return name;
        }

        public string ReserveName(string exact)
        {
            if (!names.Add(exact)) throw new InvalidOperationException("Duplicate fixed object name: " + exact);
            return exact;
        }

        public static string SanitizeName(string s)
        {
            var sb = new StringBuilder();
            foreach (char c in (s ?? "").Trim())
            {
                if (char.IsLetterOrDigit(c) || c == '_') sb.Append(c);
                else if (c == ' ' || c == '-' || c == '.' || c == '/' || c == '\\') sb.Append('_');
            }
            string r = sb.ToString().Trim('_');
            while (r.Contains("__")) r = r.Replace("__", "_");
            if (r.Length == 0) r = "Obj";
            if (char.IsDigit(r[0])) r = "O" + r;
            if (r.Length > 48) r = r.Substring(0, 48).TrimEnd('_');
            return r;
        }

        public HMIObject Add(string progId, string name, int x, int y, int w, int h)
        {
            HMIObject o = Doc.HMIObjects.AddHMIObject(name, progId);
            Props.Set(o, "Left", x);
            Props.Set(o, "Top", y);
            Props.Set(o, "Width", Math.Max(1, w));
            Props.Set(o, "Height", Math.Max(1, h));
            Props.TrySet(o, "GlobalColorScheme", false);
            Props.TrySet(o, "GlobalShadow", false);
            return o;
        }
    }
}