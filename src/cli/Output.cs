using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Text;
using System.Web.Script.Serialization;

namespace CliAnything.WinCC.Cli
{
    /// <summary>
    /// Output envelope. --json: stdout carries exactly one JSON object per command; everything the
    /// command prints is captured into "log". Non-ASCII is escaped (\uXXXX) so console code pages cannot corrupt it.
    /// </summary>
    public static class Output
    {
        public static bool Json;
        static TextWriter realOut;
        static StringWriter capture;

        public static void BeginCapture()
        {
            if (!Json) return;
            realOut = Console.Out;
            capture = new StringWriter(CultureInfo.InvariantCulture);
            Console.SetOut(capture);
        }

        public static List<string> EndCapture()
        {
            if (capture == null) return new List<string>();
            Console.SetOut(realOut);
            string text = capture.ToString();
            capture = null;
            return text.Replace("\r", "").Split('\n').Where(l => l.Length > 0).ToList();
        }

        public static void Emit(string command, int exitCode, Dictionary<string, object> data, List<string> log, Exception error, long ms)
        {
            if (Json)
            {
                var env = new Dictionary<string, object>();
                env["command"] = command;
                env["ok"] = exitCode == 0 && error == null;
                env["exit_code"] = exitCode;
                env["data"] = data;
                env["log"] = log;
                env["elapsed_ms"] = ms;
                if (error != null) env["error"] = new Dictionary<string, object> { { "type", error.GetType().Name }, { "message", error.Message } };
                Console.WriteLine(ToJson(env));
                return;
            }
            if (data != null && data.Count > 0) Print(data, "");
            if (error != null) Console.WriteLine("ERROR: " + error.GetType().Name + ": " + error.Message);
        }

        public static string ToJson(object o)
        {
            string s = new JavaScriptSerializer { MaxJsonLength = int.MaxValue, RecursionLimit = 256 }.Serialize(o);
            var sb = new StringBuilder(s.Length);
            foreach (char c in s)
                if (c > 0x7e) sb.Append("\\u").Append(((int)c).ToString("x4", CultureInfo.InvariantCulture));
                else sb.Append(c);
            return sb.ToString();
        }

        static string Scalar(object v)
        {
            if (v == null) return "";
            if (v is bool) return (bool)v ? "true" : "false";
            if (v is IFormattable) return ((IFormattable)v).ToString(null, CultureInfo.InvariantCulture);
            return v.ToString();
        }

        static int Width(string s) { int w = 0; foreach (char c in s) w += c >= 0x1100 ? 2 : 1; return w; }
        static string Pad(string s, int w) { return s + new string(' ', Math.Max(0, w - Width(s))); }

        static void Print(object v, string indent)
        {
            var dict = v as IDictionary;
            var list = v as IList;
            if (dict != null)
            {
                foreach (DictionaryEntry kv in dict)
                {
                    if (kv.Value is IDictionary || (kv.Value is IList && !(kv.Value is string)))
                    {
                        Console.WriteLine(indent + kv.Key + ":");
                        Print(kv.Value, indent + "  ");
                    }
                    else Console.WriteLine(indent + kv.Key + ": " + Scalar(kv.Value));
                }
            }
            else if (list != null && list.Count > 0 && list.Cast<object>().All(x => x is IDictionary)) Table(list.Cast<IDictionary>().ToList(), indent);
            else if (list != null) foreach (object x in list) Console.WriteLine(indent + "- " + Scalar(x));
            else Console.WriteLine(indent + Scalar(v));
        }

        static void Table(List<IDictionary> rows, string indent)
        {
            var cols = new List<string>();
            foreach (var r in rows) foreach (DictionaryEntry kv in r) if (!cols.Contains((string)kv.Key)) cols.Add((string)kv.Key);
            Func<IDictionary, string, string> cell = (r, c) =>
            {
                string s = r.Contains(c) ? Scalar(r[c]) : "";
                s = s.Replace("\r", "").Replace("\n", "\\n");
                return Width(s) > 60 ? s.Substring(0, 57) + "..." : s;
            };
            var w = cols.Select(c => Math.Max(Width(c), rows.Max(r => Width(cell(r, c))))).ToList();
            Console.WriteLine(indent + string.Join("  ", cols.Select((c, i) => Pad(c, w[i]))).TrimEnd());
            Console.WriteLine(indent + string.Join("  ", w.Select(x => new string('-', x))));
            foreach (var r in rows) Console.WriteLine(indent + string.Join("  ", cols.Select((c, i) => Pad(cell(r, c), w[i]))).TrimEnd());
        }
    }
}
