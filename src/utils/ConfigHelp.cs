using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;
using CliAnything.WinCC.Cli;

namespace CliAnything.WinCC.Utils
{
    /// <summary>JSON configs under &lt;project&gt;\.wincc\configs\ and multi-language texts.</summary>
    public static class ConfigHelp
    {
        /// <summary>--config &lt;file&gt;, else &lt;project&gt;\.wincc\configs\&lt;defaultName&gt;.</summary>
        public static Dictionary<string, object> Load(Args a, string defaultName)
        {
            string path = a.Opt("config");
            if (path == null) path = Path.Combine(Backend.Settings.ConfigsDir, defaultName);
            else if (!Path.IsPathRooted(path)) path = Path.GetFullPath(Path.Combine(Backend.Settings.ConfigsDir, path));
            if (!File.Exists(path)) throw new CliException("config not found: " + path + " (create it, or pass --config <file>)");
            try { return new JavaScriptSerializer { MaxJsonLength = int.MaxValue }.Deserialize<Dictionary<string, object>>(File.ReadAllText(path)) ?? new Dictionary<string, object>(); }
            catch (ArgumentException ex) { throw new CliException(path + ": " + ex.Message); }
        }

        public static List<Dictionary<string, object>> List(Dictionary<string, object> d, string key)
        {
            object v;
            if (!d.TryGetValue(key, out v) || v == null) return new List<Dictionary<string, object>>();
            var l = v as System.Collections.IEnumerable;
            if (l == null) throw new CliException("config: '" + key + "' must be a list");
            return l.Cast<object>().Select(o => (Dictionary<string, object>)o).ToList();
        }

        public static string Str(Dictionary<string, object> d, string key, string def = null)
        {
            object v; return d.TryGetValue(key, out v) && v != null ? Convert.ToString(v, System.Globalization.CultureInfo.InvariantCulture) : def;
        }
        public static int Int(Dictionary<string, object> d, string key, int def)
        {
            object v; if (!d.TryGetValue(key, out v) || v == null) return def;
            try { return Convert.ToInt32(v, System.Globalization.CultureInfo.InvariantCulture); } catch (Exception) { throw new CliException("config: '" + key + "' must be a number"); }
        }
        public static bool Bool(Dictionary<string, object> d, string key, bool def)
        {
            object v; if (!d.TryGetValue(key, out v) || v == null) return def;
            return v is bool ? (bool)v : Convert.ToString(v).Equals("true", StringComparison.OrdinalIgnoreCase);
        }

        // ---------------------------------------------------------------- languages and texts
        public static List<int> Languages()
        {
            return Backend.Query("SELECT LANGUAGEID FROM TXTLanguages ORDER BY LANGUAGEORDER").Select(r => Convert.ToInt32(r["LANGUAGEID"])).ToList();
        }
        /// <summary>Runtime language of the project (what texts show by default).</summary>
        public static int DisplayLanguage()
        {
            var p = Backend.Query("SELECT RTLANGUAGE FROM MCPTPROJECT");
            int id = p.Count > 0 ? Convert.ToInt32(p[0]["RTLANGUAGE"]) : 0;
            var langs = Languages();
            return langs.Contains(id) ? id : (langs.Count > 0 ? langs[0] : 1033);
        }

        /// <summary>A text spec: a string (same text in every project language) or { "2052": "...", "1033": "..." } (missing languages get the first given text).</summary>
        public static Dictionary<int, string> ParseText(object spec, List<int> langs)
        {
            var r = new Dictionary<int, string>();
            if (spec == null) return r;
            var map = spec as Dictionary<string, object>;
            if (map == null)
            {
                string s = Convert.ToString(spec);
                foreach (int l in langs) r[l] = s;
                return r;
            }
            foreach (var kv in map)
            {
                int l; if (!int.TryParse(kv.Key, out l)) throw new CliException("text: language ids are numbers (2052, 1033), got '" + kv.Key + "'");
                if (!langs.Contains(l)) throw new CliException("text: language " + l + " is not a project language (" + string.Join(", ", langs) + "); add it with 'project language-add'");
                r[l] = Convert.ToString(kv.Value);
            }
            if (r.Count == 0) return r;
            string first = r.Values.First();
            foreach (int l in langs) if (!r.ContainsKey(l)) r[l] = first;
            return r;
        }

        /// <summary>--text "x" and/or --lang "2052=x;1033=y".</summary>
        public static Dictionary<int, string> FromOptions(Args a, List<int> langs)
        {
            string text = a.Opt("text"), lang = a.Opt("lang");
            if (text == null && lang == null) return new Dictionary<int, string>();
            if (lang == null) return ParseText(text, langs);
            var map = new Dictionary<string, object>();
            foreach (string pair in lang.Split(new[] { ';', '|' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int eq = pair.IndexOf('=');
                if (eq <= 0) throw new CliException("--lang takes 2052=text;1033=text");
                map[pair.Substring(0, eq).Trim()] = pair.Substring(eq + 1);
            }
            var r = ParseText(map, langs);
            if (text != null) foreach (int l in langs) if (!map.ContainsKey(l.ToString())) r[l] = text;
            return r;
        }

        /// <summary>Creates a text-library entry holding the given texts; returns its text id.</summary>
        public static int CreateText(Hmigo go, Dictionary<int, string> texts, List<int> langs)
        {
            int first = texts.ContainsKey(DisplayLanguage()) ? DisplayLanguage() : texts.Keys.First();
            int id = go.TextCreate(first, texts[first]);
            foreach (int l in langs) if (l != first && texts.ContainsKey(l)) go.TextModify(l, id, texts[l]);
            return id;
        }

        public static string TextOf(int textId, int lang)
        {
            if (textId <= 0) return "";
            var r = Backend.Query("SELECT [L" + lang + "] AS t FROM TXTTable WHERE TEXTID = @p0", textId);
            return r.Count == 0 || r[0]["t"] is DBNull ? "" : Convert.ToString(r[0]["t"]);
        }
    }
}