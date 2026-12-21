using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Threading;
using CliAnything.WinCC.Modules.Nav;

namespace CliAnything.WinCC.Modules.Buttons
{
    /// <summary>Expected value of one generated object property: a table over a tag (or a combination of animation positions).</summary>
    public sealed class LiveDyn { public string Picture, Item, Property, Source; public Table Table; public Func<Func<string, double>, double> Value; public List<string> Tags = new List<string>(); }

    /// <summary>
    /// Read-only check against the running WinCC Runtime: reads the tags and the current properties of every generated object on the
    /// shown pictures and compares them with the model at those tag values. Catches what Designer read-back cannot: how the Runtime
    /// actually evaluates the dynamic dialogs. The main picture must be shown; other pictures (popups) are checked when they are open.
    /// No clicks, no picture change.
    /// </summary>
    public static class Live
    {
        static object Get(object o, string name, params object[] a) { return o.GetType().InvokeMember(name, BindingFlags.GetProperty, null, o, a); }
        static object Call(object o, string name, params object[] a) { return o.GetType().InvokeMember(name, BindingFlags.InvokeMethod, null, o, a); }

        public static List<LiveDyn> Model(ButtonConfig c)
        {
            var l = new List<LiveDyn>();
            string P = ButtonBuilder.Prefix;
            Action<string, string, string, string, Table> tag = (pic, item, prop, t, table) => { var d = new LiveDyn { Picture = pic, Item = item, Property = prop, Table = table, Source = t, Value = read => read(t) }; d.Tags.Add(t); l.Add(d); };
            foreach (var g in c.Groups)
            {
                string pic = c.PictureOf(g);
                for (int i = 1; i <= g.N; i++)
                {
                    var b = g.Buttons[i - 1]; string k = P + b.Key;
                    if (g.Native) { tag(pic, k + "_Bg", "BackColor", g.Tag, Rules.NativeBack(g, i)); tag(pic, k + "_Txt", "ForeColor", g.Tag, Rules.NativeText(g, i)); }
                    else { tag(pic, k, "Index", g.Tag, Rules.Index(g, i)); tag(pic, k + "_Txt", "ForeColor", g.Tag, Rules.Colour(g, i, Rules.TextOf(c, b))); tag(pic, k + "_Sub", "ForeColor", g.Tag, Rules.Colour(g, i, c.Sub)); }
                    if (Rules.HasOperation(g)) tag(pic, k + "_Hit", "Operation", g.Tag, Rules.Operation(g, i));
                    if (g.Kind == "toggle") { tag(pic, k + "_Hit", "Visible", g.Tag, Rules.ToggleVisible(0)); tag(pic, k + "_Hit2", "Visible", g.Tag, Rules.ToggleVisible(1)); }
                }
            }
            foreach (var m in c.Model)
            {
                if (m.Anim != null)
                {
                    var a = m.Anim;
                    tag(c.Picture, P + "A_" + a.Id, "Index", c.AnimTag(a.Id), Rules.Frames(a));
                    if (a.VisAnim != null) tag(c.Picture, P + "A_" + a.Id, "Visible", c.AnimTag(a.VisAnim), Rules.Visible(a));
                }
                if (m.Display != null) tag(c.Picture, P + "P_" + m.Display.Id, "Index", m.Display.Tag, Rules.Display(c, m.Display));
            }
            foreach (var s in c.Statuses)
                foreach (var p in s.Props)
                {
                    var t = Rules.Status(c, s, p); string item = P + "Sts_" + s.Id, pic = c.PictureOf(s);
                    if (s.Anims != null || s.Sim)
                    {
                        var st = s; string src; List<int> codes; int initial; c.StatusSource(s, out src, out codes, out initial);
                        var d = new LiveDyn { Picture = pic, Item = item, Property = p.Property, Table = t, Source = s.Anims != null && !s.Sim ? string.Join("*10+", s.Anims) : src, Value = read => c.StatusValue(st, read) };
                        d.Tags.AddRange(c.StatusTags(s));
                        l.Add(d);
                    }
                    else { string src; List<int> codes; int initial; c.StatusSource(s, out src, out codes, out initial); tag(pic, item, p.Property, src, t); }
                }
            return l;
        }

        public static List<string> Check(ButtonConfig c, Dictionary<string, object> data)
        {
            var bad = new List<string>();
            object rt = Activator.CreateInstance(Type.GetTypeFromProgID("CCHMIRuntime.HMIRuntime", true));
            var screens = new Dictionary<string, object>(StringComparer.OrdinalIgnoreCase);
            foreach (object s in (IEnumerable)Get(rt, "Screens")) screens[Convert.ToString(Get(s, "ObjectName"))] = s;
            Func<string, string> key = p => Path.GetFileNameWithoutExtension(p);
            if (!screens.ContainsKey(key(c.Picture))) { bad.Add(c.Picture + " is not shown in the Runtime (open the page, then run 'button live' again)"); return bad; }
            var model = Model(c).Where(d => screens.ContainsKey(key(d.Picture))).ToList();
            data["checked_pictures"] = c.Pictures.Where(p => screens.ContainsKey(key(p))).Cast<object>().ToList();
            data["not_open"] = c.Pictures.Where(p => !screens.ContainsKey(key(p))).Cast<object>().ToList();
            var names = model.SelectMany(d => d.Tags).Distinct().ToList();
            object tags = Get(rt, "Tags");
            Func<Dictionary<string, double>> snapshot = () =>
            {
                var v = new Dictionary<string, double>();
                foreach (string n in names) { object t = Get(tags, "Item", n); Call(t, "Read"); v[n] = Convert.ToDouble(Get(t, "Value"), CultureInfo.InvariantCulture); }
                return v;
            };
            Dictionary<string, double> before = null; var actual = new Dictionary<string, object>(); var present = new HashSet<string>();
            for (int attempt = 0; attempt < 6; attempt++)
            {
                before = snapshot();
                actual.Clear(); present.Clear();
                var items = new Dictionary<string, object>();
                foreach (string pic in model.Select(d => d.Picture).Distinct(StringComparer.OrdinalIgnoreCase))
                    foreach (object it in (IEnumerable)Get(screens[key(pic)], "ScreenItems")) { string n = Convert.ToString(Get(it, "ObjectName")); if (n.StartsWith(ButtonBuilder.Prefix, StringComparison.Ordinal)) items[key(pic) + "|" + n] = it; }
                foreach (var d in model)
                {
                    object it; string id = key(d.Picture) + "|" + d.Item;
                    if (!items.TryGetValue(id, out it)) continue;
                    present.Add(id);
                    actual[id + "." + d.Property] = Get(it, d.Property);
                }
                var after = snapshot();
                if (names.All(n => before[n] == after[n])) break;   // a program moved something meanwhile: read again
                Thread.Sleep(300);
            }
            int compared = 0;
            foreach (var d in model)
            {
                string id = key(d.Picture) + "|" + d.Item;
                if (!present.Contains(id)) { if (!d.Item.EndsWith("_Sub", StringComparison.Ordinal)) bad.Add(key(d.Picture) + ": " + d.Item + " is not in the Runtime picture (old version loaded? open another page and come back)"); continue; }
                compared++;
                object expect = d.Table.At(d.Value(n => before[n]));
                string got = Table.Fmt(actual[id + "." + d.Property]), exp = Table.Fmt(expect);
                if (got != exp) bad.Add(key(d.Picture) + ": " + d.Item + "." + d.Property + " shows '" + got + "', expected '" + exp + "' (" + d.Source + " = " + Table.Fmt(d.Value(n => before[n])) + ")");
            }
            data["tags"] = names.ToDictionary(n => n, n => (object)before[n]);
            data["compared"] = compared;
            return bad;
        }
    }
}