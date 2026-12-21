using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using System.Web.Script.Serialization;

namespace Figma2Pdl
{
    public static class Log
    {
        public static string FilePath;
        static readonly object Gate = new object();
        public static readonly List<string> Warnings = new List<string>();
        public static void Info(string message) { Write("INFO", message); }
        public static void Warn(string message) { lock (Gate) Warnings.Add(message); Write("WARN", message); }
        static void Write(string level, string message)
        {
            string line = DateTime.Now.ToString("HH:mm:ss", CultureInfo.InvariantCulture) + " " + level + " " + message;
            Console.WriteLine(line);
            if (FilePath != null) lock (Gate) File.AppendAllText(FilePath, line + Environment.NewLine, new UTF8Encoding(false));
        }
    }

    public static class J
    {
        public static JavaScriptSerializer Serializer()
        {
            var s = new JavaScriptSerializer();
            s.MaxJsonLength = int.MaxValue;
            s.RecursionLimit = 100000;
            return s;
        }
        public static object Parse(string text) { return Serializer().DeserializeObject(text); }
        public static object ParseFile(string path) { return Parse(File.ReadAllText(path, Encoding.UTF8)); }
        public static string Serialize(object value) { return Pretty(Serializer().Serialize(value)); }
        public static void WriteFile(string path, object value)
        {
            string dir = Path.GetDirectoryName(Path.GetFullPath(path));
            if (!Directory.Exists(dir)) Directory.CreateDirectory(dir);
            File.WriteAllText(path, Serialize(value), new UTF8Encoding(false));
        }
        public static Dictionary<string, object> Obj(object o) { return o as Dictionary<string, object>; }
        public static Dictionary<string, object> Obj(Dictionary<string, object> d, string key)
        {
            object v;
            return d != null && d.TryGetValue(key, out v) ? v as Dictionary<string, object> : null;
        }
        public static object[] Arr(Dictionary<string, object> d, string key)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return new object[0];
            return AsArray(v);
        }
        public static object[] AsArray(object v)
        {
            var a = v as object[];
            if (a != null) return a;
            var dict = v as Dictionary<string, object>;
            if (dict != null) return dict.Count == 0 ? new object[0] : new object[] { dict };
            var l = v as ArrayList;
            if (l != null) return l.ToArray();
            var e = v as IEnumerable;
            if (e != null && !(v is string)) { var r = new List<object>(); foreach (object x in e) r.Add(x); return r.ToArray(); }
            return new object[0];
        }
        public static bool Has(Dictionary<string, object> d, string key) { object v; return d != null && d.TryGetValue(key, out v) && v != null; }
        public static string Str(Dictionary<string, object> d, string key, string def)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return def;
            return Convert.ToString(v, CultureInfo.InvariantCulture);
        }
        public static double Num(Dictionary<string, object> d, string key, double def)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return def;
            try { return Convert.ToDouble(v, CultureInfo.InvariantCulture); } catch (FormatException) { return def; } catch (InvalidCastException) { return def; }
        }
        public static bool Bool(Dictionary<string, object> d, string key, bool def)
        {
            object v;
            if (d == null || !d.TryGetValue(key, out v) || v == null) return def;
            if (v is bool) return (bool)v;
            bool b; return bool.TryParse(Convert.ToString(v, CultureInfo.InvariantCulture), out b) ? b : def;
        }
        public static string Pretty(string json)
        {
            var sb = new StringBuilder(json.Length + json.Length / 4);
            int indent = 0; bool inString = false;
            for (int i = 0; i < json.Length; i++)
            {
                char c = json[i];
                if (inString)
                {
                    sb.Append(c);
                    if (c == '\\' && i + 1 < json.Length) { sb.Append(json[++i]); continue; }
                    if (c == '"') inString = false;
                    continue;
                }
                switch (c)
                {
                    case '"': inString = true; sb.Append(c); break;
                    case '{': case '[':
                        if (i + 1 < json.Length && (json[i + 1] == '}' || json[i + 1] == ']')) { sb.Append(c).Append(json[++i]); break; }
                        sb.Append(c).Append('\n').Append(' ', ++indent * 2); break;
                    case '}': case ']': sb.Append('\n').Append(' ', --indent * 2).Append(c); break;
                    case ',': sb.Append(c).Append('\n').Append(' ', indent * 2); break;
                    case ':': sb.Append(": "); break;
                    default: sb.Append(c); break;
                }
            }
            return sb.ToString();
        }
    }

    public struct Rgba
    {
        public double R, G, B, A;
        public Rgba(double r, double g, double b, double a) { R = r; G = g; B = b; A = a; }
        public static readonly Rgba Transparent = new Rgba(0, 0, 0, 0);
        public static readonly Rgba White = new Rgba(1, 1, 1, 1);
        public static Rgba FromFigma(Dictionary<string, object> color, double opacity)
        {
            if (color == null) return Transparent;
            return new Rgba(J.Num(color, "r", 0), J.Num(color, "g", 0), J.Num(color, "b", 0), J.Num(color, "a", 1) * opacity);
        }
        public static Rgba FromHex(string hex)
        {
            hex = (hex ?? "").Trim().TrimStart('#');
            if (hex.Length == 6) hex += "FF";
            if (hex.Length != 8) throw new FormatException("Color must be #RRGGBB or #RRGGBBAA: " + hex);
            Func<int, double> c = i => int.Parse(hex.Substring(i, 2), NumberStyles.HexNumber, CultureInfo.InvariantCulture) / 255.0;
            return new Rgba(c(0), c(2), c(4), c(6));
        }
        static int B8(double v) { return Math.Max(0, Math.Min(255, (int)Math.Round(v * 255.0))); }
        public int R255 { get { return B8(R); } }
        public int G255 { get { return B8(G); } }
        public int B255 { get { return B8(B); } }
        public int A255 { get { return B8(A); } }
        public int Ole { get { return R255 | (G255 << 8) | (B255 << 16); } }
        public string Hex { get { return "#" + R255.ToString("X2") + G255.ToString("X2") + B255.ToString("X2"); } }
        public bool IsOpaque { get { return A >= 0.995; } }
        public bool IsInvisible { get { return A <= 0.005; } }
        public Rgba WithAlpha(double a) { return new Rgba(R, G, B, a); }
        public Rgba Over(Rgba under)
        {
            double a = A + under.A * (1 - A);
            if (a <= 0) return Transparent;
            return new Rgba((R * A + under.R * under.A * (1 - A)) / a, (G * A + under.G * under.A * (1 - A)) / a, (B * A + under.B * under.A * (1 - A)) / a, a);
        }
        public System.Drawing.Color ToColor() { return System.Drawing.Color.FromArgb(A255, R255, G255, B255); }
        public override string ToString() { return Hex + (IsOpaque ? "" : "@" + A.ToString("0.###", CultureInfo.InvariantCulture)); }
    }
}