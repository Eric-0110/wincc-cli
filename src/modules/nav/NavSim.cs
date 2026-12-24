using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;

namespace CliAnything.WinCC.Modules.Nav
{
    /// <summary>
    /// Offline check of the compiled framework: simulates the Runtime (picture windows, direct connections, OnOpen, dialog tables)
    /// and clicks every click area in every reachable state. Runs once per Runtime variant: writing the same PictureName again
    /// reloads the picture or not, and nested OnOpen fires outer-first or inner-first. In every state: the highlighted tab,
    /// level-2 and level-3 items and the "not configured" texts must match the pictures actually shown, and a click must
    /// select what was clicked.
    /// </summary>
    public static class NavSim
    {
        sealed class State
        {
            public string W2, W3, WC; public double Tag;
            public State Copy() { return new State { W2 = W2, W3 = W3, WC = WC, Tag = Tag }; }
            public string Key { get { return W2 + "|" + W3 + "|" + WC + "|" + Tag.ToString("R", CultureInfo.InvariantCulture); } }
        }

        sealed class Variant
        {
            public bool AlwaysReload, InnerFirst, ClickFirst;
            public override string ToString() { return (AlwaysReload ? "same name reloads" : "same name ignored") + ", " + (InnerFirst ? "inner OnOpen first" : "outer OnOpen first") + ", " + (ClickFirst ? "Mouse click before Release left" : "Release left before Mouse click"); }
        }

        public static List<string> Run(NavModel m, Dictionary<string, object> data)
        {
            var bad = new List<string>();
            int steps = 0, states = 0;
            var reachedPages = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            var usedHits = new HashSet<string>();
            var variants = new List<Variant>();
            foreach (bool a in new[] { false, true }) foreach (bool b in new[] { false, true }) foreach (bool c in new[] { false, true }) variants.Add(new Variant { AlwaysReload = a, InnerFirst = b, ClickFirst = c });
            foreach (var v in variants)
            {
                var start = new State { Tag = m.C.InitialCode };
                Load(m, v, start, 2, m.Main.WindowObj.Picture, true);
                Follow(m, v, start);
                Check(m, start, "start (" + v + ")", bad);
                var seen = new HashSet<string> { start.Key };
                var queue = new Queue<State>(); queue.Enqueue(start);
                while (queue.Count > 0 && bad.Count < 20)
                {
                    var s = queue.Dequeue(); states++;
                    foreach (var click in Clicks(m, s))
                    {
                        var n = s.Copy();
                        foreach (var l in click.Value.Links.OrderBy(l => (l.Event == "OnClick") != v.ClickFirst ? 1 : 0))   // both event orders are checked
                        {
                            if (l.ToTag) n.Tag = double.Parse(l.Constant, CultureInfo.InvariantCulture);
                            else Load(m, v, n, l.Window == NavModel.Frame2 ? 2 : l.Window == NavModel.Frame3 ? 3 : 4, l.Constant, false);
                        }
                        Follow(m, v, n);
                        steps++; usedHits.Add(click.Key.Name + ":" + click.Value.Name);
                        string where = Describe(s) + " --" + click.Value.Name + " in " + click.Key.Name + "--> " + Describe(n) + " (" + v + ")";
                        Check(m, n, where, bad);
                        Effect(m, click.Key, click.Value, n, where, bad);
                        if (n.WC != null) reachedPages.Add(n.WC);
                        if (seen.Add(n.Key)) queue.Enqueue(n);
                    }
                }
            }
            foreach (var p in m.C.Pages) if (!reachedPages.Contains(p.Picture)) bad.Add("page " + p.Picture + " is never shown");
            int hitCount = m.All.Sum(p => p.Objects.Count(o => o.Kind == "hit"));
            data["variants"] = variants.Count; data["states"] = states; data["steps"] = steps; data["click_areas"] = hitCount; data["pages_reached"] = reachedPages.Count(n => m.C.Pages.Any(p => string.Equals(p.Picture, n, StringComparison.OrdinalIgnoreCase)));
            if (usedHits.Select(h => h.Split(':')[1]).Distinct().Count() < m.All.SelectMany(p => p.Objects.Where(o => o.Kind == "hit").Select(o => o.Name)).Distinct().Count()) bad.Add("some click areas are never reachable");
            foreach (var jp in m.JumpPics)
                foreach (var j in jp.Objects) if (!usedHits.Contains(jp.Name + ":" + j.Name)) bad.Add("jump area " + jp.Name + ":" + j.Name + " is never reachable");
            data["jump_areas"] = m.JumpPics.Sum(p => p.Objects.Count);
            return bad;
        }

        static string Describe(State s) { return "[" + s.W2 + " | " + s.W3 + " | " + s.WC + " | " + s.Tag.ToString("R", CultureInfo.InvariantCulture) + "]"; }

        /// <summary>Clickable areas in the current state: station tabs, the shown level-2 frame, the shown level-3 frame.</summary>
        static IEnumerable<KeyValuePair<Pic, Obj>> Clicks(NavModel m, State s)
        {
            foreach (var p in new[] { m.Main, m.Get(s.W2), m.Get(s.W3) })
                if (p != null) foreach (var o in p.Objects.Where(o => o.Kind == "hit")) yield return new KeyValuePair<Pic, Obj>(p, o);
            // the content window only exists while a level-3 frame with sidebar is shown (WC keeps its last value otherwise)
            if (m.Frames3.Any(f => string.Equals(f.Name, s.W3, StringComparison.OrdinalIgnoreCase)))
                foreach (var jp in m.JumpPics.Where(p => string.Equals(p.Name, s.WC, StringComparison.OrdinalIgnoreCase)))
                    foreach (var o in jp.Objects) yield return new KeyValuePair<Pic, Obj>(jp, o);
        }

        /// <summary>The content window follows the state tag when its PictureName has a dynamic dialog (contentFollowsState): the shown page is whatever the table says for the tag.</summary>
        static void Follow(NavModel m, Variant v, State s)
        {
            var f3 = m.Frames3.FirstOrDefault(p => string.Equals(p.Name, s.W3, StringComparison.OrdinalIgnoreCase));
            var w = f3 == null ? null : f3.WindowObj;
            Table t;
            if (w == null || !w.Dyns.TryGetValue("PictureName", out t)) return;
            Load(m, v, s, 4, Convert.ToString(t.At(s.Tag)), false);
        }

        /// <summary>Puts a picture into a window (level 2 = Nav_Frame2, 3 = Nav_Frame3, 4 = Nav_Content) like the Runtime does.</summary>
        static void Load(NavModel m, Variant v, State s, int level, string picture, bool force)
        {
            string cur = level == 2 ? s.W2 : level == 3 ? s.W3 : s.WC;
            if (!force && !v.AlwaysReload && string.Equals(cur, picture, StringComparison.OrdinalIgnoreCase)) return;
            if (level == 2) s.W2 = picture; else if (level == 3) s.W3 = picture; else { s.WC = picture; }
            var p = m.Get(picture);
            if (p == null) return;                                       // a content picture
            if (!v.InnerFirst && p.OpenCode != null) s.Tag = double.Parse(p.OpenCode, CultureInfo.InvariantCulture);
            if (p.Window != null) Load(m, v, s, level + 1, p.WindowObj.Picture, true);
            if (v.InnerFirst && p.OpenCode != null) s.Tag = double.Parse(p.OpenCode, CultureInfo.InvariantCulture);
        }

        static bool On(Obj o, string prop, double tag, object onValue)
        {
            Table t;
            if (!o.Dyns.TryGetValue(prop, out t)) return false;
            return Table.Fmt(t.At(tag)) == Table.Fmt(onValue);
        }

        /// <summary>What is highlighted must be what is shown.</summary>
        static void Check(NavModel m, State s, string where, List<string> bad)
        {
            var c = m.C;
            var f2 = m.Frames2.FirstOrDefault(p => string.Equals(p.Name, s.W2, StringComparison.OrdinalIgnoreCase));
            if (f2 == null) { bad.Add(where + ": level-2 window shows " + s.W2); return; }
            var st = c.St(f2.Station);
            var tabsOn = m.Main.Objects.Where(o => o.Name.StartsWith("Nav_TabBg_") && On(o, "BackColor", s.Tag, c.Color("tabBgOn"))).Select(o => o.Name).ToList();
            var txtOn = m.Main.Objects.Where(o => o.Name.StartsWith("Nav_TabTxt_") && On(o, "ForeColor", s.Tag, c.Color("tabTextOn"))).Select(o => o.Name).ToList();
            string wantTab = "Nav_TabBg_" + st.Tab;
            if (tabsOn.Count != 1 || tabsOn[0] != wantTab || txtOn.Count != 1 || txtOn[0] != "Nav_TabTxt_" + st.Tab) bad.Add(where + ": tabs on " + string.Join(",", tabsOn) + " / " + string.Join(",", txtOn) + ", expected " + wantTab);

            var l2On = f2.Objects.Where(o => o.Kind == "status" && On(o, "Index", s.Tag, 1)).Select(o => o.Name.Substring(5)).ToList();
            var l2Txt = f2.Objects.Where(o => o.Kind == "text" && On(o, "ForeColor", s.Tag, c.Color("l2TextOn"))).Select(o => o.Name.Substring(5, o.Name.Length - 9)).ToList();
            if (!l2On.SequenceEqual(l2Txt)) bad.Add(where + ": level-2 icon (" + string.Join(",", l2On) + ") and label (" + string.Join(",", l2Txt) + ") highlights differ");
            var f3 = m.Frames3.FirstOrDefault(p => string.Equals(p.Name, s.W3, StringComparison.OrdinalIgnoreCase));
            if (f3 != null)
            {
                if (f3.Station != st.Id) bad.Add(where + ": level-3 frame of " + f3.Station + " inside the frame of " + st.Id);
                if (l2On.Count != 1 || l2On[0] != f3.L2) bad.Add(where + ": level-2 highlight " + string.Join(",", l2On) + ", shown " + f3.L2);
                var l3On = f3.Objects.Where(o => o.Kind == "status" && On(o, "Index", s.Tag, 1)).Select(o => o.Name.Substring(5)).ToList();
                var page = c.Pages.FirstOrDefault(p => p.Station == st.Id && p.L2 == f3.L2 && string.Equals(p.Picture, s.WC, StringComparison.OrdinalIgnoreCase));
                if (page != null) { if (l3On.Count != 1 || l3On[0] != page.L3) bad.Add(where + ": level-3 highlight " + string.Join(",", l3On) + ", shown page of " + page.L3); }
                else if (string.Equals(s.WC, c.EmptyContent, StringComparison.OrdinalIgnoreCase))
                {
                    if (l3On.Count != 1) bad.Add(where + ": " + l3On.Count + " level-3 highlights on the not-configured page");
                    else
                    {
                        string want = c.Item3(l3On[0]).Title + c.EmptySuffix, got = Convert.ToString(m.EmptyContent.Find("Nav_Empty").Dyns["Text"].At(s.Tag));
                        if (c.FindPage(st.Id, f3.L2, l3On[0]) != null) bad.Add(where + ": " + l3On[0] + " has a page but the not-configured page is shown");
                        if (got != want) bad.Add(where + ": not-configured page says '" + got + "', expected '" + want + "'");
                    }
                }
                else bad.Add(where + ": content window shows " + s.WC + " which is no page of " + f3.Name);
            }
            else if (string.Equals(s.W3, c.EmptyL3, StringComparison.OrdinalIgnoreCase))
            {
                if (l2On.Count != 1) bad.Add(where + ": " + l2On.Count + " level-2 highlights on the empty level-3 frame");
                else
                {
                    if (c.Side(st.Id, l2On[0]) != null) bad.Add(where + ": " + l2On[0] + " has pages but the empty frame is shown");
                    string want = c.Item2(l2On[0]).Name + c.EmptySuffix, got = Convert.ToString(m.EmptyL3.Find("Nav_Empty").Dyns["Text"].At(s.Tag));
                    if (got != want) bad.Add(where + ": empty frame says '" + got + "', expected '" + want + "'");
                }
            }
            else bad.Add(where + ": level-3 window shows " + s.W3);
        }

        /// <summary>A click selects what was clicked.</summary>
        static void Effect(NavModel m, Pic where, Obj hit, State s, string text, List<string> bad)
        {
            var c = m.C;
            if (where == m.Main)
            {
                var st = c.Stations.First(x => x.Hit == hit.Name);
                if (!string.Equals(s.W2, st.Frame, StringComparison.OrdinalIgnoreCase)) bad.Add(text + ": station " + st.Id + " not shown");
            }
            else if (m.Frames2.Contains(where))
            {
                string id = hit.Name.Substring("Nav_Hit_L2_".Length);
                var side = c.Side(where.Station, id);
                if (!string.Equals(s.W3, side != null ? side.Frame : c.EmptyL3, StringComparison.OrdinalIgnoreCase)) bad.Add(text + ": level-2 item " + id + " not shown");
            }
            else if (m.JumpPics.Contains(where))
            {
                var j = c.Jumps.First(x => x.Name == hit.Name && string.Equals(x.Picture, where.Name, StringComparison.OrdinalIgnoreCase));
                var pg = c.FindPage(j.Station, j.L2, j.L3);
                var f3 = m.Get(s.W3);
                if (!string.Equals(s.WC, pg != null ? pg.Picture : c.EmptyContent, StringComparison.OrdinalIgnoreCase)) bad.Add(text + ": jump " + hit.Name + " did not show " + j.L3);
                if (f3 == null || !On(f3.Find("Nav3_" + j.L3), "Index", s.Tag, 1)) bad.Add(text + ": jump " + hit.Name + ": " + j.L3 + " not highlighted");
            }
            else
            {
                string id = hit.Name.Substring("Nav_Hit_".Length);
                var pg = c.FindPage(where.Station, where.L2, id);
                if (!string.Equals(s.WC, pg != null ? pg.Picture : c.EmptyContent, StringComparison.OrdinalIgnoreCase)) bad.Add(text + ": level-3 item " + id + " not shown");
                if (!On(where.Find("Nav3_" + id), "Index", s.Tag, 1)) bad.Add(text + ": level-3 item " + id + " not highlighted");
            }
        }
    }
}
