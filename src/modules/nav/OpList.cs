using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CliAnything.WinCC.Utils;
using GRAFEXELib;

namespace CliAnything.WinCC.Modules.Nav
{
    /// <summary>
    /// Writes to a picture as a list of ops that one macro run executes inside the Graphics Designer (see VbaHost, helper.vba). Every op mirrors what the
    /// COM helpers (Designer.Set, Kit.Dialog, Kit.Connect ...) do, in the same order; objects are named, so nothing is read back between ops.
    /// </summary>
    public sealed class OpList
    {
        public readonly List<string> Lines = new List<string>();
        public int Count { get { return Lines.Count; } }
        static string V(object v) { return VbaHost.Tag(v); }
        void Op(params string[] f) { Lines.Add(string.Join("\t", f)); }

        public void DocProp(string prop, object v) { Op("docprop", prop, V(v)); }
        public void TryDocProp(string prop, object v) { Op("trydocprop", prop, V(v)); }
        public void Add(string progId, string name, int x, int y, int w, int h) { Op("add", progId, name, V(x), V(y), V(Math.Max(1, w)), V(Math.Max(1, h))); }
        public void Set(string name, string prop, object v) { Op("set", name, prop, V(v)); }
        public void TrySet(string name, string prop, object v) { Op("tryset", name, prop, V(v)); }
        public void Common(string name) { TrySet(name, "GlobalShadow", false); TrySet(name, "GlobalColorScheme", false); }
        public void Delete(string name) { Op("del", name); }
        public void RemoveDynamic(string name, string prop) { Op("rmdyn", name, prop); }
        public void Deselect() { Op("deselect"); }

        /// <summary>Kit.Dialog: expression, "other" value, every row, trigger on change, compile check.</summary>
        public void Dialog(string name, string prop, string tag, Table t)
        {
            var f = new List<string> { "dialog", name, prop, VbaHost.Esc(Kit.Expr(tag)), V(t.Else) };
            var rows = t.Rows();
            f.Add(V(rows.Count));
            foreach (var r in rows) { f.Add(V(Convert.ToDouble(r.Key, CultureInfo.InvariantCulture))); f.Add(V(r.Value)); }
            Lines.Add(string.Join("\t", f));
            dialogs++; distinct.Add(prop + "\u0001" + string.Join("\t", f.Skip(3)));
        }
        int dialogs; readonly HashSet<string> distinct = new HashSet<string>(StringComparer.Ordinal);
        public int Dialogs { get { return dialogs; } }
        /// <summary>Dialogs with the same property, expression and rows: the ones a copy could replace.</summary>
        public int DistinctDialogs { get { return distinct.Count; } }

        public void ClearEvents(string name, IEnumerable<string> events) { foreach (string ev in events) Op("clearev", name, ev); }

        /// <summary>Kit.Connect: a constant into a tag (Link.ToTag) or into the PictureName of a picture window.</summary>
        public void Connect(string name, Link l, string defaultTag)
        {
            if (l.ToTag) Op("connect", name, l.Event, VbaHost.Esc(l.Constant), "tag", l.Tag ?? defaultTag, "");
            else Op("connect", name, l.Event, VbaHost.Esc(l.Constant), "prop", l.Window, "PictureName");
        }

        /// <summary>The three click events are emptied, then every link is added.</summary>
        public void Wire(string name, IEnumerable<Link> links, string defaultTag)
        {
            ClearEvents(name, Kit.ClickEvents);
            foreach (var l in links) Connect(name, l, defaultTag);
        }

        /// <summary>The picture-close event: emptied, then one direct connection (Kit.Clear + Kit.Connect).</summary>
        public void CloseConnect(Link l, string defaultTag)
        {
            if (l.ToTag) Op("closeconnect", VbaHost.Esc(l.Constant), "tag", l.Tag ?? defaultTag, "");
            else Op("closeconnect", VbaHost.Esc(l.Constant), "prop", l.Window, "PictureName");
        }
        public void OpenConnect(string constant, string tag) { Op("openconnect", VbaHost.Esc(constant), tag); }
        public void CopyProps(string src, string dst, IEnumerable<string> props) { Op("copyprops", src, dst, string.Join(",", props)); }
        public void CopyLang(string src, string dst) { Op("copylang", src, dst); }
        /// <summary>The text of one language (LDTexts, by language id).</summary>
        public void SetLd(string name, int lang, string text) { Op("setld", name, V(lang), VbaHost.Esc(text ?? "")); }
        public void SetLang(string name, string text) { Op("setlang", name, VbaHost.Esc(text ?? "")); }
        public void Vbs(string name, string ev, string body) { Op("vbs", name, ev, VbaHost.Esc(body)); }
        public void Cyclic(string name, string prop, string body, HMICycleType cycle) { Op("cyclic", name, prop, V((int)cycle), VbaHost.Esc(body)); }
        public void Stack(string anchor, IEnumerable<string> names) { Lines.Add("stack\t" + anchor + "\t" + string.Join("\t", names)); }
        public void OnTop(string prefix) { Op("ontop", prefix); }
        public void GroupAdd(string group, string member) { Op("grpadd", group, member); }
        /// <summary>Like GroupAdd, but a failure only becomes a note (VbaHost.Notes): the member stays outside the group.</summary>
        public void TryGroupAdd(string group, string member) { Op("trygrpadd", group, member); }
        /// <summary>A variable-direct dynamic on the property (on change); an existing one on the same tag stays.</summary>
        public void VarDirect(string name, string prop, string tag) { Op("vardirect", name, prop, tag); }
        public void ToBack(string name) { Op("toback", name); }

        /// <summary>Runs the ops on the open document. False: the helper is not available (nothing was done); with VbaHost.Enabled still true an op failed: see VbaHost.LastError.</summary>
        public bool Run(Application app, Document doc)
        {
            using (Prof.Scope("ops: " + Lines.Count + " ops in the Designer")) return VbaHost.Apply(app, doc.Name, Lines);
        }
    }
}