using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Text;
using CliAnything.WinCC.Core;
using CliAnything.WinCC.Utils;
using IO = CliAnything.WinCC.Modules.IoFields;

namespace CliAnything.WinCC.Modules.Nav
{
    /// <summary>State tag, plan text and the dump of every direct connection and dialog table.</summary>
    public static class NavRules
    {
        static IO.FieldSpec Field(NavConfig c)
        {
            return new IO.FieldSpec { Tag = c.StateTag, Start = c.InitialCode, Format = "999999",
                Comment = "导航（三级框架，nav apply 生成）：站点页签号*10000 + 二级编号*100 + 三级编号；画面打开和点击时由直接连接写入" };
        }

        static IO.ImportConfig TagConfig(NavConfig c, IO.FieldSpec f)
        {
            var s = Backend.Settings;
            var cfg = new IO.ImportConfig { ProjectDir = s.ProjectDir, Dsn = s.Dsn, SqlInstance = s.SqlInstance, TagGroup = c.TagGroup };
            cfg.Fields.Add(f);
            return cfg;
        }

        /// <summary>Internal 32-bit float tag, start value = code of the initial page; created when missing.</summary>
        public static void EnsureTag(NavConfig c)
        {
            var f = Field(c);
            using (var tags = new IO.Tags(TagConfig(c, f)))
            {
                if (tags.Exists(f.Tag)) { if (tags.EnsureStartValue(f)) Console.WriteLine("  " + f.Tag + ": start value " + f.Start + " now applied at Runtime start"); return; }
                tags.Create(f, tags.EnsureGroup());
                Console.WriteLine("  created internal tag " + f.Tag + " (group " + c.TagGroup + ", start value " + f.Start + ")");
            }
        }

        public static List<string> CheckTag(NavConfig c)
        {
            var f = Field(c);
            using (var tags = new IO.Tags(TagConfig(c, f)))
            {
                int? g = tags.GroupId();
                if (g == null) return new List<string> { "tag group " + c.TagGroup + " missing" };
                return tags.Check(f, g.Value);
            }
        }

        public static void Print(NavModel m)
        {
            var c = m.C;
            Console.WriteLine("three-level framework, state tag " + c.StateTag + " (group " + c.TagGroup + "), start " + c.InitialCode);
            Console.WriteLine();
            Console.WriteLine("pictures:");
            foreach (var p in m.All)
                Console.WriteLine("  " + p.Name.PadRight(34) + (p.Existing ? "changed  " : "created  ") + p.Role + (p.Window != null ? "; window " + p.Window + " -> " + p.WindowObj.Picture : "") + (p.OpenCode != null ? "; on open " + c.StateTag + " = " + p.OpenCode : ""));
            Console.WriteLine();
            Console.WriteLine("level 1 (" + c.Framework + "):");
            foreach (var s in c.Stations) Console.WriteLine("  tab " + s.Tab + " " + s.Name.PadRight(4) + "  " + s.Hit + "  click -> " + NavModel.Frame2 + " = " + s.Frame);
            foreach (var f in m.Frames2)
            {
                var s = c.St(f.Station);
                Console.WriteLine("level 2 " + s.Name + " (" + f.Name + "): " + s.L2.Count + " items");
                foreach (string id in s.L2)
                {
                    var b = c.Side(s.Id, id);
                    Console.WriteLine("  " + id + " " + c.Item2(id).Name.PadRight(6) + " click -> " + NavModel.Frame3 + " = " + (b != null ? b.Frame : c.EmptyL3 + "  (+ " + c.StateTag + " = " + c.Code(s.Id, id, null) + ")") + (id == s.Default ? "   [default]" : ""));
                }
            }
            foreach (var b in c.Sidebars)
            {
                Console.WriteLine("level 3 " + c.St(b.Station).Name + " / " + c.Item2(b.L2).Name + " (" + b.Frame + "):");
                foreach (string id in b.Items)
                {
                    var pg = c.FindPage(b.Station, b.L2, id);
                    Console.WriteLine("  " + id.PadRight(3) + c.Item3(id).Title.PadRight(10) + " click -> " + NavModel.Content + " = " + (pg != null ? pg.Picture : c.EmptyContent) + "  (+ " + c.StateTag + " = " + c.Code(b.Station, b.L2, id) + ")" + (id == b.Default ? "   [default]" : ""));
                }
            }
            if (c.ContentFollows) Console.WriteLine("content window " + NavModel.Content + ": PictureName follows " + c.StateTag + " (dynamic dialog), so writing a sibling's code switches the page");
            foreach (var jp in m.JumpPics)
                foreach (var o in jp.Objects)
                {
                    var j = c.Jumps.First(x => x.Name == o.Name && string.Equals(x.Picture, jp.Name, StringComparison.OrdinalIgnoreCase));
                    var pg = c.FindPage(j.Station, j.L2, j.L3);
                    Console.WriteLine("jump " + jp.Name + ": " + o.Name + " " + o.X + "," + o.Y + " " + o.W + "x" + o.H + " click -> " + c.StateTag + " = " + o.Links[0].Constant + " (" + c.Item3(j.L3).Title + " = " + (pg != null ? pg.Picture : c.EmptyContent) + ")");
                }
            Console.WriteLine();
            foreach (string id in new[] { "D1", "D3" }) { var r = InteractionRules.Get(id); Console.WriteLine(r.Id + " " + r.Title + ": " + r.How); }
            Console.WriteLine("S1 clocks and the simulation stay cyclic VBS (Nav_ClockDate/Time, Sim_Clock in " + c.Framework + ")");
        }

        /// <summary>Human-readable dump of the whole model; returns the number of direct connections.</summary>
        public static int Dump(NavModel m, string file)
        {
            var c = m.C; var sb = new StringBuilder(); int links = 0, dialogs = 0;
            sb.AppendLine("# Navigation model (nav dump): three-level framework, state tag " + c.StateTag);
            sb.AppendLine();
            sb.AppendLine("Code = tab * 10000 + level-2 id * 100 + level-3 code (0: level-2 item without sidebar).");
            sb.AppendLine();
            sb.AppendLine("| code | meaning |");
            sb.AppendLine("|---|---|");
            foreach (var kv in m.Codes()) sb.AppendLine("| " + kv.Key + " | " + kv.Value + " |");
            foreach (var p in m.All)
            {
                sb.AppendLine();
                sb.AppendLine("## " + p.Name + " - " + p.Role + (p.Existing ? " (changed in place)" : " (" + p.W + " x " + p.H + ")"));
                if (p.OpenCode != null) { sb.AppendLine("- picture open: direct connection \"" + p.OpenCode + "\" -> " + c.StateTag); links++; }
                foreach (var o in p.Objects)
                {
                    string head = "- " + o.Name + " [" + o.Kind + "]" + (o.Kind != "existing" && !(o.Kind == "hit" && p.Existing) ? " " + o.X + "," + o.Y + " " + o.W + "x" + o.H : "") + (o.List != null ? " list " + c.ListPrefix + o.List : "") + (o.Picture != null ? " shows " + o.Picture : "");
                    sb.AppendLine(head);
                    foreach (var l in o.Links) { sb.AppendLine("  - " + l.ToString().Replace("-> tag", "-> " + c.StateTag)); links++; }
                    foreach (var kv in o.Dyns) { sb.AppendLine("  - " + kv.Key + " follows " + (o.Tag ?? c.StateTag) + ": " + kv.Value); dialogs++; }
                }
            }
            foreach (var p in m.JumpPics)
            {
                sb.AppendLine();
                sb.AppendLine("## " + p.Name + " - " + p.Role);
                foreach (var o in p.Objects)
                {
                    sb.AppendLine("- " + o.Name + " [jump] " + o.X + "," + o.Y + " " + o.W + "x" + o.H);
                    foreach (var l in o.Links) { sb.AppendLine("  - " + l.ToString().Replace("-> tag", "-> " + c.StateTag)); links++; }
                }
            }
            Directory.CreateDirectory(Path.GetDirectoryName(file));
            File.WriteAllText(file, sb.ToString(), new UTF8Encoding(false));
            Console.WriteLine("wrote " + file + ": " + m.All.Count() + " pictures, " + links + " direct connections, " + dialogs + " dynamic dialogs");
            return links;
        }
    }
}
