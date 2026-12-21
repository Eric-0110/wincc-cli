using System;
using System.Collections;
using System.Collections.Generic;
using System.Drawing;
using System.Drawing.Imaging;
using System.Globalization;
using System.IO;
using System.Linq;
using System.Security.Cryptography;
using System.Text;
using CliAnything.WinCC.Cli;
using CliAnything.WinCC.Utils;
using Figma2Pdl;

namespace CliAnything.WinCC.Commands
{
    /// <summary>Figma node renders through the figma2pdl client (real Figma renderer).</summary>
    public static class FigmaCommands
    {
        public static void Register(Registry r)
        {
            if (!r.Groups.ContainsKey("figma")) r.Group("figma", "Figma -> PDL via the figma2pdl backend");
            r.Add(new Command { Group = "figma", Name = "render", Usage = "<fileKey|url>", Options = "ids=,scale=,out=,offline", Summary = "Render Figma nodes to PNG (--ids 1:2,1:3)", Run = Render });
            r.Add(new Command { Group = "figma", Name = "compose", Usage = "<fileKey|url>", Options = "group=,exclude=,scale=,out=,verify,offline",
                Summary = "Re-composite a group's child renders without --exclude layers (e.g. remove a baked-in moving part); --verify compares the full composite with the group render", Run = Compose });
        }

        static string Token() { return FigmaAccess.Token(); }

        internal static string TokenImpl()
        {
            string env = Environment.GetEnvironmentVariable("FIGMA_TOKEN");
            if (!string.IsNullOrEmpty(env)) return env;
            // per Windows user, outside every repository: %APPDATA%\wincc-cli\figma.token (DPAPI); older installs kept it in figma2pdl\secrets
            string file = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), @"wincc-cli\figma.token");
            if (!File.Exists(file)) file = Path.Combine(Backend.Settings.Figma2Pdl, @"secrets\figma.token");
            if (!File.Exists(file)) throw new CliException("no Figma token: set FIGMA_TOKEN or run figma2pdl\\figma2pdl.ps1 -Token figd_... -SaveToken (stored DPAPI-encrypted in %APPDATA%\\wincc-cli\\figma.token)");
            string hex = File.ReadAllText(file).Trim();   // ConvertFrom-SecureString output = DPAPI blob (current user) as hex
            byte[] blob = Enumerable.Range(0, hex.Length / 2).Select(i => Convert.ToByte(hex.Substring(i * 2, 2), 16)).ToArray();
            return Encoding.Unicode.GetString(ProtectedData.Unprotect(blob, null, DataProtectionScope.CurrentUser));
        }

        static string Key(string arg) { return arg.Contains("figma.com") ? FigmaLink.Parse(arg, null).FileKey : arg; }

        static FigmaClient Client(string key) { return FigmaAccess.Client(key); }

        internal static FigmaClient ClientImpl(string key)
        {
            return new FigmaClient(Token(), Path.Combine(Backend.Settings.WorkDir, @"figma\" + key + @"\cache"), false);
        }

        static List<string> Ids(string s) { return (s ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries).Select(x => FigmaLink.NormalizeId(x.Trim())).ToList(); }

        static int Render(Args a, Dictionary<string, object> data)
        {
            string key = Key(a.Need(0, "fileKey|url"));
            var ids = Ids(a.Opt("ids"));
            if (ids.Count == 0) throw new CliException("--ids is required");
            double scale = double.Parse(a.Opt("scale", "1"), CultureInfo.InvariantCulture);
            string dir = Path.GetFullPath(a.Opt("out") ?? Path.Combine(Backend.Settings.WorkDir, @"figma\" + key + @"\nodes_" + scale.ToString(CultureInfo.InvariantCulture)));
            var files = (a.Flag("offline") ? FigmaAccess.Offline(key) : Client(key)).Render(key, ids, "png", scale, dir);
            data["renders"] = files.Select(kv => (object)new Dictionary<string, object> { { "id", kv.Key }, { "png", kv.Value }, { "size", kv.Value == null ? "none" : Size(kv.Value) } }).ToList();
            return files.Values.Any(v => v == null) ? 1 : 0;
        }

        static string Size(string png) { using (var i = Image.FromFile(png)) return i.Width + "x" + i.Height; }

        static double D(object box, string k) { return Convert.ToDouble(((IDictionary)box)[k], CultureInfo.InvariantCulture); }

        static int Compose(Args a, Dictionary<string, object> data)
        {
            string key = Key(a.Need(0, "fileKey|url"));
            if (a.Opt("group") == null) throw new CliException("--group <node id> is required");
            string group = FigmaLink.NormalizeId(a.Opt("group"));
            var exclude = Ids(a.Opt("exclude"));
            double scale = double.Parse(a.Opt("scale", "1"), CultureInfo.InvariantCulture);
            var client = a.Flag("offline") ? FigmaAccess.Offline(key) : Client(key);   // --offline: cached nodes + renders only (no API quota)
            var g = (IDictionary)((IDictionary)((IDictionary)client.GetNodes(key, new[] { group })["nodes"])[group])["document"];
            var children = ((IEnumerable)g["children"]).Cast<IDictionary>().Where(c => !(c.Contains("visible") && !(bool)c["visible"])).ToList();
            foreach (string x in exclude) if (!children.Any(c => (string)c["id"] == x)) throw new CliException(x + " is not a visible child of " + group);
            string dir = Path.Combine(Backend.Settings.WorkDir, @"figma\" + key + @"\nodes_" + scale.ToString(CultureInfo.InvariantCulture));
            var files = client.Render(key, children.Select(c => (string)c["id"]).Concat(new[] { group }).ToList(), "png", scale, dir);
            object origin = g["absoluteRenderBounds"];
            int w = (int)Math.Ceiling(D(origin, "width") * scale - 0.01), h = (int)Math.Ceiling(D(origin, "height") * scale - 0.01);
            Func<IEnumerable<IDictionary>, Bitmap> compose = list =>
            {
                var bmp = new Bitmap(w, h, PixelFormat.Format32bppArgb);
                using (var gr = Graphics.FromImage(bmp))
                {
                    gr.Clear(Color.Transparent);
                    foreach (var c in list)
                    {
                        string id = (string)c["id"];
                        if (!c.Contains("absoluteRenderBounds") || c["absoluteRenderBounds"] == null) continue;
                        if (files[id] == null) throw new CliException("Figma returned no render for " + id);
                        object rb = c["absoluteRenderBounds"];
                        int x = (int)Math.Round((D(rb, "x") - D(origin, "x")) * scale), y = (int)Math.Round((D(rb, "y") - D(origin, "y")) * scale);
                        using (var img = Image.FromFile(files[id])) gr.DrawImage(img, new Rectangle(x, y, img.Width, img.Height));
                    }
                }
                return bmp;
            };
            if (a.Flag("verify"))
            {
                using (var full = compose(children))
                using (var reference = new Bitmap(files[group]))
                {
                    int cw = Math.Min(full.Width, reference.Width), ch = Math.Min(full.Height, reference.Height), max = 0, over = 0;
                    double sum = 0;
                    for (int y = 0; y < ch; y++)
                        for (int x = 0; x < cw; x++)
                        {
                            Color p = full.GetPixel(x, y), q = reference.GetPixel(x, y);
                            int d = 0;
                            foreach (var ch2 in new[] { new[] { p.R, q.R }, new[] { p.G, q.G }, new[] { p.B, q.B } })
                                d = Math.Max(d, Math.Abs((ch2[0] * p.A + 255 * (255 - p.A)) / 255 - (ch2[1] * q.A + 255 * (255 - q.A)) / 255));   // both over white
                            max = Math.Max(max, d); sum += d; if (d > 32) over++;
                        }
                    data["verify"] = new Dictionary<string, object> { { "group_render", Size(files[group]) }, { "composite", w + "x" + h },
                        { "mean_diff", Math.Round(sum / (cw * ch), 3) }, { "max_diff", max }, { "pixels_over_32_pct", Math.Round(100.0 * over / (cw * ch), 3) } };
                }
            }
            string outPng = Path.GetFullPath(a.Opt("out") ?? Path.Combine(dir, FigmaClient.SafeId(group) + "_without_" + string.Join("_", exclude.Select(FigmaClient.SafeId)) + ".png"));
            Directory.CreateDirectory(Path.GetDirectoryName(outPng));
            using (var bmp = compose(children.Where(c => !exclude.Contains((string)c["id"])))) bmp.Save(outPng, ImageFormat.Png);
            data["png"] = outPng;
            data["size"] = w + "x" + h;
            data["layers"] = children.Select(c => (object)new Dictionary<string, object> { { "id", c["id"] }, { "name", c["name"] }, { "excluded", exclude.Contains((string)c["id"]) } }).ToList();
            return 0;
        }
    }

    /// <summary>Shared Figma access (token + client) for the figma commands.</summary>
    public static class FigmaAccess
    {
        public static string Token() { return FigmaCommands.TokenImpl(); }
        public static FigmaClient Client(string key) { return FigmaCommands.ClientImpl(key); }
        /// <summary>Offline: answers only from responses cached under work\figma\&lt;key&gt;\cache (no token, no rate limit).</summary>
        public static FigmaClient Offline(string key) { return new FigmaClient(null, System.IO.Path.Combine(Utils.Backend.Settings.WorkDir, @"figma\" + key + @"\cache"), true); }
    }
}
