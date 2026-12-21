using System;
using System.Collections.Generic;
using System.Globalization;
using System.Reflection;
using System.Runtime.InteropServices;
using GRAFEXELib;

namespace CliAnything.WinCC.Modules.IoFields
{
    /// <summary>Replaces static number texts by I/O fields (Graphics Designer automation, 32-bit STA).</summary>
    public static class Pictures
    {
        static readonly string[] CopyProps = { "FontName", "FontSize", "FontBold", "FontItalic", "ForeColor", "AlignmentLeft", "AlignmentTop" };

        public static HMIObject Find(Document d, string name)
        {
            try { return d.HMIObjects[name]; }
            catch (COMException) { return null; }
            catch (ArgumentException) { return null; }
        }

        public static HMIProperty Prop(HMIProperties all, string name, string owner)
        {
            return Prop(all, name, owner, null);
        }

        /// <summary>Type + property names the type lacks (see Nav.Designer.Prop: a miss enumerates every property).</summary>
        static readonly HashSet<string> missing = new HashSet<string>(StringComparer.Ordinal);

        static HMIProperty Prop(HMIProperties all, string name, string owner, string type)
        {
            if (type != null && missing.Contains(type + "|" + name)) throw new MissingMemberException("property " + name + " missing on " + owner);
            try { HMIProperty p = all[name]; if (p != null && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p; }
            catch (COMException) { }
            catch (ArgumentException) { }
            foreach (HMIProperty p in all) if (string.Equals(p.Name, name, StringComparison.Ordinal)) return p;
            if (type != null) missing.Add(type + "|" + name);
            throw new MissingMemberException("property " + name + " missing on " + owner);
        }

        public static HMIProperty Prop(HMIObject o, string name) { return Prop(o.Properties, name, o.Type, o.Type); }
        public static object Get(HMIObject o, string name) { return Prop(o, name).value; }
        public static int Int(HMIObject o, string name) { return Convert.ToInt32(Get(o, name), CultureInfo.InvariantCulture); }

        public static void Set(HMIObject o, string name, object value)
        {
            HMIProperty p = Prop(o, name);
            object old = null;
            try { old = p.value; } catch (COMException) { }
            if (old != null && value != null && old.GetType() != value.GetType())
                value = Convert.ChangeType(value, old.GetType(), CultureInfo.InvariantCulture);
            p.value = value;
        }

        public static bool TrySet(HMIObject o, string name, object value)
        {
            try { Set(o, name, value); return true; }
            catch (MissingMemberException) { return false; }
            catch (COMException) { return false; }
            catch (InvalidCastException) { return false; }
        }

        static HMIGroupedObjects Members(HMIObject group)
        {
            return (HMIGroupedObjects)group.GetType().InvokeMember("GroupedHMIObjects", BindingFlags.GetProperty, null, group, null);
        }

        /// <summary>Member name -> name of the group that directly contains it.</summary>
        public static Dictionary<string, string> Parents(Document d)
        {
            var map = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (HMIObject o in d.HMIObjects)
            {
                if (o.Type != "HMIGroup") continue;
                string g = Convert.ToString(o.ObjectName.value);
                foreach (HMIObject m in Members(o)) map[Convert.ToString(m.ObjectName.value)] = g;
            }
            return map;
        }

        /// <summary>Read-only: every configured text exists and is a static text.</summary>
        public static List<string> Check(Document d, IEnumerable<FieldSpec> fields)
        {
            var bad = new List<string>();
            foreach (var f in fields)
            {
                HMIObject t = Find(d, f.Text);
                if (t == null) bad.Add(d.Name + ": text " + f.Text + " not found");
                else if (t.Type != "HMIStaticText") bad.Add(d.Name + ": " + f.Text + " is " + t.Type);
            }
            return bad;
        }

        /// <summary>Creates missing IO_&lt;text&gt; fields and updates existing ones in place (group members cannot be deleted: E_FAIL).</summary>
        public static List<string> Apply(Document d, IEnumerable<FieldSpec> fields, int inputExtraWidth)
        {
            var notes = new List<string>();
            Dictionary<string, string> parents = Parents(d);
            foreach (var f in fields)
            {
                HMIObject t = Find(d, f.Text);
                HMIObject io = Find(d, f.FieldName);
                bool created = io == null;
                if (created) io = d.HMIObjects.AddHMIObject(f.FieldName, "HMIIOField");
                Set(io, "Left", Int(t, "Left"));
                Set(io, "Top", Int(t, "Top"));
                Set(io, "Width", Int(t, "Width") + (f.Input ? inputExtraWidth : 0));
                Set(io, "Height", Int(t, "Height"));
                foreach (string p in CopyProps) TrySet(io, p, Get(t, p));
                TrySet(io, "GlobalShadow", false);
                TrySet(io, "GlobalColorScheme", false);
                Set(io, "BorderWidth", 0);
                Set(io, "FillStyle", 65536);
                Set(io, "BoxType", f.Input ? 2 : 0);
                Set(io, "OutputFormat", f.Format);
                Set(io, "OutputValue", f.Start);
                var bound = Prop(io, "OutputValue").Dynamic as HMIVariableTrigger;
                if (bound == null || bound.VarName != f.Tag)
                {
                    var trigger = (HMIVariableTrigger)Prop(io, "OutputValue").CreateDynamic(HMIDynamicCreationType.hmiDynamicCreationTypeVariableDirect, f.Tag);
                    trigger.CycleType = HMIVariableCycleType.hmiVariableCycleTypeOnChange;
                }
                // operator control: only while the enable tag is 1 (e.g. engineer unlock); fields without "enable" stay editable
                var lockTable = new CliAnything.WinCC.Modules.Nav.Table(false).Add(1, 1, true);
                if (f.Enable != null) { Set(io, "Operation", false); CliAnything.WinCC.Modules.Nav.Kit.Dialog(io, "Operation", f.Enable, lockTable); }
                else CliAnything.WinCC.Modules.Nav.Kit.RemoveDynamic(io, "Operation");
                Set(t, "Visible", false);

                string group;
                if (created && parents.TryGetValue(f.Text, out group))
                {
                    try { Members(Find(d, group)).Add(f.FieldName); }
                    catch (Exception ex) { notes.Add(f.FieldName + " left outside group " + group + ": " + ex.Message); }
                }
            }
            return notes;
        }

        /// <summary>Read-only: IO field exists, bound to its tag, original text hidden.</summary>
        public static List<string> Verify(Document d, IEnumerable<FieldSpec> fields)
        {
            var bad = new List<string>();
            foreach (var f in fields)
            {
                HMIObject io = Find(d, f.FieldName), t = Find(d, f.Text);
                if (io == null) { bad.Add(d.Name + ": " + f.FieldName + " missing"); continue; }
                if (io.Type != "HMIIOField") bad.Add(d.Name + ": " + f.FieldName + " is " + io.Type);
                var trigger = Prop(io, "OutputValue").Dynamic as HMIVariableTrigger;
                if (trigger == null || !string.Equals(trigger.VarName, f.Tag, StringComparison.Ordinal))
                    bad.Add(d.Name + ": " + f.FieldName + " not bound to " + f.Tag);
                if (Int(io, "BoxType") != (f.Input ? 2 : 0)) bad.Add(d.Name + ": " + f.FieldName + " BoxType " + Get(io, "BoxType"));
                if (t != null && Convert.ToBoolean(Get(t, "Visible"))) bad.Add(d.Name + ": " + f.Text + " still visible");
                if (f.Enable != null)
                {
                    string e = CliAnything.WinCC.Modules.Nav.Kit.CheckDialog(io, "Operation", f.Enable, new CliAnything.WinCC.Modules.Nav.Table(false).Add(1, 1, true), new[] { 0, 1, 2 });
                    if (e != null) bad.Add(d.Name + ": " + f.FieldName + "." + e);
                }
            }
            return bad;
        }
    }
}
