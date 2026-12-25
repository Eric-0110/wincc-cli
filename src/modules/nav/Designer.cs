using System;
using System.Collections.Generic;
using System.Globalization;
using System.Runtime.InteropServices;
using GRAFEXELib;
using CliAnything.WinCC.Utils;

namespace CliAnything.WinCC.Modules.Nav
{
    /// <summary>Graphics Designer automation on a picture that is already open. Needs a 32-bit STA process.</summary>
    public sealed class Designer
    {
        public readonly Application App;
        public readonly Document Doc;

        public Designer(string documentName)
        {
            if (IntPtr.Size != 4) throw new InvalidOperationException("must run as a 32-bit process");
            if (System.Threading.Thread.CurrentThread.GetApartmentState() != System.Threading.ApartmentState.STA)
                throw new InvalidOperationException("must run on an STA thread");
            App = (Application)Activator.CreateInstance(Type.GetTypeFromProgID("Grafexe.Application", true));
            if (!App.IsConnectedToProject) throw new InvalidOperationException("Graphics Designer is not connected to a WinCC project");
            foreach (Document d in App.Documents)
                if (string.Equals(d.Name, documentName, StringComparison.OrdinalIgnoreCase)) Doc = d;
            if (Doc == null) throw new InvalidOperationException(documentName + " is not open in the Graphics Designer");
        }

        /// <summary>Wraps a document the caller already holds (e.g. a new picture before SaveAs).</summary>
        public Designer(Application app, Document doc)
        {
            if (IntPtr.Size != 4) throw new InvalidOperationException("must run as a 32-bit process");
            App = app; Doc = doc;
        }
        public string GraCS { get { return App.ApplicationDataPath; } }

        public HMIObject Find(string name)
        {
            try { return Doc.HMIObjects[name]; }
            catch (COMException) { return null; }
            catch (ArgumentException) { return null; }
        }

        public HMIObject Get(string name)
        {
            HMIObject o = Find(name);
            if (o == null) throw new InvalidOperationException("object not found: " + name);
            return o;
        }

        public bool Delete(string name)
        {
            HMIObject o = Find(name);
            if (o == null) return false;
            o.Delete();
            return true;
        }

        public HMIObject Add(string progId, string name, int x, int y, int w, int h)
        {
            HMIObject o;
            using (Prof.Scope("Designer.Add: AddHMIObject")) o = Doc.HMIObjects.AddHMIObject(name, progId);
            Set(o, "Left", x); Set(o, "Top", y);
            Set(o, "Width", Math.Max(1, w)); Set(o, "Height", Math.Max(1, h));
            return o;
        }

        /// <summary>
        /// Object type + property names that the type does not have. A missing name makes the lookup enumerate all ~100 properties
        /// (~400 ms per object for the 5 shape properties an ellipse lacks), so the answer is remembered per type.
        /// </summary>
        static readonly HashSet<string> missing = new HashSet<string>(StringComparer.Ordinal);

        public static HMIProperty Prop(HMIObject o, string name)
        {
            string key = o.Type + "|" + name;
            if (missing.Contains(key)) throw new MissingMemberException("property " + name + " missing on " + o.Type);
            using (Prof.Scope("Designer.Prop by name"))
            {
                try
                {
                    HMIProperty p = o.Properties[name];
                    if (p != null && string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) return p;
                }
                catch (COMException) { }
                catch (ArgumentException) { }
            }
            using (Prof.Scope("Designer.Prop MISS (enumerates all properties)"))
                foreach (HMIProperty p in o.Properties) if (string.Equals(p.Name, name, StringComparison.Ordinal)) return p;
            missing.Add(key);
            throw new MissingMemberException("property " + name + " missing on " + o.ObjectName.value);
        }

        public static object Value(HMIObject o, string name) { return Prop(o, name).value; }
        public static int Int(HMIObject o, string name) { return Convert.ToInt32(Value(o, name), CultureInfo.InvariantCulture); }

        public static void Set(HMIObject o, string name, object value)
        {
            using (Prof.Scope("Designer.Set (lookup + read type + write)"))
            {
                HMIProperty p = Prop(o, name);
                object old = null;
                try { old = p.value; } catch (COMException) { }
                if (old != null && value != null && old.GetType() != value.GetType())
                    value = Convert.ChangeType(value, old.GetType(), CultureInfo.InvariantCulture);
                using (Prof.Scope("Designer.Set: the write itself")) p.value = value;
            }
        }

        public static bool TrySet(HMIObject o, string name, object value)
        {
            try { Set(o, name, value); return true; }
            catch (MissingMemberException) { return false; }
            catch (COMException) { return false; }
            catch (InvalidCastException) { return false; }
        }

        /// <summary>Adds a VBS action to an object event; the body is the code inside the generated Sub.</summary>
        public static void EventScript(HMIObject o, string eventName, string body)
        {
            HMIEvent ev = null;
            foreach (HMIEvent e in o.Events) if (e.EventName == eventName) { ev = e; break; }
            if (ev == null) throw new InvalidOperationException(o.ObjectName.value + " has no event " + eventName);
            var script = (IHMIScriptInfo)ev.Actions.AddAction(HMIActionCreationType.hmiActionCreationTypeVBScript);
            script.SourceCode = body;
            if (!script.Compiled) throw new InvalidOperationException(eventName + " VBS of " + o.ObjectName.value + " does not compile:\r\n" + body);
        }

        /// <summary>Adds a cyclic VBS dynamic to a property; $RESULT in the body is replaced by the function name.</summary>
        public static void CyclicDynamic(HMIObject o, string property, string body, HMICycleType cycle)
        {
            var script = (IHMIScriptInfo)Prop(o, property).CreateDynamic(HMIDynamicCreationType.hmiDynamicCreationTypeVBScript, "");
            string proto = script.Prototype ?? "";
            int i = proto.IndexOf("Function ", StringComparison.OrdinalIgnoreCase);
            if (i < 0) throw new InvalidOperationException("unexpected dynamic prototype: " + proto);
            string fn = proto.Substring(i + 9).Split('(')[0].Trim();
            script.SourceCode = body.Replace("$RESULT", fn);
            script.Trigger.Type = HMITriggerType.hmiTriggerTypeStandardCycle;
            script.Trigger.CycleType = cycle;
            if (!script.Compiled) throw new InvalidOperationException(property + " dynamic of " + o.ObjectName.value + " does not compile:\r\n" + script.SourceCode);
        }
    }
}
