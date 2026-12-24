using System;
using System.Collections.Generic;
using System.Drawing;
using System.IO;
using System.Text.RegularExpressions;
using System.Linq;
using CliAnything.WinCC.Cli;
using CliAnything.WinCC.Core;
using CliAnything.WinCC.Utils;
using GRAFEXELib;

namespace CliAnything.WinCC.Commands
{
    /// <summary>Small edits on existing picture objects (backup first, saved by the Graphics Designer).</summary>
    public static class PictureEditCommands
    {
        public static void Register(Registry r)
        {
            r.Add(new Command { Group = "picture", Name = "new", Usage = "<picture.Pdl>", Options = "size=,back=,force", Mutating = true,
                Summary = "Create an empty picture in GraCS (--size WxH, default the project screen size; --back #RRGGBB background colour; --force overwrites)", Run = New });            r.Add(new Command { Group = "picture", Name = "set-image", Usage = "<picture.Pdl> <object> <png>", Mutating = true,
                Summary = "Replace the embedded picture of a graphic object (e.g. a model image without a baked-in moving part)", Run = SetImage });
            r.Add(new Command { Group = "picture", Name = "restore", Usage = "[backup.Pdl]", Options = "as=", Mutating = true,
                Summary = "Put a backup back into GraCS (current version backed up first); no argument: list backups", Run = Restore });
        }

        static int New(Args a, Dictionary<string, object> data)
        {
            string picture = a.Need(0, "picture.Pdl");
            if (picture.IndexOfAny(new[] { '\\', '/', ':' }) >= 0) throw new CliException("give a picture name, not a path");
            if (!picture.EndsWith(".pdl", StringComparison.OrdinalIgnoreCase)) picture += ".Pdl";
            ProjectSettings s = Backend.Settings;
            int w = s.ScreenW, h = s.ScreenH;
            if (a.Opt("size") != null)
            {
                var p = a.Opt("size").ToLowerInvariant().Split('x');
                if (p.Length != 2 || !int.TryParse(p[0], out w) || !int.TryParse(p[1], out h) || w < 1 || h < 1) throw new CliException("--size needs WxH, e.g. 1920x1080");
            }
            int? back = null;
            if (a.Opt("back") != null) { if (!PropValue.IsColor(a.Opt("back"))) throw new CliException("--back needs a colour like #0A0F1C"); back = PropValue.Color(a.Opt("back")); data["back"] = a.Opt("back"); }
            data["picture"] = picture; data["size"] = w + "x" + h;
            string target = Path.Combine(s.GracsDir, picture);
            if (File.Exists(target) && !a.Flag("force")) throw new CliException("picture exists: " + target + " (use --force to overwrite)");
            if (Program.DryRun) { data["would_create"] = target; return 0; }
            if (File.Exists(target))
            {
                string keep = Path.Combine(Backend.BackupDir("picture"), Path.GetFileNameWithoutExtension(picture) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".Pdl");
                File.Copy(target, keep, false);
                data["previous_version"] = keep;
            }
            CreatePicture(picture, w, h, back);
            data["result"] = "created " + target;
            return 0;
        }

        /// <summary>New empty picture of w x h in the project's GraCS folder, saved by the Graphics Designer.</summary>
        public static void CreatePicture(string picture, int w, int h, int? backColor = null)
        {
            string target = Path.Combine(Backend.Settings.GracsDir, picture);
            Application app = Backend.Designer();
            Document d = app.Documents.Add(HMIOpenDocumentType.hmiOpenDocumentTypeVisible);
            try
            {
                d.Properties["Width"].value = w;
                d.Properties["Height"].value = h;
                if (backColor.HasValue) d.Properties["BackColor"].value = backColor.Value;
                d.SaveAs(target);
            }
            finally { d.Close(); }
            if (!File.Exists(target)) throw new CliException("the Graphics Designer did not save " + target);
        }
        static int Restore(Args a, Dictionary<string, object> data)
        {
            string root = Backend.Settings.BackupDir;
            if (a.Pos(0) == null)
            {
                data["backups"] = Directory.GetFiles(root, "*.Pdl", SearchOption.AllDirectories).Select(f => new FileInfo(f)).OrderByDescending(f => f.LastWriteTime).Take(40)
                    .Select(f => (object)new Dictionary<string, object> { { "backup", f.FullName.Substring(root.Length + 1) }, { "picture_time", f.LastWriteTime.ToString("yyyy-MM-dd HH:mm") } }).ToList();
                return 0;
            }
            string backup = a.Pos(0);
            if (!Path.IsPathRooted(backup)) backup = Path.Combine(root, backup);
            if (!File.Exists(backup)) throw new CliException("backup not found: " + backup);
            var m = Regex.Match(Path.GetFileName(backup), @"^(.*)_\d{8}_\d{6}\.Pdl$", RegexOptions.IgnoreCase);
            string picture = a.Opt("as") ?? (m.Success ? m.Groups[1].Value + ".Pdl" : null);
            if (picture == null) throw new CliException("cannot tell the picture name from " + Path.GetFileName(backup) + ": use --as <picture.Pdl>");
            string target = Path.Combine(Backend.Settings.GracsDir, picture);
            data["backup"] = backup;
            data["picture"] = picture;
            if (Program.DryRun) { data["result"] = "would copy the backup over " + target; return 0; }
            if (System.Diagnostics.Process.GetProcessesByName("Grafexe").Length > 0)
                foreach (Document d in Backend.Designer().Documents)
                {
                    if (!string.Equals(d.Name, picture, StringComparison.OrdinalIgnoreCase)) continue;
                    if (d.Modified) throw new CliException(picture + " has unsaved edits in the Graphics Designer (save or close it first)");
                    d.Close();   // reloaded from disk next time it is opened
                    break;
                }
            if (File.Exists(target))
            {
                string keep = Path.Combine(Backend.BackupDir("picture"), Path.GetFileNameWithoutExtension(picture) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".Pdl");
                File.Copy(target, keep, false);
                data["previous_version"] = keep;
            }
            File.Copy(backup, target, true);
            File.SetLastWriteTime(target, DateTime.Now);
            data["result"] = "restored; Runtime shows it after 'runtime restart'";
            return 0;
        }
        static int SetImage(Args a, Dictionary<string, object> data)
        {
            string picture = a.Need(0, "picture.Pdl"), name = a.Need(1, "object"), png = Path.GetFullPath(a.Need(2, "png"));
            if (!File.Exists(png)) throw new CliException("image not found: " + png);
            using (var img = Image.FromFile(png)) data["image_size"] = img.Width + "x" + img.Height;
            Application app = Backend.Designer();
            bool here;
            Document d = Backend.Open(app, picture, !Program.DryRun, out here);
            try
            {
                HMIObject o = null;
                try { o = d.HMIObjects[name]; } catch (System.Runtime.InteropServices.COMException) { } catch (ArgumentException) { }
                if (o == null) throw new CliException("object not found: " + name);
                if (Inspect.Prop(o, "PictureName") == null) throw new CliException(name + " (" + o.Type + ") has no PictureName");
                data["object"] = name;
                data["object_size"] = Inspect.Prop(o, "Width") + "x" + Inspect.Prop(o, "Height");
                data["old_picture"] = Inspect.Prop(o, "PictureName");
                if (Program.DryRun) return 0;
                if (!here && d.Modified) Console.WriteLine(picture + ": had unsaved edits in the Designer; they are saved too");
                string src = Path.Combine(Backend.Settings.GracsDir, picture);
                string backup = Path.Combine(Backend.BackupDir("picture"), Path.GetFileNameWithoutExtension(picture) + "_" + DateTime.Now.ToString("yyyyMMdd_HHmmss") + ".Pdl");
                File.Copy(src, backup, false);
                data["backup"] = backup;
                // the Designer copies the source file into the GraCS root when PictureName is set: stage under a unique name, drop the copy after saving
                string staged = Path.Combine(Backend.Settings.WorkDir, @"stage\cli_" + Guid.NewGuid().ToString("N").Substring(0, 8) + ".png");
                Directory.CreateDirectory(Path.GetDirectoryName(staged));
                File.Copy(png, staged);
                string copy = Path.Combine(Backend.Settings.GracsDir, Path.GetFileName(staged));
                o.Properties["PicReferenced"].value = false;
                o.Properties["PictureName"].value = staged;
                d.Selection.DeselectAll();
                d.Save();
                data["new_picture"] = Inspect.Prop(o, "PictureName");
                data["embedded"] = !(bool)Inspect.Prop(o, "PicReferenced");
                foreach (string f in new[] { copy, staged }) if (File.Exists(f)) File.Delete(f);
                Console.WriteLine("saved " + picture + ": " + name + " now shows " + Path.GetFileName(png) + " (embedded)");
                return 0;
            }
            finally { if (here) d.Close(); }
        }
    }
}
