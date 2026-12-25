using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using CliAnything.WinCC.Utils;
using GRAFEXELib;

namespace Figma2Pdl
{
    /// <summary>Object names of one picture: sanitised, unique (case-insensitive), the same rule for every way of writing.</summary>
    public sealed class NameBook
    {
        readonly HashSet<string> names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        public string Unique(string wanted)
        {
            string baseName = PdlCanvas.SanitizeName(wanted);
            string name = baseName; int n = 2;
            while (names.Contains(name)) name = baseName + "_" + (n++).ToString(CultureInfo.InvariantCulture);
            names.Add(name);
            return name;
        }
        public string Reserve(string exact)
        {
            if (!names.Add(exact)) throw new InvalidOperationException("Duplicate fixed object name: " + exact);
            return exact;
        }
    }

    /// <summary>One object as PdlWriter.Create sees it: written to the Designer at once (COM) or recorded as an op for one macro run inside the Designer.</summary>
    public abstract class SObj
    {
        public string Name;
        public abstract void Set(string prop, object value);
        public abstract void TrySet(string prop, object value);
        /// <summary>Text dynamic: VBS, standard cycle 1 s; $RESULT in the body is the function name.</summary>
        public abstract void TextDynamic(string body);
        /// <summary>VBS action on OnClick, compiled.</summary>
        public abstract void ClickAction(string body);
    }

    /// <summary>The picture being written: new objects, groups, names.</summary>
    public abstract class Surface
    {
        public string GraCS;
        public abstract string UniqueName(string wanted);
        public abstract string ReserveName(string exact);
        /// <summary>Object with position and size, shadow and colour scheme off (PdlCanvas.Add).</summary>
        public abstract SObj Add(string progId, string name, int x, int y, int w, int h);
        /// <summary>Object without position (a line gets its points afterwards).</summary>
        public abstract SObj AddBare(string progId, string name);
        /// <summary>The members become one group; groupName is asked after the group exists (a failed group reserves no name).</summary>
        public abstract SObj Group(List<SObj> members, Func<string> groupName);
    }

    // ---------------------------------------------------------------- COM: every call goes to the Designer at once (the reference, and the way without the helper)

    sealed class ComObj : SObj
    {
        public readonly HMIObject O;
        public ComObj(string name, HMIObject o) { Name = name; O = o; }
        public override void Set(string prop, object value) { Props.Set(O, prop, value); }
        public override void TrySet(string prop, object value) { Props.TrySet(O, prop, value); }
        public override void TextDynamic(string body)
        {
            HMIProperty p = Props.Find(O, "Text");
            var script = (IHMIScriptInfo)p.CreateDynamic(HMIDynamicCreationType.hmiDynamicCreationTypeVBScript, "");
            string proto = script.Prototype ?? "";
            int i = proto.IndexOf("Function ", StringComparison.OrdinalIgnoreCase);
            if (i < 0) throw new InvalidOperationException("Unexpected dynamic prototype: " + proto);
            string fn = proto.Substring(i + 9).Split('(')[0].Trim();
            script.SourceCode = body.Replace("$RESULT", fn);
            script.Trigger.Type = HMITriggerType.hmiTriggerTypeStandardCycle;
            script.Trigger.CycleType = HMICycleType.hmiCycleType_1s;
            if (!script.Compiled) throw new InvalidOperationException("VBS Text dynamic of " + Name + " does not compile:\r\n" + body);
        }
        public override void ClickAction(string body)
        {
            HMIEvent ev = null;
            foreach (HMIEvent e in O.Events) if (e.EventName == "OnClick") { ev = e; break; }
            if (ev == null) throw new InvalidOperationException("Object has no OnClick event: " + Name);
            var script = (IHMIScriptInfo)ev.Actions.AddAction(HMIActionCreationType.hmiActionCreationTypeVBScript);
            script.SourceCode = body;
            if (!script.Compiled) throw new InvalidOperationException("VBS OnClick of " + Name + " does not compile:\r\n" + body);
        }
    }

    sealed class ComSurface : Surface
    {
        readonly PdlCanvas c;
        public ComSurface(PdlCanvas canvas) { c = canvas; GraCS = canvas.Doc.Application.ApplicationDataPath; }
        public override string UniqueName(string wanted) { return c.UniqueName(wanted); }
        public override string ReserveName(string exact) { return c.ReserveName(exact); }
        public override SObj Add(string progId, string name, int x, int y, int w, int h) { return new ComObj(name, c.Add(progId, name, x, y, w, h)); }
        public override SObj AddBare(string progId, string name) { return new ComObj(name, c.Doc.HMIObjects.AddHMIObject(name, progId)); }
        public override SObj Group(List<SObj> members, Func<string> groupName)
        {
            c.Doc.Selection.DeselectAll();
            foreach (ComObj m in members) m.O.Selected = true;
            HMIObject g = c.Doc.Selection.CreateGroup();
            string gname = groupName();
            g.ObjectName.value = gname;
            c.Doc.Selection.DeselectAll();
            return new ComObj(gname, g);
        }
    }

    // ---------------------------------------------------------------- ops: the same calls, recorded; one macro run executes them inside the Designer

    sealed class OpsObj : SObj
    {
        readonly OpsSurface s;
        public OpsObj(OpsSurface surface, string name) { s = surface; Name = name; }
        public override void Set(string prop, object value) { s.Op("set", Name, prop, VbaHost.Tag(value)); }
        public override void TrySet(string prop, object value) { s.Op("tryset", Name, prop, VbaHost.Tag(value)); }
        public override void TextDynamic(string body) { s.Op("cyclic", Name, "Text", VbaHost.Tag((int)HMICycleType.hmiCycleType_1s), VbaHost.Esc(body)); }
        public override void ClickAction(string body) { s.Op("vbs", Name, "OnClick", VbaHost.Esc(body)); }
    }

    public sealed class OpsSurface : Surface
    {
        public readonly List<string> Ops = new List<string>();
        readonly NameBook names = new NameBook();
        public OpsSurface(string gracs) { GraCS = gracs; }
        internal void Op(params string[] f) { Ops.Add(string.Join("\t", f)); }
        public override string UniqueName(string wanted) { return names.Unique(wanted); }
        public override string ReserveName(string exact) { return names.Reserve(exact); }
        public override SObj Add(string progId, string name, int x, int y, int w, int h)
        {
            Op("add", progId, name, VbaHost.Tag(x), VbaHost.Tag(y), VbaHost.Tag(Math.Max(1, w)), VbaHost.Tag(Math.Max(1, h)));
            Op("tryset", name, "GlobalColorScheme", VbaHost.Tag(false));
            Op("tryset", name, "GlobalShadow", VbaHost.Tag(false));
            return new OpsObj(this, name);
        }
        public override SObj AddBare(string progId, string name) { Op("addbare", progId, name); return new OpsObj(this, name); }
        public override SObj Group(List<SObj> members, Func<string> groupName)
        {
            string gname = groupName();
            Ops.Add("group\t" + gname + "\t" + string.Join("\t", members.Select(m => m.Name)));
            return new OpsObj(this, gname);
        }
        public void DocProp(string prop, object v) { Op("docprop", prop, VbaHost.Tag(v)); }
        public void TryDocProp(string prop, object v) { Op("trydocprop", prop, VbaHost.Tag(v)); }
    }
}