using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text.RegularExpressions;
using CliAnything.WinCC.Cli;
using Figma2Pdl;

namespace CliAnything.WinCC.Commands
{
    /// <summary>Layer geometry straight from the Figma file (always fetched live).</summary>
    public static class FigmaLayerCommands
    {
        public static void Register(Registry r)
        {
            r.Add(new Command { Group = "figma", Name = "layers", Usage = "<fileKey|url>", Options = "node=,depth=,match=,shift=,offline",
                Summary = "Layers under --node with render bounds relative to that node; --shift 140,140 converts page to content-picture coordinates", Run = Layers });
        }

        static double D(object box, string k) { return Convert.ToDouble(((IDictionary)box)[k], CultureInfo.InvariantCulture); }

        public static IDictionary Node(string key, string id, bool offline = false)
        {
            var nodes = (IDictionary)(offline ? FigmaAccess.Offline(key) : FigmaAccess.Client(key)).GetNodes(key, new[] { id })["nodes"];
            if (nodes[id] == null) throw new CliException("node " + id + " not found in " + key);
            return (IDictionary)((IDictionary)nodes[id])["document"];
        }

        static int Layers(Args a, Dictionary<string, object> data)
        {
            string arg = a.Need(0, "fileKey|url");
            string key = arg.Contains("figma.com") ? FigmaLink.Parse(arg, null).FileKey : arg;
            string id = a.Opt("node") ?? (arg.Contains("figma.com") ? FigmaLink.Parse(arg, null).NodeId : null);
            if (id == null) throw new CliException("--node <id> is required (or a link with node-id)");
            id = FigmaLink.NormalizeId(id);
            int depth = a.Int("depth", 3);
            var rx = a.Opt("match") == null ? null : new Regex(a.Opt("match"));
            double sx = 0, sy = 0;
            if (a.Opt("shift") != null)
            {
                var p = a.Opt("shift").Split(',');
                sx = double.Parse(p[0], CultureInfo.InvariantCulture); sy = double.Parse(p[1], CultureInfo.InvariantCulture);
            }
            IDictionary root = Node(key, id, a.Flag("offline"));
            object origin = root["absoluteBoundingBox"];
            var rows = new List<object>();
            Action<IDictionary, int, bool> walk = null;
            walk = (n, level, parentVisible) =>
            {
                bool visible = parentVisible && !(n.Contains("visible") && !(bool)n["visible"]);
                object rb = n.Contains("absoluteRenderBounds") ? n["absoluteRenderBounds"] : null;
                string name = Convert.ToString(n["name"]);
                if (level > 0 && rb != null && (rx == null || rx.IsMatch(name)))
                {
                    bool image = n.Contains("fills") && n["fills"] is IEnumerable && ((IEnumerable)n["fills"]).Cast<IDictionary>().Any(f => Convert.ToString(f["type"]) == "IMAGE");
                    rows.Add(new Dictionary<string, object> {
                        { "id", n["id"] }, { "name", name }, { "type", n["type"] }, { "level", level }, { "visible", visible }, { "image", image },
                        { "x", Math.Round(D(rb, "x") - D(origin, "x") - sx, 2) }, { "y", Math.Round(D(rb, "y") - D(origin, "y") - sy, 2) },
                        { "w", Math.Round(D(rb, "width"), 2) }, { "h", Math.Round(D(rb, "height"), 2) } });
                }
                if (level < depth && n.Contains("children") && n["children"] is IEnumerable)
                    foreach (IDictionary c in (IEnumerable)n["children"]) walk(c, level + 1, visible);
            };
            walk(root, 0, true);
            data["node"] = id + " " + root["name"];
            data["size"] = D(origin, "width") + "x" + D(origin, "height");
            data["layers"] = rows;
            return 0;
        }
    }
}
