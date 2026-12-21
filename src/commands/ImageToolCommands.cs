using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using CliAnything.WinCC.Cli;
using CliAnything.WinCC.Core;

namespace CliAnything.WinCC.Commands
{
    /// <summary>Image tools for making button state pictures.</summary>
    public static class ImageToolCommands
    {
        // colours of the design's manual buttons (闸门下降-0 / -1 / -禁用): background, icon
        const string Normal = "#EEF6FD,#197BF3", Pressed = "#197BF3,#FFFFFF", Disabled = "#F6F6F8,#87B8F5";

        public static void Register(Registry r)
        {
            r.Add(new Command { Group = "image", Name = "recolor", Usage = "<in.png> <out.png>", Options = "from=,to=",
                Summary = "Recolour a flat button image: --from bg,fg --to bg,fg (#RRGGBB), anti-aliasing kept", Run = RecolorCmd });
            r.Add(new Command { Group = "image", Name = "button-states", Usage = "<normal.png>", Options = "out=,from=,pressed=,disabled=",
                Summary = "Write <out>-0/-1/-2.png (normal / pressed / disabled) from a normal-state render, colours of the design's buttons by default", Run = States });
        }

        static Color[] Pair(string s, string what)
        {
            var p = s.Split(',');
            if (p.Length != 2) throw new CliException(what + " needs two colours: background,foreground");
            try { return new[] { Recolor.Parse(p[0]), Recolor.Parse(p[1]) }; }
            catch (FormatException ex) { throw new CliException(what + ": " + ex.Message); }
        }

        static string In(Args a)
        {
            string p = Path.GetFullPath(a.Need(0, "in.png"));
            if (!File.Exists(p)) throw new CliException("not found: " + p);
            return p;
        }

        static int RecolorCmd(Args a, Dictionary<string, object> data)
        {
            string src = In(a), dst = Path.GetFullPath(a.Need(1, "out.png"));
            Color[] from = Pair(a.Opt("from", Normal), "--from"), to = Pair(a.Opt("to") ?? Pressed, "--to");
            Directory.CreateDirectory(Path.GetDirectoryName(dst));
            Recolor.Run(src, dst, from[0], from[1], to[0], to[1]);
            data["out"] = dst;
            return 0;
        }

        static int States(Args a, Dictionary<string, object> data)
        {
            string src = In(a);
            string prefix = Path.GetFullPath(a.Opt("out") ?? Path.Combine(Path.GetDirectoryName(src), Path.GetFileNameWithoutExtension(src)));
            Color[] from = Pair(a.Opt("from", Normal), "--from");
            Directory.CreateDirectory(Path.GetDirectoryName(prefix));
            string n = prefix + "-0.png", p = prefix + "-1.png", d = prefix + "-2.png";
            if (!string.Equals(src, n, StringComparison.OrdinalIgnoreCase)) File.Copy(src, n, true);
            Color[] cp = Pair(a.Opt("pressed", Pressed), "--pressed"), cd = Pair(a.Opt("disabled", Disabled), "--disabled");
            Recolor.Run(src, p, from[0], from[1], cp[0], cp[1]);
            Recolor.Run(src, d, from[0], from[1], cd[0], cd[1]);
            data["normal"] = n;
            data["pressed"] = p;
            data["disabled"] = d;
            data["next"] = "add the three files to a fileLists entry in configs\\graphiclists*.json, then 'graphiclist apply'";
            return 0;
        }
    }
}
