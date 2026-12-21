using System;
using System.Collections.Generic;
using System.IO;
using GRAFEXELib;

namespace CliAnything.WinCC.Modules.SeqButton
{
    /// <summary>Static overlay pictures and the draw order (Z order) of the generated objects.</summary>
    public static class Layout
    {
        static string Relative(ImageSpec im) { return Path.Combine(Spec.GracsSubdir, im.Name + Path.GetExtension(im.Png)); }

        public static void CreateImages(Designer d)
        {
            foreach (var im in Spec.Images)
            {
                string rel = Relative(im);
                File.Copy(im.Png, Path.Combine(d.GraCS, rel), true);   // referenced from GraCS like the graphic-list pictures
                File.SetLastWriteTime(Path.Combine(d.GraCS, rel), DateTime.Now);
                int[] r = Builder.KeptRect(im.Name) ?? new[] { im.X, im.Y, im.W, im.H };
                HMIObject o = d.Add("HMIGraphicObject", im.Name, r[0], r[1], r[2], r[3]);
                Designer.TrySet(o, "BorderWidth", 0);
                Designer.TrySet(o, "GlobalShadow", false);
                Designer.TrySet(o, "GlobalColorScheme", false);
                Designer.TrySet(o, "PicUseTransColor", false);
                Designer.Set(o, "PicReferenced", true);
                Designer.Set(o, "PictureName", rel);
                Console.WriteLine("  image " + im.Name + " (" + rel + ") at " + r[0] + "," + r[1] + " " + r[2] + "x" + r[3]);
            }
        }

        /// <summary>Top-level objects in draw order (first = bottom).</summary>
        static List<string> Order(Document doc)
        {
            var list = new List<string>();
            foreach (HMIObject o in doc.HMIObjects) if (o.GroupParent == null) list.Add(Convert.ToString(o.ObjectName.value));
            return list;
        }

        /// <summary>Places StackOrder (bottom -> top) directly above StackAbove: callouts and panels stay on top.</summary>
        public static void Stack(Designer d)
        {
            if (Spec.StackAbove == null) return;
            if (d.Find(Spec.StackAbove) == null) throw new InvalidOperationException("stack anchor not found: " + Spec.StackAbove);
            // WinCC draws higher layers above lower ones; reordering only works inside a layer, so use the anchor's layer
            int layer = Designer.Int(d.Get(Spec.StackAbove), "Layer");
            foreach (string n in Spec.StackOrder)
            {
                HMIObject o = d.Get(n);
                int was = Designer.Int(o, "Layer");
                if (was == layer) continue;
                Designer.Set(o, "Layer", layer);
                Console.WriteLine("  " + n + ": layer " + was + " -> " + layer + " (same layer as " + Spec.StackAbove + ")");
            }
            // selection commands act on the active Designer window: bring this picture's view to the front first
            foreach (HMIView v in d.Doc.Views) { v.Activate(); break; }
            for (int k = Spec.StackOrder.Count - 1; k >= 0; k--)
            {
                string n = Spec.StackOrder[k];
                HMIObject o = d.Get(n);
                d.Doc.Selection.DeselectAll();
                o.Selected = true;
                d.Doc.Selection.SendToBack();
                if (Order(d.Doc).IndexOf(n) != 0) throw new InvalidOperationException(NoEffect(n));
                for (int last = 0; ; )
                {
                    List<string> z = Order(d.Doc);
                    int at = z.IndexOf(n);
                    if (at > z.IndexOf(Spec.StackAbove)) break;
                    d.Doc.Selection.ForwardOneLevel();
                    if (Order(d.Doc).IndexOf(n) == at) throw new InvalidOperationException(NoEffect(n));
                    last = at;
                }
            }
            d.Doc.Selection.DeselectAll();
            Console.WriteLine("  stacked " + Spec.StackOrder.Count + " object(s) directly above " + Spec.StackAbove);
        }

        static string NoEffect(string n) { return "draw order of " + n + " did not change: the selection command went to another picture (activate " + Spec.Document + " in the Graphics Designer) or the object is locked"; }

        /// <summary>Read-only: overlay pictures exist, stack order is as configured.</summary>
        public static List<string> Check(Designer d)
        {
            var bad = new List<string>();
            foreach (var im in Spec.Images)
            {
                HMIObject o = d.Find(im.Name);
                if (o == null) { bad.Add(im.Name + " missing"); continue; }
                if (!File.Exists(Path.Combine(d.GraCS, Relative(im)))) bad.Add(Relative(im) + " missing in GraCS");
            }
            if (Spec.StackAbove == null) return bad;
            List<string> z = Order(d.Doc);
            int a = z.IndexOf(Spec.StackAbove);
            int layer = Designer.Int(d.Get(Spec.StackAbove), "Layer");
            foreach (string n in Spec.StackOrder) { HMIObject o = d.Find(n); if (o != null && Designer.Int(o, "Layer") != layer) bad.Add(n + " is on layer " + Designer.Int(o, "Layer") + ", " + Spec.StackAbove + " on " + layer); }
            for (int k = 0; k < Spec.StackOrder.Count; k++)
            {
                int at = z.IndexOf(Spec.StackOrder[k]);
                if (at != a + 1 + k) bad.Add(Spec.StackOrder[k] + " at draw position " + at + ", expected " + (a + 1 + k) + " (above " + Spec.StackAbove + ")");
            }
            return bad;
        }
    }
}
