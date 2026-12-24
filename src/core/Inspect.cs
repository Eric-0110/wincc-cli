using System;
using System.Collections;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.RegularExpressions;
using GRAFEXELib;

namespace CliAnything.WinCC.Core
{
    /// <summary>Read-only inspection of a Graphics Designer document.</summary>
    public static class Inspect
    {
        public static object Prop(object owner, string name)
        {
            HMIProperties all = owner is Document ? ((Document)owner).Properties : ((HMIObject)owner).Properties;
            try
            {
                HMIProperty p = all[name];
                if (p != null && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p.value;
            }
            catch (COMException) { }
            catch (ArgumentException) { }
            return null;
        }

        static object Late(object com, string member)
        {
            try { return com.GetType().InvokeMember(member, BindingFlags.GetProperty, null, com, null); }
            catch (TargetInvocationException) { return null; }
            catch (MissingMethodException) { return null; }
            catch (COMException) { return null; }
        }

        /// <summary>Member name -> directly containing group.</summary>
        public static Dictionary<string, string> Parents(Document d)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (HMIObject o in d.HMIObjects)
            {
                if (o.Type != "HMIGroup") continue;
                var members = Late(o, "GroupedHMIObjects") as IEnumerable;
                if (members != null) foreach (HMIObject m in members) map[Convert.ToString(m.ObjectName.value)] = Convert.ToString(o.ObjectName.value);
            }
            return map;
        }

        public static Dictionary<string, object> Info(Document d)
        {
            var types = new SortedDictionary<string, object>(StringComparer.Ordinal);
            int n = 0;
            foreach (HMIObject o in d.HMIObjects) { n++; types[o.Type] = (types.ContainsKey(o.Type) ? (int)types[o.Type] : 0) + 1; }
            return new Dictionary<string, object> {
                { "picture", d.Name }, { "width", Prop(d, "Width") }, { "height", Prop(d, "Height") }, { "back_color", Prop(d, "BackColor") },
                { "objects", n }, { "types", new Dictionary<string, object>(types) }, { "modified", d.Modified } };
        }

        /// <summary>Objects whose name or text matches; extra properties and event/dynamic counts on request.</summary>
        public static List<Dictionary<string, object>> Objects(Document d, string match, string type, string[] props, bool scripts, int limit)
        {
            var rx = string.IsNullOrEmpty(match) ? null : new Regex(match);
            var parents = Parents(d);
            var list = new List<Dictionary<string, object>>();
            foreach (HMIObject o in d.HMIObjects)
            {
                string name = Convert.ToString(o.ObjectName.value);
                if (!string.IsNullOrEmpty(type) && !string.Equals(o.Type, type, StringComparison.OrdinalIgnoreCase)) continue;
                // ActiveX controls (trend, alarm ...) have hundreds of properties and no "Text": looking up a missing name makes the Designer
                // enumerate them all, which is what crashed it on some controls
                bool control = string.Equals(o.Type, "HMIActiveXControl", StringComparison.Ordinal);
                string text = control ? null : Convert.ToString(Prop(o, "Text"));
                if (rx != null && !rx.IsMatch(name) && !rx.IsMatch(text ?? "")) continue;
                var row = new Dictionary<string, object> {
                    { "name", name }, { "type", o.Type }, { "left", Prop(o, "Left") }, { "top", Prop(o, "Top") },
                    { "width", Prop(o, "Width") }, { "height", Prop(o, "Height") }, { "visible", Prop(o, "Visible") } };
                if (!string.IsNullOrEmpty(text)) row["text"] = text;
                string g;
                if (parents.TryGetValue(name, out g)) row["group"] = g;
                // a requested property that only differs in case from a fixed column (Text / text, Visible / visible) fills that column: no duplicate keys
                foreach (string p in props ?? new string[0]) row[row.Keys.FirstOrDefault(k => string.Equals(k, p, StringComparison.OrdinalIgnoreCase)) ?? p] = Prop(o, p);
                if (scripts) { row["actions"] = Actions(o); row["dynamics"] = Dynamics(o); }
                list.Add(row);
                if (limit > 0 && list.Count >= limit) break;
            }
            return list;
        }

        static string Actions(HMIObject o)
        {
            var names = new List<string>();
            foreach (HMIEvent e in o.Events) { int n = 0; try { n = e.Actions.Count; } catch (COMException) { } if (n > 0) names.Add(e.EventName + (n > 1 ? "x" + n : "")); }
            return string.Join(",", names);
        }

        static string Dynamics(HMIObject o)
        {
            var names = new List<string>();
            foreach (HMIProperty p in o.Properties)
            {
                object dyn = null;
                try { dyn = p.Dynamic; } catch (COMException) { }
                if (dyn == null) continue;
                var trig = dyn as HMIVariableTrigger;
                names.Add(p.Name + (trig != null ? "=tag:" + trig.VarName : dyn is IHMIScriptInfo ? "=vbs" : ""));
            }
            return string.Join(",", names);
        }

        /// <summary>Per-language object texts (LDTexts); cjkOnly keeps texts with CJK characters.</summary>
        public static List<Dictionary<string, object>> Texts(Document d, int lang, bool cjkOnly)
        {
            var list = new List<Dictionary<string, object>>();
            var cjk = new Regex("[\u3400-\u9FFF]");
            foreach (HMIObject o in d.HMIObjects)
            {
                if (o.Type == "HMIGroup") continue;
                var texts = Late(o, "LDTexts") as IEnumerable;
                if (texts == null) continue;
                foreach (HMILanguageText t in texts)
                {
                    if (lang > 0 && t.LanguageID != lang) continue;
                    string s = t.DisplayName ?? "";
                    if (s.Length == 0 || (cjkOnly && !cjk.IsMatch(s))) continue;
                    list.Add(new Dictionary<string, object> { { "name", Convert.ToString(o.ObjectName.value) }, { "type", o.Type }, { "lang", t.LanguageID }, { "text", s }, { "visible", Prop(o, "Visible") } });
                }
            }
            return list;
        }
    }
}
