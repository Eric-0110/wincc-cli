using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace CliAnything.WinCC.Modules.IoFields
{
    /// <summary>One static number text replaced by an I/O field bound to an internal tag.</summary>
    public sealed class FieldSpec
    {
        public string Picture;     // PDL file name in GraCS
        public string Text;        // original static text object (hidden, not deleted)
        public string Tag;         // internal tag name; several fields may show one tag (overview card + detail page) if start, sim and input agree
        public double Start;       // tag start value = the number shown in the design
        public string Format;      // I/O field OutputFormat, e.g. 999.9
        public bool Input;         // true: input/output field (operator may enter), false: output only
        public double SimAmplitude, SimPeriod;   // simulation: start + amplitude * sin(2*pi*t/period); 0 = constant
        public string Comment;     // tag comment
        public string Enable;      // input fields: tag that must be 1 for the operator to edit (Operation follows it); null = always editable
        public string FieldName { get { return "IO_" + Text; } }
        public int Decimals { get { int i = Format.IndexOf('.'); return i < 0 ? 0 : Format.Length - i - 1; } }
    }

    public sealed class ImportConfig
    {
        public string ProjectDir, Dsn, SqlInstance = @".\WINCC", TagGroup, Framework;
        public int InputExtraWidth;
        public string InputFit;   // "box": input fields fill the input box behind the number (InputBox)
        public List<FieldSpec> Fields = new List<FieldSpec>();
        public string GracsDir { get { return Path.Combine(ProjectDir, "GraCS"); } }

        public IEnumerable<string> Pictures { get { return Fields.Select(f => f.Picture).Distinct(StringComparer.OrdinalIgnoreCase); } }

        public static ImportConfig Load(string path)
        {
            var root = new JavaScriptSerializer().Deserialize<Dictionary<string, object>>(File.ReadAllText(path));
            var c = new ImportConfig();
            // project folder, database and SQL instance come from the project (--project / WinCC Explorer) unless the config names them
            var s = CliAnything.WinCC.Utils.Backend.Settings;
            c.ProjectDir = (Str(root, "projectDir", false) ?? s.ProjectDir).TrimEnd('\\');
            c.Dsn = Str(root, "dsn", false) ?? s.Dsn;
            c.SqlInstance = Str(root, "sqlInstance", false) ?? s.SqlInstance;
            c.TagGroup = Str(root, "tagGroup", true);
            c.Framework = Str(root, "framework", true);
            c.InputExtraWidth = (int)Num(root, "inputExtraWidth", 0);
            c.InputFit = Str(root, "inputFit", false);
            object list;
            if (!root.TryGetValue("fields", out list) || !(list is IEnumerable)) throw new InvalidDataException("config.json: missing \"fields\"");
            foreach (object o in (IEnumerable)list)
            {
                var d = (Dictionary<string, object>)o;
                var f = new FieldSpec();
                f.Picture = Str(d, "picture", true);
                f.Text = Str(d, "text", true);
                f.Tag = Str(d, "tag", true);
                f.Start = Num(d, "start", double.NaN);
                f.Format = Str(d, "format", true);
                f.Input = d.ContainsKey("input") && Convert.ToBoolean(d["input"]);
                f.Comment = Str(d, "comment", false) ?? "";
                f.Enable = Str(d, "enable", false);
                object sim;
                if (d.TryGetValue("sim", out sim) && sim is IList && ((IList)sim).Count == 2)
                {
                    f.SimAmplitude = Convert.ToDouble(((IList)sim)[0], CultureInfo.InvariantCulture);
                    f.SimPeriod = Convert.ToDouble(((IList)sim)[1], CultureInfo.InvariantCulture);
                }
                c.Fields.Add(f);
            }
            return c;
        }

        /// <summary>Configuration errors (empty = OK).</summary>
        public List<string> Validate()
        {
            var e = new List<string>();
            foreach (var f in Fields)
            {
                if (double.IsNaN(f.Start)) e.Add(f.Tag + ": missing start");
                if (f.Tag.Any(ch => !(ch < 128 && (char.IsLetterOrDigit(ch) || ch == '_')))) e.Add(f.Tag + ": tag name must be ASCII letters, digits, _");
                if (f.Format.Any(ch => ch != '9' && ch != '.') || f.Format.Count(ch => ch == '.') > 1) e.Add(f.Tag + ": format must be like 999.9");
                if (f.SimAmplitude != 0 && f.SimPeriod <= 0) e.Add(f.Tag + ": sim period must be > 0");
            }
            // one process value may be shown in several places (e.g. overview card and detail page): it stays one tag,
            // so every field that shows it must describe it the same way
            foreach (var g in Fields.GroupBy(f => f.Tag, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1))
            {
                var first = g.First();
                string where = string.Join(", ", g.Select(f => f.Picture + ":" + f.Text));
                if (g.Select(f => f.Tag).Distinct(StringComparer.Ordinal).Count() > 1) e.Add("tag " + g.Key + " is spelled differently in " + where);
                if (g.Any(f => f.Start != first.Start || f.SimAmplitude != first.SimAmplitude || f.SimPeriod != first.SimPeriod || f.Input != first.Input))
                    e.Add("tag " + g.Key + " is shown by " + where + " with different start / sim / input (a shared tag needs the same values)");
            }
            foreach (var g in Fields.GroupBy(f => f.Picture + "|" + f.Text, StringComparer.OrdinalIgnoreCase).Where(g => g.Count() > 1)) e.Add("text used twice: " + g.Key);
            return e;
        }

        static string Str(Dictionary<string, object> d, string key, bool required)
        {
            object v;
            if (d.TryGetValue(key, out v) && v != null && Convert.ToString(v, CultureInfo.InvariantCulture).Length > 0) return Convert.ToString(v, CultureInfo.InvariantCulture);
            if (required) throw new InvalidDataException("config.json: missing \"" + key + "\"");
            return null;
        }

        static double Num(Dictionary<string, object> d, string key, double fallback)
        {
            object v;
            return d.TryGetValue(key, out v) && v != null ? Convert.ToDouble(v, CultureInfo.InvariantCulture) : fallback;
        }
    }
}
