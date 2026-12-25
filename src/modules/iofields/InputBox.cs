using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using CliAnything.WinCC.Core;
using CliAnything.WinCC.Modules.Nav;
using GRAFEXELib;

namespace CliAnything.WinCC.Modules.IoFields
{
    /// <summary>
    /// "inputFit": "box" — an input field fills the white input box behind its number up to the unit text (number position
    /// unchanged, vertically centred, corners clear of the rounded border) and has EditAtOnce on.
    /// Runtime (measured 12-18): a transparent-fill I/O field only takes clicks where it draws (the digits) and paints its
    /// edit mode in BackColor. So the field is filled solid in the box colour (whole field clickable, edit box in the box
    /// colour), and transparent strips IO_..._HitL/_HitR/_HitT/_HitB on the rest of the box (incl. a unit inside it) activate it.
    /// </summary>
    public static class InputBox
    {
        const string Marker = "' iofields: focus ";
        static readonly string[] Sides = { "L", "R", "T", "B" };
        const int Overlap = 2;

        sealed class Box { public Item Rect, Unit; public int UnitLeft, L, T, W, H, Border, Radius; public int? Fill; }
        /// <summary>A visible rectangle / static text: geometry up front, the other properties from the COM object or from the one-pass dump (Row).</summary>
        sealed class Item
        {
            public string Name, Type; public int L, T, W, H;
            public HMIObject O; public Dictionary<string, object> Row;
            public int Opt(string p, int dflt)
            {
                if (O != null) return InputBox.Opt(O, p, dflt);
                object v; return Row != null && Row.TryGetValue(p, out v) && v != null ? Convert.ToInt32(v, System.Globalization.CultureInfo.InvariantCulture) : dflt;
            }
            public bool Flag(string p)
            {
                if (O != null) return InputBox.Flag(O, p);
                object v; return Row != null && Row.TryGetValue(p, out v) && v != null && Convert.ToBoolean(v, System.Globalization.CultureInfo.InvariantCulture);
            }
        }
        /// <summary>Position of the number text.</summary>
        sealed class Geo { public int L, T, W, H; }
        static Geo GeoOf(HMIObject t) { return new Geo { L = I(t, "Left"), T = I(t, "Top"), W = I(t, "Width"), H = I(t, "Height") }; }
        /// <summary>Field rectangle and the click strips (left, right, top, bottom: x, y, w, h) around it inside the box.</summary>
        sealed class Layout { public int Left, Top, Width, Height; public int[][] Strips; }

        static int I(HMIObject o, string p) { return Pictures.Int(o, p); }
        static int Opt(HMIObject o, string p, int dflt)
        {
            try { return Pictures.Int(o, p); }
            catch (MissingMemberException) { return dflt; }
            catch (COMException) { return dflt; }
            catch (InvalidCastException) { return dflt; }
        }
        static bool Flag(HMIObject o, string p)
        {
            try { return Convert.ToBoolean(Pictures.Get(o, p)); }
            catch (MissingMemberException) { return false; }
            catch (COMException) { return false; }
        }
        static bool Visible(HMIObject o) { return Flag(o, "Visible"); }

        /// <summary>Geometry of all visible rectangles and static texts, read once per picture (COM reads are slow).</summary>
        static List<Item> Load(Document d)
        {
            var list = new List<Item>();
            foreach (HMIObject o in d.HMIObjects)
            {
                if (o.Type != "HMIRoundRectangle" && o.Type != "HMIRectangle" && o.Type != "HMIStaticText") continue;
                if (!Visible(o)) continue;
                list.Add(new Item { Name = Convert.ToString(o.ObjectName.value), O = o, Type = o.Type, L = I(o, "Left"), T = I(o, "Top"), W = I(o, "Width"), H = I(o, "Height") });
            }
            return list;
        }

        /// <summary>
        /// Smallest visible rectangle around the number (at most 3x its height) and the static text to its right inside it.
        /// The box is often two objects with the same geometry (fill + border): fill colour, border width and corner radius come from all of them.
        /// </summary>
        static Box Find(List<Item> items, Geo text)
        {
            int cx = text.L + text.W / 2, cy = text.T + text.H / 2, th = text.H;
            Item r = items.Where(x => x.Type != "HMIStaticText" && cx >= x.L && cx <= x.L + x.W && cy >= x.T && cy <= x.T + x.H && x.H <= 3 * th)
                          .OrderBy(x => x.W * x.H).FirstOrDefault();
            if (r == null) return null;
            Item u = items.Where(x => x.Type == "HMIStaticText" && x.L > cx && x.L < r.L + r.W && x.T + x.H / 2 >= r.T && x.T + x.H / 2 <= r.T + r.H)
                          .OrderBy(x => x.L).FirstOrDefault();
            var b = new Box { Rect = r, Unit = u, UnitLeft = u == null ? 0 : u.L, L = r.L, T = r.T, W = r.W, H = r.H };
            foreach (Item x in items.Where(x => x.Type != "HMIStaticText" && x.L == r.L && x.T == r.T && x.W == r.W && x.H == r.H))
            {
                if (b.Fill == null && x.Opt("FillStyle", 65536) == 0 && x.Opt("Transparency", 0) == 0) b.Fill = x.Opt("BackColor", 16777215);
                b.Border = Math.Max(b.Border, x.Opt("BorderWidth", 0));
                if (x.Type != "HMIRoundRectangle") continue;
                // pixel mode: RoundCornerWidth 16 renders a ~16 px radius (measured in Runtime); relative mode: assume a pill
                int rad = x.Flag("CornerRadiusMode") ? Math.Max(x.Opt("RoundCornerWidth", 0), x.Opt("RoundCornerHeight", 0)) : Math.Min(r.W, r.H) / 2;
                b.Radius = Math.Max(b.Radius, rad);
            }
            b.Radius = Math.Min(b.Radius, Math.Min(r.W, r.H) / 2);
            return b;
        }

        /// <summary>Inset from the top/bottom edge so a field corner dx in from the left/right edge stays inside the rounded border.</summary>
        static int Need(Box b, int dx)
        {
            int r = b.Radius;
            if (dx >= r) return 0;
            double ri = r - b.Border, a = r - dx;          // corner circle centre: r in from both edges; inner radius inside the border
            if (a >= ri) return b.H;                       // column outside the rounded border altogether
            return (int)Math.Ceiling(r - Math.Sqrt(ri * ri - a * a) + 0.5);
        }

        /// <summary>
        /// Field: left = number left (unchanged); right = 2 px before a unit inside the box, else the number's inset mirrored;
        /// top/bottom inset symmetric (vertically centred), enough to keep the corners off the rounded border; never lower than the number.
        /// </summary>
        static Layout Fit(Box b, Geo text)
        {
            int th = text.H, left = text.L, R = b.L + b.W, B = b.T + b.H, dxl = left - b.L;
            int right = b.Unit != null ? b.UnitLeft - 2 : R - Math.Max(b.Border + 1, Math.Min(dxl, b.Radius));
            int dy = Math.Max(Math.Max(1, b.Border), Math.Max(Need(b, dxl), Need(b, R - right)));
            dy = Math.Max(0, Math.Min(dy, (b.H - th) / 2));
            int top = b.T + dy, height = b.H - 2 * dy;
            return new Layout
            {
                Left = left, Top = top, Width = right - left, Height = height,
                // the Runtime does not take clicks on the outer pixel of a transparent rectangle (measured 12-21: of the 3 px top strip only
                // the middle row worked), so every strip reaches Overlap px into the field; strips and field activate the same field
                Strips = new[]
                {
                    new[] { b.L, b.T, left - b.L + Overlap, b.H },
                    new[] { right - Overlap, b.T, R - right + Overlap, b.H },
                    new[] { left, b.T, right - left, top - b.T + Overlap },
                    new[] { left, top + height - Overlap, right - left, B - top - height + Overlap }
                }
            };
        }

        static bool Used(int[] s) { return s[2] >= 2 + Overlap && s[3] >= 2 || s[3] >= 2 + Overlap && s[2] >= 2; }

        /// <summary>
        /// Transparent click strip that activates the field. Design objects created by figma2pdl have no action collection
        /// (Events[..].Actions is null), so the click handler lives on a generated rectangle instead.
        /// </summary>
        static void Hit(Document d, string name, int[] s, int layer, string field)
        {
            HMIObject old = Pictures.Find(d, name);
            if (old != null) old.Delete();
            if (!Used(s)) return;
            HMIObject r = d.HMIObjects.AddHMIObject(name, "HMIRectangle");
            Pictures.Set(r, "Left", s[0]); Pictures.Set(r, "Top", s[1]); Pictures.Set(r, "Width", s[2]); Pictures.Set(r, "Height", s[3]);
            Pictures.TrySet(r, "Layer", layer);
            Pictures.TrySet(r, "BorderWidth", 0);
            Pictures.TrySet(r, "BackColor", 16777215);
            Pictures.TrySet(r, "GlobalColorScheme", false);
            Pictures.TrySet(r, "GlobalShadow", false);
            Pictures.Set(r, "Transparency", 100);
            foreach (HMIEvent e in r.Events)
            {
                if (e.EventName != "OnClick") continue;
                var sc = (IHMIScriptInfo)e.Actions.AddAction(HMIActionCreationType.hmiActionCreationTypeVBScript);
                sc.SourceCode = Marker + field + "\r\nScreenItems(\"" + field + "\").Activate\r\n";
                if (!sc.Compiled) throw new InvalidOperationException("focus script on " + name + " does not compile");
            }
        }

        // ---------- the same on the one-pass dump (ops inside the Designer, no COM object per rectangle)

        /// <summary>Visible rectangles and static texts of the dump; hidden = texts that this apply hides first (the dump still shows them).</summary>
        static List<Item> LoadRows(List<Inspect.ObjRow> rows, HashSet<string> hidden)
        {
            var l = new List<Item>();
            foreach (var r in rows)
            {
                if (r.Type != "HMIRoundRectangle" && r.Type != "HMIRectangle" && r.Type != "HMIStaticText") continue;
                if (!r.Visible || (hidden != null && hidden.Contains(r.Name))) continue;
                l.Add(new Item { Name = r.Name, Type = r.Type, L = r.X, T = r.Y, W = r.W, H = r.H, Row = r.Row });
            }
            return l;
        }

        /// <summary>The properties InputBox reads from every rectangle (ask for them in the dump).</summary>
        public static readonly string[] RowProps = { "Layer", "FillStyle", "Transparency", "BackColor", "BorderWidth", "CornerRadiusMode", "RoundCornerWidth", "RoundCornerHeight" };

        static void HitOps(OpList ops, HashSet<string> exists, string name, int[] s, int layer, string field)
        {
            if (exists.Contains(name)) ops.Delete(name);
            if (!Used(s)) return;
            ops.Add("HMIRectangle", name, s[0], s[1], s[2], s[3]);
            ops.TrySet(name, "Layer", layer);
            ops.TrySet(name, "BorderWidth", 0);
            ops.TrySet(name, "BackColor", 16777215);
            ops.TrySet(name, "GlobalColorScheme", false);
            ops.TrySet(name, "GlobalShadow", false);
            ops.Set(name, "Transparency", 100);
            ops.Vbs(name, "OnClick", Marker + field + "\r\nScreenItems(\"" + field + "\").Activate\r\n");
        }

        /// <summary>Apply as ops: rows = the picture before any change, hidden = the field texts Pictures.Apply hides, exists = object names of the picture.</summary>
        public static void ApplyOps(OpList ops, List<Inspect.ObjRow> rows, HashSet<string> hidden, HashSet<string> exists, IEnumerable<FieldSpec> fields)
        {
            List<Item> items = LoadRows(rows, hidden);
            var byName = new Dictionary<string, Inspect.ObjRow>(StringComparer.Ordinal);
            foreach (var r in rows) if (!byName.ContainsKey(r.Name)) byName[r.Name] = r;
            foreach (var f in fields.Where(x => x.Input))
            {
                Inspect.ObjRow t = byName[f.Text];
                var tg = new Geo { L = t.X, T = t.Y, W = t.W, H = t.H };
                Box b = Find(items, tg);
                if (b == null) { Console.WriteLine("  note: no input box around " + f.Text + ", field size unchanged"); continue; }
                Layout g = Fit(b, tg);
                string io = f.FieldName;
                ops.Set(io, "Left", g.Left); ops.Set(io, "Top", g.Top); ops.Set(io, "Width", g.Width); ops.Set(io, "Height", g.Height);
                ops.Set(io, "AlignmentTop", 1);
                ops.Set(io, "EditAtOnce", true);
                if (b.Fill != null) { ops.Set(io, "BackColor", b.Fill.Value); ops.Set(io, "FillStyle", 0); }
                else Console.WriteLine("  note: box around " + f.Text + " has no solid fill: " + f.FieldName + " stays transparent (only its digits take clicks)");
                int layer = Math.Max(b.Rect.Opt("Layer", 0), b.Unit != null ? b.Unit.Opt("Layer", 0) : 0);
                for (int i = 0; i < Sides.Length; i++) HitOps(ops, exists, f.FieldName + "_Hit" + Sides[i], g.Strips[i], layer, f.FieldName);
            }
        }

        /// <summary>The same checks as Verify, on the dump (rows after the apply) and a snapshot (the I/O fields and strips).</summary>
        public static List<string> VerifyRows(string docName, List<Inspect.ObjRow> rows, Snap s, IEnumerable<FieldSpec> fields)
        {
            var bad = new List<string>();
            List<Item> items = LoadRows(rows, null);
            var byName = new Dictionary<string, Inspect.ObjRow>(StringComparer.Ordinal);
            foreach (var r in rows) if (!byName.ContainsKey(r.Name)) byName[r.Name] = r;
            Func<object, int> N = v => Convert.ToInt32(v, System.Globalization.CultureInfo.InvariantCulture);
            foreach (var f in fields.Where(x => x.Input))
            {
                ObjSnap io; Inspect.ObjRow text;
                if (!s.Objs.TryGetValue(f.FieldName, out io) || !io.Found || !byName.TryGetValue(f.Text, out text)) continue;   // reported by the I/O field checks
                var tg = new Geo { L = text.X, T = text.Y, W = text.W, H = text.H };
                Box b = Find(items, tg);
                if (b == null) continue;
                Layout g = Fit(b, tg);
                int l = N(io.P("Left")), t = N(io.P("Top")), w = N(io.P("Width")), h = N(io.P("Height"));
                if (l != g.Left || t != g.Top || w != g.Width || h != g.Height)
                    bad.Add(docName + ": " + f.FieldName + " does not fill its box (" + l + "," + t + " " + w + "x" + h + ", expected " + g.Left + "," + g.Top + " " + g.Width + "x" + g.Height + ")");
                if (!(io.P("EditAtOnce") is bool && (bool)io.P("EditAtOnce"))) bad.Add(docName + ": " + f.FieldName + " EditAtOnce off");
                if (b.Fill != null && (N(io.P("FillStyle")) != 0 || N(io.P("BackColor")) != b.Fill.Value))
                    bad.Add(docName + ": " + f.FieldName + " not filled solid in the box colour " + b.Fill.Value + " (FillStyle " + N(io.P("FillStyle")) + ", BackColor " + N(io.P("BackColor")) + ")");
                for (int i = 0; i < Sides.Length; i++)
                {
                    string hn = f.FieldName + "_Hit" + Sides[i];
                    ObjSnap o; bool found = s.Objs.TryGetValue(hn, out o) && o.Found;
                    if (!Used(g.Strips[i])) { if (found) bad.Add(docName + ": " + hn + " left over"); continue; }
                    if (!found) { bad.Add(docName + ": " + hn + " missing"); continue; }
                    int[] st = g.Strips[i];
                    if (N(o.P("Left")) != st[0] || N(o.P("Top")) != st[1] || N(o.P("Width")) != st[2] || N(o.P("Height")) != st[3]) bad.Add(docName + ": " + hn + " not at " + string.Join(",", st));
                    bool ok = false; EvSnap e;
                    if (o.Ev.TryGetValue("OnClick", out e))
                        foreach (var a in e.Acts) if (a.IsScript && a.Compiled && (a.Source ?? "").Contains(Marker + f.FieldName + "\r")) ok = true;
                    if (!ok) bad.Add(docName + ": click on " + hn + " does not activate " + f.FieldName);
                }
            }
            return bad;
        }

        public static void Apply(Document d, IEnumerable<FieldSpec> fields)
        {
            List<Item> items = Load(d);
            foreach (var f in fields.Where(x => x.Input))
            {
                HMIObject io = Pictures.Find(d, f.FieldName), text = Pictures.Find(d, f.Text);
                Geo tg = GeoOf(text);
                Box b = Find(items, tg);
                if (b == null) { Console.WriteLine("  note: no input box around " + f.Text + ", field size unchanged"); continue; }
                Layout g = Fit(b, tg);
                Pictures.Set(io, "Left", g.Left); Pictures.Set(io, "Top", g.Top);
                Pictures.Set(io, "Width", g.Width); Pictures.Set(io, "Height", g.Height);
                Pictures.Set(io, "AlignmentTop", 1);
                Pictures.Set(io, "EditAtOnce", true);
                if (b.Fill != null) { Pictures.Set(io, "BackColor", b.Fill.Value); Pictures.Set(io, "FillStyle", 0); }
                else Console.WriteLine("  note: box around " + f.Text + " has no solid fill: " + f.FieldName + " stays transparent (only its digits take clicks)");
                int layer = Math.Max(b.Rect.Opt("Layer", 0), b.Unit != null ? b.Unit.Opt("Layer", 0) : 0);
                for (int i = 0; i < Sides.Length; i++) Hit(d, f.FieldName + "_Hit" + Sides[i], g.Strips[i], layer, f.FieldName);
            }
        }

        /// <summary>Read-only: each input field has the fitted geometry, the box colour as solid fill, EditAtOnce, and the box strips activate it.</summary>
        public static List<string> Verify(Document d, IEnumerable<FieldSpec> fields)
        {
            var bad = new List<string>();
            List<Item> items = Load(d);
            foreach (var f in fields.Where(x => x.Input))
            {
                HMIObject io = Pictures.Find(d, f.FieldName), text = Pictures.Find(d, f.Text);
                if (io == null || text == null) continue;   // reported by Pictures.Verify
                Geo tg = GeoOf(text);
                Box b = Find(items, tg);
                if (b == null) continue;
                Layout g = Fit(b, tg);
                int l = I(io, "Left"), t = I(io, "Top"), w = I(io, "Width"), h = I(io, "Height");
                if (l != g.Left || t != g.Top || w != g.Width || h != g.Height)
                    bad.Add(d.Name + ": " + f.FieldName + " does not fill its box (" + l + "," + t + " " + w + "x" + h + ", expected " + g.Left + "," + g.Top + " " + g.Width + "x" + g.Height + ")");
                if (!Flag(io, "EditAtOnce")) bad.Add(d.Name + ": " + f.FieldName + " EditAtOnce off");
                if (b.Fill != null && (I(io, "FillStyle") != 0 || I(io, "BackColor") != b.Fill.Value))
                    bad.Add(d.Name + ": " + f.FieldName + " not filled solid in the box colour " + b.Fill.Value + " (FillStyle " + I(io, "FillStyle") + ", BackColor " + I(io, "BackColor") + ")");
                for (int i = 0; i < Sides.Length; i++)
                {
                    string hn = f.FieldName + "_Hit" + Sides[i];
                    HMIObject o = Pictures.Find(d, hn);
                    if (!Used(g.Strips[i])) { if (o != null) bad.Add(d.Name + ": " + hn + " left over"); continue; }
                    if (o == null) { bad.Add(d.Name + ": " + hn + " missing"); continue; }
                    int[] s = g.Strips[i];
                    if (I(o, "Left") != s[0] || I(o, "Top") != s[1] || I(o, "Width") != s[2] || I(o, "Height") != s[3]) bad.Add(d.Name + ": " + hn + " not at " + string.Join(",", s));
                    bool ok = false;
                    foreach (HMIEvent e in o.Events)
                        if (e.EventName == "OnClick" && e.Actions != null)
                            foreach (HMIActionDynamic a in e.Actions) { var si = a as IHMIScriptInfo; if (si != null && si.Compiled && (si.SourceCode ?? "").Contains(Marker + f.FieldName + "\r")) ok = true; }
                    if (!ok) bad.Add(d.Name + ": click on " + hn + " does not activate " + f.FieldName);
                }
            }
            return bad;
        }
    }
}