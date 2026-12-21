using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using CCPROJECTMGRLib;
using CCTEXTASOLib;
using CCTEXTTRANSMUTERASOLib;

namespace CliAnything.WinCC.Modules.GraphicLists
{
    /// <summary>
    /// Writes through the WinCC configuration ASOs of the project opened in WinCC Explorer.
    /// Parameter layouts follow the verified delivery (WinCC_AI 8.4):
    ///   list  { RLISTID, RLISTNAME, DATATYPE=0, RESOURCETYPE=1 (graphic) }
    ///   entry { RLISTDATAID, RLISTID, RANGE_FROM, RANGE_TO, RANGE_DEFAULT, TEXTID, FLASH_PIC_ID, FLASH_RATE }
    ///   text  { 0, path per language }
    /// </summary>
    public sealed class WinccAso : IDisposable
    {
        ICCProjectConnector connector;
        ICCProjectStorage storage;
        ICCTxtAso text;
        ICCTransmuterAso lists;
        ICCTxtAsoRw textRw;
        ICCTransmuterRw listRw, dataRw;

        public string ProjectName { get; private set; }
        public string ProjectPath { get; private set; }

        public WinccAso(ImportConfig cfg)
        {
            Type t = Type.GetTypeFromProgID("WinCC.ProjectOrganization.1", true);
            connector = (ICCProjectConnector)Activator.CreateInstance(t);
            object found = connector.FindProjectByDSN(cfg.Dsn);
            if (found == null)
                throw new InvalidOperationException("no open project with DSN " + cfg.Dsn + " (open the project in WinCC Explorer)");
            storage = (ICCProjectStorage)found;
            ProjectName = storage.Name;
            ProjectPath = storage.LocalPath;
            if (!SamePath(ProjectPath, cfg.ProjectDir))
                throw new InvalidOperationException("DSN " + cfg.Dsn + " belongs to \"" + ProjectPath + "\", config expects \"" + cfg.ProjectDir + "\"");

            text = (ICCTxtAso)storage.GetAso("WinCC.CCTextRDPAso.1");
            lists = (ICCTransmuterAso)storage.GetAso("WinCC.CCTransmuterRDPAso.1");
            textRw = text.GetRwInterface(ENUM_TXTDATA.ENUM_TEXT);
            listRw = lists.GetRwInterface(ENUM_TRANSMUTERDATA.ENUM_RESOURCELISTS);
            dataRw = lists.GetRwInterface(ENUM_TRANSMUTERDATA.ENUM_RESOURCELISTDATA);
        }

        /// <summary>Creates a text library entry holding the same picture path in every language; returns TEXTID.</summary>
        public int CreateText(string value, int languageCount)
        {
            var p = new object[languageCount + 1];
            p[0] = 0;
            for (int i = 1; i <= languageCount; i++) p[i] = value;
            object prm = p, errors, textId;
            textRw.Create(ref prm, 0, 2052, 0, out errors, out textId);
            Check(errors, "text \"" + value + "\"");
            object id = textId;
            var arr = textId as Array;
            if (arr != null) { id = null; foreach (object o in arr) { id = o; break; } }
            int result = id == null || id is DBNull ? 0 : Convert.ToInt32(id);
            if (result <= 0) throw new InvalidOperationException("text ASO returned no TEXTID for \"" + value + "\"");
            return result;
        }

        /// <summary>Creates an empty graphic list (DATATYPE 0 = decimal ranges, RESOURCETYPE 1 = graphic).</summary>
        public void CreateList(int listId, string name)
        {
            object prm = new object[] { listId, name, 0, 1 };
            object errors;
            listRw.Create(ref prm, 0, 0, out errors);
            Check(errors, "graphic list " + name);
        }

        /// <summary>Maps exactly one Index value to a picture (no flash picture).</summary>
        public void CreateEntry(int dataId, int listId, int index, bool isDefault, int textId)
        {
            object prm = new object[] { dataId, listId, (double)index, (double)index, isDefault ? 1 : 0, textId, 0, 0 };
            object errors;
            dataRw.Create(ref prm, 0, 0, out errors);
            Check(errors, "list " + listId + " index " + index);
        }

        static void Check(object errors, string what)
        {
            if (errors == null || errors is DBNull) return;
            var codes = new List<string>();
            bool bad = false;
            var arr = errors as Array;
            if (arr == null) { bad = NonZero(errors); codes.Add(Convert.ToString(errors)); }
            else foreach (object e in arr) { if (NonZero(e)) bad = true; codes.Add(Convert.ToString(e)); }
            if (bad) throw new InvalidOperationException(what + ": ASO error [" + string.Join(", ", codes) + "]");
        }

        static bool NonZero(object v)
        {
            if (v == null || v is DBNull) return false;
            try { return Convert.ToInt64(v) != 0; } catch { return true; }
        }

        static bool SamePath(string actual, string expected)
        {
            if (string.IsNullOrEmpty(actual)) return false;
            string a = actual.Trim();
            if (a.EndsWith(".mcp", StringComparison.OrdinalIgnoreCase)) a = Path.GetDirectoryName(a);
            return string.Equals(Path.GetFullPath(a).TrimEnd('\\'), Path.GetFullPath(expected).TrimEnd('\\'),
                                 StringComparison.OrdinalIgnoreCase);
        }

        public void Dispose()
        {
            foreach (object o in new object[] { dataRw, listRw, textRw, lists, text, storage, connector })
                if (o != null && Marshal.IsComObject(o)) Marshal.ReleaseComObject(o);
            dataRw = null; listRw = null; textRw = null; lists = null; text = null; storage = null; connector = null;
        }
    }
}
