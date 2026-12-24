using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Linq;
using CliAnything.WinCC.Cli;
using CliAnything.WinCC.Core;
using CliAnything.WinCC.Utils;
using GRAFEXELib;

namespace CliAnything.WinCC.Commands
{
    public static class PictureCommands
    {
        public static void Register(Registry r)
        {
            r.Group("picture", "Pictures (PDL): list, inspect objects/texts, capture, backup");
            r.Add(new Command { Group = "picture", Name = "list", Summary = "PDL files in GraCS", Run = List });
            r.Add(new Command { Group = "picture", Name = "info", Usage = "<picture.Pdl>", Summary = "Size, background, object counts by type", Run = Info });
            r.Add(new Command { Group = "picture", Name = "objects", Usage = "<picture.Pdl>", Options = "match=,type=,props=,limit=,scripts",
                Summary = "Objects (geometry, visibility, text, group); --match regex on name/text, --props extra properties, --scripts events/dynamics", Run = Objects });
            r.Add(new Command { Group = "picture", Name = "texts", Usage = "<picture.Pdl>", Options = "lang=,cjk", Summary = "Per-language object texts (--lang 2052, --cjk only CJK)", Run = Texts });
            r.Add(new Command { Group = "picture", Name = "capture", Usage = "<picture.Pdl>", Options = "out=,transparent=,window",
                Summary = "Render with the real Graphics Designer (temporary copy) to PNG and verify the file; --transparent a,b renders those objects invisible", Run = Capture });
            r.Add(new Command { Group = "picture", Name = "backup", Usage = "<picture.Pdl>", Summary = "Copy the saved PDL to backups\\picture", Run = Backup });
        }

        /// <summary>Read-only access to a picture. When the Graphics Designer dies during the call (it does now and then) a new one is started and the read is repeated once.</summary>
        static T WithDocument<T>(string picture, Func<Document, T> f)
        {
            for (int attempt = 1; ; attempt++)
            {
                try { return WithDocumentOnce(picture, f); }
                catch (System.Runtime.InteropServices.COMException ex)
                {
                    if (attempt >= 3 || !Backend.IsDesignerGone(ex)) throw;
                    Console.WriteLine("the Graphics Designer stopped answering; reading again with a new one (attempt " + (attempt + 1) + ") ...");
                    System.Threading.Thread.Sleep(3000);   // a new Designer cannot start while the old one is still being torn down
                }
            }
        }

        static T WithDocumentOnce<T>(string picture, Func<Document, T> f)
        {
            Application app = Backend.Designer();
            bool here;
            Document d = Backend.Open(app, picture, false, out here);
            try { return f(d); }
            finally { if (here) { try { d.Close(); } catch (System.Runtime.InteropServices.COMException) { } } }
        }

        static int List(Args a, Dictionary<string, object> data)
        {
            data["gracs"] = Backend.Settings.GracsDir;
            data["pictures"] = new DirectoryInfo(Backend.Settings.GracsDir).GetFiles("*.pdl").OrderBy(f => f.Name, StringComparer.Ordinal)
                .Select(f => (object)new Dictionary<string, object> { { "picture", f.Name }, { "bytes", f.Length }, { "modified", f.LastWriteTime.ToString("yyyy-MM-dd HH:mm:ss") } }).ToList();
            return 0;
        }

        static int Info(Args a, Dictionary<string, object> data)
        {
            foreach (var kv in WithDocument(a.Need(0, "picture.Pdl"), Inspect.Info)) data[kv.Key] = kv.Value;
            return 0;
        }

        static int Objects(Args a, Dictionary<string, object> data)
        {
            string[] props = (a.Opt("props") ?? "").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
            var rows = WithDocument(a.Need(0, "picture.Pdl"), d => Inspect.Objects(d, a.Opt("match"), a.Opt("type"), props, a.Flag("scripts"), a.Int("limit", 0)));
            data["count"] = rows.Count;
            data["objects"] = rows.Cast<object>().ToList();
            return 0;
        }

        static int Texts(Args a, Dictionary<string, object> data)
        {
            var rows = WithDocument(a.Need(0, "picture.Pdl"), d => Inspect.Texts(d, a.Int("lang", 0), a.Flag("cjk")));
            data["count"] = rows.Count;
            data["texts"] = rows.Cast<object>().ToList();
            return 0;
        }

        static int Capture(Args a, Dictionary<string, object> data)
        {
            string picture = a.Need(0, "picture.Pdl");
            string src = Path.Combine(Backend.Settings.GracsDir, picture);
            if (!File.Exists(src)) throw new CliException("picture not found: " + src);
            int[] size = WithDocument(picture, d => new[] { Convert.ToInt32(Inspect.Prop(d, "Width")), Convert.ToInt32(Inspect.Prop(d, "Height")) });
            string png = Path.GetFullPath(a.Opt("out") ?? Path.Combine(Backend.Settings.WorkDir, @"captures\" + Path.GetFileNameWithoutExtension(picture) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".png"));
            Directory.CreateDirectory(Path.GetDirectoryName(png));
            string copy = a.Opt("transparent") == null ? null : TransparentCopy(picture, a.Opt("transparent").Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries));
            // default: EMF export through the Designer COM interface (no window); --window: old screen capture of the shown Designer
            try { data["method"] = a.Flag("window") ? Figma2Pdl.PdlWriter.CaptureWindow(copy ?? src, png, size[0], size[1]) : Figma2Pdl.PdlWriter.CaptureEmf(copy ?? src, png, size[0], size[1]); }
            finally { if (copy != null) foreach (string f in new[] { copy, Path.ChangeExtension(copy, ".sav") }) if (File.Exists(f)) File.Delete(f); }
            byte[] head = new byte[8];
            using (var fs = File.OpenRead(png)) fs.Read(head, 0, 8);
            if (head[0] != 0x89 || head[1] != (byte)'P' || head[2] != (byte)'N' || head[3] != (byte)'G') throw new CliException("capture is not a PNG: " + png);
            using (var img = Image.FromFile(png)) { data["png_width"] = img.Width; data["png_height"] = img.Height; }
            data["png"] = png;
            data["bytes"] = new FileInfo(png).Length;
            data["picture_size"] = size[0] + "x" + size[1];
            return 0;
        }

        /// <summary>Workspace copy of the picture with the named objects at Transparency 100 (the real picture is not touched).</summary>
        static string TransparentCopy(string picture, string[] names)
        {
            string copy = Path.Combine(Backend.Settings.WorkDir, @"captures\tmp_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".Pdl");
            Directory.CreateDirectory(Path.GetDirectoryName(copy));
            File.Copy(Path.Combine(Backend.Settings.GracsDir, picture), copy);
            Document d = Backend.Designer().Documents.Open(copy, HMIOpenDocumentType.hmiOpenDocumentTypeVisible);
            try
            {
                foreach (string n in names)
                {
                    HMIObject o = null;
                    try { o = d.HMIObjects[n.Trim()]; } catch (System.Runtime.InteropServices.COMException) { } catch (ArgumentException) { }
                    if (o == null) throw new CliException("object not found: " + n);
                    o.Properties["Transparency"].value = 100;
                }
                d.Save();
            }
            finally { d.Close(); }
            return copy;
        }

        static int Backup(Args a, Dictionary<string, object> data)
        {
            string picture = a.Need(0, "picture.Pdl");
            string src = Path.Combine(Backend.Settings.GracsDir, picture);
            if (!File.Exists(src)) throw new CliException("picture not found: " + src);
            string dst = Path.Combine(Backend.BackupDir("picture"), Path.GetFileNameWithoutExtension(picture) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".Pdl");
            if (!Program.DryRun) File.Copy(src, dst, false);
            data["backup"] = dst;
            return 0;
        }
    }
}
