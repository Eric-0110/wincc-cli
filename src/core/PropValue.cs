using System;
using System.Globalization;
using CliAnything.WinCC.Cli;

namespace CliAnything.WinCC.Core
{
    /// <summary>Command-line text -> value of a Graphics Designer property (typed by the property's current value).</summary>
    public static class PropValue
    {
        /// <summary>"#RRGGBB" is a colour; WinCC colours are integers R + G * 256 + B * 65536.</summary>
        public static bool IsColor(string s)
        {
            if (s == null || s.Length != 7 || s[0] != '#') return false;
            for (int i = 1; i < 7; i++) if (!Uri.IsHexDigit(s[i])) return false;
            return true;
        }

        public static int Color(string hex)
        {
            int r = Convert.ToInt32(hex.Substring(1, 2), 16), g = Convert.ToInt32(hex.Substring(3, 2), 16), b = Convert.ToInt32(hex.Substring(5, 2), 16);
            return r + g * 256 + b * 65536;
        }

        static bool Bool(string s)
        {
            switch ((s ?? "").Trim().ToLowerInvariant())
            {
                case "true": case "1": case "yes": case "on": return true;
                case "false": case "0": case "no": case "off": return false;
            }
            throw new CliException("'" + s + "' is not a yes / no value (use true or false)");
        }

        static int Int(string s)
        {
            s = (s ?? "").Trim(); int v;
            if (s.StartsWith("0x", StringComparison.OrdinalIgnoreCase) && int.TryParse(s.Substring(2), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out v)) return v;
            if (int.TryParse(s, NumberStyles.Integer, CultureInfo.InvariantCulture, out v)) return v;
            throw new CliException("'" + s + "' is not a whole number");
        }

        static double Dbl(string s)
        {
            double v;
            if (double.TryParse((s ?? "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out v)) return v;
            throw new CliException("'" + s + "' is not a number");
        }

        /// <summary>The value to assign: the type follows the property's current value (bool, whole number or colour, number, text); unknown: guessed from the text.</summary>
        public static object Parse(string text, object current)
        {
            if (current is bool) return Bool(text);
            if (current is string) return text;
            if (current is double || current is float || current is decimal) return Dbl(text);
            if (current is int || current is short || current is byte || current is uint || current is ushort || current is long)
                return IsColor(text) ? Color(text) : Int(text);
            if (IsColor(text)) return Color(text);
            string t = (text ?? "").Trim().ToLowerInvariant();
            if (t == "true" || t == "false") return t == "true";
            int i; if (int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out i)) return i;
            double d; if (t.IndexOf('.') > 0 && double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out d)) return d;
            return text;
        }

        /// <summary>"A=1;B=#102030;Text=hello" -> pairs (separator ';', first '=' of each item).</summary>
        public static System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, string>> Pairs(string spec, string option)
        {
            var r = new System.Collections.Generic.List<System.Collections.Generic.KeyValuePair<string, string>>();
            foreach (string item in (spec ?? "").Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries))
            {
                int e = item.IndexOf('=');
                if (e <= 0) throw new CliException("--" + option + " needs Property=value pairs separated by ';': " + item);
                r.Add(new System.Collections.Generic.KeyValuePair<string, string>(item.Substring(0, e).Trim(), item.Substring(e + 1)));
            }
            return r;
        }
    }
}